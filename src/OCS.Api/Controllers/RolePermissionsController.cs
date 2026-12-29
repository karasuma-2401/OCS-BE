using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OCS.Api.Authorization;
using OCS.Api.Context;
using OCS.Api.Entities;
using OCS.Api.Interfaces.Repositories;
using OCS.Api.Models.Authorization;

namespace OCS.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize(Policy = AuthorizationPolicies.ShopAccess)]
public sealed class RolePermissionsController(AppDbContext dbContext, IAuthRepository authRepository) : ControllerBase
{
    [HttpGet("permissions")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<ActionResult<IReadOnlyList<PermissionDto>>> GetPermissions(CancellationToken cancellationToken)
    {
        var permissions = await dbContext.Permissions
            .AsNoTracking()
            .OrderBy(permission => permission.Code)
            .ToListAsync(cancellationToken);

        return Ok(permissions.Select(permission => new PermissionDto(
            permission.Code,
            permission.Name,
            permission.Description,
            PermissionCatalog.RequiredAdminCodes.Contains(permission.Code))).ToArray());
    }

    [HttpGet("roles")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<ActionResult<IReadOnlyList<RolePermissionsDto>>> GetRoles(CancellationToken cancellationToken)
    {
        var roles = await dbContext.Roles
            .AsNoTracking()
            .Include(role => role.RolePermissions)
            .ThenInclude(rolePermission => rolePermission.Permission)
            .OrderBy(role => role.Code)
            .ToListAsync(cancellationToken);
        var accountCounts = await dbContext.AccountRoles.GroupBy(accountRole => accountRole.RoleId)
            .ToDictionaryAsync(group => group.Key, group => group.Count(), cancellationToken);

        return Ok(roles.Select(role => new RolePermissionsDto(
                role.Id,
                role.Code,
                role.Name,
                role.Description,
                (role.Code == "Admin"
                    ? role.RolePermissions.Select(rolePermission => rolePermission.Permission.Code)
                        .Concat(PermissionCatalog.RequiredAdminCodes)
                    : role.RolePermissions.Select(rolePermission => rolePermission.Permission.Code)).Distinct().Order().ToArray(),
                role.Code == "Admin",
                Role.IsBuiltIn(role.Id),
                accountCounts.GetValueOrDefault(role.Id))).ToArray());
    }

    /// <summary>Danh sách vai trò nhân viên để lọc và gán tài khoản.</summary>
    [HttpGet("roles/options")]
    [Authorize(Policy = PermissionCatalog.AccountsRead)]
    public async Task<ActionResult<IReadOnlyList<RoleOptionDto>>> GetRoleOptions(CancellationToken cancellationToken) =>
        Ok(await dbContext.Roles.AsNoTracking().Where(role => role.Id != Role.CustomerRoleId)
            .OrderBy(role => role.Name).Select(role => new RoleOptionDto(role.Code, role.Name)).ToListAsync(cancellationToken));

    /// <summary>Tạo vai trò mới, chưa có quyền nào.</summary>
    [HttpPost("roles")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<IActionResult> CreateRole([FromBody] CreateRoleRequest request, CancellationToken cancellationToken)
    {
        var name = Regex.Replace(request.Name?.Trim() ?? string.Empty, @"\s+", " ");
        var description = NormalizeDescription(request.Description);
        var code = RoleCode.FromName(name);
        if (code.Length == 0 || name.Length > 100 || description?.Length > 500)
            return BadRequest(new ProblemDetails { Title = "Tên vai trò cần có chữ hoặc số và tối đa 100 ký tự; mô tả tối đa 500 ký tự." });

        var existing = await dbContext.Roles.AsNoTracking().Select(role => new { role.Code, role.Name }).ToListAsync(cancellationToken);
        if (existing.Any(role => string.Equals(role.Name, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(role.Code, code, StringComparison.OrdinalIgnoreCase)))
            return DuplicateRole();

        var created = new Role { Code = code, Name = name, Description = description };
        dbContext.Roles.Add(created);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return DuplicateRole();
        }

        return StatusCode(StatusCodes.Status201Created,
            new RolePermissionsDto(created.Id, created.Code, created.Name, created.Description, [], false, false, 0));
    }

    private ConflictObjectResult DuplicateRole() => RoleConflict("Đã có vai trò trùng tên này. Vui lòng chọn tên khác.");

    private ConflictObjectResult RoleConflict(string title) => Conflict(new ProblemDetails
    {
        Status = StatusCodes.Status409Conflict,
        Title = title
    });

    [HttpPut("roles/{roleId:guid}/permissions")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<IActionResult> ReplaceRolePermissions(
        Guid roleId,
        [FromBody] ReplaceRolePermissionsRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Roles\" WHERE \"Id\" = {roleId} FOR UPDATE", cancellationToken);
        var role = await dbContext.Roles
            .Include(item => item.RolePermissions)
            .ThenInclude(item => item.Permission)
            .FirstOrDefaultAsync(item => item.Id == roleId, cancellationToken);

        if (role is null)
        {
            return NotFound(new ProblemDetails { Title = "Không tìm thấy vai trò." });
        }

        if (request.ExpectedPermissionCodes is not null &&
            !request.ExpectedPermissionCodes.ToHashSet(StringComparer.Ordinal).SetEquals(
                role.RolePermissions.Select(item => item.Permission.Code).Concat(
                    role.Code == "Admin" ? PermissionCatalog.RequiredAdminCodes : [])))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Phân quyền đã được thay đổi ở phiên khác. Vui lòng tải lại."
            });
        }

        if (request.PermissionCodes is null || request.PermissionCodes.Any(string.IsNullOrWhiteSpace))
        {
            return BadRequest(new ProblemDetails { Title = "Danh sách mã quyền không hợp lệ." });
        }

        var codes = request.PermissionCodes
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var permissions = await dbContext.Permissions
            .Where(permission => codes.Contains(permission.Code))
            .ToListAsync(cancellationToken);

        if (permissions.Count != codes.Length)
        {
            var knownCodes = permissions.Select(permission => permission.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return BadRequest(new ProblemDetails
            {
                Title = "Danh sách quyền có mã không hợp lệ.",
                Detail = string.Join(", ", codes.Where(code => !knownCodes.Contains(code)))
            });
        }

        // Người được ủy quyền phân quyền không thể tự nâng quyền qua vai trò khác.
        if (!User.IsInRole("Admin"))
        {
            if (role.Id == Role.AdminRoleId)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Chỉ Admin được sửa quyền của vai trò Admin."
                });
            }

