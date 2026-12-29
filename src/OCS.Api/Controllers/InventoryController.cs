using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Extensions;
using OCS.Api.Models.Products;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

[ApiController]
[Route("api/inventory")]
[Authorize(Policy = AuthorizationPolicies.ShopAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InventoryController(InventoryService inventory, IAuthorizationService authorization) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = PermissionCatalog.ProductsRead)]
    public async Task<IActionResult> List([FromQuery] InventoryQuery query, CancellationToken ct) =>
        (await inventory.ListAsync(query, ct)).ToActionResult(this);

    [HttpGet("summary")]
    [Authorize(Policy = PermissionCatalog.ProductsRead)]
    public async Task<IActionResult> Summary(CancellationToken ct) => Ok(await inventory.SummaryAsync(ct));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = PermissionCatalog.ProductsRead)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct) =>
        (await inventory.DetailAsync(id, ct, (await authorization.AuthorizeAsync(User, PermissionCatalog.StoreInventory)).Succeeded)).ToActionResult(this);

    [HttpGet("store/options")]
    [Authorize(Policy = PermissionCatalog.StoreInventory)]
    public async Task<IActionResult> StoreOptions(CancellationToken ct) => Ok(await inventory.StoreOptionsAsync(ct));

    [HttpGet("store/count")]
    [Authorize(Policy = PermissionCatalog.StockCount)]
    public async Task<IActionResult> StockCount(CancellationToken ct) => Ok(await inventory.StockCountAsync(ct));

    [HttpPost("store")]
    [Authorize(Policy = PermissionCatalog.StoreInventory)]
    public async Task<IActionResult> Intake(StoreIntakeRequest request, CancellationToken ct)
    {
        if (Actor() is not Guid actor) return Unauthorized();
        if (request.Offer && !(await authorization.AuthorizeAsync(User, PermissionCatalog.ProductsOffer)).Succeeded)
            return Forbid();
        if (request.Items?.Any(x => x?.LocationId != null) == true &&
            !(await authorization.AuthorizeAsync(User, PermissionCatalog.ProductsLocation)).Succeeded)
            return Forbid();
        return (await inventory.IntakeAsync(actor, request, ct)).ToActionResult(this);
    }

    [HttpPost("{id:guid}/store-adjustment")]
    [Authorize(Policy = PermissionCatalog.StoreInventory)]
    public async Task<IActionResult> AdjustStore(Guid id, StoreAdjustmentRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.AdjustStoreAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpGet("locations")]
    [Authorize(Policy = PermissionCatalog.ProductsRead)]
    public async Task<IActionResult> Locations(CancellationToken ct) => Ok(await inventory.LocationsAsync(ct));

    [HttpPost("locations")]
    [Authorize(Policy = PermissionCatalog.ProductsLocationsManage)]
    public async Task<IActionResult> CreateLocation(CreateInventoryLocationRequest request, CancellationToken ct) =>
        (await inventory.CreateLocationAsync(request, ct)).ToActionResult(this);

    [HttpPost("{id:guid}/review")]
    [Authorize(Policy = PermissionCatalog.ProductsApprove)]
    public async Task<IActionResult> Review(Guid id, InventoryReviewRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ReviewAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPost("{id:guid}/resubmit")]
    [Authorize(Policy = PermissionCatalog.ProductsCreate)]
    public async Task<IActionResult> Resubmit(Guid id, InventoryVersionRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ResubmitAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPost("{id:guid}/offer")]
    [Authorize(Policy = PermissionCatalog.ProductsOffer)]
    public async Task<IActionResult> Offer(Guid id, InventoryVersionRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.OfferAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPut("{id:guid}/location")]
    [Authorize(Policy = PermissionCatalog.ProductsLocation)]
    public async Task<IActionResult> ChangeLocation(Guid id, InventoryLocationRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ChangeLocationAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPut("bulk-location")]
    [Authorize(Policy = PermissionCatalog.ProductsLocation)]
    public async Task<IActionResult> BulkChangeLocation(BulkInventoryLocationRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.BulkChangeLocationAsync(actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPost("bulk-offer")]
    [Authorize(Policy = PermissionCatalog.ProductsOffer)]
    public async Task<IActionResult> BulkOffer(BulkInventoryOfferRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.BulkOfferAsync(actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPut("{id:guid}/price")]
    [Authorize(Policy = PermissionCatalog.ProductsPrice)]
    public async Task<IActionResult> ChangePrice(Guid id, InventoryPriceRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ChangePriceAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPut("{id:guid}/details")]
    [Authorize(Policy = PermissionCatalog.ProductsCreate)]
    public async Task<IActionResult> ChangeDetails(Guid id, InventoryInfoRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ChangeInfoAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    [HttpPut("{id:guid}/images")]
    [Authorize(Policy = PermissionCatalog.ProductsCreate)]
    public async Task<IActionResult> ChangeImages(Guid id, InventoryImagesRequest request, CancellationToken ct) =>
        Actor() is Guid actor ? (await inventory.ChangeImagesAsync(id, actor, request, ct)).ToActionResult(this) : Unauthorized();

    private Guid? Actor() => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
}
