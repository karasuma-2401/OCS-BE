using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Extensions;
using OCS.Api.Models.SystemConfig;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

/// <summary>Dữ liệu mặc định khi lập hợp đồng ký gửi.</summary>
[ApiController]
[Route("api/contract-defaults")]
[Authorize(Roles = "Admin,Manager")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContractDefaultsController(SystemConfigService systemConfig, IAuthorizationService authorization) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ContractDefaultsDto>> Get(CancellationToken ct) => Ok(await systemConfig.GetContractDefaultsAsync(ct));

    /// <summary>Đổi thời hạn cần quyền riêng; cách xử lý khi hết hạn thì mọi quản lý đều đổi được.</summary>
    [HttpPut]
    public async Task<IActionResult> Update(UpdateContractDefaultsRequest request, CancellationToken ct)
    {
        var current = await systemConfig.GetContractDefaultsAsync(ct);
        if (request.ConsignmentDurationDays != current.ConsignmentDurationDays &&
            !(await authorization.AuthorizeAsync(User, PermissionCatalog.ContractDurationUpdate)).Succeeded)
            return Forbid();
        return (await systemConfig.UpdateContractDefaultsAsync(request, ct)).ToActionResult(this);
    }
}
