using System.Net;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using OCS.Api.Configuration;

namespace OCS.Api.Context.Seeds;

internal sealed record ProductPhotoSet(string Cover, string Detail1, string Detail2);

internal sealed class FullShopPhotos(IAmazonS3 client, IOptions<R2Options> options, IWebHostEnvironment environment)
{
    // BC is the immutable album identifier, independent of individual stock barcodes.
    // Variant 0 = Cover, Variant 1 = Detail 1 (close-up upper/tag), Variant 2 = Detail 2 (close-up fabric/detail).
    private static readonly (int Number, int Variant, string Code, string Sha256, long Bytes)[] Album =
    [
        (1, 0, "BC-0001", "657e84bf966716ba18584a5469dc9c0f0e85cc8eb02912f6d767a381e7e2e2d0", 352504),
        (1, 1, "BC-0001-d1", "620e717e29abdbe5c0cb2617c6993273513b3ba9605755962f62edbfc452d763", 208246),
        (1, 2, "BC-0001-d2", "77bf4ba3cde38cd8cace8af7d8ec7bc85b89d35623736329fec8f6ccea56d829", 228860),
        (2, 0, "BC-0002", "44955c6b25f3452b9a15c9c5ffdee0c256edc9f7a7c321ac9bea53e5f7d28221", 509158),
        (2, 1, "BC-0002-d1", "3e929e7872749883f8526ce6ac0b2b5d91d0e9de8a8f047e6f247cca15a99917", 313150),
        (2, 2, "BC-0002-d2", "c0df757b4d531d6f9443a372046bb37f066ba2d9bcc86850e8ecc57ebce04a24", 275217),
        (3, 0, "BC-0003", "dfd26d03b4c442700d59679ce5704095024f8aa1fcb7b08fc8780be8ff64d3f0", 285423),
        (3, 1, "BC-0003-d1", "5b25f190e984fe70b5d47386714ce763d597010ec200bab213f92aac6377696a", 178813),
        (3, 2, "BC-0003-d2", "93cee08e8dcb5f897245c4c3e64d2b29c52f45d3b0627cf3e0dc7eac2601a806", 172074),
        (4, 0, "BC-0004", "d960b22617ae235056bf478c52dfff94b18bb3d93776d65e746fea92a94a5b88", 270039),
        (4, 1, "BC-0004-d1", "d05e69a0ac6c01d1fff100dc84d0f79cdd80e6b05c3ed968c7837654d3212fff", 167429),
        (4, 2, "BC-0004-d2", "222c89f974ceef106073afded79d6a87a70cb14176534c43da93326ae0ea7db6", 163132),
        (5, 0, "BC-0005", "6b5ddbcc4291392310b7acdb73136fa3507c826db0b5a21b46a9a83258887fe1", 168044),
        (5, 1, "BC-0005-d1", "99372091fbe9c480fa1394f3446457753cdc7837ca36e81e721d14b1cb89677d", 117930),
        (5, 2, "BC-0005-d2", "2c579a1252eb7eba78a619a4afa70f4e2303c13d32d139835ac46875d85bd805", 96220),
        (6, 0, "BC-0006", "160321adc3965331036995e6fc0af036cabb2d554303e055fa35cf04b54cab95", 183137),
        (6, 1, "BC-0006-d1", "e0b5e95c8b13e98739b4a25489552e561f7adee46f9a16dd4e62cf572d9a83c0", 136659),
        (6, 2, "BC-0006-d2", "4f3516ff3bf151b957f0719f1f49607fe509b996bd47878f0cb7443a2d758bb0", 123309),
        (7, 0, "BC-0007", "ab2f6df5309e1a86c614c32cdcc478d171fb4a94cd4f0dbfb474a96907418286", 148650),
        (7, 1, "BC-0007-d1", "f70d61c589ad5e04f9fbb898d7b8512663164a3f821678cdf9595b7872649dfe", 95561),
        (7, 2, "BC-0007-d2", "c696d9f2f09a4b4b73ca31efa52d50663369093631d4a229176f4092ac3d3729", 77588),
        (8, 0, "BC-0008", "ecdc382340b233eb48f9d95c1a235954a73ebc9d1b1034a4c2f558e443053473", 317797),
        (8, 1, "BC-0008-d1", "04e841d2cfa383594e059ad845c2121e2f39c9f81b08258242ddf75426afec89", 228215),
        (8, 2, "BC-0008-d2", "e9b66b76b08edbae97654413125abdc31176b6da1d2e8ef9c81f134c8e33f8a5", 215544),
        (9, 0, "BC-0009", "001444e1ac034066f6af331a0ae8174f95163f647e5e09e3452f4ab3ea41b188", 325059),
        (9, 1, "BC-0009-d1", "0344d5eb4adbdab1a30d9504986bf7f50ec68b617cb08c3ae046eece7c43b5db", 190931),
        (9, 2, "BC-0009-d2", "1353bd649626505c46264252a4d50a2f9fad0cf6579fd50902497fc214d3efab", 199631),
        (10, 0, "BC-0010", "5b7ade007d231be479b7c4c8a243c9a8523efd71623a780fb448de58d1a4f9fe", 225936),
        (10, 1, "BC-0010-d1", "6ca0a04f0cff88cc54d1f854e296355a95b23299d72b1727ed4a2f97ce93da99", 159107),
        (10, 2, "BC-0010-d2", "22de9b66841dc122d2d1b7c1f145713b361b3e06789045d1b52fbd0f27590792", 149549),
        (11, 0, "BC-0011", "32bedd6146902172fcb0406af09db17c76dacdcf770496ee868c4ee16c565137", 485052),
        (11, 1, "BC-0011-d1", "8b148027e9fe1ded65778d485d1d1b113d8b169e421d3eb7a238875450aea2df", 179810),
        (11, 2, "BC-0011-d2", "09bbf1b4e0fc1a860beb857e1c8c4d52f0b57e25e77ddd55a0638f54d8823451", 181958),
        (12, 0, "BC-0012", "82d2582064eb8a2d23582554b4e8c735f51f5b1f47d7611b53a28da1ed8a9f1f", 198644),
        (12, 1, "BC-0012-d1", "30d2cecd95292c40306f53c5af761843cb7962fcc3d334601f180022c3f0e381", 129687),
        (12, 2, "BC-0012-d2", "4a9ccc5899b96b7f2b0511ce2d0175c9d4479e54ab12cab1db16b156cc4237ca", 115655),
        (13, 0, "BC-0013", "91c846790cb022fabba8e81a48723a17bfabf016c6d4e6b2ed5db26feb6258dc", 362833),
        (13, 1, "BC-0013-d1", "bce92092c129fc177b364139fc9ae353fce7553be5017abb6bf6a1df98644b4c", 164781),
        (13, 2, "BC-0013-d2", "c5fd87efc01cd71e0e8f56584d6f552ddac961b30976ec57c68cdde4fbf998aa", 163507),
        (14, 0, "BC-0014", "f11b388c4d453a529207d7aafc84c18697b84c1b7d079c556007e51282de5c66", 201561),
        (14, 1, "BC-0014-d1", "9af7444143fa6ee78b5c24a452811782e39c29445eb1e851f15d426cc25100ea", 154318),
        (14, 2, "BC-0014-d2", "c3c200559654c7f00be956e7980625673f63795016f1f79c89624f181da7ee56", 166676),
        (15, 0, "BC-0015", "fcba562e1503f6b14430825c983f7d0482fa9c7b41f44495b14e9d873343d259", 523722),
        (15, 1, "BC-0015-d1", "1606cf4d238e11391fcdb9309837e498ed0cbcbd4f59d833c8891f6ac19f71c5", 338144),
        (15, 2, "BC-0015-d2", "e1539563c961a069310191ee08242bf82bc7d2547eedadf16137a80371bf22f7", 283669),
        (16, 0, "BC-0016", "90277e25897fd5a9d5e2537555fd096c3b26b4e2c87b129d0a30c9b0ca3c3a48", 243153),
        (16, 1, "BC-0016-d1", "f7a09f1826783c4ba22e9e7ffcd92e44586261588a35588128fcaff9cde7be30", 181702),
        (16, 2, "BC-0016-d2", "02e2bafe136bda7d8d5ae61c4f115b984526719a65c3ab331efb239cf15827c8", 173609),
        (17, 0, "BC-0017", "a589295d20507df8eba0eaee9ff8efd9fc3c3cbef28b7651177811b0573b1b39", 93439),
        (17, 1, "BC-0017-d1", "8b95b3f80f9b9319f32e2876ce9b7d72b480121e3915db47349fb76572c2e81d", 88827),
        (17, 2, "BC-0017-d2", "6ee04253fdfeef859f993544f245ac111c626057111fc9c0506f861f13bffcd4", 88755),
        (18, 0, "BC-0018", "5df77f9db906a5fada89d2e385511ecd3a84eccae26ed5f127e412533839f0c3", 286864),
        (18, 1, "BC-0018-d1", "2122b7f243cef48227bb51715c93d5ce75cf598a5c01c787e01a8ec43c20d5b4", 190931),
        (18, 2, "BC-0018-d2", "2a7b7ee29a5e9466c19d68340a2dc50f5224aac4de1018105d84b032a291ed13", 157666),
        (19, 0, "BC-0019", "31d9b6cecae66ae29d004b0cd0ae2932449f56bdb72185ca003ce008c1cb8e10", 400118),
        (19, 1, "BC-0019-d1", "eff1e1addb8cfa9fb739f3fb8c23ad71af152f057f568464b662d6a2d450ae68", 260045),
        (19, 2, "BC-0019-d2", "5950f36b7da2413a864b0614774fa26a65d6d783de29fa5f7a9edb3abe5f76ae", 246480),
        (20, 0, "BC-0020", "311bb0fd20c41b86fcc671a8c0603e3243daf3293d211b81c0e75eecce2b7557", 150605),
        (20, 1, "BC-0020-d1", "224bb6d13b0f13c056c8cc79cc17fa1a1ed5ff5bf05b4434b686817584913692", 167323),
        (20, 2, "BC-0020-d2", "3d517da0f4740ca53c7835697a4a35ccfcd56ab1ba3272380c8b5425d6e861d1", 158215),
        (21, 0, "BC-0021", "a729dd1fc4a8f5add25aee1dff071908bbeb477d192cadefbd648f8a7e72dab8", 60406),
        (21, 1, "BC-0021-d1", "2830e6e7f00d497980bfd91ac685f88480858b79269ab73bf106752cc49467f8", 128745),
        (21, 2, "BC-0021-d2", "fa56f815cf7347473c465131ccdf2bfed6163e9e905bc0a3f49b1ca55e4d9b6d", 121114),
        (22, 0, "BC-0022", "a071b43964f51301f0330a19e69706369e7f9ca900e6c1af221f981be30ea1b7", 435541),
        (22, 1, "BC-0022-d1", "80df655bcab1aed3603e1f7bf721d94bef5fc397f80302a6d3d1ebafbae4f4ac", 329323),
        (22, 2, "BC-0022-d2", "33899f331b61f6db86a6242ddb4ef249d7dfd4dd35a0b5c99cef17eeddd87114", 321303),
        (23, 0, "BC-0023", "9ebfea635c21da858de5ec119297ab30ed246c441e0e94dad5d5ff21446765d5", 319686),
        (23, 1, "BC-0023-d1", "1f7cf6318d624799f84f35852c76079c51d50a8affc3ca6c3d95f59d44cc4abf", 229244),
        (23, 2, "BC-0023-d2", "ddd0df27bc0f5a5df6346fa1d0cc2903a67820688bd9b13d36bfe11c02651572", 199299),
        (24, 0, "BC-0024", "8bf5df01acbf5c63b9cbafd3fd8684f37fce7638e56ff6739b0721f120e341ba", 299248),
        (24, 1, "BC-0024-d1", "b79ec9483ce126af010433352ca2e8cf0c657f7bf8700fc1c64a03d2cadeb0b3", 216548),
        (24, 2, "BC-0024-d2", "ba039bb04c55944c74afa99e00749d4ca844d2914a60572f230a3e5c58d6d912", 214670),
        (25, 0, "BC-0025", "6c7bd14e164512c752cef614684ab33b695d0c1f8e344833338e681cc95b998f", 455481),
        (25, 1, "BC-0025-d1", "823368cef2c7ed721b123e3747ad4e8bfa9290e91409e8796a01fc6bd6157cde", 302011),
        (25, 2, "BC-0025-d2", "b6d265a7c986f3aa59f600feef3317696e7f682c47dc87a7e1f24742b5dc4a3a", 289538),
        (26, 0, "BC-0026", "a730b7a21e285bef9b6c43f21b2f1de5198268aac5cd92c32e864eda1a50c818", 497934),
        (26, 1, "BC-0026-d1", "97159153ba1600844f62c7cdb647f63bf9c485e06357744a5be42b2286348611", 303797),
        (26, 2, "BC-0026-d2", "54c7ea220592ad10557c42c8da6bedcbd70cf9c4d89f3f56575ae475f24f587b", 299449),
        (27, 0, "BC-0027", "1b08856ef04df50f118b5fe31b686fe308b252cc9dcde8e590ffbba307c1bf67", 89978),
        (27, 1, "BC-0027-d1", "763dd4cbaa5dbdeea9d3c939dcda64055e0c355fe94e00547977f16cab506eb2", 124452),
        (27, 2, "BC-0027-d2", "42cd8664d79c5da0820dab4395340859ad2e0f115a72280f545250b3bb434627", 137469),
        (28, 0, "BC-0028", "820b09179aea7fea429e71abe3a49df2b9979e0fc133cb285114a404ce895169", 175314),
        (28, 1, "BC-0028-d1", "e836fffb103e200daeb0969478addd5a60045078cb30e39ea02b90c4b8cfaafe", 134576),
        (28, 2, "BC-0028-d2", "ee0bf49d0f10a8e6259cef672821d0d628b15e680f9e02521e4c3efd096cb53f", 127294),
        (29, 0, "BC-0029", "a41d38c8e59314aecb9c4a134c96fe62108f20a4acac2cee0e0103ba80af86e7", 125071),
        (29, 1, "BC-0029-d1", "c22538fc4bf2aa5bf3bcc51fb59a1012087f1a703df0168265ad18792c6f1fbf", 102846),
        (29, 2, "BC-0029-d2", "691e38ab346d6251e209809acd5297b197eb343c91edf78c4238b7b91cd89642", 95096),
        (30, 0, "BC-0030", "cea34aada68dca0358e62e2a4ec537955e855964f4b2e8409a7b0fd207097273", 215263),
        (30, 1, "BC-0030-d1", "515c91cb5508d8ab601c32f04fa4cd6cbdebd7273b04b7071bb560d2a36d3b62", 124393),
        (30, 2, "BC-0030-d2", "18d98e9d4423033ed9a03ee20390e9ad56795418a1553287b7725d37af7979e9", 169725),
        (31, 0, "BC-0031", "2859beba5bde45f7cf1bcd8c8d3eb191618a0a39f0d57477dfd8d274c4102112", 214503),
        (31, 1, "BC-0031-d1", "4adb7f6f4679211f5fda6d7f91bd0992dfd4fbee9e8f11cc6c7ddbb1e4fdbd16", 128471),
        (31, 2, "BC-0031-d2", "4be88f2e495f81c5da6f2ca76c51ab0276518d321ffe58ec8ed0c5e28efb7ea2", 120924),
        (32, 0, "BC-0032", "03b31158471058a9eb56c458830c6289ce68c44c838ab1d37be595a4d937f1e6", 604152),
        (32, 1, "BC-0032-d1", "8de7790d8a8836056ad280288e8b0ef874fc98beebb30a83954c0c52ad608769", 259504),
        (32, 2, "BC-0032-d2", "700815c8e8d4cdc6cce92326c32cbbb21bc29e0dcf13b6ee9d092e6699e61df2", 254447),
    ];

