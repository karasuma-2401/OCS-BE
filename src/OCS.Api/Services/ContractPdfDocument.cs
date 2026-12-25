using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace OCS.Api.Services;

/// <summary>Vẽ tài liệu hợp đồng lên khổ A4, cùng kích thước và khoảng cách với trang soạn mẫu trên web (contractDocument.css).</summary>
internal sealed class ContractPdfDocument : IDisposable
{
    private readonly record struct Run(string Text, double Size, bool Bold = false, bool Italic = false, bool Underline = false);
    private sealed record Word(IReadOnlyList<Run> Parts, double Width, double SpaceBefore);
    private sealed record TextLine(IReadOnlyList<Word> Words, double Width, double Size, bool EndsParagraph);
    /// <summary>Phần không tách trang. Không có Draw là khoảng trắng; Room là chỗ tối thiểu phải còn để bắt đầu trên trang hiện tại.</summary>
    private sealed record Item(double Height, Action<double, double>? Draw = null, double Room = 0);
    private enum Align { Left, Center, Right, Justify }

    private const double TableLineSpacing = 1.1;
    private const double SignatureHeight = 80;
    /// <summary>Đoạn văn cao dưới tỷ lệ này của trang thì in trọn trên một trang.</summary>
    private const double KeepShare = 0.4;
    private static readonly Dictionary<string, (string Heading, double Share, Align Align)> Columns = new(StringComparer.Ordinal)
    {
        ["index"] = ("STT", 0.075, Align.Center),
        ["name"] = ("Tên hàng hóa", 0.355, Align.Left),
        ["barcode"] = ("Mã hàng", 0.15, Align.Left),
        ["category"] = ("Danh mục", 0.15, Align.Left),
        ["size"] = ("Kích cỡ", 0.1, Align.Center),
        ["material"] = ("Chất liệu", 0.12, Align.Left),
        ["condition"] = ("Độ mới", 0.09, Align.Center),
        ["price"] = ("Giá niêm yết (đồng)", 0.145, Align.Right),
        ["commission"] = ("Hoa hồng", 0.09, Align.Center),
        ["payout"] = ("Bên B dự kiến nhận (đồng)", 0.145, Align.Right)
    };

    private readonly PdfDocument pdf = new();
    private readonly ContractLayout layout;
    private readonly IReadOnlyDictionary<string, string?> values;
    private readonly Dictionary<(double, bool, bool), XFont> fonts = [];
    private readonly double left;
    private readonly double width;
    private readonly double top;
    private readonly double bottom;
    private XGraphics graphics = null!;
    private double y;

    private ContractPdfDocument(ContractLayout layout, IReadOnlyDictionary<string, string?> values)
    {
        this.layout = layout;
        this.values = values;
        left = Mm(layout.MarginLeft);
        top = Mm(layout.MarginTop);
        width = Mm(210 - layout.MarginLeft - layout.MarginRight);
        bottom = Mm(297 - layout.MarginBottom);
        NewPage();
    }

    public void Dispose()
    {
        graphics.Dispose();
        pdf.Dispose();
    }

    public static byte[] Render(ConsignmentContract contract, string employeeName, string employeeTitle, string employeePhone,
        IReadOnlyList<(Product Product, string Brand, string Category)> products, string? terms, byte[]? signature, bool preview, ContractTemplate template, byte[]? employeeSignature = null)
    {
        var content = ContractContent.Parse(template.ContentJson) ?? ContractContent.FromLegacy(template, [], terms);
        var values = ContractFieldCatalog.Values(contract, employeeName, employeeTitle, employeePhone, [.. products.Select(item => item.Product)]);
        using var document = new ContractPdfDocument(ContractTemplateLibrary.Layout(template), values);
        document.pdf.Info.Title = $"Hợp đồng {contract.ContractNumber}";
        document.Blocks(content.Children, products, contract.CustomerNameSnapshot, employeeName, signature, employeeSignature);
        document.graphics.Dispose();
        document.Margins(preview ? "Bản xem trước, chưa lưu hợp đồng" : signature is null ? "Bản dự thảo, chưa phê duyệt" : null);
        using var output = new MemoryStream();
        document.pdf.Save(output, false);
        return output.ToArray();
    }

