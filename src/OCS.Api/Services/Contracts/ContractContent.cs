using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using OCS.Api.Common;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;

namespace OCS.Api.Services;

/// <summary>Tài liệu hợp đồng soạn trực tiếp trên trang mẫu: đọc, kiểm tra, điền trường và chuyển từ mẫu dạng cũ.</summary>
public static class ContractContent
{
    public const int MaxLength = 200_000;
    public const string Terms = "termsSection";
    public const string Products = "productTable";
    public const string Signature = "signatureBlock";
    /// <summary>In ra khi trường chưa có dữ liệu, để điền tay.</summary>
    public const string Blank = "……………";
    private const double SampleRate = 12.34;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 64 };
    private static readonly HashSet<string> TextBlocks = ["paragraph", "heading"];
    private static readonly HashSet<string> CellBlocks = ["paragraph", "heading", "bulletList", "orderedList"];
    private static readonly HashSet<string> TermBlocks = [.. CellBlocks, "table", "pageBreak"];
    private static readonly HashSet<string> RootBlocks = [.. TermBlocks, Terms, Products, Signature];
    private static readonly int[] HeaderWidths = [40, 60];
    private static readonly int[] DateWidths = [45, 55];
    private static readonly string[] ProductColumns = ["index", "name", "barcode", "category", "size", "material", "condition", "price", "commission", "payout"];
    private static readonly string[] DefaultColumns = ["index", "name", "size", "condition", "price", "commission", "payout"];

    public static ContractNode? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<ContractNode>(json, Json) is { Type: "doc" } document ? document : null; }
        catch (JsonException) { return null; }
    }

    public static string ToJson(ContractNode document) => JsonSerializer.Serialize(document, Json);

    /// <summary>Tài liệu của mẫu; mẫu lưu trước khi có trang soạn thảo được chuyển từ các ô nội dung cũ.</summary>
    public static ContractNode Of(ContractTemplate template, IReadOnlyList<ContractField> fields) =>
        Parse(template.ContentJson) ?? FromLegacy(template, fields, TermsWithRateField(template.DefaultTerms));

    /// <summary>Cột của bảng sản phẩm theo đúng thứ tự chuẩn.</summary>
    public static IReadOnlyList<string> ColumnsOf(ContractNode node)
    {
        var chosen = Array(node, "columns")?.Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()).ToHashSet();
        return chosen is null ? DefaultColumns : [.. ProductColumns.Where(column => chosen.Contains(column) || column is "name" or "price")];
    }

    /// <summary>Tỷ lệ độ rộng các cột của bảng; null khi các cột bằng nhau.</summary>
    public static double[]? Widths(ContractNode table) =>
        Array(table, "widths")?.Select(item => ContractMark.Number(item) ?? 0).ToArray() is { Length: > 0 } widths && widths.All(width => width > 0) ? widths : null;

    public static string SignatureTitle(ContractNode node, bool store) =>
        node.Str(store ? "storeTitle" : "customerTitle") is { } title && !string.IsNullOrWhiteSpace(title) ? title.Trim() : store ? "ĐẠI DIỆN BÊN A" : "ĐẠI DIỆN BÊN B";

    private static List<JsonElement>? Array(ContractNode node, string name) =>
        node.Attrs is not null && node.Attrs.TryGetValue(name, out var value) && value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray()] : null;

    // ---------- Kiểm tra ----------

    /// <summary>Lỗi làm tài liệu không lưu được; trả về null khi hợp lệ.</summary>
    public static string? Validate(ContractNode document, IReadOnlyList<ContractField> fields)
    {
        if (document.Type != "doc") return "Nội dung mẫu không đúng định dạng.";
        if (ToJson(document).Length > MaxLength) return "Nội dung mẫu quá dài.";
        if (!CheckBlocks(document.Children, RootBlocks)) return "Nội dung mẫu có phần không được hỗ trợ. Hãy xóa phần vừa dán và thử lại.";
        foreach (var (type, label) in new[] { (Terms, "phần điều khoản"), (Products, "bảng sản phẩm"), (Signature, "phần chữ ký") })
            if (document.Children.Count(node => node.Type == type) > 1) return $"Mẫu chỉ được có một {label}.";
        var known = ContractFieldCatalog.System.Select(field => field.Key).Concat(fields.Select(field => field.Key)).ToHashSet(StringComparer.Ordinal);
        foreach (var node in document.All())
        {
            if (node.Type == "field" && !known.Contains(node.Str("key") ?? "")) return "Mẫu có trường đã bị xóa khỏi danh sách trường. Hãy thay bằng trường khác.";
            if (node.Marks?.Any(mark => mark.FontSize is < 8 or > 26) == true) return "Cỡ chữ phải từ 8 đến 26.";
            if (node.Type == Signature && (SignatureTitle(node, true).Length > 60 || SignatureTitle(node, false).Length > 60)) return "Tên bên ký tối đa 60 ký tự.";
            if (node.Num("spacing") is < 0 or > 48) return "Khoảng cách sau đoạn phải từ 0 đến 48 pt.";
        }
        return TermsText(document, _ => null).Length > ContractTermsFormatter.MaxTemplateDefaultTermsLength
            ? $"Phần điều khoản dài quá {ContractTermsFormatter.MaxTemplateDefaultTermsLength:N0} ký tự." : null;
    }

    private static bool CheckBlocks(IReadOnlyList<ContractNode> nodes, HashSet<string> allowed) => nodes.All(node => allowed.Contains(node.Type) && node.Type switch
    {
        "paragraph" or "heading" => node.Children.All(child => child.Type is "field" or "hardBreak" || child is { Type: "text", Text.Length: > 0 }),
        "bulletList" or "orderedList" => node.Children.Count > 0 && node.Children.All(item => item.Type == "listItem" && CheckBlocks(item.Children, CellBlocks)),
        "table" => node.Children.Count > 0 && node.Children.All(row => row.Type == "tableRow" && row.Children.Count is > 0 and <= 12 && row.Children.Count == node.Children[0].Children.Count &&
            row.Children.All(cell => cell.Type is "tableCell" or "tableHeader" && !(cell.Num("colspan") > 1) && !(cell.Num("rowspan") > 1) && CheckBlocks(cell.Children, CellBlocks))),
        Terms => CheckBlocks(node.Children, TermBlocks),
        _ => node.Children.Count == 0
    });

    /// <summary>Những phần hợp đồng bắt buộc phải có mà tài liệu còn thiếu.</summary>
    public static IReadOnlyList<string> Missing(ContractNode document)
    {
        var nodes = document.All().ToList();
        bool Has(string key) => nodes.Any(node => node.Type == "field" && node.Str("key") == key);
        var missing = new List<string>();
        if (!nodes.Any(node => node is { Type: "heading" } && node.Num("level") == 1 && PlainText([node], LabelText).Length > 0)) missing.Add("tên hợp đồng");
        if (!Has("contractNumber")) missing.Add("số hợp đồng");
        if (!Has("signDate") && !Has("signDateLong")) missing.Add("ngày ký");
        if (!Has("endDate") && !Has("termDays")) missing.Add("thời hạn ký gửi");
        if (!Has("expiryHandling")) missing.Add("cách xử lý khi hết hạn");
        if (!Has("customerName")) missing.Add("họ tên khách hàng");
        if (!nodes.Any(node => node.Type == Products)) missing.Add("bảng sản phẩm");
        if (!HasFeeClause(document)) missing.Add("điều khoản phí rút hàng sớm có trường Tỷ lệ phí rút sớm");
        if (!nodes.Any(node => node.Type == Signature)) missing.Add("phần chữ ký");
        return missing;
    }

    private static bool HasFeeClause(ContractNode document)
    {
        var terms = TermsText(document, key => key == ContractFieldCatalog.FeeRate ? "12.34" : null);
        var effective = ContractTermsFormatter.BuildEffectiveTerms(terms, (decimal)SampleRate);
        return effective.IsSuccess && effective.Data == terms && terms.Contains("12.34", StringComparison.Ordinal);
    }

    // ---------- Đọc chữ ----------

    public static string Title(ContractNode document) =>
        document.All().Where(node => node.Type == "heading" && node.Num("level") == 1).Select(node => PlainText([node], LabelText)).FirstOrDefault(text => text.Length > 0) ?? "";

    private static string LabelText(ContractNode field) => $"[{ContractFieldCatalog.LabelOf(field.Str("key") ?? "")}]";

    private static string PlainText(IEnumerable<ContractNode> nodes, Func<ContractNode, string> field)
    {
        var text = new StringBuilder();
        foreach (var node in nodes.SelectMany(node => node.All()))
            text.Append(node.Type switch { "text" => node.Text, "field" => field(node), "hardBreak" => " ", _ => "" });
        return text.ToString().Trim();
    }

    /// <summary>Phần điều khoản ở dạng văn bản có định dạng đang lưu trong hợp đồng; trường chưa có giá trị ghi bằng tên trường.</summary>
    public static string TermsText(ContractNode document, Func<string, string?> values)
    {
        var section = document.Children.FirstOrDefault(node => node.Type == Terms);
        if (section is null) return "";
        var output = new StringBuilder(ContractRichTextTerms.Prefix);
        void Inline(ContractNode node)
        {
            var text = node.Type switch
            {
                "text" => node.Text,
                "field" => node.Str("value") ?? values(node.Str("key") ?? "") ?? LabelText(node),
                _ => null
            };
            if (node.Type == "hardBreak") { output.Append("<br/>"); return; }
            if (string.IsNullOrEmpty(text)) return;
            string[] tags = [.. new[] { ("bold", "strong"), ("italic", "em"), ("underline", "u") }.Where(pair => node.Marks?.Any(mark => mark.Type == pair.Item1) == true).Select(pair => pair.Item2)];
            foreach (var tag in tags) output.Append('<').Append(tag).Append('>');
            // Giữ nguyên chữ tiếng Việt; HtmlEncode đổi cả "ê" thành mã số, làm tốn giới hạn độ dài.
            output.Append(text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal));
            foreach (var tag in tags.Reverse()) output.Append("</").Append(tag).Append('>');
        }
        void Block(ContractNode node)
        {
            switch (node.Type)
            {
                case "paragraph" or "heading":
                    if (node.Children.Count == 0) return;
                    output.Append("<p>");
                    if (node.Type == "heading") output.Append("<strong>");
                    foreach (var child in node.Children) Inline(child);
                    if (node.Type == "heading") output.Append("</strong>");
                    output.Append("</p>");
                    break;
                case "bulletList" or "orderedList":
                    var tag = node.Type == "bulletList" ? "ul" : "ol";
                    output.Append('<').Append(tag).Append('>');
                    foreach (var item in node.Children)
                    {
                        output.Append("<li>");
                        foreach (var (child, index) in item.Children.Select((child, index) => (child, index)))
                        {
                            if (!TextBlocks.Contains(child.Type)) { Block(child); continue; }
                            if (index > 0) output.Append("<br/>");
                            foreach (var inline in child.Children) Inline(inline);
                        }
                        output.Append("</li>");
                    }
                    output.Append("</").Append(tag).Append('>');
                    break;
                default:
                    foreach (var child in node.Children) Block(child);
                    break;
            }
        }
        foreach (var node in section.Children) Block(node);
        return output.Length == ContractRichTextTerms.Prefix.Length ? "" : output.ToString();
    }

    // ---------- Điền trường ----------

    /// <summary>Ghi sẵn giá trị của các trường không lấy lại được từ hợp đồng, để sửa thông tin cửa hàng sau này không đổi bản đã ký.</summary>
    public static ContractNode Fill(ContractNode node, IReadOnlyDictionary<string, string?> values) => node.Type == "field"
        ? node.Str("key") is string key && values.TryGetValue(key, out var value) ? node.With("value", value ?? "") : node
        : node.Content is null ? node : node with { Content = [.. node.Content.Select(child => Fill(child, values))] };

    public static ContractNode WithTerms(ContractNode document, string terms) =>
        document with { Content = [.. document.Children.Select(node => node.Type == Terms ? node with { Content = TermBlocksOf(terms) } : node)] };

    /// <summary>Phiên bản khách đã xem: đổi cả khi mẫu đổi lẫn khi thông tin cửa hàng dùng trong mẫu đổi.</summary>
    public static Guid SigningVersion(ContractTemplate template, ContractNode document, IReadOnlyList<ContractField> fields)
    {
        var used = document.All().Where(node => node.Type == "field").Select(node => node.Str("key")).ToHashSet();
        var values = fields.Where(field => used.Contains(field.Key)).OrderBy(field => field.Key, StringComparer.Ordinal).ToList();
        if (values.Count == 0) return template.Version;
        var text = template.Version.ToString("N") + string.Concat(values.Select(field => $"\n{field.Key}={field.Value}"));
        return new Guid(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
    }

    // ---------- Chuyển từ mẫu dạng cũ ----------

    private static ContractNode Node(string type, params ContractNode[] content) => new() { Type = type, Content = [.. content] };

    private static ContractNode Text(string text, bool bold = false, bool italic = false, bool underline = false, double? size = null) =>
        new() { Type = "text", Text = text, Marks = Marks(bold, italic, underline, size) };

    private static ContractNode Field(string key, bool bold = false, bool italic = false, bool underline = false, double? size = null) =>
        new ContractNode { Type = "field", Marks = Marks(bold, italic, underline, size) }.With("key", key);

    private static List<ContractMark>? Marks(bool bold, bool italic, bool underline, double? size)
    {
        var marks = new List<ContractMark>();
        if (bold) marks.Add(new() { Type = "bold" });
        if (italic) marks.Add(new() { Type = "italic" });
        if (underline) marks.Add(new() { Type = "underline" });
        if (size is not null) marks.Add(new() { Type = "textStyle", Attrs = new() { ["fontSize"] = JsonSerializer.SerializeToElement(FormattableString.Invariant($"{size}pt")) } });
        return marks.Count == 0 ? null : marks;
    }

    private static ContractNode Centered(params ContractNode[] content) => Node("paragraph", content).With("textAlign", "center");

    private static ContractNode Body(params ContractNode[] content) => Node("paragraph", content).With("indent", true);

    private static ContractNode Line(string label, ContractNode value) =>
        Node("paragraph", Text(label + ": "), value).With("spacing", 2).With("hideEmpty", true);

    private static ContractNode Heading(int level, string text) => Node("heading", Text(text)).With("level", level);

    private static IEnumerable<string> Lines(string? text) =>
        (text ?? "").Replace("\r", "", StringComparison.Ordinal).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);

    /// <summary>Dựng tài liệu từ các ô nội dung cũ, giữ đúng vị trí đã chọn trong cách trình bày.</summary>
    public static ContractNode FromLegacy(ContractTemplate template, IReadOnlyList<ContractField> fields, string? terms)
    {
        var layout = ContractTemplateLibrary.Layout(template);
        // Chữ trùng với thông tin cửa hàng thì chuyển thành trường để sửa một chỗ; khác thì giữ nguyên chữ.
        ContractNode Store(string key, string value, bool bold = false, bool italic = false, double? size = null, bool upper = false)
        {
            if (!fields.Any(field => field.Key == key && field.Value.Length > 0 && field.Value == value)) return Text(upper ? value.ToUpperInvariant() : value, bold, italic, size: size);
            var node = Field(key, bold, italic, size: size);
            return upper ? node.With("upper", true) : node;
        }

        var blocks = new List<ContractNode>();
        var small = Math.Min(13, layout.FontSize - 1) - (layout.FontFamily == "Arial" ? 1 : 0);
        var national = new[]
        {
            Centered(Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", bold: true, size: small)).With("spacing", 0),
            Centered(Text("Độc lập - Tự do - Hạnh phúc", bold: true, size: small + 1)).With("rule", "text").With("spacing", 0)
        };
        var organization = string.IsNullOrWhiteSpace(template.OrganizationName) ? null
            : Centered(Store("store.name", template.OrganizationName.Trim(), bold: true, size: small, upper: true)).With("rule", "short").With("spacing", 0);
        var number = Centered(Text("Số: "), Field("contractNumber"));
        ContractNode PlaceAndDate(string align) => Node("paragraph", string.IsNullOrWhiteSpace(layout.Place) ? [Field("signDateLong", italic: true)]
            : [Store("store.place", layout.Place.Trim(), italic: true), Text(", ", italic: true), Field("signDateLong", italic: true)]).With("textAlign", align);
        static ContractNode[] Present(params ContractNode?[] nodes) => [.. nodes.OfType<ContractNode>()];

        var numberInHeader = layout.NumberPosition == "header" ? number : null;
        if (layout.NationalHeader == "center")
        {
            blocks.AddRange(Present(national[0], national[1].With("spacing", 6), organization, numberInHeader?.With("spacing", 0), layout.DatePosition == "header" ? PlaceAndDate("right").With("spacing", 0) : null));
        }
        else
        {
            var left = Present(organization, numberInHeader);
            blocks.Add(Node("table", Node("tableRow",
                Node("tableCell", left.Length > 0 ? left : [Node("paragraph")]),
                Node("tableCell", Present(national[0], national[1], layout.DatePosition == "header" ? PlaceAndDate("center") : null))))
                .With("border", false).With("widths", HeaderWidths));
        }

        blocks.Add(Heading(1, template.Title.Trim().ToUpperInvariant()));
        if (layout.NumberPosition == "title") blocks.Add(number);
        blocks.AddRange(Lines(layout.LegalBasis).Select(line => Body(Text(line, italic: true))));
        blocks.Add(string.IsNullOrWhiteSpace(layout.OrganizationAddress)
            ? Body(Text("Hôm nay, "), Field("signDateLong"), Text(", chúng tôi gồm:"))
            : Body(Text("Hôm nay, "), Field("signDateLong"), Text(", tại "), Store("store.address", layout.OrganizationAddress.Trim()), Text(", chúng tôi gồm:")));

        blocks.Add(Node("paragraph", Text("BÊN A (BÊN NHẬN KÝ GỬI): ", bold: true),
            string.IsNullOrWhiteSpace(template.OrganizationName) ? Text(Blank, bold: true) : Store("store.name", template.OrganizationName.Trim(), bold: true)).With("spacing", 2));
        foreach (var (label, key, value) in new[] { ("Địa chỉ", "store.address", layout.OrganizationAddress), ("Điện thoại", "store.phone", layout.OrganizationPhone), ("Mã số thuế", "store.taxCode", layout.OrganizationTaxCode) })
            if (!string.IsNullOrWhiteSpace(value)) blocks.Add(Line(label, Store(key, value.Trim())));
        blocks.Add(Line("Đại diện", Field("employeeName")));
        blocks.Add(Line("Chức vụ", Field("employeeTitle")));
        blocks.Add(Line("Điện thoại người đại diện", Field("employeePhone")).With("spacing", null));

        blocks.Add(Node("paragraph", Text("BÊN B (BÊN KÝ GỬI): ", bold: true), Field("customerName", bold: true)).With("spacing", 2));
        blocks.Add(Line("Số CCCD/giấy tờ", Field("customerIdentity")));
        blocks.Add(Line("Địa chỉ", Field("customerAddress")));
        blocks.Add(Line("Điện thoại", Field("customerPhone")));
        blocks.Add(Line("Email", Field("customerEmail")));
        blocks.Add(Line("Tài khoản nhận tiền", Field("bankAccount")).With("spacing", null));
        blocks.AddRange(Lines(template.HeaderText).Select(line => Body(Text(line))));

        var sections = new List<(string Title, ContractNode[] Content)>
        {
            ("THỜI HẠN VÀ XỬ LÝ KHI HẾT HẠN",
            [
                Body(Text("Thời hạn hợp đồng: từ ngày "), Field("signDate"), Text(" đến hết ngày "), Field("endDate"), Text(".")),
                Body(Text("Sản phẩm chưa bán khi hết hạn: "), Field("expiryHandling"), Text(".")),
                Body(Text("Ghi chú: "), Field(ContractFieldCatalog.Note)).With("hideEmpty", true)
            ]),
            ("ĐIỀU KHOẢN THỎA THUẬN", [Node(Terms, [.. TermBlocksOf(terms)])])
        };
        sections.Insert(layout.ProductsPosition == "afterTerms" ? 2 : 0, ("DANH MỤC HÀNG HÓA KÝ GỬI", [new ContractNode { Type = Products }]));
        string[] numerals = ["I", "II", "III"];
        foreach (var (section, index) in sections.Select((section, index) => (section, index)))
        {
            blocks.Add(Heading(2, $"{numerals[index]}. {section.Title}"));
            blocks.AddRange(section.Content);
        }
        blocks.AddRange(Lines(template.FooterText).Select(line => Body(Text(line))));
        if (layout.DatePosition == "signature")
            blocks.Add(Node("table", Node("tableRow", Node("tableCell", Node("paragraph")), Node("tableCell", PlaceAndDate("center")))).With("border", false).With("widths", DateWidths));
        blocks.Add(new ContractNode { Type = Signature }.With("order", layout.SignatureOrder));
        return Node("doc", [.. blocks]);
    }

    /// <summary>Điều khoản mẫu với chỗ ghi tỷ lệ phí rút sớm được đánh dấu để chuyển thành trường; thiếu thì bổ sung câu phí rút sớm.</summary>
    private static string TermsWithRateField(string? terms)
    {
        var effective = ContractTermsFormatter.BuildEffectiveTerms(terms, (decimal)SampleRate);
        return effective.IsSuccess ? effective.Data!.Replace("12.34%", ContractTermsFormatter.FeeRateToken + "%", StringComparison.Ordinal) : terms ?? "";
    }

    private static List<ContractNode> TermBlocksOf(string? terms)
    {
        var blocks = new List<ContractNode>();
        var root = ContractRichTextTerms.Parse(terms);
        if (root is null)
        {
            blocks.AddRange(Lines(ContractRichTextTerms.ToPlainText(terms)).Select(line => Body([.. Inline(line, false, false, false)])));
        }
        else
        {
            foreach (var node in root.Nodes())
            {
                if (node is XElement { Name.LocalName: "ul" or "ol" } list)
                {
                    var items = list.Elements("li").Select(item => Node("listItem", Node("paragraph", [.. Collect(item, false, false, false)]))).ToArray();
                    if (items.Length > 0) blocks.Add(Node(list.Name.LocalName == "ul" ? "bulletList" : "orderedList", items));
                    continue;
                }
                var content = Collect(node, false, false, false).ToArray();
                if (content.Any(child => child.Type == "field" || !string.IsNullOrWhiteSpace(child.Text))) blocks.Add(Body(content));
            }
        }
        if (blocks.Count == 0) blocks.Add(Node("paragraph").With("indent", true));
        return blocks;

        static IEnumerable<ContractNode> Inline(string text, bool bold, bool italic, bool underline)
        {
            var parts = text.Split(ContractTermsFormatter.FeeRateToken);
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0) yield return Field(ContractFieldCatalog.FeeRate, bold, italic, underline);
                if (parts[index].Length > 0) yield return Text(parts[index], bold, italic, underline);
            }
        }
        static IEnumerable<ContractNode> Collect(XNode node, bool bold, bool italic, bool underline)
        {
            if (node is XText text) return Inline(text.Value, bold, italic, underline);
            if (node is not XElement element) return [];
            var tag = element.Name.LocalName;
            if (tag == "br") return [new ContractNode { Type = "hardBreak" }];
            return element.Nodes().SelectMany(child => Collect(child, bold || tag == "strong", italic || tag == "em", underline || tag == "u"));
        }
    }
}
