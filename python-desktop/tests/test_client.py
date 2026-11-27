import base64
import hashlib
import io
import json
import threading
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from urllib.parse import parse_qs, urlsplit

import requests
from joserfc import jwt
from joserfc.jwk import RSAKey
from requests.adapters import BaseAdapter

from customer_authentication import AuthenticationError, CustomerClient, Options, Provider, ResourceOptions
from dataclasses import replace


class FakeProvider(BaseAdapter):
    issuer = "https://issuer.example.test/"
    subject = "11111111-1111-1111-1111-111111111111"

    def __init__(self):
        self.key = RSAKey.generate_key(2048, parameters={"kid": "test-key"})
        self.other_key = RSAKey.generate_key(2048, parameters={"kid": "other-key"})
        self.nonce = ""
        self.challenge = ""
        self.redirect = ""
        self.token_count = 0
        self.refresh_count = 0
        self.access_lifetime = 300
        self.connection_expiry = int(time.time()) + 3600
        self.failure = ""
        self.refresh_failure = ""
        self.pkce_verified = False
        self.bad_state_rejected = False
        self.foreign_metadata = False
        self.deny_consent = False
        self.revoked_token = None
        self.api_requests = []
        self.callback_error = None
        self.rotate_key = False
        self.jwks_count = 0

    def open_browser(self, address):
        query = parse_qs(urlsplit(address).query)
        self.authorization_parameters = query
        self.nonce = query["nonce"][0]
        self.challenge = query["code_challenge"][0]
        self.redirect = query["redirect_uri"][0]

        def callback():
            try:
                with requests.Session() as browser:
                    browser.trust_env = False
                    bad = browser.get(self.redirect, params={"code": "bad", "state": "bad"}, timeout=3)
                    self.bad_state_rejected = bad.status_code == 400
                    result = {"error": "access_denied"} if self.deny_consent else {"code": "test-code"}
                    result["state"] = query["state"][0]
                    browser.get(self.redirect, params=result, timeout=3).raise_for_status()
            except Exception as error:
                self.callback_error = error

        threading.Thread(target=callback, daemon=True).start()
        return True

    def send(self, request, **kwargs):
        assert kwargs.get("verify") is not False
        path = urlsplit(request.url).path
        if path == "/.well-known/openid-configuration":
            return self.response({
                "issuer": self.issuer,
                "authorization_endpoint": self.issuer + "connect/authorize",
                "token_endpoint": ("https://foreign.example/" if self.foreign_metadata else self.issuer) + "connect/token",
                "revocation_endpoint": self.issuer + "connect/revoke",
                "jwks_uri": self.issuer + "keys",
                "id_token_signing_alg_values_supported": ["RS256"],
            })
        if path == "/keys":
            self.jwks_count += 1
            key = self.other_key if self.rotate_key and self.jwks_count > 1 else self.key
            return self.response({"keys": [key.as_dict(private=False)]})
        if path.startswith("/api/"):
            self.api_requests.append(request)
            return self.response({"items": [], "organizationId": request.headers.get("MCS-Organization-Id")})
        form = parse_qs(request.body)
        if path == "/connect/revoke":
            self.revoked_token = form["token"][0]
            return self.response({})
        self.token_count += 1
        refresh = form["grant_type"][0] == "refresh_token"
        if refresh:
            self.refresh_count += 1
            if self.refresh_failure == "transport":
                raise requests.ConnectionError("Simulated lost response")
            if self.refresh_failure == "duplicate":
                return self.response('{"access_token":"a","access_token":"b"}')
            if self.refresh_failure == "invalid_grant":
                return self.response({"error": "invalid_grant"}, status=400)
        else:
            # OpenIddict rejects scope on authorization-code exchange (ID2074).
            # The consented grant supplies scopes; resource selects the API.
            if "scope" in form:
                return self.response({"error": "invalid_request"}, status=400)
            verifier = form["code_verifier"][0]
            challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode()
            self.pkce_verified = challenge == self.challenge and form["redirect_uri"][0] == self.redirect
        failure = self.refresh_failure if refresh else self.failure
        now = int(time.time())
        claims = {
            "iss": "https://wrong.example/" if failure == "issuer" else self.issuer,
            "sub": "different" if failure == "subject" else self.subject,
            "aud": "wrong-client" if failure == "audience" else "test-desktop",
            "iat": now,
            "exp": now - 100 if failure == "expired" else now + 300,
            "name": "Test User",
        }
        if not refresh or failure == "nonce":
            claims["nonce"] = "wrong" if failure == "nonce" else self.nonce
        if failure == "at_hash":
            claims["at_hash"] = "wrong"
        if failure == "azp":
            claims["azp"] = "wrong-client"
        key = self.other_key if failure == "signature" or self.rotate_key else self.key
        kid = "other-key" if self.rotate_key else "test-key"
        tokens = {
            "access_token": f"access-{self.token_count}",
            "token_type": "Bearer",
            "expires_in": self.access_lifetime,
            "connection_expires_at": self.connection_expiry,
            "refresh_token": "refresh-1" if failure == "same_refresh" else f"refresh-{self.token_count}",
            "id_token": jwt.encode({"alg": "RS256", "kid": kid}, claims, key),
        }
        if failure == "missing_id":
            del tokens["id_token"]
        if failure == "missing_refresh":
            del tokens["refresh_token"]
        return self.response(tokens)

    @staticmethod
    def response(body, status=200):
        response = requests.Response()
        response.status_code = status
        response.raw = io.BytesIO((body if isinstance(body, str) else json.dumps(body)).encode())
        response.headers["Content-Type"] = "application/json"
        return response

    def close(self):
        pass


