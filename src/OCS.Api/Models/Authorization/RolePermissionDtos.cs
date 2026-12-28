namespace OCS.Api.Models.Authorization;

public sealed record PermissionDto(
    string Code,
    string Name,
    string? Description,
    bool IsRequiredForAdmin,
    IReadOnlyList<string> AllowedRoleCodes);

public sealed record RolePermissionsDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<string> PermissionCodes,
    bool IsProtected);

public sealed record ReplaceRolePermissionsRequest(
    string[] PermissionCodes,
    string[]? ExpectedPermissionCodes = null);
