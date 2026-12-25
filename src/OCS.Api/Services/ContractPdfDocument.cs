using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OCS.Api.Consts;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace OCS.Api.Services;

/// <summary>Vẽ hợp đồng theo cách trình bày đã lưu trong mẫu, cùng bố cục với bản in trên web.</summary>
internal sealed class ContractPdfDocument : IDisposable
{
    private readonly record struct Run(string Text, bool Bold = false, bool Italic = false, bool Underline = false);
    private sealed record Word(IReadOnlyList<Run> Parts, double Width, double SpaceBefore);
    private sealed record TextLine(IReadOnlyList<Word> Words, double Width, bool EndsParagraph);
    private enum Align { Left, Center, Right, Justify }

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly string[] Numerals = ["I", "II", "III", "IV"];

    private readonly PdfDocument pdf = new();
    private readonly ContractLayout layout;
    private readonly Dictionary<(double, bool, bool), XFont> fonts = [];
    private readonly double left;
    private readonly double width;
    private readonly double top;
    private readonly double bottom;
    private XGraphics graphics = null!;
    private double y;

    private ContractPdfDocument(ContractLayout layout)
    {
        this.layout = layout;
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
        IReadOnlyList<(Product Product, string Brand, string Category)> products, string? terms, byte[]? signature, bool preview, ContractTemplate template)
    {
        using var document = new ContractPdfDocument(ContractTemplateLibrary.Layout(template));
        document.pdf.Info.Title = $"Hợp đồng {contract.ContractNumber}";
        document.Compose(contract, employeeName, employeeTitle, employeePhone, products, terms, signature, preview, template);
        document.graphics.Dispose();
        document.NumberPages();
        using var output = new MemoryStream();
        document.pdf.Save(output, false);
        return output.ToArray();
    }

    private void Compose(ConsignmentContract contract, string employeeName, string employeeTitle, string employeePhone,
        IReadOnlyList<(Product Product, string Brand, string Category)> products, string? terms, byte[]? signature, bool preview, ContractTemplate template)
    {
        var size = layout.FontSize;
        var signed = contract.SignedAt.ToOffset(TimeSpan.FromHours(7));
        var date = $"ngày {signed:dd} tháng {signed:MM} năm {signed:yyyy}";
        var placeAndDate = string.IsNullOrWhiteSpace(layout.Place) ? char.ToUpper(date[0], Vietnamese) + date[1..] : $"{layout.Place}, {date}";
        var number = $"Số: {contract.ContractNumber}";

        Header(template.OrganizationName, number, placeAndDate);
        Space(size * 0.9);
        Text(template.Title.ToUpper(Vietnamese), size + 1, Align.Center, bold: true);
        if (layout.NumberPosition == "title") Text(number, size, Align.Center);
        var notice = preview ? "Bản xem trước, chưa lưu hợp đồng" : signature is null ? "Bản dự thảo, chưa phê duyệt" : null;
        if (notice is not null) Text($"({notice})", size - 1, Align.Center, italic: true);
        Space(layout.ParagraphSpacing);

        foreach (var line in Lines(layout.LegalBasis)) Body([new Run(line, Italic: true)]);
        Body([new Run($"Hôm nay, {date}{(string.IsNullOrWhiteSpace(layout.OrganizationAddress) ? "" : $", tại {layout.OrganizationAddress}")}, chúng tôi gồm:")]);

        Party("BÊN A (BÊN NHẬN KÝ GỬI)", template.OrganizationName,
        [
            ("Địa chỉ", layout.OrganizationAddress), ("Điện thoại", layout.OrganizationPhone), ("Mã số thuế", layout.OrganizationTaxCode),
            ("Đại diện", employeeName), ("Chức vụ", employeeTitle), ("Điện thoại người đại diện", employeePhone)
        ]);
        Party("BÊN B (BÊN KÝ GỬI)", contract.CustomerNameSnapshot,
        [
            ("Số CCCD/giấy tờ", contract.CustomerIdentitySnapshot), ("Địa chỉ", contract.CustomerAddressSnapshot),
            ("Điện thoại", contract.CustomerPhoneSnapshot), ("Email", contract.CustomerEmailSnapshot),
            ("Tài khoản nhận tiền", string.IsNullOrWhiteSpace(contract.BankAccountNumberSnapshot) ? null
                : Join($"{contract.BankAccountNumberSnapshot} ({contract.BankCodeSnapshot})", contract.BankAccountHolderSnapshot))
        ]);
        foreach (var line in Lines(template.HeaderText)) Body([new Run(line)]);

        var sections = new List<(string Title, Action Draw)>
        {
            ("THỜI HẠN VÀ XỬ LÝ KHI HẾT HẠN", () =>
            {
                Body([new Run($"Thời hạn hợp đồng: từ ngày {signed:dd/MM/yyyy} đến hết ngày {contract.EndsAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy}.")]);
                Body([new Run($"Sản phẩm chưa bán khi hết hạn: {(contract.ExpiryHandling == ExpiryHandling.Return ? "trả lại cho Bên B" : "quyên góp từ thiện theo chính sách của Bên A")}.")]);
            }),
            ("ĐIỀU KHOẢN THỎA THUẬN", () => Terms(string.IsNullOrWhiteSpace(terms) ? "Chưa có nội dung điều khoản." : terms))
        };
        sections.Insert(layout.ProductsPosition == "afterTerms" ? 2 : 0, ("DANH MỤC HÀNG HÓA KÝ GỬI", () => Products(products)));
        for (var index = 0; index < sections.Count; index++)
        {
            Ensure(LineHeight(size) * 4);
            Space(layout.ParagraphSpacing / 2);
            Body([new Run($"{Numerals[index]}. {sections[index].Title}", Bold: true)], indent: false);
            sections[index].Draw();
        }
        foreach (var line in Lines(template.FooterText)) Body([new Run(line)]);
        Signatures(contract.CustomerNameSnapshot, employeeName, signature, placeAndDate);
    }

