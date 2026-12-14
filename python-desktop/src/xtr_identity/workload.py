"""Managed workload credentials for trusted Python processes."""

from __future__ import annotations

import re
import uuid
from typing import Any

import requests

from .client import AuthenticationError, Provider, _ENDPOINTS, _api_request, _https_address


class WorkloadClient:
    """Send organization-scoped requests to one approved API without interactive sign-in."""

    def __init__(self, provider: Provider, api_key: str, *, api_base_address: str | None = None):
        if not isinstance(provider, Provider):
            raise ValueError("Select MCS or XTR.")
        if not isinstance(api_key, str) or not re.fullmatch(r"xtr_wk_[A-Za-z0-9_-]{22}\.[A-Za-z0-9_-]{43}", api_key):
            raise ValueError("Supply a managed workload API key.")

        address = _ENDPOINTS[provider][1] if api_base_address is None else api_base_address
        _https_address(address)
        if not address.endswith("/") or "\\" in address:
            raise ValueError("Use an HTTPS API base address ending in a slash.")

        self._api_address = address
        self._api_key = api_key
        self._http = requests.Session()
        # Environment credentials (.netrc) must never replace the workload header.
        self._http.trust_env = False

    def request(self, method: str, path: str, *, organization_id: str, **kwargs: Any) -> requests.Response:
        """Send once with the workload key and a required target organization."""
        if not self._api_key:
            raise RuntimeError("The workload client is closed.")
        organization = uuid.UUID(str(organization_id))
        if not organization.int:
            raise ValueError("A nonempty organization ID is required.")
        if "hooks" in kwargs or "resource" in kwargs:
            raise ValueError("Workload requests do not support hooks or resource overrides.")

        address, headers = _api_request(self._api_address, path, kwargs)
        headers["MCS-Organization-Id"] = str(organization)
        headers["Authorization"] = "XTR-Workload " + self._api_key
        kwargs.setdefault("timeout", 30)
        try:
            response = self._http.request(method, address, headers=headers, allow_redirects=False, **kwargs)
        except requests.RequestException as error:
            if error.request is not None:
                error.request.headers.pop("Authorization", None)
            raise

        # Requests retains the prepared request and can prepare a redirect even when following is disabled.
        response.request.headers.pop("Authorization", None)
        if 300 <= response.status_code < 400:
            response.close()
            raise AuthenticationError("redirect_rejected", "Authenticated API redirects are not followed.")
        return response

    def close(self) -> None:
        self._api_key = ""
        self._http.close()

    def __enter__(self) -> WorkloadClient:
        return self

    def __exit__(self, *_args: Any) -> None:
        self.close()
