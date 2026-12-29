using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using OCS.Api.Interfaces.Repositories;

namespace OCS.Api.Authorization;

public static class AuthorizationPolicies
{
    /// <summary>Có ít nhất một quyền của khu vực cửa hàng, bất kể tên vai trò.</summary>
    public const string ShopAccess = "shop.access";
}

public sealed record PermissionRequirement(string Code) : IAuthorizationRequirement;

public sealed record ShopAccessRequirement : IAuthorizationRequirement;

/// <summary>Quyết định truy cập theo quyền đã gán cho vai trò; tên vai trò không tự mở quyền nào.</summary>
public sealed class PermissionAuthorizationHandler(IAuthRepository authRepository) : IAuthorizationHandler
{
    // Một request thường kiểm tra nhiều quyền; handler có vòng đời theo request nên chỉ đọc một lần.
    private readonly Dictionary<Guid, IReadOnlyList<string>> loaded = [];

    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        var requirements = context.PendingRequirements
            .Where(requirement => requirement is PermissionRequirement or ShopAccessRequirement).ToArray();
        if (requirements.Length == 0
            || !Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId)) return;

        if (!loaded.TryGetValue(accountId, out var permissions))
        {
            permissions = PermissionCatalog.Effective(
                await authRepository.GetEffectivePermissionsAsync(accountId), context.User.IsInRole("Admin"));
            loaded[accountId] = permissions;
        }

        foreach (var requirement in requirements)
        {
            var granted = requirement is PermissionRequirement permission
                ? permissions.Contains(permission.Code, StringComparer.Ordinal)
                : permissions.Any(code => !PermissionCatalog.CustomerCodes.Contains(code));
            if (granted) context.Succeed(requirement);
        }
    }
}