    private void Header(string organization, string number, string placeAndDate)
    {
        // Cỡ chữ Quốc hiệu nhỏ hơn Tiêu ngữ một bậc theo thể thức.
        var small = Math.Min(13, layout.FontSize - 1) - (layout.FontFamily == "Arial" ? 1 : 0);
        void National(double x, double columnWidth)
        {
            Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", small, Align.Center, bold: true, x: x, columnWidth: columnWidth, spacing: 1);
            Text("Độc lập - Tự do - Hạnh phúc", small + 1, Align.Center, bold: true, x: x, columnWidth: columnWidth, spacing: 1);
            Rule(x + columnWidth / 2, Measure("Độc lập - Tự do - Hạnh phúc", small + 1, true));
        }
        void Organization(double x, double columnWidth)
        {
            if (string.IsNullOrWhiteSpace(organization)) return;
            Text(organization.ToUpper(Vietnamese), small, Align.Center, bold: true, x: x, columnWidth: columnWidth, spacing: 1);
            Rule(x + columnWidth / 2, Math.Min(columnWidth, Measure(organization.ToUpper(Vietnamese), small, true)) * 0.4);
        }

        if (layout.NationalHeader == "center")
        {
            National(left, width);
            Space(6);
            Organization(left, width);
            if (layout.NumberPosition == "header") Text(number, layout.FontSize, Align.Center);
            if (layout.DatePosition == "header") Text(placeAndDate, layout.FontSize, Align.Right, italic: true);
            return;
        }
        var start = y;
        var leftWidth = width * 0.4;
        Organization(left, leftWidth - 6);
        if (layout.NumberPosition == "header") Text(number, layout.FontSize, Align.Center, x: left, columnWidth: leftWidth - 6);
        var leftEnd = y;
        y = start;
        National(left + leftWidth, width - leftWidth);
        if (layout.DatePosition == "header") Text(placeAndDate, layout.FontSize, Align.Center, italic: true, x: left + leftWidth, columnWidth: width - leftWidth);
        y = Math.Max(y, leftEnd);
    }

    private void Party(string label, string? name, IReadOnlyList<(string Label, string? Value)> details)
    {
        Ensure(LineHeight(layout.FontSize) * 3);
        Body([new Run($"{label}: ", Bold: true), new Run(string.IsNullOrWhiteSpace(name) ? "Chưa cung cấp" : name.Trim(), Bold: true)], indent: false, spacing: 2);
        foreach (var (detail, value) in details)
            if (!string.IsNullOrWhiteSpace(value)) Body([new Run($"{detail}: {value.Trim()}")], indent: false, spacing: 2);
        Space(layout.ParagraphSpacing / 2);
    }