    // ---------- Khối ----------

    private void Blocks(IReadOnlyList<ContractNode> content, IReadOnlyList<(Product Product, string Brand, string Category)> products,
        string? customerName, string employeeName, byte[]? signature, byte[]? employeeSignature)
    {
        var nodes = content.SelectMany(node => node.Type == ContractContent.Terms ? node.Children : [node]).ToList();
        var texts = nodes.Select(node => node.Type is "paragraph" or "heading" or "bulletList" or "orderedList" ? Text(node, width, inCell: false) : null).ToList();
        KeepWithNext(nodes, texts);
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            switch (node.Type)
            {
                case ContractContent.Products: Products(node, products); break;
                case ContractContent.Signature: Signatures(node, customerName, employeeName, signature, employeeSignature); break;
                case "pageBreak": if (y > top) NewPage(); break;
                // Địa danh, ngày ký đặt ngay trên chữ ký thì sang trang cùng phần chữ ký.
                case "table": Table(node, index + 1 < nodes.Count && nodes[index + 1].Type == ContractContent.Signature ? SignatureRoom : 0); break;
                default: Flow(texts[index]!); break;
            }
        }
    }

    /// <summary>Đề mục và dòng in đậm đứng riêng không nằm trơ ở cuối trang mà đi cùng khối ngay sau. Giữ khớp với pageBreaks.ts ở frontend.</summary>
    private void KeepWithNext(List<ContractNode> nodes, List<List<Item>?> texts)
    {
        double next = 0, nextAlone = 0;
        for (var index = nodes.Count - 1; index >= 0; index--)
        {
            double alone, room;
            if (texts[index] is { } items)
            {
                var first = items.FindIndex(item => item.Draw is not null);
                if (first < 0) continue;
                var before = items.Take(first).Sum(item => item.Height);
                var total = items.Sum(item => item.Height);
                alone = before + Math.Max(items[first].Height, items[first].Room);
                var isHeading = nodes[index].Type == "heading";
                room = isHeading ? total + next : nodes[index].Type == "paragraph" && IsBold(Runs(nodes[index], layout.FontSize, false)) ? total + nextAlone : alone;
                if (room > bottom - top) room = alone;
                items[first] = items[first] with { Room = room - before };
            }
            else alone = room = nodes[index].Type switch
            {
                ContractContent.Products => ProductsRoom,
                ContractContent.Signature => SignatureRoom,
                "table" => layout.FontSize * 1.15 * TableLineSpacing * 2,
                _ => 0
            };
            (next, nextAlone) = (room, alone);
        }
    }

    private static bool IsBold(List<Run> runs) => runs.Any(run => run.Bold) && runs.All(run => run.Bold || string.IsNullOrWhiteSpace(run.Text));

    private void Flow(IEnumerable<Item> items)
    {
        foreach (var item in items)
        {
            if (item.Draw is not null)
            {
                if (y > top && y + Math.Max(item.Height, item.Room) > bottom) NewPage();
                item.Draw(left, y);
            }
            // Khoảng trắng rơi vào đầu trang thì bỏ.
            else if (y <= top) continue;
            y += item.Height;
        }
    }

    private List<Item> Text(ContractNode node, double maxWidth, bool inCell, int depth = 0)
    {
        if (node.Type is not ("bulletList" or "orderedList")) return Paragraph(node, maxWidth, inCell, "");
        var items = new List<Item>();
        var shift = depth == 0 ? 0 : layout.FontSize * 1.6;
        var number = (int)(node.Num("start") ?? 1);
        foreach (var entry in node.Children)
        {
            var marker = node.Type == "bulletList" ? "- " : depth % 2 == 1 ? $"{(char)('a' + (number++ - 1) % 26)}. " : $"{number++}. ";
            foreach (var child in entry.Children)
            {
                var isText = child.Type is "paragraph" or "heading";
                items.AddRange(isText ? Paragraph(child, maxWidth - shift, inCell, marker, isListItem: true) : Text(child, maxWidth - shift, inCell, depth + 1));
                if (isText) marker = "";
            }
        }
        return shift == 0 ? items : [.. items.Select(item => item.Draw is Action<double, double> draw ? item with { Draw = (x, lineY) => draw(x + shift, lineY) } : item)];
    }

    private List<Item> Paragraph(ContractNode node, double maxWidth, bool inCell, string marker, bool isListItem = false)
    {
        var level = node.Type == "heading" ? (int)(node.Num("level") ?? 1) : 0;
        if (node.Flag("hideEmpty") && node.Children.Any(child => child.Type == "field") && node.Children.All(child => child.Type != "field" || Value(child).Length == 0)) return [];
        var size = layout.FontSize + (level == 1 ? 1d : 0);
        var runs = Runs(node, size, level > 0);
        if (marker.Length > 0) runs.Insert(0, new Run(marker, size, level > 0));
        var align = node.Str("textAlign") switch
        {
            "center" => Align.Center,
            "right" => Align.Right,
            "justify" => Align.Justify,
            "left" => Align.Left,
            _ => level == 1 ? Align.Center : level > 0 || inCell || layout.TextAlign != "justify" ? Align.Left : Align.Justify
        };
        var indent = (node.Flag("indent") || isListItem && !inCell && marker.Length > 0) && align is Align.Left or Align.Justify ? Mm(layout.FirstLineIndent) : 0;
        var items = TextItems(runs, size, maxWidth, align, inCell ? TableLineSpacing : layout.LineSpacing, indent);
        if (!inCell)
        {
            // Đoạn văn ngắn không cắt đôi giữa hai trang.
            var height = items.Sum(item => item.Height);
            items[0] = items[0] with { Room = height <= (bottom - top) * KeepShare ? height : items[0].Height * 2 };
            if (level > 0) items.Insert(0, new Item(level == 1 ? size * 0.9 : layout.ParagraphSpacing / 2));
        }
        if (node.Str("rule") is "text" or "short")
        {
            var length = Math.Min(maxWidth, Wrap(runs, size, maxWidth, 0).Max(line => line.Width)) * (node.Str("rule") == "short" ? 0.4 : 1);
            var offset = align switch { Align.Center => (maxWidth - length) / 2, Align.Right => maxWidth - length, _ => 0 };
            items.Add(new Item(8, (x, lineY) => graphics.DrawLine(new XPen(XColors.Black, 0.75), x + offset, lineY + 2, x + offset + length, lineY + 2)));
        }
        items.Add(new Item(node.Num("spacing") ?? (inCell ? 0 : layout.ParagraphSpacing)));
        return items;
    }

    private string Value(ContractNode field) => (field.Str("value") ?? values.GetValueOrDefault(field.Str("key") ?? "") ?? "").Trim();

    private List<Run> Runs(ContractNode node, double size, bool bold)
    {
        var runs = new List<Run>();
        foreach (var child in node.Children)
        {
            var text = child.Type switch { "text" => child.Text ?? "", "field" => Value(child), "hardBreak" => "\n", _ => "" };
            if (child.Type == "field")
            {
                if (text.Length == 0) text = ContractContent.Blank;
                else if (child.Flag("upper")) text = text.ToUpper(CultureInfo.GetCultureInfo("vi-VN"));
                else if (runs.Count == 0) text = char.ToUpper(text[0], CultureInfo.GetCultureInfo("vi-VN")) + text[1..];
            }
            bool Has(string mark) => child.Marks?.Any(item => item.Type == mark) == true;
            runs.Add(new Run(text, child.Marks?.Select(mark => mark.FontSize).FirstOrDefault(value => value is not null) ?? size, bold || Has("bold"), Has("italic"), Has("underline")));
        }
        return runs;
    }

    private List<Item> TextItems(IReadOnlyList<Run> runs, double size, double maxWidth, Align align, double spacing, double indent = 0) =>
        [.. Wrap(runs, size, maxWidth, indent).Select((line, index) =>
        {
            var shift = index == 0 ? indent : 0;
            return new Item(line.Size * 1.15 * spacing, (x, lineY) => DrawLine(line, x + shift, lineY, maxWidth - shift, align));
        })];

    // ---------- Bảng ----------

    private void Table(ContractNode node, double room)
    {
        var rows = node.Children;
        var count = rows.Max(row => row.Children.Count);
        var border = !(node.Attrs?.TryGetValue("border", out var value) == true && value.ValueKind == System.Text.Json.JsonValueKind.False);
        var shares = ContractContent.Widths(node) is { } widths && widths.Length == count ? widths : [.. Enumerable.Repeat(1d, count)];
        var columns = shares.Select(share => share / shares.Sum() * width).ToArray();
        var headers = rows.TakeWhile(row => row.Children.All(cell => cell.Type == "tableHeader")).Count();
        if (headers == rows.Count) headers = 0;
        var cells = rows.Select(row => row.Children.Select((cell, column) => cell.Children.SelectMany(child => Text(child, CellWidth(columns, column, border), inCell: true)).ToList()).ToList()).ToList();
        double Height(List<List<Item>> row) => row.Select(cell => cell.Sum(item => item.Height)).DefaultIfEmpty(0).Max() + (border ? 6 : 0);
        void Headers() { foreach (var row in cells.Take(headers)) Row(row, columns, border, null); }
        for (var index = 0; index < cells.Count; index++)
        {
            // Dòng tiêu đề đi cùng dòng nội dung đầu tiên.
            var keep = index < headers ? cells.Skip(index + 1).Take(headers - index).Sum(Height) : index == cells.Count - 1 ? room : 0;
            Row(cells[index], columns, border, index < headers || headers == 0 ? null : Headers, room: keep);
        }
        Space(layout.ParagraphSpacing);
    }

    private static double CellWidth(double[] columns, int column, bool border) => columns[column] - (border ? 8 : column < columns.Length - 1 ? 6 : 0);

    /// <summary>Vẽ một dòng bảng; dòng vừa một trang thì không cắt đôi, dòng quá dài mới tách sang trang sau.</summary>
    private void Row(IReadOnlyList<List<Item>> cells, double[] columns, bool border, Action? repeat, bool middle = false, double room = 0)
    {
        var padding = border ? 3d : 0;
        var next = new int[cells.Count];
        var fresh = y <= top;
        var pageHeight = bottom - top;
        void Continue()
        {
            NewPage();
            repeat?.Invoke();
            fresh = true;
        }
        while (true)
        {
            var rest = cells.Select((cell, column) => cell.Skip(next[column]).Sum(item => item.Height)).DefaultIfEmpty(0).Max() + padding * 2;
            var available = bottom - y;
            if (!fresh && rest + room > available && rest + room < pageHeight * 0.9) { Continue(); continue; }
            var taken = cells.Select((cell, column) =>
            {
                double used = 0;
                return cell.Skip(next[column]).TakeWhile(item => (used += item.Height) <= available - padding * 2 + 0.01).Count();
            }).ToArray();
            var ends = cells.Select((cell, column) => next[column] + taken[column] >= cell.Count).All(done => done);
            if (!ends && taken.All(number => number == 0))
            {
                if (!fresh) { Continue(); continue; }
                taken = [.. cells.Select((cell, column) => Math.Min(1, cell.Count - next[column]))];
            }
            var parts = cells.Select((cell, column) => cell.Skip(next[column]).Take(taken[column]).ToList()).ToList();
            var content = parts.Select(part => part.Sum(item => item.Height)).DefaultIfEmpty(0).Max();
            var x = left;
            for (var column = 0; column < columns.Length; column++)
            {
                if (border) graphics.DrawRectangle(new XPen(XColors.Black, 0.5), x, y, columns[column], content + padding * 2);
                if (column < parts.Count)
                {
                    var lineY = y + padding + (middle ? (content - parts[column].Sum(item => item.Height)) / 2 : 0);
                    foreach (var item in parts[column])
                    {
                        item.Draw?.Invoke(x + (border ? 4 : 0), lineY);
                        lineY += item.Height;
                    }
                    next[column] += taken[column];
                }
                x += columns[column];
            }
            y += content + padding * 2;
            if (cells.Select((cell, column) => next[column] >= cell.Count).All(done => done)) return;
            Continue();
        }
    }

    /// <summary>Đủ chỗ cho dòng tiêu đề và sản phẩm đầu tiên.</summary>
    private double ProductsRoom => (layout.FontSize - 2) * 1.15 * TableLineSpacing * 6 + 12;

    private void Products(ContractNode node, IReadOnlyList<(Product Product, string Brand, string Category)> products)
    {
        if (products.Count == 0) { Flow([.. TextItems([new Run("Chưa có sản phẩm.", layout.FontSize)], layout.FontSize, width, Align.Left, layout.LineSpacing, Mm(layout.FirstLineIndent)), new Item(layout.ParagraphSpacing)]); return; }
        double size = layout.FontSize - 2;
        var keys = ContractContent.ColumnsOf(node);
        var total = keys.Sum(key => Columns[key].Share);
        var columns = keys.Select(key => Columns[key].Share / total * width).ToArray();
        List<Item> Cell(string? text, int column, bool bold, Align align) => string.IsNullOrWhiteSpace(text) ? []
            : TextItems([new Run(text, size, bold)], size, columns[column] - 8, align, TableLineSpacing);
        void Headings() => Row([.. keys.Select((key, column) => Cell(Columns[key].Heading, column, true, Align.Center))], columns, true, null, middle: true);

        if (y > top && y + ProductsRoom > bottom) NewPage();
        Headings();
        for (var index = 0; index < products.Count; index++)
        {
            var (product, brand, category) = products[index];
            var rate = product.AgreedCommissionRate ?? 0;
            string Name() => string.Join("\n", new[]
            {
                product.Name,
                keys.Contains("barcode") ? null : $"Mã: {product.Barcode}",
                Join(keys.Contains("category") ? null : category, brand),
                string.IsNullOrWhiteSpace(product.Description) ? null : $"Mô tả: {product.Description.Trim()}"
            }.Where(value => !string.IsNullOrWhiteSpace(value)));
            Row([.. keys.Select((key, column) => Cell(key switch
            {
                "index" => (index + 1).ToString(CultureInfo.InvariantCulture),
                "name" => Name(),
                "barcode" => product.Barcode,
                "category" => category,
                "size" => product.Size,
                "material" => product.Material,
                "condition" => $"{product.ConditionPercentage}%",
                "price" => ContractFieldCatalog.Money(ContractFieldCatalog.Listed(product)),
                "commission" => string.Create(CultureInfo.InvariantCulture, $"{rate:0.##}%"),
                _ => ContractFieldCatalog.Money(ContractFieldCatalog.Payout(product))
            }, column, false, Columns[key].Align))], columns, true, Headings);
        }
        Row([.. keys.Select((key, column) => Cell(key switch
        {
            "name" => $"Tổng cộng: {products.Count} sản phẩm",
            "price" => values["listedTotal"],
            "payout" => values["payoutTotal"],
            _ => null
        }, column, true, Columns[key].Align))], columns, true, Headings);
        Space(layout.ParagraphSpacing);
    }

    // ---------- Chữ ký ----------

    private double SignatureRoom => layout.FontSize * 1.15 * layout.LineSpacing * 5 + SignatureHeight;

    private void Signatures(ContractNode node, string? customerName, string employeeName, byte[]? signature, byte[]? employeeSignature)
    {
        if (y > top && y + SignatureRoom > bottom) NewPage();
        double size = layout.FontSize;
        Space(size / 2);
        var column = width / 2;
        var start = y;
        var storeFirst = node.Str("order") != "customerFirst";
        void Line(string text, double lineSize, double x, bool bold = false, bool italic = false)
        {
            foreach (var item in TextItems([new Run(text, lineSize, bold, italic)], lineSize, column, Align.Center, layout.LineSpacing))
            {
                item.Draw!(x, y);
                y += item.Height;
            }
        }
        double Side(bool store, double x)
        {
            y = start;
            Line(ContractContent.SignatureTitle(node, store), size, x, bold: true);
            Line("(Ký, ghi rõ họ tên)", size - 1, x, italic: true);
            if ((store ? employeeSignature : signature) is { } written)
            {
                using var stream = new MemoryStream(written);
                using var image = XImage.FromStream(stream);
                var scale = Math.Min((column - 30) / image.PixelWidth, (SignatureHeight - 8) / image.PixelHeight);
                graphics.DrawImage(image, x + (column - image.PixelWidth * scale) / 2, y + 4, image.PixelWidth * scale, image.PixelHeight * scale);
            }
            y += SignatureHeight;
            Line((store ? employeeName : customerName) ?? "", size, x, bold: true);
            return y;
        }
        y = Math.Max(Side(storeFirst, left), Side(!storeFirst, left + column));
        Space(layout.ParagraphSpacing);
    }

    /// <summary>Số trang từ trang thứ hai và ghi chú bản chưa ký, nằm trong lề trên.</summary>
    private void Margins(string? notice)
    {
        for (var index = 0; index < pdf.PageCount; index++)
        {
            using var page = XGraphics.FromPdfPage(pdf.Pages[index]);
            if (layout.ShowPageNumbers && index > 0)
                page.DrawString((index + 1).ToString(CultureInfo.InvariantCulture), Font(layout.FontSize, false, false), XBrushes.Black,
                    new XRect(left, top / 2 - layout.FontSize / 2, width, layout.FontSize), XStringFormats.TopCenter);
            if (notice is not null)
                page.DrawString($"({notice})", Font(9, false, true), XBrushes.Gray, new XRect(left, top / 2 - 5, width, 10), XStringFormats.TopRight);
        }
    }

    // ---------- Chữ ----------

    private List<TextLine> Wrap(IReadOnlyList<Run> runs, double size, double maxWidth, double firstIndent)
    {
        var lines = new List<TextLine>();
        var words = new List<Word>();
        double lineWidth = 0, pendingSpace = 0;
        // Khoảng trắng đầu đoạn được giữ để canh chữ; khoảng trắng ở chỗ tự xuống dòng thì bỏ.
        var keepSpace = true;
        double Limit() => maxWidth - (lines.Count == 0 ? firstIndent : 0);
        void Flush(bool ends)
        {
            lines.Add(new TextLine(words, lineWidth, words.Count == 0 ? size : Math.Max(size, words.Max(word => word.Parts.Max(part => part.Size))), ends));
            keepSpace = ends;
            words = [];
            lineWidth = 0;
            pendingSpace = 0;
        }
        void Add(List<Run> parts)
        {
            if (parts.Count == 0) return;
            var wordWidth = parts.Sum(Measure);
            if (words.Count > 0 && lineWidth + pendingSpace + wordWidth > Limit() + 0.01) Flush(false);
            while (wordWidth > Limit() && parts.Count == 1 && parts[0].Text.Length > 1)
            {
                // Từ dài hơn cả dòng (đường dẫn, mã) được cắt theo ký tự.
                var part = parts[0];
                var length = part.Text.Length - 1;
                while (length > 1 && Measure(part with { Text = part.Text[..length] }) > Limit()) length--;
                if (char.IsHighSurrogate(part.Text[length - 1]) && length > 1) length--;
                var head = part with { Text = part.Text[..length] };
                words.Add(new Word([head], Measure(head), 0));
                lineWidth = words[^1].Width;
                Flush(false);
                parts = [part with { Text = part.Text[length..] }];
                wordWidth = Measure(parts[0]);
            }
            var space = words.Count == 0 && !keepSpace ? 0 : pendingSpace;
            words.Add(new Word(parts, wordWidth, space));
            lineWidth += space + wordWidth;
            pendingSpace = 0;
        }

        var current = new List<Run>();
        foreach (var run in runs)
        {
            foreach (Match match in Regex.Matches((run.Text ?? "").Normalize(NormalizationForm.FormC).Replace("\r", ""), @"\n|[^\S\n]+|\S+"))
            {
                if (match.Value == "\n") { Add(current); current = []; Flush(true); }
                else if (string.IsNullOrWhiteSpace(match.Value)) { Add(current); current = []; pendingSpace += Measure(run with { Text = " " }) * match.Value.Replace("\t", "    ", StringComparison.Ordinal).Length; }
                else current.Add(run with { Text = match.Value });
            }
        }
        Add(current);
        Flush(true);
        return lines;
    }

    private void DrawLine(TextLine line, double x, double lineY, double lineWidth, Align align)
    {
        var extra = align == Align.Justify && !line.EndsParagraph && line.Words.Count > 1 ? Math.Max(0, lineWidth - line.Width) / (line.Words.Count - 1) : 0;
        x += align switch { Align.Center => (lineWidth - line.Width) / 2, Align.Right => lineWidth - line.Width, _ => 0 };
        // Chữ khác cỡ trên cùng dòng đứng chung một đường chân chữ.
        var baseline = lineY + Ascent(line.Size);
        for (var index = 0; index < line.Words.Count; index++)
        {
            var word = line.Words[index];
            x += word.SpaceBefore + (index > 0 ? extra : 0);
            foreach (var part in word.Parts)
            {
                var partWidth = Measure(part);
                graphics.DrawString(part.Text, Font(part.Size, part.Bold, part.Italic), XBrushes.Black, new XPoint(x, baseline), XStringFormats.Default);
                if (part.Underline) graphics.DrawLine(new XPen(XColors.Black, 0.6), x, baseline + part.Size * 0.2, x + partWidth, baseline + part.Size * 0.2);
                x += partWidth;
            }
        }
    }

    private double Ascent(double size)
    {
        var family = Font(size, false, false).FontFamily;
        return size * family.GetCellAscent(XFontStyleEx.Regular) / family.GetEmHeight(XFontStyleEx.Regular);
    }

    private void Space(double height) => y += height;

    private void NewPage()
    {
        graphics?.Dispose();
        var page = pdf.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        graphics = XGraphics.FromPdfPage(page);
        y = top;
    }

    private XFont Font(double size, bool bold, bool italic)
    {
        if (fonts.TryGetValue((size, bold, italic), out var font)) return font;
        var style = (bold ? XFontStyleEx.Bold : XFontStyleEx.Regular) | (italic ? XFontStyleEx.Italic : XFontStyleEx.Regular);
        return fonts[(size, bold, italic)] = new XFont(layout.FontFamily, size, style);
    }

    private double Measure(Run run) => graphics.MeasureString(run.Text, Font(run.Size, run.Bold, run.Italic)).Width;

    private static double Mm(double value) => value * 72 / 25.4;

    private static string Join(params string?[] values) => string.Join(" - ", values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim()));
}
