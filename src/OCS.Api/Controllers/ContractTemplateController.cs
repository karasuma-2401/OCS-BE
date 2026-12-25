using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OCS.Api.Extensions;
using OCS.Api.Interfaces.Services;
using OCS.Api.Models.Contracts;
using OCS.Api.Services;

namespace OCS.Api.Controllers;

/// <summary>Quản lý mẫu PDF hợp đồng của cửa hàng.</summary>
[ApiController]
[Route("api/contract-template")]
[Authorize(Roles = "Admin,Manager")]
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
    public ActionResult<ContractTemplateResponse> Standard() => Ok(templates.GetStandard());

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
    public IActionResult Preview(UpdateContractTemplateRequest request)
    {
        var result = templates.Preview(request);
        return result.IsSuccess ? File(result.Data!, "application/pdf") : result.ToActionResult(this);
    }
}