    private void Terms(string terms)
    {
        var root = ContractRichTextTerms.Parse(terms);
        if (root is null)
        {
            foreach (var line in Lines(ContractRichTextTerms.ToPlainText(terms))) Body([new Run(line)]);
            return;
        }
        static void Collect(XNode node, Run style, List<Run> runs)
        {
            if (node is XText text) { runs.Add(style with { Text = text.Value }); return; }
            if (node is not XElement element) return;
            var tag = element.Name.LocalName;
            if (tag == "br") { runs.Add(new Run("\n")); return; }
            var inner = style with { Bold = style.Bold || tag == "strong", Italic = style.Italic || tag == "em", Underline = style.Underline || tag == "u" };
            foreach (var child in element.Nodes()) Collect(child, inner, runs);
        }
        foreach (var node in root.Nodes())
        {
            var list = node is XElement { Name.LocalName: "ul" or "ol" } element ? element : null;
            var number = 1;
            foreach (var item in list is null ? [node] : list.Elements("li").Cast<XNode>())
            {
                var runs = new List<Run>();
                if (list is not null) runs.Add(new Run(list.Name.LocalName == "ol" ? $"{number++}. " : "- "));
                Collect(item, default, runs);
                // Giữ tiêu đề điều cùng trang với đoạn ngay sau nó.
                if (runs.Count > 0 && runs.All(run => run.Bold || string.IsNullOrWhiteSpace(run.Text))) Ensure(LineHeight(layout.FontSize) * 3);
                if (runs.Any(run => !string.IsNullOrWhiteSpace(run.Text))) Body(runs);
            }
        }
    }

    private void Products(IReadOnlyList<(Product Product, string Brand, string Category)> products)
    {
        if (products.Count == 0) { Body([new Run("Chưa có sản phẩm.")]); return; }
        var size = layout.FontSize - 2;
        var lineHeight = LineHeight(size, 1.1);
        double[] shares = [0.075, 0.355, 0.1, 0.09, 0.145, 0.09, 0.145];
        var columns = shares.Select(share => share * width).ToArray();
        Align[] aligns = [Align.Center, Align.Left, Align.Center, Align.Center, Align.Right, Align.Center, Align.Right];
        string[] headings = ["STT", "Tên hàng hóa", "Kích cỡ", "Độ mới", "Giá niêm yết (đồng)", "Hoa hồng", "Bên B dự kiến nhận (đồng)"];
        var pen = new XPen(XColors.Black, 0.5);

        void Row(string[] values, Align[] rowAligns, bool bold, bool isHeader = false)
        {
            var cells = values.Select((value, column) => value.Split('\n')
                .SelectMany(line => Wrap([new Run(line, bold)], size, columns[column] - 8, 0)).ToList()).ToArray();
            var count = cells.Max(cell => cell.Count);
            for (var offset = 0; offset < count;)
            {
                var available = (int)((bottom - y - 6) / lineHeight);
                // Dòng vừa một trang thì không cắt đôi; dòng quá dài mới tách sang trang sau.
                var fitsOnePage = (count + 4) * lineHeight < bottom - top;
                if (available < 1 || (fitsOnePage && available < count - offset))
                {
                    NewPage();
                    if (!isHeader) Row(headings, [.. headings.Select(_ => Align.Center)], true, true);
                    continue;
                }
                var part = Math.Min(available, count - offset);
                var height = part * lineHeight + 6;
                var x = left;
                for (var column = 0; column < columns.Length; column++)
                {
                    graphics.DrawRectangle(pen, x, y, columns[column], height);
                    var lines = cells[column].Skip(offset).Take(part).ToList();
                    var lineY = y + 3 + (isHeader ? (part - lines.Count) * lineHeight / 2 : 0);
                    foreach (var line in lines)
                    {
                        DrawLine(line, size, x + 4, lineY, columns[column] - 8, rowAligns[column]);
                        lineY += lineHeight;
                    }
                    x += columns[column];
                }
                y += height;
                offset += part;
            }
        }

        Ensure(lineHeight * 6);
        Row(headings, [.. headings.Select(_ => Align.Center)], true, true);
        decimal listed = 0, received = 0;
        for (var index = 0; index < products.Count; index++)
        {
            var (product, brand, category) = products[index];
            var price = product.AgreedListedPrice ?? product.ListedPrice;
            var rate = product.AgreedCommissionRate ?? 0;
            var payout = price * (1 - rate / 100);
            listed += price;
            received += payout;
            string?[] details = [product.Name, $"Mã: {product.Barcode}", Join(category, brand), string.IsNullOrWhiteSpace(product.Description) ? null : $"Mô tả: {product.Description.Trim()}"];
            Row([(index + 1).ToString(CultureInfo.InvariantCulture), string.Join("\n", details.Where(value => !string.IsNullOrWhiteSpace(value))), product.Size,
                $"{product.ConditionPercentage}%", Money(price), $"{rate:0.##}%", Money(payout)], aligns, false);
        }
        Row(["", $"Tổng cộng: {products.Count} sản phẩm", "", "", Money(listed), "", Money(received)], aligns, true);
        Space(layout.ParagraphSpacing);
    }

