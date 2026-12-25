using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OCS.Api.Models.Contracts;

/// <summary>Một phần của tài liệu hợp đồng: đoạn văn, bảng, trường điền dữ liệu, khối sản phẩm, khối chữ ký…</summary>
public sealed record ContractNode
{
    public string Type { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, JsonElement>? Attrs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ContractNode>? Content { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Text { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ContractMark>? Marks { get; init; }

    [JsonIgnore] public IReadOnlyList<ContractNode> Children => Content ?? [];

    public string? Str(string name) => Attrs is not null && Attrs.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    public bool Flag(string name) => Attrs is not null && Attrs.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.True;
    public double? Num(string name) => Attrs is not null && Attrs.TryGetValue(name, out var value) ? ContractMark.Number(value) : null;

    public ContractNode With(string name, object? value) => this with
    {
        Attrs = new Dictionary<string, JsonElement>(Attrs ?? []) { [name] = JsonSerializer.SerializeToElement(value) }
    };

    /// <summary>Phần này và mọi phần nằm trong nó.</summary>
    public IEnumerable<ContractNode> All()
    {
        yield return this;
        foreach (var child in Children)
            foreach (var node in child.All()) yield return node;
    }
}

/// <summary>Định dạng của chữ: đậm, nghiêng, gạch chân hoặc cỡ chữ riêng.</summary>
public sealed record ContractMark
{
    public string Type { get; init; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<string, JsonElement>? Attrs { get; init; }

    /// <summary>Cỡ chữ ghi dạng "14pt".</summary>
    [JsonIgnore] public double? FontSize => Type == "textStyle" && Attrs is not null && Attrs.TryGetValue("fontSize", out var value) ? Number(value) : null;

    internal static double? Number(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.String when double.TryParse(value.GetString()!.Replace("pt", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
        _ => null
    };
}

/// <summary>Trường có thể chèn vào mẫu. Trường của cửa hàng có Id và nội dung nhập sẵn; trường tự động được điền từ từng hợp đồng, Sample là dữ liệu mẫu sửa được.</summary>
public sealed record ContractFieldResponse(string Key, string Label, string Group, string? Value = null, int? Id = null, Guid? Version = null, string? Sample = null);

/// <summary>Dữ liệu mẫu theo mã trường tự động.</summary>
public sealed record SaveContractSampleValuesRequest(IReadOnlyDictionary<string, string?>? Values);

/// <summary>Tên và giá trị của trường cửa hàng.</summary>
public sealed record SaveContractFieldRequest(string? Label, string? Value, Guid? Version = null);
