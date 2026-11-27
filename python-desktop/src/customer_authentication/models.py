"""Public API response shapes. Names preserve the provider's JSON contract."""

from typing import Generic, NotRequired, TypedDict, TypeVar


class CustomerProfile(TypedDict):
    subject: str
    userId: str
    firstName: str | None
    lastName: str | None
    displayName: str | None
    email: NotRequired[str | None]


class CustomerOrganization(TypedDict):
    organizationId: str
    organizationName: str
    address: NotRequired[str | None]
    phoneNumber: NotRequired[str | None]


class CustomerAccess(TypedDict):
    organizationId: str
    resource: str
    allowedOperations: list[str]
    evaluatedAt: str


class CustomerApplication(TypedDict):
    applicationId: str
    applicationName: str
    description: str | None


class CustomerEntitlement(TypedDict):
    applicationId: str
    applicationName: str
    isLicensed: bool
    validUntil: str | None
    evaluatedAt: str


class CustomerUser(TypedDict):
    userId: str
    firstName: str | None
    lastName: str | None
    displayName: str | None


class CustomerGroup(TypedDict):
    groupId: str
    organizationId: str
    name: str


T = TypeVar("T")


class CustomerPage(TypedDict, Generic[T]):
    items: list[T]
    nextCursor: NotRequired[str | None]
    nextOffset: NotRequired[int | None]
    organizationId: NotRequired[str]
