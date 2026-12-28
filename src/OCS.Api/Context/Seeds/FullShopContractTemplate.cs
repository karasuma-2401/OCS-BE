using System.Text.RegularExpressions;
using OCS.Api.Entities;
using OCS.Api.Models.Contracts;
using OCS.Api.Services;

namespace OCS.Api.Context.Seeds;

/// <summary>Mẫu hợp đồng ký gửi 10 điều của cửa hàng. Chữ trong ngoặc vuông là mã trường, ví dụ [customerName].</summary>
internal static partial class FullShopContractTemplate
{
    private static readonly int[] HeaderWidths = [40, 60];

    internal static ContractTemplate Create()
    {
        var content = Content();
        var template = ContractTemplateLibrary.Standard();
        template.Name = "Hợp đồng ký gửi thời trang đầy đủ";
        template.Title = ContractContent.Title(content);
        // Lời dẫn và đoạn kết đã nằm trong tài liệu.
        template.HeaderText = template.FooterText = "";
        template.DefaultTerms = ContractContent.TermsText(content, _ => null);
        template.LayoutJson = new ContractLayout { LineSpacing = 1.15, ParagraphSpacing = 4 }.ToJson();
        template.ContentJson = ContractContent.ToJson(content);
        return template;
    }

    private static ContractNode Content() => Node("doc",
        Header(),
        Node("heading", Text("HỢP ĐỒNG KÝ GỬI HÀNG THỜI TRANG")).With("level", 1),
        Body("Căn cứ Bộ luật Dân sự số 91/2015/QH13 ngày 24 tháng 11 năm 2015;", "italic"),
        Body("Căn cứ Luật Bảo vệ dữ liệu cá nhân số 91/2025/QH15 ngày 26 tháng 6 năm 2025;", "italic"),
        Body("Căn cứ nhu cầu và sự thỏa thuận tự nguyện của hai bên.", "italic"),
        Body("Hôm nay, [signDateLong], tại [store.address], chúng tôi gồm:"),

        Party("BÊN A (BÊN NHẬN KÝ GỬI): [store.name]"),
        Line("Địa chỉ: [store.address]"),
        Line("Mã số thuế: [store.taxCode]"),
        Line("Điện thoại: [store.phone]"),
        Line("Người đại diện: [employeeName]"),
        Line("Chức vụ: [employeeTitle]"),
        LastLine("Điện thoại người đại diện: [employeePhone]"),

        Party("BÊN B (BÊN KÝ GỬI): [customerName]"),
        Line("Số CCCD/giấy tờ tùy thân: [customerIdentity]"),
        Line("Địa chỉ: [customerAddress]"),
        Line("Điện thoại: [customerPhone]"),
        Line("Email: [customerEmail]"),
        Line("Số tài khoản: [bankAccountNumber]"),
        Line("Ngân hàng: [bankCode]"),
        LastLine("Chủ tài khoản: [bankAccountHolder]"),
        Body("Sau khi trao đổi, hai bên thống nhất ký hợp đồng ký gửi với các điều khoản sau:"),

        Article("ĐIỀU 1. HÀNG HÓA KÝ GỬI"),
        Body("1. Bên B giao và Bên A nhận [productCount] sản phẩm thời trang để trưng bày, giới thiệu và bán hộ theo danh mục dưới đây:"),
        new ContractNode { Type = ContractContent.Products },
        Body("2. Tổng giá niêm yết là [listedTotal] đồng. Nếu bán hết theo giá niêm yết, sau khi trừ hoa hồng, Bên B dự kiến nhận [payoutTotal] đồng."),
        Body("3. Danh mục trên đồng thời là biên bản giao nhận. Hai bên đã cùng kiểm tra số lượng, tình trạng và độ mới của từng sản phẩm."),
        Body("4. Sản phẩm vẫn thuộc quyền sở hữu của Bên B cho đến khi được bán cho người mua."),
        Body("Ghi chú khi tiếp nhận: [note].").With("hideEmpty", true),

        Article("ĐIỀU 2. THỜI HẠN VÀ XỬ LÝ KHI HẾT HẠN"),
        Body("1. Thời hạn ký gửi là [termDays] ngày, từ ngày [signDate] đến hết ngày [endDate]."),
        Body("2. Sản phẩm chưa bán khi hết thời hạn được xử lý theo lựa chọn của Bên B: [expiryHandling]."),
        Body("3. Trường hợp trả lại, Bên A báo cho Bên B đến nhận tại cửa hàng. Bên B xuất trình hợp đồng này hoặc giấy tờ tùy thân khi nhận. Trong thời gian chờ nhận, Bên A tiếp tục bảo quản, không tự ý bán hoặc quyên góp sản phẩm."),
        Body("4. Trường hợp quyên góp, Bên A giao sản phẩm cho tổ chức tiếp nhận, lập biên nhận quyên góp và cung cấp cho Bên B khi được yêu cầu."),
        Body("5. Nếu muốn tiếp tục ký gửi sau khi hết hạn, hai bên lập hợp đồng mới."),

        Node(ContractContent.Terms, Terms()),
        new ContractNode { Type = ContractContent.Signature }.With("order", "storeFirst").With("customerTitle", "BÊN B"));

