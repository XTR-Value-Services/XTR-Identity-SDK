"""Authorization code/PKCE, validated OIDC identity, and rotating refresh tokens.

Tokens are intentionally held only in process memory. No credentials or private
provider implementation are needed by this public client.
"""

from __future__ import annotations

import base64
import hashlib
import hmac
import json
import secrets
import threading
import time
import uuid
import webbrowser
from dataclasses import dataclass, field, replace
from enum import Enum
from http.server import BaseHTTPRequestHandler, HTTPServer
from http.client import LineTooLong
from typing import Any, Callable, cast
from urllib.parse import parse_qs, unquote, urlencode, urljoin, urlsplit

import requests
from authlib.oidc.core import CodeIDToken
from joserfc import jwt
from joserfc.errors import InvalidKeyIdError
from joserfc.jwk import KeySet

from .models import (
    IdentityAccess, IdentityApplication, IdentityEntitlement, IdentityGroup,
    IdentityOrganization, IdentityPage, IdentityProfile, IdentityUser,
)


class Provider(str, Enum):
    MCS = "MCS"
    XTR = "XTR"


_ENDPOINTS = {
    Provider.MCS: (
        "https://mcsaccount.azurewebsites.net/",
        "https://mooreauthenticationapi.azurewebsites.net/",
    ),
    Provider.XTR: (
        "https://xtraccountserver-bah0h5bqfbb5cje8.centralus-01.azurewebsites.net/",
        "https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/",
    ),
}


class AuthenticationError(Exception):
    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code


def _https_address(value: str) -> None:
    parsed = urlsplit(value)
    if (
        parsed.scheme != "https"
        or not parsed.hostname
        or parsed.username is not None
        or parsed.password
        or parsed.query
        or parsed.fragment
    ):
        raise ValueError("Use an absolute HTTPS URL without credentials, query, or fragment.")


def _origin(value: str) -> tuple[str, str | None, int]:
    parsed = urlsplit(value)
    return parsed.scheme, parsed.hostname, parsed.port or (443 if parsed.scheme == "https" else 80)


def _api_request(api_address: str, path: str, kwargs: dict[str, Any]) -> tuple[str, dict[str, str]]:
    parsed = urlsplit(path)
    decoded_path = unquote(parsed.path)
    if (parsed.scheme or parsed.netloc or parsed.fragment or path.startswith(("/", "\\"))
            or "\\" in decoded_path or any(part in (".", "..") for part in decoded_path.split("/"))):
        raise ValueError("Supply a relative API path.")
    address = urljoin(api_address, path)
    if _origin(address) != _origin(api_address) or not address.startswith(api_address):
        raise ValueError("The request must remain within the configured API base address.")
    forbidden = {"allow_redirects", "verify", "auth", "cookies", "proxies", "cert"}
    if forbidden.intersection(kwargs):
        raise ValueError("Per-request security overrides are not supported.")
    headers = dict(kwargs.pop("headers", {}))
    if any(not isinstance(name, str) or name.lower() in ("authorization", "mcs-organization-id", "host") for name in headers):
        raise ValueError("Authentication and organization headers are managed by the SDK.")
    return address, headers


@dataclass(frozen=True)
class ResourceOptions:
    """A startup-approved resource, its exact API base, and its requested API scopes."""

    resource: str
    api_base_address: str
    scopes: tuple[str, ...]

    def __post_init__(self) -> None:
        object.__setattr__(self, "scopes", tuple(self.scopes))
        if self.resource not in ("urn:xtr:authentication-api", "urn:xtr:valuation-api"):
            raise ValueError("Select a supported resource.")
        _https_address(self.api_base_address)
        if not self.api_base_address.endswith("/"):
            raise ValueError("API base addresses must end with a slash.")
        prefix = "auth." if self.resource == "urn:xtr:authentication-api" else "valuation."
        if not self.scopes or len(set(self.scopes)) != len(self.scopes) or any(
            not scope.startswith(prefix) or any(char.isspace() for char in scope) for scope in self.scopes
        ):
            raise ValueError("Supply distinct API scopes belonging to the configured resource.")