class ClientTests(unittest.TestCase):
    def test_offline_token_validation(self):
        client, server = self.make_client()
        with self.assertRaises(AttributeError):
            client.options = Options(Provider.XTR, "different-client")
        nonce = "expected-nonce"
        claims = {"iss": server.issuer, "sub": server.subject, "aud": "test-desktop", "nonce": nonce,
                  "iat": int(time.time()), "exp": int(time.time()) + 300}
        def response(identity):
            return {"access_token": "access", "token_type": "Bearer", "expires_in": 300,
                    "refresh_token": "refresh", "id_token": identity,
                    "connection_expires_at": server.connection_expiry}
        encoded = jwt.encode({"alg": "RS256", "kid": "test-key"}, claims, server.key)
        session = client._validate_tokens(response(encoded), nonce, None)
        self.assertEqual(session.claims["sub"], server.subject)
        self.assertEqual(session.session_expires_at, server.connection_expiry)
        for name, value in (("nonce", "wrong"), ("iss", "https://wrong.example/"), ("aud", "wrong"),
                            ("exp", int(time.time()) - 100), ("at_hash", "wrong"), ("azp", "wrong")):
            with self.subTest(claim=name):
                invalid = jwt.encode({"alg": "RS256", "kid": "test-key"}, {**claims, name: value}, server.key)
                with self.assertRaises(AuthenticationError):
                    client._validate_tokens(response(invalid), nonce, None)
        for field, value in (("expires_in", "300"), ("scope", 1), ("refresh_token", 1),
                             ("connection_expires_at", "invalid"), ("id_token", None)):
            with self.subTest(field=field):
                with self.assertRaises(AuthenticationError):
                    client._validate_tokens({**response(encoded), field: value}, nonce, None)

    def make_client(self, provider=Provider.MCS):
        server = FakeProvider()
        client = CustomerClient(Options(provider, "test-desktop", authority=server.issuer,
                                        api_base_address="https://api.example.test/"), open_browser=server.open_browser)
        client._http.mount("https://", server)
        self.addCleanup(client.close)
        return client, server

    def login(self, client, server):
        try:
            return client.login(timeout=5)
        except AuthenticationError:
            if server.callback_error is not None:
                raise AssertionError(f"Loopback callback failed: {server.callback_error}") from None
            raise

    def test_consent_prompt_is_explicit_and_not_sent_by_default(self):
        client, server = self.make_client()
        client.login(timeout=5)
        self.assertNotIn("prompt", server.authorization_parameters)
        client.login(timeout=5, force_consent=True)
        self.assertEqual(["consent"], server.authorization_parameters["prompt"])
        self.assertTrue(server.pkce_verified)

    def test_provider_presets(self):
        presets = {
            Provider.MCS: ("https://mcsaccount.azurewebsites.net/", "https://mooreauthenticationapi.azurewebsites.net/"),
            Provider.XTR: ("https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/",
                           "https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/"),
        }
        for provider, (issuer, api) in presets.items():
            with self.subTest(provider=provider):
                options = Options(provider, "provider-preset-fixture")
                self.assertEqual(options.issuer, issuer)
                self.assertEqual(options.api_address, api)
                self.assertEqual(options.resource, "urn:xtr:authentication-api")
                self.assertEqual(options.scopes, ("openid", "profile", "offline_access", "auth.profile.read", "auth.organizations.read"))
        for provider in (None, "MCS", "XTR", "invalid"):
            with self.assertRaises(ValueError):
                Options(provider, "provider-preset-fixture")

    def test_both_providers_login_refresh_disconnect(self):
        for provider in Provider:
            with self.subTest(provider=provider):
                client, server = self.make_client(provider)
                session = self.login(client, server)
                self.assertEqual(session.claims["sub"], server.subject)
                self.assertTrue(server.pkce_verified)
                self.assertTrue(server.bad_state_rejected)
                self.assertEqual(session.session_expires_at, server.connection_expiry)
                self.assertEqual(client.get_access_token(), "access-1")
                refreshed = client.refresh()
                self.assertEqual(refreshed.session_expires_at, session.session_expires_at)
                self.assertEqual(client.get_access_token(), "access-2")
                client.disconnect()
                self.assertEqual(server.revoked_token, "refresh-2")
                self.assertIsNone(client.session)

    def test_concurrent_refresh_and_local_logout(self):
        client, server = self.make_client()
        server.access_lifetime = 1
        self.login(client, server)
        server.access_lifetime = 300
        with ThreadPoolExecutor(max_workers=12) as workers:
            tokens = list(workers.map(lambda _: client.get_access_token(), range(12)))
        self.assertEqual(server.refresh_count, 1)
        self.assertEqual(set(tokens), {"access-2"})
        client.sign_out()
        self.assertIsNone(server.revoked_token)
        with self.assertRaises(AuthenticationError):
            client.get_access_token()

    def test_identity_failures(self):
        for failure in ("nonce", "issuer", "audience", "signature", "expired", "missing_id", "at_hash", "azp"):
            with self.subTest(failure=failure):
                client, server = self.make_client()
                server.failure = failure
                with self.assertRaises(AuthenticationError):
                    self.login(client, server)
                self.assertIsNone(client.session)

    def test_refresh_failures_invalidate_without_replay(self):
        for failure in ("nonce", "subject", "same_refresh", "missing_refresh", "transport", "duplicate", "invalid_grant"):
            with self.subTest(failure=failure):
                client, server = self.make_client()
                self.login(client, server)
                server.refresh_failure = failure
                with self.assertRaises(AuthenticationError):
                    client.refresh()
                self.assertIsNone(client.session)
                self.assertEqual(server.refresh_count, 1)

    def test_key_rollover(self):
        client, server = self.make_client()
        server.rotate_key = True
        self.login(client, server)
        self.assertEqual(server.jwks_count, 2)

    def test_provider_absolute_expiry(self):
        client, server = self.make_client()
        session = self.login(client, server)
        server.connection_expiry = int(time.time()) + 40
        replacement = client.refresh()
        self.assertLess(replacement.session_expires_at, session.session_expires_at)
        self.assertEqual(replacement.expires_at, server.connection_expiry)
        server.connection_expiry = int(time.time()) - 1
        with self.assertRaises(AuthenticationError):
            client.refresh()
        self.assertIsNone(client.session)

    def test_api_origin_headers_and_pagination(self):
        client, server = self.make_client(Provider.XTR)
        self.login(client, server)
        organization = "22222222-2222-2222-2222-222222222222"
        client.organization(organization)
        self.assertEqual(server.api_requests[-1].headers["MCS-Organization-Id"], organization)
        self.assertEqual(server.api_requests[-1].headers["Authorization"], "Bearer access-1")
        client.users(organization, limit=100)
        self.assertIn("limit=100", server.api_requests[-1].url)
        for path in ("https://foreign.example/", "//foreign.example/", "../escape", "%2e%2e/escape", "\\foreign"):
            with self.subTest(path=path):
                with self.assertRaises(ValueError):
                    client.request("GET", path)
        with self.assertRaises(ValueError):
            client.users(organization, limit=101)
        with self.assertRaises(ValueError):
            client.organization("00000000-0000-0000-0000-000000000000")
        with self.assertRaises(ValueError):
            client.request("GET", "api/test", headers={"Authorization": "wrong"})

    def test_foreign_metadata_consent_and_cancel(self):
        client, server = self.make_client()
        server.foreign_metadata = True
        with self.assertRaises(AuthenticationError):
            self.login(client, server)
        self.assertEqual(server.token_count, 0)
        client, server = self.make_client()
        server.deny_consent = True
        with self.assertRaises(AuthenticationError) as denial:
            self.login(client, server)
        self.assertEqual(denial.exception.code, "access_denied")
        client, server = self.make_client()
        client._open_browser = lambda _: True
        cancel = threading.Event()
        cancel.set()
        with self.assertRaises(AuthenticationError) as cancelled:
            client.login(cancel=cancel)
        self.assertEqual(cancelled.exception.code, "cancelled")
        with self.assertRaises(AuthenticationError) as timeout:
            client.login(timeout=0.1)
        self.assertEqual(timeout.exception.code, "timeout")


