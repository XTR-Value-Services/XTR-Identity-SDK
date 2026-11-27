namespace Customer.Authentication
{
    public sealed record CustomerProfile(string Subject, Guid UserId, string? FirstName, string? LastName, string? DisplayName, string? Email);
    public sealed record CustomerOrganization(Guid OrganizationId, string OrganizationName, string? Address = null, string? PhoneNumber = null);
    public sealed record CustomerAccess(Guid OrganizationId, string Resource, string[] AllowedOperations, DateTimeOffset EvaluatedAt);
    public sealed record CustomerApplication(Guid ApplicationId, string ApplicationName, string? Description);
    public sealed record CustomerEntitlement(Guid ApplicationId, string ApplicationName, bool IsLicensed, DateTimeOffset? ValidUntil, DateTimeOffset EvaluatedAt);
    public sealed record CustomerUser(Guid UserId, string? FirstName, string? LastName, string? DisplayName);
    public sealed record CustomerGroup(Guid GroupId, Guid OrganizationId, string Name);
    public sealed record CustomerPage<T>(T[] Items, string? NextCursor = null, int? NextOffset = null, Guid? OrganizationId = null);
}
