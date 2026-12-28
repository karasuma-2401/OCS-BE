using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OCS.Api.Common;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OCS.Api.Services;

public static class ContractPdfRenderer
{
    public static readonly IReadOnlySet<string> Fields = new HashSet<string>(StringComparer.Ordinal)
    {
        "contractNumber", "signedAt", "endsAt", "expiryHandling", "employeeName", "employeeTitle", "employeePhone",
        "customerName", "customerPhone", "customerEmail", "identityNumber", "address", "bankCode", "bankAccountNumber",
        "bankAccountHolder", "products", "terms", "signature"
    };
    private sealed class FontResolver : IFontResolver
    {
        // Phông có sẵn trên máy chủ: Windows dùng Times New Roman/Arial, Linux dùng bộ Liberation cùng kích thước chữ (cài trong Dockerfile).
        private static readonly string[] Folders = [Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "/usr/share/fonts/truetype/liberation"];
        private static readonly string[] Styles = ["-Regular", "-Bold", "-Italic", "-BoldItalic"];
        private static readonly string[] WindowsStyles = ["", "bd", "i", "bi"];

        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
        {
            var style = (isBold ? 1 : 0) + (isItalic ? 2 : 0);
            string[] names = familyName switch
            {
                "Times New Roman" => [$"times{WindowsStyles[style]}.ttf", $"LiberationSerif{Styles[style]}.ttf"],
                "Arial" => [$"arial{WindowsStyles[style]}.ttf", $"LiberationSans{Styles[style]}.ttf"],
                _ => []
            };
            var path = Folders.Where(folder => folder.Length > 0).SelectMany(folder => names.Select(name => Path.Combine(folder, name))).FirstOrDefault(File.Exists);
            return path is null ? new(isBold ? "noto-bold" : "noto-regular", false, isItalic) : new(path);
        }
        public byte[] GetFont(string faceName)
        {
            if (Path.IsPathRooted(faceName)) return File.ReadAllBytes(faceName);
            var name = faceName == "noto-bold" ? "NotoSans-Bold.ttf" : "NotoSans-Regular.ttf";
            using var stream = typeof(ContractPdfRenderer).Assembly.GetManifestResourceStream($"OCS.Api.Assets.Fonts.{name}")
                ?? throw new InvalidOperationException("Không tìm thấy phông chữ PDF.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
        }
    }

    private static readonly object FontLock = new();

    public static void EnsureFontResolver()
    {
        lock (FontLock)
        {
            GlobalFontSettings.FontResolver ??= new FontResolver();
        }
    }

    public static byte[] CreateSampleBackground()
    {
        EnsureFontResolver();
        using var pdf = new PdfDocument();
        var page = pdf.AddPage();
        using (var graphics = XGraphics.FromPdfPage(page))
        {
            var font = new XFont("Noto Sans", 10, XFontStyleEx.Regular);
            var bold = new XFont("Noto Sans", 11, XFontStyleEx.Bold);
            var title = new XFont("Noto Sans", 15, XFontStyleEx.Bold);
            graphics.DrawString("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", bold, XBrushes.Black, new XRect(85, 60, 450, 20), XStringFormats.TopCenter);
            graphics.DrawString("Độc lập - Tự do - Hạnh phúc", bold, XBrushes.Black, new XRect(85, 80, 450, 20), XStringFormats.TopCenter);
            graphics.DrawString("HỢP ĐỒNG KÝ GỬI", title, XBrushes.Black, new XRect(85, 120, 450, 25), XStringFormats.TopCenter);
            var labels = new (string Label, double Y)[] { ("Số hợp đồng:", 20), ("Ngày ký:", 23), ("Ngày kết thúc:", 26),
                ("Nhân viên lập:", 31), ("Chức vụ:", 34), ("Điện thoại nhân viên:", 37), ("Họ tên khách hàng:", 42),
                ("Điện thoại khách hàng:", 45), ("CCCD / giấy tờ:", 48), ("Địa chỉ:", 51), ("Ngân hàng:", 54),
                ("Số tài khoản:", 57), ("Chủ tài khoản:", 60) };
            foreach (var (label, y) in labels) graphics.DrawString(label, font, XBrushes.Black, new XPoint(85, page.Height.Point * y / 100 + 11));
            graphics.DrawString("Chi tiết sản phẩm và điều khoản tại phụ lục kèm theo.", font, XBrushes.Black, new XPoint(85, page.Height.Point * 67 / 100));
            graphics.DrawString("KHÁCH HÀNG", bold, XBrushes.Black, new XRect(page.Width.Point * .60, page.Height.Point * .71, page.Width.Point * .30, 20), XStringFormats.TopCenter);
        }
        using var output = new MemoryStream();
        pdf.Save(output, false);
        return output.ToArray();
    }

