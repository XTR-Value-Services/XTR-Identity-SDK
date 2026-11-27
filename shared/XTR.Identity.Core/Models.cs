namespace XTR.Identity
{
    public sealed record IdentityProfile(string Subject, Guid UserId, string? FirstName, string? LastName, string? DisplayName, string? Email);
    public sealed record IdentityOrganization(Guid OrganizationId, string OrganizationName, string? Address = null, string? PhoneNumber = null);
    public sealed record IdentityAccess(Guid OrganizationId, string Resource, string[] AllowedOperations, DateTimeOffset EvaluatedAt);
    public sealed record IdentityApplication(Guid ApplicationId, string ApplicationName, string? Description);
    public sealed record IdentityEntitlement(Guid ApplicationId, string ApplicationName, bool IsLicensed, DateTimeOffset? ValidUntil, DateTimeOffset EvaluatedAt);
    public sealed record IdentityUser(Guid UserId, string? FirstName, string? LastName, string? DisplayName);
    public sealed record IdentityGroup(Guid GroupId, Guid OrganizationId, string Name);
    public sealed record IdentityPage<T>(T[] Items, string? NextCursor = null, int? NextOffset = null, Guid? OrganizationId = null);
}