    private void Signatures(string? customerName, string employeeName, byte[]? signature, string placeAndDate)
    {
        const double imageHeight = 80;
        var size = layout.FontSize;
        Ensure(LineHeight(size) * 6 + imageHeight);
        Space(size);
        var column = width / 2;
        if (layout.DatePosition == "signature")
        {
            // Địa danh dài hơn nửa trang thì canh phải trên cả dòng để không bị ngắt.
            if (Measure(placeAndDate, size, false, true) > column) Text(placeAndDate, size, Align.Right, italic: true);
            else Text(placeAndDate, size, Align.Center, italic: true, x: left + column, columnWidth: column);
        }
        var start = y;
        var storeFirst = layout.SignatureOrder == "storeFirst";
        void Side(bool store, double x)
        {
            y = start;
            Text(store ? "ĐẠI DIỆN BÊN A" : "ĐẠI DIỆN BÊN B", size, Align.Center, bold: true, x: x, columnWidth: column);
            Text("(Ký, ghi rõ họ tên)", size - 1, Align.Center, italic: true, x: x, columnWidth: column);
            if (!store && signature is not null)
            {
                using var stream = new MemoryStream(signature);
                using var image = XImage.FromStream(stream);
                var scale = Math.Min((column - 30) / image.PixelWidth, (imageHeight - 8) / image.PixelHeight);
                graphics.DrawImage(image, x + (column - image.PixelWidth * scale) / 2, y + 4, image.PixelWidth * scale, image.PixelHeight * scale);
            }
            y += imageHeight;
            Text((store ? employeeName : customerName) ?? "", size, Align.Center, bold: true, x: x, columnWidth: column);
        }
        Side(storeFirst, left);
        Side(!storeFirst, left + column);
    }

    private void NumberPages()
    {
        if (!layout.ShowPageNumbers) return;
        // Trang đầu không hiện số trang.
        for (var index = 1; index < pdf.PageCount; index++)
        {
            using var page = XGraphics.FromPdfPage(pdf.Pages[index]);
            page.DrawString((index + 1).ToString(CultureInfo.InvariantCulture), Font(layout.FontSize, false, false), XBrushes.Black,
                new XRect(left, top / 2 - layout.FontSize / 2, width, layout.FontSize), XStringFormats.TopCenter);
        }
    }

    private void Body(IReadOnlyList<Run> runs, bool indent = true, double? spacing = null)
    {
        var size = layout.FontSize;
        var align = layout.TextAlign == "justify" ? Align.Justify : Align.Left;
        var firstIndent = indent ? Mm(layout.FirstLineIndent) : 0;
        var first = true;
        foreach (var line in Wrap(runs, size, width, firstIndent))
        {
            Ensure(LineHeight(size));
            var shift = first ? firstIndent : 0;
            DrawLine(line, size, left + shift, y, width - shift, align);
            y += LineHeight(size);
            first = false;
        }
        Space(spacing ?? layout.ParagraphSpacing);
    }

