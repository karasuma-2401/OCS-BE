using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Models.SystemConfig;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

/// <summary>Dữ liệu mặc định khi lập hợp đồng ký gửi; sửa trong phần cấu hình tham số.</summary>
[ApiController]
[Route("api/contract-defaults")]
[Authorize(Policy = PermissionCatalog.ContractTemplatesManage)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContractDefaultsController(SystemConfigService systemConfig) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ContractDefaultsDto>> Get(CancellationToken ct) => Ok(await systemConfig.GetContractDefaultsAsync(ct));
}
