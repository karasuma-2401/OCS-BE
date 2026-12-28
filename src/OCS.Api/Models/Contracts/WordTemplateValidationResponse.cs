namespace OCS.Api.Models.Contracts;

/// <summary>Kết quả kiểm tra các ô trong mẫu Word.</summary>
public sealed record WordTemplateValidationResponse(bool Valid, IReadOnlyList<string> Errors);
