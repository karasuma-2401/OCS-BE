using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Consts;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

[ApiController]
[Route("api/shop/customers")]
[Authorize(Policy = AuthorizationPolicies.ShopAccess)]
[Authorize(Policy = PermissionCatalog.CustomersRead)]
[Authorize(Policy = PermissionCatalog.ScreenCustomers)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CustomerWorkspaceController(CustomerWorkspaceService service) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(string? query, AccountStatus? status, int page = 1, int pageSize = 10, bool activeContract = false, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000 || pageSize < 1 || pageSize > 100 || query?.Length > 200 || (status.HasValue && !Enum.IsDefined(status.Value))) return BadRequest();
        return Ok(await service.ListAsync(query, status, page, pageSize, ct, activeContract));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Overview(Guid id, CancellationToken ct) =>
        await service.OverviewAsync(id, ct) is { } result ? Ok(result) : NotFound();

    [HttpGet("{id:guid}/history")]
    public async Task<IActionResult> History(Guid id, string kind = "contracts", int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        if (page < 1 || page > 100000 || pageSize < 1 || pageSize > 100 || !new[] { "contracts", "products", "payouts", "buyouts", "appointments", "withdrawals", "incidents", "expiry" }.Contains(kind)) return BadRequest();
        return await service.HistoryAsync(id, kind, page, pageSize, ct) is { } result ? Ok(result) : NotFound();
    }
}