    private static ContractNode[] Terms() =>
    [
        Article("ĐIỀU 3. GIÁ BÁN, HOA HỒNG VÀ THANH TOÁN"),
        Body("1. Bên A bán sản phẩm theo giá niêm yết tại Điều 1. Mọi thay đổi giá phải được Bên B đồng ý trước."),
        Body("2. Tiền hoa hồng của mỗi sản phẩm bằng giá bán thực tế nhân với tỷ lệ hoa hồng ghi trong danh mục tại Điều 1. Bên B không phải trả hoa hồng cho sản phẩm chưa bán được."),
        Body("3. Bên A lập bảng quyết toán khi hợp đồng hết hạn hoặc khi tất cả sản phẩm đã được xử lý xong. Bảng quyết toán ghi rõ tiền bán, hoa hồng, tiền bồi thường và phí dịch vụ khác (nếu có). Bên A chỉ được trừ khoản phí đã ghi rõ nội dung và số tiền trên bảng quyết toán."),
        Body("4. Bên A chuyển khoản số tiền Bên B được nhận vào tài khoản: [bankAccount]. Nếu thay đổi tài khoản, Bên B phải báo cho Bên A trước khi Bên A chuyển tiền."),
        Body("5. Khi được báo đã chuyển tiền, Bên B kiểm tra và xác nhận đã nhận đủ, hoặc gửi khiếu nại cho Bên A. Khoản tiền đang có khiếu nại chỉ hoàn tất sau khi hai bên giải quyết xong."),
        Body("6. Mỗi bên tự thực hiện nghĩa vụ thuế của mình theo quy định của pháp luật."),

        Article("ĐIỀU 4. QUYỀN VÀ NGHĨA VỤ CỦA BÊN A"),
        Body("1. Bảo quản sản phẩm cẩn thận, giữ đúng tình trạng khi nhận; không sử dụng, cho mượn hoặc cầm cố sản phẩm."),
        Body("2. Trưng bày, giới thiệu sản phẩm trung thực tại cửa hàng và trên các kênh bán hàng của mình; được chụp ảnh sản phẩm để phục vụ việc bán hàng."),
        Body("3. Thông báo kịp thời cho Bên B về kết quả bán, sự cố của sản phẩm và việc hợp đồng hết hạn."),
        Body("4. Được từ chối nhận hoặc ngừng bán sản phẩm khi có căn cứ cho thấy sản phẩm là hàng giả, có nguồn gốc không hợp pháp hoặc không đúng mô tả của Bên B."),

        Article("ĐIỀU 5. QUYỀN VÀ NGHĨA VỤ CỦA BÊN B"),
        Body("1. Cam kết sản phẩm thuộc quyền sở hữu hoặc quyền định đoạt hợp pháp của mình; không phải hàng giả, hàng cấm; không đang bị cầm cố hoặc tranh chấp."),
        Body("2. Cung cấp đúng thông tin về nguồn gốc, tình trạng và khiếm khuyết của sản phẩm, thông tin cá nhân và tài khoản nhận tiền; báo ngay cho Bên A khi có thay đổi."),
        Body("3. Không bán, tặng hoặc giao quyền đối với sản phẩm cho người khác trong thời gian ký gửi."),
        Body("4. Được theo dõi tình trạng sản phẩm, xem bảng quyết toán và chứng từ chuyển tiền."),
        Body("5. Bồi thường thiệt hại thực tế cho Bên A nếu vi phạm cam kết tại khoản 1 Điều này."),

        Article("ĐIỀU 6. RÚT HÀNG TRƯỚC HẠN"),
        Body("1. Trong thời hạn hợp đồng, Bên B có quyền yêu cầu nhận lại sản phẩm chưa bán. Bên A trả sản phẩm sau khi yêu cầu được duyệt và Bên B đã thanh toán đủ theo khoản 2 Điều này."),
        Body("2. Phí rút hàng sớm của mỗi sản phẩm bằng giá niêm yết nhân với tỷ lệ phí rút sớm [feeRate]% trên hợp đồng; làm tròn đến 2 chữ số thập phân."),
        Body("3. Sản phẩm đã bán trước khi yêu cầu được duyệt thì không rút được; Bên B nhận tiền bán sản phẩm đó theo Điều 3."),

        Article("ĐIỀU 7. SỰ CỐ VÀ BỒI THƯỜNG"),
        Body("1. Khi sản phẩm bị mất hoặc hư hỏng trong thời gian Bên A giữ, Bên A phải ngừng bán, lập biên bản sự cố và thông báo cho Bên B."),
        Body("2. Bên A bồi thường theo mức độ thiệt hại, tối đa bằng giá niêm yết của sản phẩm đã thỏa thuận tại Điều 1."),
        Body("3. Bên A không phải bồi thường đối với khiếm khuyết đã ghi nhận khi giao nhận, hao mòn tự nhiên, hoặc thiệt hại do sự kiện bất khả kháng khi Bên A đã áp dụng mọi biện pháp cần thiết để hạn chế thiệt hại."),

        Article("ĐIỀU 8. BẢO VỆ DỮ LIỆU CÁ NHÂN"),
        Body("1. Bên B đồng ý để Bên A sử dụng thông tin trong hợp đồng này cho việc quản lý sản phẩm, thanh toán và liên hệ với Bên B."),
        Body("2. Bên A bảo mật thông tin của Bên B và chỉ cung cấp cho bên thứ ba khi cần để chuyển tiền hoặc theo yêu cầu của cơ quan nhà nước có thẩm quyền."),

        Article("ĐIỀU 9. CHẤM DỨT HỢP ĐỒNG VÀ GIẢI QUYẾT TRANH CHẤP"),
        Body("1. Hợp đồng chấm dứt khi tất cả sản phẩm đã được xử lý và hai bên đã thanh toán xong, hoặc khi hai bên thỏa thuận chấm dứt bằng văn bản."),
        Body("2. Bên vi phạm nghĩa vụ mà gây thiệt hại thì phải bồi thường thiệt hại thực tế cho bên kia."),
        Body("3. Tranh chấp trước hết được giải quyết bằng thương lượng. Nếu thương lượng không thành, mỗi bên có quyền yêu cầu Tòa án có thẩm quyền giải quyết."),

        Article("ĐIỀU 10. ĐIỀU KHOẢN CHUNG"),
        Body("1. Hợp đồng có hiệu lực từ ngày ký. Mọi sửa đổi, bổ sung phải được lập thành văn bản và có chữ ký của hai bên."),
        Body("2. Hai bên đã đọc, hiểu và đồng ý với toàn bộ nội dung hợp đồng."),
        Body("3. Hợp đồng được lập thành 02 bản có giá trị như nhau, mỗi bên giữ 01 bản.")
    ];

