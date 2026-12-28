using OCS.Api.Consts;

namespace OCS.Api.Context.Seeds;

internal static class FullShopCatalog
{
    internal static readonly (int Number, string Name)[] Groups =
    [
        (1, "Áo khoác"),
        (2, "Đầm & Váy"),
        (3, "Quần & Jeans"),
        (4, "Phụ kiện"),
        (6, "Áo"),
        (7, "Giày")
    ];

    internal static readonly (int Number, string Name, BrandTier Tier, decimal Rate)[] Labels =
    [
        (1, "Zara", BrandTier.Commercial, 25m),
        (2, "Uniqlo", BrandTier.Commercial, 25m),
        (6, "Converse", BrandTier.Commercial, 25m),
        (7, "Old Navy", BrandTier.Commercial, 25m),
        (8, "Nike", BrandTier.Commercial, 25m),
        (9, "Target", BrandTier.Commercial, 25m),
        (10, "Playboy", BrandTier.Commercial, 25m),
        (11, "DISSH", BrandTier.Commercial, 25m),
        (12, "Tiger Mist", BrandTier.Commercial, 25m),
        (13, "Trixxi", BrandTier.Commercial, 25m),
        (14, "Jaded London", BrandTier.Commercial, 25m),
        (15, "KK Wear", BrandTier.Commercial, 25m),
        (16, "Dockers", BrandTier.Commercial, 25m),
        (17, "SHEIN", BrandTier.Commercial, 25m),
        (18, "Forever 21", BrandTier.Commercial, 25m),
        (19, "H&M", BrandTier.Commercial, 25m),
        (20, "Routine", BrandTier.LocalBrand, 30m),
        (21, "Levents", BrandTier.LocalBrand, 30m),
        (22, "Coach", BrandTier.Luxury, 20m),
        (23, "Burberry", BrandTier.Luxury, 20m),
        (99, "Khác", BrandTier.NoBrand, 35m),
    ];

    internal sealed record Item(int Number, string Name, int Category, string Brand, string Size,
        decimal Price, int Condition, string Note, string Color, string Material, decimal? Cost = null)
    {
        public string Barcode => $"V2-{Number:D4}";
        public bool StoreOwned => Number is >= 22 and <= 25;
        public int Contract => Number <= 8 || Number is 28 or 29 or 32 ? 1 : 2;
    }