@dataclass(frozen=True)
class Options:
    provider: Provider
    client_id: str
    resource: str = "urn:xtr:authentication-api"
    scopes: tuple[str, ...] = (
        "openid", "profile", "offline_access", "auth.profile.read", "auth.organizations.read"
    )
    authority: str | None = None
    api_base_address: str | None = None
    additional_resources: tuple[ResourceOptions, ...] = ()

    def __post_init__(self) -> None:
        if not isinstance(self.provider, Provider) or not self.client_id.strip() or len(self.client_id) > 100:
            raise ValueError("Select an MCS or XTR provider and an assigned client ID.")
        object.__setattr__(self, "scopes", tuple(self.scopes))
        object.__setattr__(self, "additional_resources", tuple(self.additional_resources))
        if (
            "openid" not in self.scopes
            or len(self.scopes) > 32
            or len(set(self.scopes)) != len(self.scopes)
            or any(not scope or any(char.isspace() for char in scope) for scope in self.scopes)
        ):
            raise ValueError("Provide distinct scopes including openid.")
        if self.resource not in ("urn:xtr:authentication-api", "urn:xtr:valuation-api"):
            raise ValueError("Select one supported resource.")
        if self.resource != "urn:xtr:authentication-api" and not self.api_base_address:
            raise ValueError("An API base address is required for this resource.")
        if any(not isinstance(item, ResourceOptions) for item in self.additional_resources):
            raise ValueError("Additional resources must be ResourceOptions values.")
        if len(set(self.resources)) != len(self.resources) or len(self.all_scopes) > 32:
            raise ValueError("Configure each resource once, with at most 32 combined scopes.")
        prefix = "auth." if self.resource == "urn:xtr:authentication-api" else "valuation."
        if any(scope not in ("openid", "profile", "email", "offline_access") and not scope.startswith(prefix)
               for scope in self.scopes):
            raise ValueError("Primary API scopes must belong to the primary resource.")
        if self.additional_resources and "offline_access" not in self.scopes:
            raise ValueError("Combined connections require approved refresh access for resource token acquisition.")
        for address in (self.issuer, self.api_address):
            _https_address(address)
            if not address.endswith("/"):
                raise ValueError("Base addresses must end with a slash.")

    @property
    def issuer(self) -> str:
        return self.authority or _ENDPOINTS[self.provider][0]

    @property
    def api_address(self) -> str:
        return self.api_base_address or _ENDPOINTS[self.provider][1]

    @property
    def resources(self) -> tuple[str, ...]:
        return (self.resource,) + tuple(item.resource for item in self.additional_resources)

    @property
    def all_scopes(self) -> tuple[str, ...]:
        return tuple(dict.fromkeys(self.scopes + tuple(scope for item in self.additional_resources for scope in item.scopes)))

    def api_address_for(self, resource: str) -> str:
        if resource == self.resource:
            return self.api_address
        for item in self.additional_resources:
            if item.resource == resource:
                return item.api_base_address
        raise ValueError("The resource was not configured at application startup.")

    def scopes_for(self, resource: str) -> tuple[str, ...]:
        if resource == self.resource:
            return self.scopes
        for item in self.additional_resources:
            if item.resource == resource:
                protocol = tuple(scope for scope in self.scopes if scope in ("openid", "profile", "email", "offline_access"))
                return protocol + item.scopes
        raise ValueError("The resource was not configured at application startup.")


@dataclass(frozen=True)
class Session:
    claims: dict[str, Any]
    expires_at: float
    session_expires_at: float
    scopes: tuple[str, ...]
    _access_token: str = field(repr=False)
    _refresh_token: str | None = field(repr=False)
    _nonce: str = field(repr=False)
    access_scopes: tuple[str, ...] = ()


def _unique_object(pairs: list[tuple[str, Any]]) -> dict[str, Any]:
    result: dict[str, Any] = {}
    for key, value in pairs:
        if key in result:
            raise AuthenticationError("invalid_response", "The server returned duplicate JSON fields.")
        result[key] = value
    return result