class CombinedProvider(FakeProvider):
    """Strict resource-targeting and rotating-family fixture; no real issuer requests."""

    def __init__(self):
        super().__init__()
        self.browser_count = 0
        self.forms = []
        self.expected_refresh = None
        self.bad_scope = False
        self.disabled_resource = None
        self.scope_overrides = {}

    def open_browser(self, address):
        self.browser_count += 1
        self.expected_refresh = None
        return super().open_browser(address)

    def send(self, request, **kwargs):
        if urlsplit(request.url).path.startswith("/api-base/"):
            self.api_requests.append(request)
            return self.response({"items": []})
        if urlsplit(request.url).path != "/connect/token":
            return super().send(request, **kwargs)
        form = parse_qs(request.body)
        self.forms.append(form)
        resources = form.get("resource", [])
        if len(resources) != 1 or resources[0] not in self.authorization_parameters["resource"]:
            return self.response({"error": "invalid_target"}, status=400)
        if resources[0] == self.disabled_resource:
            return self.response({"error": "invalid_target"}, status=400)
        if form["grant_type"] == ["refresh_token"] and form.get("refresh_token") != [self.expected_refresh]:
            return self.response({"error": "invalid_grant"}, status=400)
        response = super().send(request, **kwargs)
        body = json.loads(response.raw.read())
        if response.status_code != 200:
            return self.response(body, response.status_code)
        self.expected_refresh = body["refresh_token"]
        body["access_token"] = resources[0] + "-" + body["access_token"]
        prefix = "auth." if resources[0] == "urn:xtr:authentication-api" else "valuation."
        approved_scopes = " ".join(scope for scope in self.authorization_parameters["scope"][0].split()
                                   if scope.startswith(prefix) or scope in ("openid", "profile", "email", "offline_access"))
        body["scope"] = self.scope_overrides.get(resources[0], form.get("scope", [approved_scopes])[0])
        if self.bad_scope:
            body["scope"] += " valuation.models.write"
        return self.response(body)


