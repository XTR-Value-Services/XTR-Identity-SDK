# Shared protocol fixtures

`protocol.json` provides public PKCE and synthetic discovery vectors plus the common connection contract for new consumer tests. It contains no signing key or usable credential. Existing platform harnesses generate fresh signing keys and timestamps at runtime to exercise their own transport boundaries; they do not load this reference file automatically.

Executable fixtures are in `tests/Customer.Authentication.Checks`, `dotnet-desktop/tests`, `python-desktop/tests`, and `dotnet-blazor-webassembly/tests`. The local HTTP fixture in `postman/mocks/authentication-api` provides shared synthetic profile, organization, and access responses. See `docs/validation.md` for coverage and commands. Never substitute a production issuer or identity in these tests.