    private static ContractNode Header() => Node("table", Node("tableRow",
        Node("tableCell",
            Centered(Sized(Field("store.name", "bold").With("upper", true), 12)).With("rule", "short").With("spacing", 0),
            Centered(Inline("Số: [contractNumber]"))),
        Node("tableCell",
            Centered(Sized(Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", "bold"), 12)).With("spacing", 0),
            Centered(Sized(Text("Độc lập - Tự do - Hạnh phúc", "bold"), 13)).With("rule", "text").With("spacing", 0),
            Centered(Inline("[store.place], [signDateLong]", "italic")))))
        .With("border", false).With("widths", HeaderWidths);

    // ---------- Các phần của tài liệu ----------

    [GeneratedRegex(@"(\[[A-Za-z.]+\])", RegexOptions.CultureInvariant)]
    private static partial Regex FieldPattern();

    private static ContractNode Node(string type, params ContractNode[] content) => new() { Type = type, Content = [.. content] };

    private static ContractNode Text(string text, params string[] marks) => new() { Type = "text", Text = text, Marks = Marks(marks) };

    private static ContractNode Field(string key, params string[] marks) => new ContractNode { Type = "field", Marks = Marks(marks) }.With("key", key);

    private static List<ContractMark>? Marks(string[] marks) => marks.Length == 0 ? null : [.. marks.Select(mark => new ContractMark { Type = mark })];

    private static ContractNode Sized(ContractNode node, int size) => node with
    {
        Marks = [.. node.Marks ?? [], new ContractMark { Type = "textStyle", Attrs = new() { ["fontSize"] = System.Text.Json.JsonSerializer.SerializeToElement($"{size}pt") } }]
    };

    private static ContractNode[] Inline(string text, params string[] marks) =>
        [.. FieldPattern().Split(text).Where(part => part.Length > 0).Select(part => part[0] == '[' ? Field(part[1..^1], marks) : Text(part, marks))];

    private static ContractNode Centered(params ContractNode[] content) => Node("paragraph", content).With("textAlign", "center");

    private static ContractNode Body(string text, params string[] marks) => Node("paragraph", Inline(text, marks)).With("indent", true);

    private static ContractNode Article(string text) => Node("heading", Text(text)).With("level", 2);

    private static ContractNode Party(string text) => Node("paragraph", Inline(text, "bold")).With("spacing", 2);

    /// <summary>Dòng thông tin của một bên; không in khi trường trống.</summary>
    private static ContractNode Line(string text) => LastLine(text).With("spacing", 2);

    /// <summary>Dòng cuối của một bên giữ khoảng cách đoạn thông thường.</summary>
    private static ContractNode LastLine(string text) => Node("paragraph", Inline(text)).With("hideEmpty", true);
}
