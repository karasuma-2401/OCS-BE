using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Extensions;
using OCS.Api.Models.Catalogs;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

/// <summary>Danh mục nhập sản phẩm; type là categories, brands, sizes hoặc materials.</summary>
[ApiController]
[Route("api/catalogs")]
[Authorize(Policy = AuthorizationPolicies.ShopAccess)]
public sealed class CatalogsController(CatalogService catalogs) : ControllerBase
{
    [HttpGet("options")]
    public async Task<IActionResult> Options(CancellationToken ct) => Ok(await catalogs.OptionsAsync(ct));

    [HttpGet("{type}")]
    [Authorize(Policy = PermissionCatalog.CatalogsManage)]
    public async Task<IActionResult> List(string type, CancellationToken ct) =>
        (await catalogs.ListAsync(type, ct)).ToActionResult(this);

    [HttpPost("{type}")]
    [Authorize(Policy = PermissionCatalog.CatalogsManage)]
    public async Task<IActionResult> Create(string type, SaveCatalogItemRequest request, CancellationToken ct) =>
        (await catalogs.SaveAsync(type, null, request, ct)).ToActionResult(this);

    [HttpPut("{type}/{id:guid}")]
    [Authorize(Policy = PermissionCatalog.CatalogsManage)]
    public async Task<IActionResult> Update(string type, Guid id, SaveCatalogItemRequest request, CancellationToken ct) =>
        (await catalogs.SaveAsync(type, id, request, ct)).ToActionResult(this);
}