    public async Task<Dictionary<int, ProductPhotoSet>> PrepareAsync(CancellationToken ct)
    {
        var bucket = options.Value.BucketName;
        var byVariant = new Dictionary<(int Number, int Variant), string>();
        var missing = new List<(string Key, byte[] Bytes)>();
        foreach (var (number, variant, code, hash, length) in Album)
        {
            var key = $"products/seed/{code}-{hash}.jpg";
            byVariant[(number, variant)] = $"/api/storage/{key}";
            try
            {
                await VerifyAsync(bucket, key, length, ct);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                var path = Path.Combine(environment.ContentRootPath, "SeedAssets", "Images", code + ".jpg");
                if (!File.Exists(path) || new FileInfo(path).Length != length)
                    throw new InvalidDataException($"R2 thiếu {code}. Cần đúng ảnh V2 tại {path}.");
                var bytes = await File.ReadAllBytesAsync(path, ct);
                if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != hash)
                    throw new InvalidDataException($"Ảnh {code} khác bản V2 đã duyệt.");
                missing.Add((key, bytes));
            }
        }

        // No PUT until all missing originals have passed verification.
        foreach (var (key, bytes) in missing)
        {
            using var stream = new MemoryStream(bytes, writable: false);
            try
            {
                await client.PutObjectAsync(new PutObjectRequest
                {
                    BucketName = bucket,
                    Key = key,
                    InputStream = stream,
                    IfNoneMatch = "*",
                    ContentType = "image/jpeg",
                    UseChunkEncoding = false,
                    DisablePayloadSigning = true,
                    DisableDefaultChecksumValidation = true
                }, ct);
            }
            catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                // Another process created the same key first.
            }
            await VerifyAsync(bucket, key, bytes.LongLength, ct);
        }

        var photos = new Dictionary<int, ProductPhotoSet>();
        for (var n = 1; n <= 32; n++)
        {
            photos[n] = new ProductPhotoSet(byVariant[(n, 0)], byVariant[(n, 1)], byVariant[(n, 2)]);
        }

        Console.WriteLine($"Album V2: {Album.Length} ảnh R2 (32 bìa + 64 cận cảnh), {missing.Count} ảnh cần tải lên.");
        return photos;
    }

    private async Task VerifyAsync(string bucket, string key, long length, CancellationToken ct)
    {
        var metadata = await client.GetObjectMetadataAsync(bucket, key, ct);
        if (metadata.ContentLength != length)
            throw new InvalidDataException($"Sai kích thước ảnh R2 {key}. Dừng để tránh ghi đè.");
    }
}