    internal static readonly Item[] Catalog =
    [
        new(1, "Blazer nâu chocolate dáng rộng", 1, "Old Navy", "M", 520_000m, 95, "Blazer nâu sẫm, ve chữ K và hai túi trước. Ảnh gợi ý phối cùng áo trắng và jeans, giá chỉ tính áo blazer.", "Nâu chocolate", "Polyester"),
        new(2, "Áo phao lửng xanh than", 1, "Nike", "L", 580_000m, 90, "Áo phao xanh than chần ngang, có mũ và khóa kéo trước. Thân lửng, tay áo phồng nhẹ.", "Xanh than", "Polyester"),
        new(3, "Bomber denim bo gấu", 1, "Khác", "XL", 260_000m, 92, "Áo khoác denim xanh cổ tròn, khóa kéo giữa thân và hai túi nắp. Gấu bo tạo độ phồng ở eo.", "Xanh denim", "Denim"),
        new(4, "Sơ mi sọc xanh phom rộng", 6, "Target", "M", 195_000m, 98, "Sơ mi trắng sọc xanh dọc, cổ bẻ và tay dài. Thân rộng, có thể mặc khoác ngoài áo thun.", "Sọc xanh trắng", "Cotton"),
        new(5, "Đầm hai dây đen viền ren", 2, "Playboy", "S", 285_000m, 95, "Đầm đen hai dây mảnh, viền ren ở ngực và nơ nhỏ giữa thân. Chân váy xòe nhẹ.", "Đen", "Ren (Lace)"),
        new(6, "Đầm mini linen tay phồng", 2, "DISSH", "M", 230_000m, 90, "Đầm linen trắng dáng ngắn, tay dài phồng và cổ rộng. Phần thân nhún ôm eo, chân váy xòe.", "Trắng", "Vải đũi (Linen)"),
        new(7, "Chân váy xếp ly cài khóa đôi", 2, "Tiger Mist", "S", 145_000m, 90, "Chân váy ngắn màu be, xếp ly bản rộng. Hai đai khóa kim loại lệch một bên cạp.", "Be", "Polyester"),
        new(8, "Đầm mini hoa nhí xanh rêu", 2, "Trixxi", "M", 165_000m, 95, "Đầm xanh rêu in hoa nhỏ, cổ vuông và tay phồng ngắn. Thân trên nhún, đường eo cao.", "Xanh rêu", "Polyester"),
        new(9, "Quần tây đen ống suông rộng", 3, "Jaded London", "31", 240_000m, 95, "Quần tây đen có ly trước và đỉa thắt lưng. Ống rộng từ đùi xuống gấu.", "Đen", "Polyester"),
        new(10, "Jeans xanh đậm ống rộng", 3, "KK Wear", "30", 255_000m, 92, "Jeans xanh chàm đậm, phom baggy với đường chỉ nổi và ống rộng. Có túi trước và đỉa thắt lưng.", "Xanh chàm", "Denim"),
        new(11, "Kaki xếp ly dáng rộng", 3, "Dockers", "32", 185_000m, 90, "Quần kaki be xếp hai ly trước, rộng ở đùi và suông xuống gấu. Hợp với sơ mi sơ vin.", "Be", "Kaki"),
        new(12, "Áo trắng buộc nơ", 6, "Khác", "S", 215_000m, 100, "Áo trắng dáng ngắn, cổ nhún và tay phồng. Hai vạt buộc nơ phía trước, có thể chỉnh độ ôm.", "Trắng", "Cotton"),
        new(13, "Khăn vuông nâu phối xanh", 4, "Khác", "FreeSize", 85_000m, 95, "Khăn vuông nền nâu, họa tiết paisley xanh với viền nhiều lớp. Có thể buộc cổ hoặc quấn quai túi.", "Nâu phối xanh", "Lụa (Silk)"),
        new(14, "Thắt lưng da khóa bạc", 4, "Khác", "L", 120_000m, 90, "Thắt lưng da nâu kiểu cao bồi. Mặt khóa và đai giữ màu bạc có hoa văn nổi.", "Nâu", "Da thật (Leather)"),
        new(15, "Tote vải in chữ", 4, "Khác", "FreeSize", 65_000m, 85, "Túi vải màu kem, hai quai dài. Mặt trước in chữ Le Café và hình minh họa dụng cụ pha cà phê.", "Kem", "Cotton"),
        new(16, "Túi đeo vai nâu", 4, "Khác", "FreeSize", 245_000m, 90, "Túi đeo vai dáng hobo màu nâu chocolate. Thân mềm rủ, quai bản rộng nối với khoen kim loại.", "Nâu chocolate", "Da nhân tạo (PU)", 120_000m),
        new(17, "Măng tô tối màu dáng dài", 1, "Khác", "L", 650_000m, 94, "Măng tô dài màu xám đậm, ve áo rộng và hàng cúc trước. Phom suông, có túi hai bên.", "Xám đậm", "Nỉ / Dạ", 340_000m),
        new(18, "Áo len đỏ rượu", 6, "Khác", "S", 190_000m, 91, "Áo len đỏ rượu vang, cổ lọ và tay dài. Thân áo ôm nhẹ, dễ mặc bên trong blazer.", "Đỏ rượu", "Len (Wool)", 90_000m),
        new(19, "Cardigan kem dáng lửng", 1, "SHEIN", "M", 155_000m, 88, "Cardigan màu kem dáng lửng, dệt vặn thừng. Cổ tim, cúc nâu và gấu bo gân.", "Kem", "Len (Wool)", 70_000m),
        new(20, "Đầm maxi hoa hai dây", 2, "Zara", "M", 280_000m, 90, "Đầm maxi nền xanh lá in hoa nhỏ hồng trắng. Dây vai mảnh, thân trên ôm và chân váy dài.", "Xanh lá", "Polyester", 140_000m),
        new(21, "Đầm sơ mi sọc thắt eo", 2, "SHEIN", "XL", 295_000m, 92, "Đầm sơ mi sọc dọc xanh trắng, cổ bẻ và tay ngắn. Đai vải cùng màu buộc ở eo.", "Xanh trắng", "Cotton", 150_000m),
        new(22, "Chân váy mini denim", 2, "Forever 21", "S", 125_000m, 87, "Chân váy denim xanh bạc dáng chữ A, dài trên gối. Cạp có đỉa thắt lưng và cúc kim loại.", "Xanh bạc", "Denim", 55_000m),
        new(23, "Short denim trắng cạp cao", 3, "Zara", "S", 135_000m, 89, "Quần short denim trắng cạp cao, ống rộng vừa. Mặt trước có túi cong và cúc tương phản.", "Trắng", "Denim", 60_000m),
        new(24, "Jogger nỉ xám phom rộng", 3, "Uniqlo", "XL", 165_000m, 90, "Quần nỉ xám nhạt, cạp chun có dây rút. Ống rộng ở đùi và bo gọn ở cổ chân.", "Xám nhạt", "Nỉ / Dạ", 80_000m),
        new(25, "Quần cargo kẻ nâu", 3, "Khác", "29", 150_000m, 88, "Quần cargo kẻ ô tông nâu, ống rộng. Hai túi hộp có nắp ở bên đùi tạo điểm nhấn.", "Nâu kẻ ô", "Kaki", 65_000m),
        new(26, "Áo len cổ tim màu kem", 6, "Zara", "M", 145_000m, 85, "Áo len kem dệt vặn thừng, cổ tim sâu và vai trễ. Tay dài, cổ tay và gấu bo gân.", "Kem", "Len (Wool)"),
        new(27, "Túi bán nguyệt đen", 4, "Uniqlo", "FreeSize", 175_000m, 95, "Túi đen dáng bán nguyệt, thân nhỏ gọn. Khóa kéo chạy theo miệng túi và dây đeo chỉnh được độ dài.", "Đen", "Polyester", 85_000m),
        new(28, "Chân váy chấm bi", 2, "Zara", "S", 220_000m, 95, "Chân váy dài nền đen chấm bi trắng nhỏ. Thân váy suông, phần gấu hơi xòe.", "Đen chấm trắng", "Polyester"),
        new(29, "Sơ mi xanh cổ trụ", 6, "H&M", "M", 160_000m, 98, "Sơ mi xanh nhạt cổ trụ, tay dài và hàng cúc dọc thân. Có túi ngực, dễ phối cùng quần kaki.", "Xanh nhạt", "Cotton"),
        new(30, "Converse đen cổ thấp", 7, "Converse", "38", 500_000m, 88, "Giày vải đen cổ thấp, dây buộc trắng. Mũi cao su sáng màu và viền đế có sọc đen.", "Đen", "Cotton"),
        new(31, "Áo thun trắng ôm nhẹ", 6, "Uniqlo", "XL", 95_000m, 90, "Áo thun trắng trơn cổ tròn, tay ngắn. Dáng baby tee ôm nhẹ, dễ phối với jeans ống rộng.", "Trắng", "Cotton"),
        new(32, "Khăn choàng kẻ be", 4, "Khác", "FreeSize", 145_000m, 95, "Khăn choàng nền be kẻ ô đen, trắng và đỏ. Hai đầu khăn có tua rua.", "Be kẻ ô", "Len (Wool)"),
    ];
}
