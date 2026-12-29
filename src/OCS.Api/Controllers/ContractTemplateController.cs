using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Authorization;
using OCS.Api.Extensions;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Contracts;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

/// <summary>Quản lý mẫu PDF hợp đồng của cửa hàng.</summary>
[ApiController]
[Route("api/contract-template")]
[Authorize(Policy = PermissionCatalog.ContractTemplatesManage)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ContractTemplateController(IContractTemplateService templates) : ControllerBase
{
    /// <summary>Tải mẫu nền tham khảo để tự chỉnh sửa.</summary>
    [HttpGet("sample-background")]
    public IActionResult SampleBackground() => File(ContractPdfRenderer.CreateSampleBackground(), "application/pdf", "mau-nen-hop-dong.pdf");

    /// <summary>Lấy mẫu và điều khoản mặc định để quản lý.</summary>
    [HttpGet]
    public async Task<ActionResult<ContractTemplateResponse>> Get(CancellationToken cancellationToken) => Ok(await templates.GetAsync(cancellationToken));

    /// <summary>Danh sách mẫu đã lưu, gồm mẫu đang áp dụng.</summary>
    [HttpGet("all")]
    public async Task<ActionResult<IReadOnlyList<ContractTemplateResponse>>> List(CancellationToken cancellationToken) => Ok(await templates.ListAsync(cancellationToken));

    /// <summary>Nội dung và thể thức chuẩn để bắt đầu một mẫu mới.</summary>
    [HttpGet("standard")]
    public async Task<ActionResult<ContractTemplateResponse>> Standard(CancellationToken cancellationToken) => Ok(await templates.GetStandardAsync(cancellationToken));

    /// <summary>Các trường chèn được vào mẫu: trường hệ thống và trường của cửa hàng.</summary>
    [HttpGet("fields")]
    public async Task<ActionResult<IReadOnlyList<ContractFieldResponse>>> Fields(CancellationToken cancellationToken) => Ok(await templates.ListFieldsAsync(cancellationToken));

    /// <summary>Thêm trường của cửa hàng.</summary>
    [HttpPost("fields")]
    public async Task<IActionResult> CreateField(SaveContractFieldRequest request, CancellationToken cancellationToken) =>
        TryGetActor(out var actorId) ? (await templates.SaveFieldAsync(null, request, actorId, cancellationToken)).ToActionResult(this) : Unauthorized();

    /// <summary>Sửa trường của cửa hàng; hợp đồng đã tạo không thay đổi.</summary>
    [HttpPut("fields/{id:int}")]
    public async Task<IActionResult> UpdateField(int id, SaveContractFieldRequest request, CancellationToken cancellationToken) =>
        TryGetActor(out var actorId) ? (await templates.SaveFieldAsync(id, request, actorId, cancellationToken)).ToActionResult(this) : Unauthorized();

    /// <summary>Xóa trường không còn dùng trong mẫu nào.</summary>
    [HttpDelete("fields/{id:int}")]
    public async Task<IActionResult> DeleteField(int id, CancellationToken cancellationToken)
    {
        var result = await templates.DeleteFieldAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    /// <summary>Sửa dữ liệu mẫu dùng khi xem thử; không ảnh hưởng hợp đồng.</summary>
    [HttpPut("sample-values")]
    public async Task<IActionResult> SaveSampleValues(SaveContractSampleValuesRequest request, CancellationToken cancellationToken) =>
        (await templates.SaveSampleValuesAsync(request, cancellationToken)).ToActionResult(this);

    /// <summary>Lưu thêm một mẫu; mẫu đang áp dụng không đổi.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(UpdateContractTemplateRequest request, CancellationToken cancellationToken) =>
        TryGetActor(out var actorId) ? (await templates.CreateAsync(request, actorId, cancellationToken)).ToActionResult(this) : Unauthorized();

    /// <summary>Sửa mẫu đang áp dụng; các hợp đồng đã tạo không thay đổi.</summary>
    [HttpPut]
    public async Task<IActionResult> Update(UpdateContractTemplateRequest request, CancellationToken cancellationToken) =>
        TryGetActor(out var actorId) ? (await templates.UpdateAsync(request, actorId, cancellationToken)).ToActionResult(this) : Unauthorized();

    /// <summary>Sửa một mẫu đã lưu; các hợp đồng đã tạo không thay đổi.</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateById(int id, UpdateContractTemplateRequest request, CancellationToken cancellationToken) =>
        TryGetActor(out var actorId) ? (await templates.UpdateAsync(request, actorId, cancellationToken, id)).ToActionResult(this) : Unauthorized();

    /// <summary>Áp dụng mẫu cho các hợp đồng tạo từ lúc này.</summary>
    [HttpPost("{id:int}/apply")]
    public async Task<IActionResult> Apply(int id, ApplyContractTemplateRequest request, CancellationToken cancellationToken) =>
        (await templates.ApplyAsync(id, request.Version, cancellationToken)).ToActionResult(this);

    /// <summary>Xóa mẫu không còn áp dụng.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await templates.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? NoContent() : result.ToActionResult(this);
    }

    private bool TryGetActor(out Guid actorId) => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out actorId);

    /// <summary>Xem PDF minh họa bằng mẫu đang chỉnh mà không lưu.</summary>
    [HttpPost("preview")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    public async Task<IActionResult> Preview(UpdateContractTemplateRequest request, CancellationToken cancellationToken)
    {
        var result = await templates.PreviewAsync(request, cancellationToken);
        return result.IsSuccess ? File(result.Data!, "application/pdf") : result.ToActionResult(this);
    }
}