    private void Text(string text, double size, Align align, bool bold = false, bool italic = false, double? x = null, double? columnWidth = null, double? spacing = null)
    {
        foreach (var line in Wrap([new Run(text, bold, italic)], size, columnWidth ?? width, 0))
        {
            DrawLine(line, size, x ?? left, y, columnWidth ?? width, align);
            y += LineHeight(size, spacing);
        }
    }

    private List<TextLine> Wrap(IReadOnlyList<Run> runs, double size, double maxWidth, double firstIndent)
    {
        var lines = new List<TextLine>();
        var words = new List<Word>();
        double lineWidth = 0, pendingSpace = 0;
        double Limit() => maxWidth - (lines.Count == 0 ? firstIndent : 0);
        void Flush(bool ends)
        {
            lines.Add(new TextLine(words, lineWidth, ends));
            words = [];
            lineWidth = 0;
            pendingSpace = 0;
        }
        void Add(List<Run> parts)
        {
            if (parts.Count == 0) return;
            var wordWidth = parts.Sum(part => Measure(part.Text, size, part.Bold, part.Italic));
            if (words.Count > 0 && lineWidth + pendingSpace + wordWidth > Limit()) Flush(false);
            while (wordWidth > Limit() && parts.Count == 1 && parts[0].Text.Length > 1)
            {
                // Từ dài hơn cả dòng (đường dẫn, mã) được cắt theo ký tự.
                var part = parts[0];
                var length = part.Text.Length - 1;
                while (length > 1 && Measure(part.Text[..length], size, part.Bold, part.Italic) > Limit()) length--;
                if (char.IsHighSurrogate(part.Text[length - 1]) && length > 1) length--;
                var head = part with { Text = part.Text[..length] };
                words.Add(new Word([head], Measure(head.Text, size, part.Bold, part.Italic), 0));
                lineWidth = words[^1].Width;
                Flush(false);
                parts = [part with { Text = part.Text[length..] }];
                wordWidth = Measure(parts[0].Text, size, part.Bold, part.Italic);
            }
            var space = words.Count == 0 ? 0 : pendingSpace;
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
                else if (string.IsNullOrWhiteSpace(match.Value)) { Add(current); current = []; pendingSpace = Measure(" ", size, run.Bold, run.Italic); }
                else current.Add(run with { Text = match.Value });
            }
        }
        Add(current);
        Flush(true);
        return lines;
    }

    private void DrawLine(TextLine line, double size, double x, double lineY, double lineWidth, Align align)
    {
        var extra = align == Align.Justify && !line.EndsParagraph && line.Words.Count > 1 ? Math.Max(0, lineWidth - line.Width) / (line.Words.Count - 1) : 0;
        x += align switch { Align.Center => (lineWidth - line.Width) / 2, Align.Right => lineWidth - line.Width, _ => 0 };
        for (var index = 0; index < line.Words.Count; index++)
        {
            var word = line.Words[index];
            x += word.SpaceBefore + (index > 0 ? extra : 0);
            foreach (var part in word.Parts)
            {
                var font = Font(size, part.Bold, part.Italic);
                var partWidth = Measure(part.Text, size, part.Bold, part.Italic);
                graphics.DrawString(part.Text, font, XBrushes.Black, new XPoint(x, lineY), XStringFormats.TopLeft);
                if (part.Underline) graphics.DrawLine(new XPen(XColors.Black, 0.6), x, lineY + size * 1.1, x + partWidth, lineY + size * 1.1);
                x += partWidth;
            }
        }
    }

    private void Rule(double center, double length)
    {
        graphics.DrawLine(new XPen(XColors.Black, 0.75), center - length / 2, y + 2, center + length / 2, y + 2);
        y += 8;
    }

    private void Ensure(double height)
    {
        if (y + height > bottom) NewPage();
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

    private double Measure(string text, double size, bool bold, bool italic = false) => graphics.MeasureString(text, Font(size, bold, italic)).Width;

    private double LineHeight(double size, double? spacing = null) => size * 1.15 * (spacing ?? layout.LineSpacing);

    private static double Mm(double value) => value * 72 / 25.4;

    private static string Money(decimal value) => decimal.Round(value).ToString("N0", Vietnamese);

    private static string Join(params string?[] values) => string.Join(" - ", values.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value!.Trim()));

    private static IEnumerable<string> Lines(string? text) =>
        (text ?? "").Replace("\r", "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
}