            var held = Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var requesterId)
                ? await authRepository.GetEffectivePermissionsAsync(requesterId, cancellationToken) : [];
            if (codes.Except(role.RolePermissions.Select(item => item.Permission.Code), StringComparer.Ordinal)
                .Except(held, StringComparer.Ordinal).Any())
            {
                return StatusCode(StatusCodes.Status403Forbidden, new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Bạn chỉ được cấp những quyền mà chính bạn đang có."
                });
            }
        }

        if (role.Code == "Admin" && PermissionCatalog.RequiredAdminCodes.Any(code => !codes.Contains(code, StringComparer.Ordinal)))
        {
            return BadRequest(new ProblemDetails { Title = "Không thể bỏ các quyền quản trị cốt lõi của Admin." });
        }

        var requestedPermissionIds = permissions.Select(permission => permission.Id).ToHashSet();
        var removed = role.RolePermissions
            .Where(rolePermission => !requestedPermissionIds.Contains(rolePermission.PermissionId))
            .ToArray();
        dbContext.RolePermissions.RemoveRange(removed);
        foreach (var permission in permissions.Where(permission =>
                     role.RolePermissions.All(rolePermission => rolePermission.PermissionId != permission.Id)))
        {
            role.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new RolePermissionsDto(role.Id, role.Code, role.Name, role.Description, codes, role.Code == "Admin",
            Role.IsBuiltIn(role.Id), await CountAccountsAsync(role.Id, cancellationToken)));
    }

    /// <summary>Sửa mô tả của vai trò, kể cả vai trò có sẵn.</summary>
    [HttpPatch("roles/{roleId:guid}")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<IActionResult> UpdateRole(Guid roleId, [FromBody] UpdateRoleRequest request, CancellationToken cancellationToken)
    {
        var description = NormalizeDescription(request.Description);
        if (description?.Length > 500)
            return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Mô tả tối đa 500 ký tự." });
        var role = await dbContext.Roles.FirstOrDefaultAsync(item => item.Id == roleId, cancellationToken);
        if (role is null)
            return NotFound(new ProblemDetails { Status = StatusCodes.Status404NotFound, Title = "Không tìm thấy vai trò." });

        role.Description = description;
        await dbContext.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private static string? NormalizeDescription(string? description) =>
        string.IsNullOrWhiteSpace(description) ? null : description.Trim();

    /// <summary>Xóa vai trò tự tạo khi không còn tài khoản nào giữ nó.</summary>
    [HttpDelete("roles/{roleId:guid}")]
    [Authorize(Policy = PermissionCatalog.ManagePermissions)]
    public async Task<IActionResult> DeleteRole(Guid roleId, CancellationToken cancellationToken)
    {
        if (Role.IsBuiltIn(roleId))
            return RoleConflict("Không thể xóa vai trò có sẵn của hệ thống.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // Khóa dòng vai trò: lượt gán vai trò cùng lúc phải chờ, nên số tài khoản đếm được là số cuối cùng.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Roles\" WHERE \"Id\" = {roleId} FOR UPDATE", cancellationToken);
        var role = await dbContext.Roles.Include(item => item.RolePermissions)
            .FirstOrDefaultAsync(item => item.Id == roleId, cancellationToken);
        if (role is null)
            return NotFound(new ProblemDetails { Status = StatusCodes.Status404NotFound, Title = "Không tìm thấy vai trò." });

        var accountCount = await CountAccountsAsync(roleId, cancellationToken);
        if (accountCount > 0)
            return RoleConflict($"Còn {accountCount} tài khoản đang giữ vai trò này. Hãy đổi vai trò của các tài khoản đó trước khi xóa.");

        dbContext.RolePermissions.RemoveRange(role.RolePermissions);
        dbContext.Roles.Remove(role);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    private Task<int> CountAccountsAsync(Guid roleId, CancellationToken cancellationToken) =>
        dbContext.AccountRoles.CountAsync(accountRole => accountRole.RoleId == roleId, cancellationToken);
}
