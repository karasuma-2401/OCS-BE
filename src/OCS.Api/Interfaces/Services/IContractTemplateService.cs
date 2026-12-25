using OCS.Api.Common;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Interfaces.Services;

public interface IContractTemplateService
{
    /// <summary>Mẫu đang áp dụng cho hợp đồng mới.</summary>
    Task<ContractTemplateResponse> GetAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<ContractTemplateResponse>> ListAsync(CancellationToken cancellationToken);
    /// <summary>Nội dung và thể thức chuẩn để bắt đầu một mẫu mới.</summary>
    ContractTemplateResponse GetStandard();
    Task<Result<ContractTemplateResponse>> CreateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken);
    /// <summary>Sửa mẫu theo mã; bỏ trống mã thì sửa mẫu đang áp dụng.</summary>
    Task<Result<ContractTemplateResponse>> UpdateAsync(UpdateContractTemplateRequest request, Guid actorId, CancellationToken cancellationToken, int? id = null);
    Task<Result<ContractTemplateResponse>> ApplyAsync(int id, Guid version, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken);
    Result<byte[]> Preview(UpdateContractTemplateRequest request);
}