class IdentityClient:
    """One application connection with resource-bound tokens; call blocking methods off the UI thread."""

    def __init__(
        self,
        options: Options,
        *,
        open_browser: Callable[[str], Any] = webbrowser.open,
    ):
        self._options = options
        self._http = requests.Session()
        self._lock = threading.RLock()
        self._session: Session | None = None
        self._resource_tokens: dict[str, tuple[str, float, tuple[str, ...]]] = {}
        self._metadata: dict[str, Any] | None = None
        self._keys: dict[str, Any] | None = None
        self._metadata_expires = 0.0
        self._open_browser = open_browser

    @property
    def options(self) -> Options:
        """The immutable provider/resource selection captured when this client was created."""
        return self._options

    @property
    def session(self) -> Session | None:
        with self._lock:
            return self._session

    def login(self, *, timeout: float = 300, cancel: threading.Event | None = None, force_consent: bool = False) -> Session:
        """Open the system browser and consume one state-bound IP-loopback callback."""
        if timeout <= 0:
            raise ValueError("The login timeout must be positive.")
        with self._lock:
            self._session = None
            self._resource_tokens.clear()
            metadata = self._discover()
            state, nonce, verifier = (secrets.token_urlsafe(32) for _ in range(3))
            result: dict[str, str] = {}
            expected_host: list[str] = []

            class CallbackHandler(BaseHTTPRequestHandler):
                def setup(self) -> None:
                    super().setup()
                    self.rfile = BoundedHeaderReader(self.rfile)

                def log_message(self, *_args: Any) -> None:
                    # The callback includes an authorization code: never log its request URL.
                    pass

                def do_GET(self) -> None:
                    parsed = urlsplit(self.path)
                    query = parse_qs(parsed.query, keep_blank_values=True, max_num_fields=20)
                    states = query.get("state", [])
                    codes = query.get("code", [])
                    errors = query.get("error", [])
                    accepted = (
                        len(self.path) <= 8192
                        and parsed.path == "/callback"
                        and self.headers.get("Host") == expected_host[0]
                        and len(self.headers.get_all("Host", [])) == 1
                        and "Content-Length" not in self.headers
                        and "Transfer-Encoding" not in self.headers
                        and len(states) == 1
                        and hmac.compare_digest(states[0].encode("utf-8"), state.encode("ascii"))
                        and ((len(codes) == 1 and bool(codes[0]) and not errors) or (len(errors) == 1 and not codes))
                        and not result
                    )
                    self.send_response(200 if accepted else 400)
                    self.send_header("Content-Type", "text/plain; charset=utf-8")
                    self.send_header("Cache-Control", "no-store")
                    self.send_header("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'")
                    self.end_headers()
                    self.wfile.write(b"Return to the application." if accepted else b"Invalid callback.")
                    if accepted:
                        result.update({"code": codes[0]} if codes else {"error": errors[0]})

            class BoundedHeaderReader:
                def __init__(self, stream):
                    self.stream = stream
                    self.remaining = 8192

                def readline(self, size=-1):
                    limit = self.remaining + 1 if size < 0 else min(size, self.remaining + 1)
                    line = self.stream.readline(limit)
                    self.remaining -= len(line)
                    if self.remaining < 0:
                        raise LineTooLong("callback request headers")
                    return line

                def close(self):
                    self.stream.close()

            class CallbackServer(HTTPServer):
                def get_request(self) -> Any:
                    connection, address = super().get_request()
                    connection.settimeout(2)
                    return connection, address

                def handle_error(self, *_args: Any) -> None:
                    # Malformed callback requests must not write URLs or stack traces to stderr.
                    pass

            with CallbackServer(("127.0.0.1", 0), CallbackHandler) as listener:
                listener.timeout = 0.2
                expected_host.append(f"127.0.0.1:{listener.server_port}")
                redirect_uri = f"http://{expected_host[0]}/callback"
                challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode("ascii")).digest()).rstrip(b"=").decode()
                parameters = {
                    "client_id": self.options.client_id,
                    "response_type": "code",
                    "redirect_uri": redirect_uri,
                    "scope": " ".join(self.options.all_scopes),
                    "resource": self.options.resources,
                    "state": state,
                    "nonce": nonce,
                    "code_challenge": challenge,
                    "code_challenge_method": "S256",
                }
                if force_consent:
                    parameters["prompt"] = "consent"
                authorization = metadata["authorization_endpoint"] + "?" + urlencode(parameters, doseq=True)
                if self._open_browser(authorization) is False:
                    raise AuthenticationError("browser_unavailable", "The system browser could not be opened.")
                deadline = time.monotonic() + timeout
                while not result:
                    if cancel is not None and cancel.is_set():
                        raise AuthenticationError("cancelled", "Sign-in was cancelled.")
                    if time.monotonic() >= deadline:
                        raise AuthenticationError("timeout", "Sign-in timed out.")
                    listener.handle_request()
                if "error" in result:
                    raise AuthenticationError("access_denied", "The connection was not approved.")
                tokens = self._token_request({
                    "grant_type": "authorization_code",
                    "client_id": self.options.client_id,
                    "redirect_uri": redirect_uri,
                    "code": result["code"],
                    "code_verifier": verifier,
                    "resource": self.options.resource,
                })
                self._session = self._validate_tokens(tokens, nonce, None)
                return self._session

    def get_access_token(self, resource: str | None = None) -> str:
        """Return a usable token, refreshing once when concurrent callers need renewal."""
        resource = self.options.resource if resource is None else resource
        self.options.api_address_for(resource)
        with self._lock:
            current = self._require_session()
            if resource == self.options.resource:
                if current.expires_at <= time.time() + 30:
                    current = self._refresh(current, resource)
                return current._access_token
            cached = self._resource_tokens.get(resource)
            if cached is not None and min(cached[1], current.session_expires_at) > time.time() + 30:
                return cached[0]
            self._refresh(current, resource)
            return self._resource_tokens[resource][0]

    def refresh(self) -> Session:
        with self._lock:
            return self._refresh(self._require_session())

    def _token_scopes(self, resource: str, previous: Session | None) -> tuple[str, ...]:
        configured = self.options.scopes_for(resource)
        if previous is None:
            return configured
        if resource == self.options.resource:
            granted = previous.access_scopes or previous.scopes
            return tuple(scope for scope in configured if scope in granted)
        cached = self._resource_tokens.get(resource)
        # Retain the grant bound even after token expiry or an explicit target denial.
        # Only a new connection or local logout discards these prior grants.
        return tuple(scope for scope in configured if scope in cached[2]) if cached is not None else configured

    def _refresh(self, previous: Session, resource: str | None = None) -> Session:
        resource = resource or self.options.resource
        if not previous._refresh_token:
            self.sign_out()
            raise AuthenticationError("login_required", "Interactive sign-in is required.")
        self._discover()
        try:
            tokens = self._token_request({
                "grant_type": "refresh_token",
                "client_id": self.options.client_id,
                "refresh_token": previous._refresh_token,
                "resource": resource,
                "scope": " ".join(self._token_scopes(resource, previous)),
            })
            replacement = self._validate_tokens(tokens, previous._nonce, previous, resource)
            if not replacement._refresh_token or replacement._refresh_token == previous._refresh_token:
                raise AuthenticationError("invalid_response", "The server did not rotate the refresh token.")
            if resource == self.options.resource:
                self._session = replacement
            else:
                self._resource_tokens[resource] = (replacement._access_token, replacement.expires_at, replacement.access_scopes)
                self._session = replace(previous, claims=replacement.claims,
                                        _refresh_token=replacement._refresh_token,
                                        session_expires_at=replacement.session_expires_at,
                                        expires_at=min(previous.expires_at, replacement.session_expires_at))
            return self._session
        except AuthenticationError as error:
            # This explicit provider response is emitted before redemption. Other failures
            # may already have rotated the credential and cannot safely be retried.
            if error.code != "resource_unavailable":
                self.sign_out()
            raise
        except Exception:
            # A lost response may already have rotated the token; never replay that token.
            self.sign_out()
            raise

    def sign_out(self) -> None:
        """Forget this process's tokens. This does not end the provider's browser session."""
        with self._lock:
            self._session = None
            self._resource_tokens.clear()

    def disconnect(self) -> None:
        """Revoke the remote connection and clear local tokens; report remote failure."""
        with self._lock:
            previous = self._session
            if previous is None:
                return
            try:
                metadata = self._discover()
                endpoint = metadata.get("revocation_endpoint", "")
                self._provider_endpoint(endpoint)
                response = self._http.post(endpoint, data={
                    "client_id": self.options.client_id,
                    "token": previous._refresh_token or previous._access_token,
                    "token_type_hint": "refresh_token" if previous._refresh_token else "access_token",
                }, timeout=30, allow_redirects=False)
                try:
                    if not 200 <= response.status_code < 300:
                        raise AuthenticationError("revocation_failed", "The server did not confirm disconnection.")
                finally:
                    response.close()
            except requests.RequestException:
                raise AuthenticationError("revocation_failed", "The disconnection request failed.") from None
            finally:
                self.sign_out()

    def _require_session(self) -> Session:
        if self._session is None or self._session.session_expires_at <= time.time():
            self.sign_out()
            raise AuthenticationError("login_required", "Interactive sign-in is required.")
        return self._session

    def _provider_endpoint(self, endpoint: str) -> None:
        _https_address(endpoint)
        if _origin(endpoint) != _origin(self.options.issuer):
            raise AuthenticationError("invalid_metadata", "Provider endpoints must use the configured HTTPS origin.")

    def _discover(self, *, force: bool = False) -> dict[str, Any]:
        if not force and self._metadata is not None and self._metadata_expires > time.monotonic():
            return self._metadata
        metadata = self._json_request("GET", urljoin(self.options.issuer, ".well-known/openid-configuration"))
        if metadata.get("issuer") != self.options.issuer:
            raise AuthenticationError("invalid_metadata", "Discovery returned a different issuer.")
        for name in ("authorization_endpoint", "token_endpoint", "jwks_uri"):
            self._provider_endpoint(metadata.get(name, ""))
        if not set(metadata.get("id_token_signing_alg_values_supported", [])).intersection(("RS256", "ES256")):
            raise AuthenticationError("invalid_metadata", "No supported ID-token signature algorithm was advertised.")
        keys = self._json_request("GET", metadata["jwks_uri"])
        if not isinstance(keys.get("keys"), list):
            raise AuthenticationError("invalid_metadata", "The provider signing keys are invalid.")
        self._keys = keys
        self._metadata = metadata
        self._metadata_expires = time.monotonic() + 3600
        return metadata

    def _json_request(self, method: str, endpoint: str, **kwargs: Any) -> dict[str, Any]:
        self._provider_endpoint(endpoint)
        try:
            with self._http.request(method, endpoint, timeout=30, allow_redirects=False, stream=True, **kwargs) as response:
                body = bytearray()
                for chunk in response.iter_content(8192):
                    body.extend(chunk)
                    if len(body) > 1024 * 1024:
                        raise AuthenticationError("invalid_response", "The provider response exceeded the size limit.")
                result = json.loads(body, object_pairs_hook=_unique_object)
                if not isinstance(result, dict):
                    raise AuthenticationError("invalid_response", "The provider returned an invalid JSON response.")
                if not 200 <= response.status_code < 300 or "error" in result:
                    code = "login_required" if result.get("error") == "invalid_grant" else "request_failed"
                    if (response.status_code == 400 and result.get("error") == "invalid_target"
                            and "access_token" not in result and "refresh_token" not in result):
                        code = "resource_unavailable"
                    raise AuthenticationError(code, "The provider request failed.")
                return result
        except requests.RequestException:
            raise AuthenticationError("transport_error", "The provider request could not be completed.") from None
        except (ValueError, UnicodeDecodeError):
            raise AuthenticationError("invalid_response", "The provider returned invalid JSON.") from None

    def _token_request(self, form: dict[str, str]) -> dict[str, Any]:
        return self._json_request("POST", self._discover()["token_endpoint"], data=form)

    def _validate_tokens(self, tokens: dict[str, Any], nonce: str, previous: Session | None,
                         resource: str | None = None) -> Session:
        access = tokens.get("access_token")
        lifetime = tokens.get("expires_in")
        refresh = tokens.get("refresh_token")
        if (
            not isinstance(access, str) or not access
            or str(tokens.get("token_type", "")).lower() != "bearer"
            or type(lifetime) is not int or not 0 < lifetime <= 86400
            or (refresh is not None and (not isinstance(refresh, str) or not refresh))
        ):
            raise AuthenticationError("invalid_response", "The token response is invalid.")
        authorized = self._token_scopes(resource or self.options.resource, previous)
        if "scope" in tokens and not isinstance(tokens["scope"], str):
            raise AuthenticationError("invalid_response", "The granted scopes are invalid.")
        scopes = tuple(tokens["scope"].split()) if isinstance(tokens.get("scope"), str) else authorized
        if "openid" not in scopes or len(set(scopes)) != len(scopes) or not set(scopes).issubset(authorized):
            raise AuthenticationError("invalid_response", "The response changed the authorized scopes.")
        if previous is None and "offline_access" in scopes and not refresh:
            raise AuthenticationError("invalid_response", "The server did not return the requested refresh token.")
        if "id_token" in tokens:
            if not isinstance(tokens["id_token"], str) or not tokens["id_token"]:
                raise AuthenticationError("invalid_response", "The ID token is invalid.")
            claims = self._validate_identity(tokens["id_token"], access, nonce, previous)
        elif previous is not None:
            claims = previous.claims.copy()
        else:
            raise AuthenticationError("invalid_response", "The server did not return an ID token.")
        session_expiry = previous.session_expires_at if previous else time.time() + 86400
        if "connection_expires_at" in tokens:
            provider_expiry = tokens["connection_expires_at"]
            if type(provider_expiry) is not int or not 0 <= provider_expiry <= 253402300799:
                raise AuthenticationError("invalid_response", "The connection expiry is invalid.")
            session_expiry = min(session_expiry, provider_expiry)
        if session_expiry <= time.time():
            raise AuthenticationError("login_required", "The connection has expired.")
        access_expiry = time.time() + lifetime
        if not refresh:
            session_expiry = min(session_expiry, access_expiry)
        access_expiry = min(session_expiry, access_expiry)
        granted = self.options.all_scopes if self.options.additional_resources else scopes
        return Session(claims, access_expiry, session_expiry,
                       granted, access, refresh, nonce, scopes)

    def _validate_identity(self, encoded: str, access: str, nonce: str, previous: Session | None) -> dict[str, Any]:
        metadata = self._discover()
        algorithms = list(set(metadata["id_token_signing_alg_values_supported"]).intersection(("RS256", "ES256")))
        parameters = {"client_id": self.options.client_id, "access_token": access}
        if previous is None:
            parameters["nonce"] = nonce
        options = {
            "iss": {"essential": True, "value": self.options.issuer},
            "sub": {"essential": True},
            "aud": {"essential": True, "value": self.options.client_id},
            "exp": {"essential": True},
            "iat": {"essential": True},
        }
        try:
            try:
                decoded = jwt.decode(encoded, KeySet.import_key_set(self._keys), algorithms=algorithms)
            except InvalidKeyIdError:
                # Retry discovery once for signing-key rollover, never for a known-key bad signature.
                self._discover(force=True)
                decoded = jwt.decode(encoded, KeySet.import_key_set(self._keys), algorithms=algorithms)
            claims = CodeIDToken(decoded.claims, decoded.header, options, parameters)
            claims.validate(leeway=30)
            if not isinstance(claims.get("sub"), str) or not claims["sub"]:
                raise ValueError("Missing subject")
            if previous is not None:
                if claims["sub"] != previous.claims["sub"]:
                    raise ValueError("Changed subject")
                for name in ("auth_time", "azp"):
                    if name in claims and claims[name] != previous.claims.get(name):
                        raise ValueError("Changed identity")
                    if name not in claims and name in previous.claims:
                        claims[name] = previous.claims[name]
                if "nonce" in claims and not hmac.compare_digest(claims["nonce"], nonce):
                    raise ValueError("Changed nonce")
            return dict(claims)
        except Exception:
            raise AuthenticationError("invalid_identity", "The ID token could not be validated.") from None

    def request(self, method: str, path: str, *, organization_id: str | None = None,
                resource: str | None = None, **kwargs: Any) -> requests.Response:
        """Send an authenticated API request only within the configured API origin/base path."""
        resource = self.options.resource if resource is None else resource
        api_address = self.options.api_address_for(resource)
        address, headers = _api_request(api_address, path, kwargs)
        headers["Authorization"] = "Bearer " + self.get_access_token(resource)
        if organization_id is not None:
            organization = uuid.UUID(str(organization_id))
            if organization.int == 0:
                raise ValueError("A nonempty organization ID is required.")
            headers["MCS-Organization-Id"] = str(organization)
        kwargs.setdefault("timeout", 30)
        return self._http.request(method, address, headers=headers, allow_redirects=False, **kwargs)

    def _read(self, endpoint: str, organization_id: str | None = None, **params: Any) -> dict[str, Any]:
        if "urn:xtr:authentication-api" not in self.options.resources:
            raise ValueError("Directory methods require an authentication-api connection.")
        if endpoint not in ("Me", "Organizations") and organization_id is None:
            raise ValueError("An explicit organization ID is required.")
        with self.request("GET", "api/Integrations/v1/" + endpoint, organization_id=organization_id,
                          resource="urn:xtr:authentication-api", params=params) as response:
            if not 200 <= response.status_code < 300:
                raise AuthenticationError("api_request_failed", f"The API returned HTTP {response.status_code}.")
            return response.json()

    def me(self) -> IdentityProfile:
        return cast(IdentityProfile, self._read("Me"))

    def organizations(self) -> IdentityPage[IdentityOrganization]:
        return cast(IdentityPage[IdentityOrganization], self._read("Organizations"))

    def organization(self, organization_id: str) -> IdentityOrganization:
        return cast(IdentityOrganization, self._read("Organization", organization_id))

    def access(self, organization_id: str) -> IdentityAccess:
        return cast(IdentityAccess, self._read("Access", organization_id))

    def applications(self, organization_id: str) -> IdentityPage[IdentityApplication]:
        return cast(IdentityPage[IdentityApplication], self._read("Applications", organization_id))

    def entitlements(self, organization_id: str) -> IdentityPage[IdentityEntitlement]:
        return cast(IdentityPage[IdentityEntitlement], self._read("Entitlements", organization_id))

    def users(self, organization_id: str, *, offset: int = 0, limit: int = 50) -> IdentityPage[IdentityUser]:
        self._pagination(offset, limit)
        return cast(IdentityPage[IdentityUser], self._read("Users", organization_id, offset=offset, limit=limit))

    def groups(self, organization_id: str, *, offset: int = 0, limit: int = 50) -> IdentityPage[IdentityGroup]:
        self._pagination(offset, limit)
        return cast(IdentityPage[IdentityGroup], self._read("Groups", organization_id, offset=offset, limit=limit))

    @staticmethod
    def _pagination(offset: int, limit: int) -> None:
        if type(offset) is not int or type(limit) is not int or offset < 0 or not 1 <= limit <= 100:
            raise ValueError("Use offset >= 0 and a limit between 1 and 100.")

    def close(self) -> None:
        self.sign_out()
        self._http.close()

    def for_resource(self, resource: str) -> ResourceClient:
        """Return an HTTP view sharing this connection and its rotating refresh credential."""
        self.options.api_address_for(resource)
        return ResourceClient(self, resource)

    def __enter__(self) -> IdentityClient:
        return self

    def __exit__(self, *_args: Any) -> None:
        self.close()


class ResourceClient:
    """A resource-bound HTTP view. Sign-in, logout and revocation belong to its IdentityClient."""

    def __init__(self, connection: IdentityClient, resource: str):
        connection.options.api_address_for(resource)
        self._connection = connection
        self._resource = resource

    @property
    def resource(self) -> str:
        return self._resource

    def request(self, method: str, path: str, **kwargs: Any) -> requests.Response:
        if "resource" in kwargs:
            raise ValueError("A resource-bound client cannot change its resource.")
        return self._connection.request(method, path, resource=self._resource, **kwargs)

    def get_access_token(self) -> str:
        return self._connection.get_access_token(self._resource)
