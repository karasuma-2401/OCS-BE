namespace OCS.Api.Models.Products;

/// <summary>Sản phẩm cần tạo phiếu, theo thứ tự được chọn.</summary>
public sealed record WordProductDocumentRequest(List<Guid> ProductIds);
