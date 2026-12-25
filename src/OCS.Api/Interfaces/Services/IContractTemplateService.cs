using OCS.Api.Common;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Interfaces.Services;

public interface IContractTemplateService
{
    /// <summary>Mẫu đang áp dụng cho hợp đồng mới.</summary>
    Task<ContractTemplateResponse> GetAsync(CancellationToken cancellationToken);
    /// <summary>Mẫu đang áp dụng với thông tin cửa hàng đã điền và phiên bản để khách ký.</summary>
    Task<ContractTemplateResponse> GetForSigningAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ContractTemplateResponse>> ListAsync(CancellationToken cancellationToken);
    /// <summary>Nội dung và thể thức chuẩn để bắt đầu một mẫu mới.</summary>
    Task<ContractTemplateResponse> GetStandardAsync(CancellationToken cancellationToken);
    Task<Result<ContractTemplateResponse>> CreateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken);
    /// <summary>Sửa mẫu theo mã; bỏ trống mã thì sửa mẫu đang áp dụng.</summary>
    Task<Result<ContractTemplateResponse>> UpdateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken, int? id = null);
    Task<Result<ContractTemplateResponse>> ApplyAsync(int id, Guid version, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken);
    Task<Result<byte[]>> PreviewAsync(UpdateContractTemplateRequest request, CancellationToken cancellationToken);
    /// <summary>Trường hệ thống và trường của cửa hàng có thể chèn vào mẫu.</summary>
    Task<IReadOnlyList<ContractFieldResponse>> ListFieldsAsync(CancellationToken cancellationToken);
    /// <summary>Thêm hoặc sửa trường của cửa hàng; bỏ trống mã thì thêm mới.</summary>
    Task<Result<ContractFieldResponse>> SaveFieldAsync(int? id, SaveContractFieldRequest request, Guid actorId, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteFieldAsync(int id, CancellationToken cancellationToken);
    /// <summary>Sửa dữ liệu mẫu của các trường tự động; trả về danh sách trường mới.</summary>
    Task<Result<IReadOnlyList<ContractFieldResponse>>> SaveSampleValuesAsync(SaveContractSampleValuesRequest request, CancellationToken cancellationToken);
}