class CombinedConnectionTests(unittest.TestCase):
    auth = "urn:xtr:authentication-api"
    valuation = "urn:xtr:valuation-api"

    def make_client(self, narrowed_resource=None, provider=Provider.MCS):
        server = CombinedProvider()
        options = Options(provider, "test-desktop", authority=server.issuer,
                          api_base_address="https://directory.example.test/api-base/",
                          additional_resources=(ResourceOptions(self.valuation, "https://valuation.example.test/",
                                                                 ("valuation.plugins.read", "valuation.models.read")),))
        client = CustomerClient(options, open_browser=server.open_browser)
        if narrowed_resource is not None:
            removed = "auth.organizations.read" if narrowed_resource == self.auth else "valuation.plugins.read"
            server.scope_overrides[narrowed_resource] = " ".join(
                scope for scope in options.scopes_for(narrowed_resource) if scope != removed)
        client._http.mount("https://", server)
        self.addCleanup(client.close)
        client.login(timeout=5)
        return client, server

    def test_code_exchange_omits_scope_and_refresh_selects_resource_scopes(self):
        for provider in Provider:
            with self.subTest(provider=provider):
                client, server = self.make_client(provider=provider)
                self.assertEqual(server.forms[0]["grant_type"], ["authorization_code"])
                self.assertNotIn("scope", server.forms[0])
                self.assertEqual(server.forms[0]["resource"], [self.auth])
                client.get_access_token(self.valuation)
                client.refresh()
                for form in server.forms[1:]:
                    self.assertEqual(form["grant_type"], ["refresh_token"])
                    self.assertEqual(form["scope"][0].split(), list(client.options.scopes_for(form["resource"][0])))
                self.assertEqual(server.browser_count, 1)

    def test_one_browser_combined_consent_and_resource_bound_cached_tokens(self):
        client, server = self.make_client()
        self.assertEqual(server.authorization_parameters["resource"], [self.auth, self.valuation])
        self.assertEqual(set(server.authorization_parameters["scope"][0].split()), set(client.options.all_scopes))
        expiry = client.session.session_expires_at
        directory = client.get_access_token()
        valuation = client.for_resource(self.valuation)
        target = valuation.get_access_token()
        self.assertNotEqual(directory, target)
        self.assertTrue(directory.startswith(self.auth))
        self.assertTrue(target.startswith(self.valuation))
        self.assertEqual(server.refresh_count, 1)
        self.assertEqual(client.get_access_token(), directory)
        self.assertEqual(valuation.get_access_token(), target)
        self.assertEqual(server.refresh_count, 1)
        self.assertEqual(server.browser_count, 1)
        self.assertEqual(expiry, client.session.session_expires_at)
        self.assertIn("valuation.models.read", client.session.scopes)
        client.request("GET", "api/test")
        valuation.request("GET", "api/test")
        self.assertTrue(server.api_requests[-2].url.startswith("https://directory.example.test/api-base/"))
        self.assertEqual(server.api_requests[-2].headers["Authorization"], "Bearer " + directory)
        self.assertTrue(server.api_requests[-1].url.startswith("https://valuation.example.test/"))
        self.assertEqual(server.api_requests[-1].headers["Authorization"], "Bearer " + target)
        client.disconnect()
        self.assertEqual(server.revoked_token, server.expected_refresh)
        self.assertEqual(client._resource_tokens, {})
        with self.assertRaises(AuthenticationError):
            valuation.get_access_token()

    def test_cross_resource_concurrency_uses_latest_rotated_credential(self):
        client, server = self.make_client()
        client._session = replace(client.session, expires_at=time.time() - 1)
        with ThreadPoolExecutor(max_workers=16) as workers:
            tokens = list(workers.map(lambda index: client.get_access_token(self.auth if index % 2 else self.valuation), range(32)))
        self.assertEqual(server.refresh_count, 2)
        self.assertEqual(server.browser_count, 1)
        self.assertEqual(len(set(tokens)), 2)
        self.assertEqual(server.forms[1]["refresh_token"], ["refresh-1"])
        self.assertEqual(server.forms[2]["refresh_token"], ["refresh-2"])
        self.assertNotIn("scope", server.forms[0])
        for form in server.forms[1:]:
            prefix = "auth." if form["resource"] == [self.auth] else "valuation."
            self.assertTrue(all(scope.startswith(prefix) or scope in ("openid", "profile", "offline_access")
                                for scope in form["scope"][0].split()))

    def test_logout_failure_and_cutoff_clear_all_resources(self):
        for failure in ("invalid_grant", "transport"):
            with self.subTest(failure=failure):
                client, server = self.make_client()
                client.get_access_token(self.valuation)
                server.refresh_failure = failure
                with self.assertRaises(AuthenticationError):
                    client.refresh()
                self.assertIsNone(client.session)
                self.assertFalse(client._resource_tokens)
                with self.assertRaises(AuthenticationError):
                    client.get_access_token(self.valuation)
        client, server = self.make_client()
        client.get_access_token(self.valuation)
        client._session = replace(client.session, session_expires_at=time.time() - 1)
        with self.assertRaises(AuthenticationError):
            client.get_access_token(self.valuation)
        self.assertEqual(server.refresh_count, 1)
        self.assertFalse(client._resource_tokens)

    def test_explicit_resource_denial_does_not_consume_shared_refresh_credential(self):
        client, server = self.make_client()
        original = client.session._refresh_token
        server.disabled_resource = self.valuation
        with self.assertRaises(AuthenticationError) as denied:
            client.get_access_token(self.valuation)
        self.assertEqual(denied.exception.code, "resource_unavailable")
        self.assertEqual(client.session._refresh_token, original)
        self.assertEqual(server.refresh_count, 0)
        client.refresh()
        self.assertEqual(server.refresh_count, 1)
        self.assertEqual(server.browser_count, 1)
        self.assertTrue(client.get_access_token().startswith(self.auth))

    def test_each_resource_preserves_narrowed_grant_through_rotation_and_target_denial(self):
        for resource in (self.auth, self.valuation):
            with self.subTest(resource=resource):
                client, server = self.make_client(narrowed_resource=resource)
                client.get_access_token(self.valuation)
                denied_scope = "auth.organizations.read" if resource == self.auth else "valuation.plugins.read"
                granted = client.session.access_scopes if resource == self.auth else client._resource_tokens[resource][2]
                self.assertNotIn(denied_scope, granted)
                original_expiry = client.session.session_expires_at
                # A rotation for the other API must not replace this resource's grant bound.
                if resource == self.auth:
                    client._session = replace(client.session, expires_at=time.time() - 1)
                else:
                    client.refresh()
                    token, _, scopes = client._resource_tokens[resource]
                    client._resource_tokens[resource] = (token, time.time() - 1, scopes)
                server.disabled_resource = resource
                refresh_before = server.expected_refresh
                with self.assertRaises(AuthenticationError) as denied:
                    client.get_access_token(resource)
                self.assertEqual(denied.exception.code, "resource_unavailable")
                self.assertEqual(client.session._refresh_token, refresh_before)
                self.assertNotIn(denied_scope, server.forms[-1]["scope"][0].split())
                # Returning a formerly removed scope is an expansion even if it was
                # included in initial configuration and retained by the issuer grant.
                server.disabled_resource = None
                server.scope_overrides[resource] = " ".join(client.options.scopes_for(resource))
                with self.assertRaises(AuthenticationError) as expanded:
                    client.get_access_token(resource)
                self.assertEqual(expanded.exception.code, "invalid_response")
                self.assertNotIn(denied_scope, server.forms[-1]["scope"][0].split())
                self.assertIsNone(client.session)
                self.assertFalse(client._resource_tokens)
                self.assertEqual(server.browser_count, 1)
                self.assertEqual(original_expiry, server.connection_expiry)

    def test_unconfigured_resources_scope_expansion_and_destinations_rejected(self):
        client, server = self.make_client()
        count = len(server.forms)
        for resource in ("urn:unknown", "", self.auth + " " + self.valuation):
            with self.assertRaises(ValueError):
                client.for_resource(resource)
        self.assertEqual(len(server.forms), count)
        bound = client.for_resource(self.valuation)
        for path in ("https://directory.example.test/", "//foreign.example/", "../escape", "%2e%2e/escape"):
            with self.assertRaises(ValueError):
                bound.request("GET", path)
        with self.assertRaises(ValueError):
            bound.request("GET", "api/test", resource=self.auth)
        self.assertEqual(len(server.forms), count)
        server.bad_scope = True
        with self.assertRaises(AuthenticationError):
            bound.get_access_token()
        self.assertIsNone(client.session)

    def test_combined_configuration_and_explicit_review(self):
        for additional in (
            (ResourceOptions(self.auth, "https://api.example/", ("auth.profile.read",)),),
            ("invalid",),
        ):
            with self.assertRaises(ValueError):
                Options(Provider.MCS, "test-desktop", additional_resources=additional)
        with self.assertRaises(ValueError):
            ResourceOptions(self.valuation, "https://api.example/", ("auth.profile.read",))
        with self.assertRaises(ValueError):
            Options(Provider.MCS, "test-desktop", scopes=("openid", "auth.profile.read"),
                    additional_resources=(ResourceOptions(self.valuation, "https://api.example/", ("valuation.models.read",)),))
        client, server = self.make_client()
        client.get_access_token(self.valuation)
        client.login(timeout=5, force_consent=True)
        self.assertEqual(server.authorization_parameters["prompt"], ["consent"])
        self.assertEqual(server.browser_count, 2)
        self.assertFalse(client._resource_tokens)
        client.sign_out()
        self.assertIsNone(client.session)


if __name__ == "__main__":
    unittest.main()