    public static bool IsValidSignature(byte[] data, string contentType)
    {
        var png = data.Length >= 8 && data.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var jpeg = data.Length >= 3 && data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff;
        if (!(contentType == "image/png" ? png : jpeg)) return false;
        try
        {
            using var stream = new MemoryStream(data);
            using var image = XImage.FromStream(stream);
            return image.PixelWidth is > 0 and <= 3000 && image.PixelHeight is > 0 and <= 3000;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Đọc ảnh chữ ký gửi lên; trả về null khi ảnh không hợp lệ hoặc quá 512 KB.</summary>
    public static byte[]? ReadSignature(ContractImageRequest image)
    {
        if (string.IsNullOrWhiteSpace(image.Data) || image.Data.Length > 700000) return null;
        try
        {
            var data = Convert.FromBase64String(image.Data);
            return data.Length <= 512 * 1024 && IsValidSignature(data, image.ContentType) ? data : null;
        }
        catch (FormatException) { return null; }
    }

    public static byte[] Render(ConsignmentContract contract, string employeeName, string employeeTitle, string employeePhone,
        IReadOnlyList<(Product Product, string Brand, string Category)> products, string? terms, byte[]? signature, bool preview = false, ContractTemplate? template = null, byte[]? employeeSignature = null)
    {
        EnsureFontResolver();
        if (template?.PdfBackground is not null)
            return RenderCustom(contract, employeeName, employeeTitle, employeePhone, products, terms, signature, preview, template, employeeSignature);
        return ContractPdfDocument.Render(contract, employeeName, employeeTitle, employeePhone, products, terms, signature, preview, template ?? new ContractTemplate(), employeeSignature);
    }

    private static byte[] RenderCustom(ConsignmentContract contract, string employeeName, string employeeTitle, string employeePhone,
        IReadOnlyList<(Product Product, string Brand, string Category)> products, string? terms, byte[]? signature, bool preview, ContractTemplate template, byte[]? employeeSignature)
    {
        static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? "Chưa cung cấp" : value.Trim();
        static string Date(DateTimeOffset value) => VietnamTime.ToVietnamTime(value).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        var values = new Dictionary<string, string>
        {
            ["contractNumber"] = contract.ContractNumber,
            ["signedAt"] = Date(contract.SignedAt),
            ["endsAt"] = Date(contract.EndsAt),
            ["expiryHandling"] = contract.ExpiryHandling == OCS.Api.Consts.ExpiryHandling.Return ? "Trả lại khách hàng" : "Quyên góp",
            ["employeeName"] = Value(employeeName),
            ["employeeTitle"] = Value(employeeTitle),
            ["employeePhone"] = Value(employeePhone),
            ["customerName"] = Value(contract.CustomerNameSnapshot),
            ["customerPhone"] = Value(contract.CustomerPhoneSnapshot),
            ["customerEmail"] = Value(contract.CustomerEmailSnapshot),
            ["identityNumber"] = Value(contract.CustomerIdentitySnapshot),
            ["address"] = Value(contract.CustomerAddressSnapshot),
            ["bankCode"] = Value(contract.BankCodeSnapshot),
            ["bankAccountNumber"] = Value(contract.BankAccountNumberSnapshot),
            ["bankAccountHolder"] = Value(contract.BankAccountHolderSnapshot),
            ["terms"] = Value(ContractRichTextTerms.ToPlainText(terms)),
            ["products"] = products.Count == 0 ? "Chưa có sản phẩm." : string.Join("\n", products.Select((item, index) =>
                $"{index + 1}. {item.Product.Name} | Mã: {item.Product.Barcode} | {item.Brand} | {item.Category} | Size: {item.Product.Size} | Độ mới: {item.Product.ConditionPercentage}% | Giá: {item.Product.ListedPrice.ToString("N2", CultureInfo.GetCultureInfo("vi-VN"))} đ | Hoa hồng: {item.Product.AgreedCommissionRate:0.##}% | {Value(item.Product.Description)}"))
        };
        using var pdf = PdfReader.Open(new MemoryStream(template.PdfBackground!), PdfDocumentOpenMode.Modify);
        pdf.Info.Title = $"Hợp đồng {contract.ContractNumber}";
        var font = new XFont("Noto Sans", 10, XFontStyleEx.Regular);
        using (var graphics = XGraphics.FromPdfPage(pdf.Pages[0], XGraphicsPdfPageOptions.Append))
        {
            var label = preview ? "BẢN XEM TRƯỚC - CHƯA LƯU" : "BẢN DỰ THẢO - CHƯA PHÊ DUYỆT";
            graphics.DrawString(label, new XFont("Noto Sans", 8, XFontStyleEx.Bold), XBrushes.DarkRed,
                new XRect(10, 4, pdf.Pages[0].Width.Point - 20, 14), XStringFormats.TopRight);
        }
        List<ContractPdfFieldMapping> mappings = [];
        try
        {
            var trimmed = template.FieldMappingsJson.Trim();
            if (trimmed.StartsWith('['))
                mappings = JsonSerializer.Deserialize<List<ContractPdfFieldMapping>>(trimmed) ?? [];
            else if (trimmed.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.TryGetProperty("fieldMappings", out var fm))
                    mappings = JsonSerializer.Deserialize<List<ContractPdfFieldMapping>>(fm.GetRawText()) ?? [];
            }
        }
        catch { }
        foreach (var group in mappings.GroupBy(x => x.Page))
        {
            var page = pdf.Pages[group.Key - 1];
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            foreach (var mapping in group)
            {
                var rect = new XRect(page.Width.Point * mapping.X / 100, page.Height.Point * mapping.Y / 100,
                    page.Width.Point * mapping.Width / 100, page.Height.Point * mapping.Height / 100);
                if (mapping.Field == "signature")
                {
                    if (signature is null) continue;
                    using var image = XImage.FromStream(new MemoryStream(signature));
                    var scale = Math.Min(rect.Width / image.PixelWidth, rect.Height / image.PixelHeight);
                    graphics.DrawImage(image, rect.X, rect.Y, image.PixelWidth * scale, image.PixelHeight * scale);
                    continue;
                }
                var remaining = values[mapping.Field].Normalize(NormalizationForm.FormC).Replace("\r", "");
                var lines = new List<string>();
                foreach (var paragraph in remaining.Split('\n'))
                {
                    var text = paragraph.Length == 0 ? " " : paragraph;
                    while (text.Length > 0)
                    {
                        var length = text.Length;
                        while (length > 1 && graphics.MeasureString(text[..length], font).Width > rect.Width) length--;
                        if (length < text.Length) { var space = text.LastIndexOf(' ', length - 1, length); if (space > 0) length = space; }
                        lines.Add(text[..length]);
                        text = text[length..].TrimStart();
                    }
                }
                var maxLines = Math.Max(0, (int)(rect.Height / 14));
                for (var i = 0; i < Math.Min(lines.Count, maxLines); i++)
                {
                    var line = lines[i];
                    if (i == maxLines - 1 && lines.Count > maxLines)
                    {
                        while (line.Length > 0 && graphics.MeasureString(line + "…", font).Width > rect.Width) line = line[..^1];
                        line += "…";
                    }
                    graphics.DrawString(line, font, XBrushes.Black, new XPoint(rect.X, rect.Y + 11 + i * 14));
                }
            }
        }
        // Bản chi tiết luôn được đính kèm để vùng điền ngắn không làm mất dữ liệu hoặc chữ ký.
        var appendixTemplate = new ContractTemplate
        {
            Title = "PHỤ LỤC THÔNG TIN HỢP ĐỒNG",
            OrganizationName = template.OrganizationName,
            HeaderText = template.HeaderText,
            FooterText = template.FooterText,
            DefaultTerms = template.DefaultTerms
        };
        var appendix = Render(contract, employeeName, employeeTitle, employeePhone, products, terms, signature, preview, appendixTemplate, employeeSignature);
        using var appendixPdf = PdfReader.Open(new MemoryStream(appendix), PdfDocumentOpenMode.Import);
        foreach (var page in appendixPdf.Pages) pdf.AddPage(page);
        using var output = new MemoryStream();
        pdf.Save(output, false);
        return output.ToArray();
    }
}
