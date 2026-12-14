import io
import unittest
import uuid

import requests
from requests.adapters import BaseAdapter

from xtr_identity import AuthenticationError, Provider, WorkloadClient


class WorkloadTransport(BaseAdapter):
    def __init__(self):
        self.calls = []
        self.status = 200

    def send(self, request, **kwargs):
        self.calls.append((request.url, dict(request.headers), request.body))
        if self.status is None:
            raise requests.Timeout("Timed out", request=request)
        response = requests.Response()
        response.request = request
        response.url = request.url
        response.status_code = self.status
        response.raw = io.BytesIO(b"{}")
        if self.status == 307:
            response.headers["Location"] = "https://other.example/"
        return response

    def close(self):
        pass


class WorkloadTests(unittest.TestCase):
    key = "xtr_wk_" + "A" * 20 + "-_." + "b" * 43
    organization = str(uuid.uuid4())

    def client(self, provider=Provider.MCS, address=None):
        client = WorkloadClient(provider, self.key, api_base_address=address)
        self.addCleanup(client.close)
        self.transport = WorkloadTransport()
        client._http.mount("https://", self.transport)
        return client

    def test_provider_requests(self):
        for provider, address in (
            (Provider.MCS, "https://mooreauthenticationapi.azurewebsites.net/"),
            (Provider.XTR, "https://authenticationapi20260323130653-cvdjgqh9ffdqcpaz.centralus-01.azurewebsites.net/"),
        ):
            with self.client(provider) as client:
                path = "api/Authentication/RequestContext"
                with client.request("GET", path, organization_id=self.organization.upper()) as result:
                    self.assertNotIn("Authorization", result.request.headers)
                self.assertEqual(len(self.transport.calls), 1)
                url, headers, _ = self.transport.calls[0]
                self.assertEqual(url, address + path)
                self.assertEqual(headers["Authorization"], "XTR-Workload " + self.key)
                self.assertEqual(headers["MCS-Organization-Id"], self.organization)
                self.assertNotIn(self.key, repr(client))
            with self.assertRaises(RuntimeError):
                client.request("GET", path, organization_id=self.organization)

    def test_invalid_configuration(self):
        for key in (None, "", self.key + "\n", self.key[:-1], self.key + "x", self.key[:-1] + "+", "Bearer " + self.key):
            with self.assertRaises(ValueError) as error:
                WorkloadClient(Provider.XTR, key)
            self.assertNotIn(self.key, str(error.exception))
        for address in ("", "http://api.example/", "https://user@api.example/", "https://api.example/base",
                        "https://api.example/?q=/", "https://api.example/#/"):
            with self.assertRaises(ValueError):
                WorkloadClient(Provider.MCS, self.key, api_base_address=address)
        with self.assertRaises(ValueError):
            WorkloadClient("XTR", self.key)

    def test_rejected_before_transport(self):
        client = self.client(address="https://api.example/base/")
        for path in ("https://other.example/", "//other.example", "/root", "../escape", "%2e%2e/escape", "a%5cb", "a#fragment"):
            with self.assertRaises(ValueError):
                client.request("GET", path, organization_id=self.organization)
        for organization in ("", None, "invalid", str(uuid.UUID(int=0))):
            with self.assertRaises(ValueError):
                client.request("GET", "test", organization_id=organization)
        for name in ("Authorization", "Mcs-Organization-ID", "host", b"Host"):
            with self.assertRaises(ValueError):
                client.request("GET", "test", organization_id=self.organization, headers={name: "override"})
        for name in ("allow_redirects", "verify", "auth", "cookies", "proxies", "cert", "hooks", "resource"):
            with self.assertRaises(ValueError):
                client.request("GET", "test", organization_id=self.organization, **{name: False})
        self.assertEqual(self.transport.calls, [])

    def test_rejected_writes_are_not_retried(self):
        client = self.client(address="https://api.example/base/")
        for status in (401, 403):
            self.transport.status = status
            organization = str(uuid.uuid4())
            with client.request("POST", "jobs?limit=5", organization_id=organization, data=b"job") as response:
                self.assertEqual(response.status_code, status)
            url, headers, body = self.transport.calls[-1]
            self.assertEqual(url, "https://api.example/base/jobs?limit=5")
            self.assertEqual(headers["MCS-Organization-Id"], organization)
            self.assertEqual(body, b"job")
        self.assertEqual(len(self.transport.calls), 2)

    def test_redirect_and_timeout(self):
        client = self.client()
        self.transport.status = 307
        with self.assertRaises(AuthenticationError) as error:
            client.request("POST", "test", organization_id=self.organization)
        self.assertEqual(error.exception.code, "redirect_rejected")
        self.assertEqual(len(self.transport.calls), 1)
        self.transport.status = None
        with self.assertRaises(requests.Timeout) as error:
            client.request("GET", "test", organization_id=self.organization)
        self.assertNotIn("Authorization", error.exception.request.headers)
        self.assertEqual(len(self.transport.calls), 2)
