namespace OCS.Api.Models.Authorization;

public sealed record PermissionDto(
    string Code,
    string Name,
    string? Description,
    bool IsRequiredForAdmin);

public sealed record RolePermissionsDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    IReadOnlyList<string> PermissionCodes,
    bool IsProtected);

/// <summary>Vai trò gán được cho tài khoản nhân viên.</summary>
public sealed record RoleOptionDto(string Code, string Name);

public sealed record CreateRoleRequest(string? Name, string? Description);

public sealed record ReplaceRolePermissionsRequest(
    string[] PermissionCodes,
    string[]? ExpectedPermissionCodes = null);
