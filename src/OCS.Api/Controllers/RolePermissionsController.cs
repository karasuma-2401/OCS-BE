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

        return Ok(roles.Select(role => new RolePermissionsDto(
                role.Id,
                role.Code,
                role.Name,
                role.Description,
                (role.Code == "Admin"
                    ? role.RolePermissions.Select(rolePermission => rolePermission.Permission.Code)
                        .Concat(PermissionCatalog.RequiredAdminCodes)
                    : role.RolePermissions.Select(rolePermission => rolePermission.Permission.Code)).Distinct().Order().ToArray(),
                role.Code == "Admin")).ToArray());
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
        var description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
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
            new RolePermissionsDto(created.Id, created.Code, created.Name, created.Description, [], false));
    }

    private ConflictObjectResult DuplicateRole() => Conflict(new ProblemDetails
    {
        Status = StatusCodes.Status409Conflict,
        Title = "Đã có vai trò trùng tên này. Vui lòng chọn tên khác."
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
        return Ok(new RolePermissionsDto(role.Id, role.Code, role.Name, role.Description, codes, role.Code == "Admin"));
    }
}
