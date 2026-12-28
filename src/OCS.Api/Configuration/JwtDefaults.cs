namespace OCS.Api.Configuration;

internal static class JwtDefaults
{
    public const string DefaultIssuer = "OCS";
    public const string DefaultAudience = "OCS";
    public const string PlaceholderKey = "ocs-super-secret-key-that-is-at-least-32-bytes-long";

    public static string ResolveIssuer(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Jwt:Issuer"]) ? DefaultIssuer : configuration["Jwt:Issuer"]!;

    public static string ResolveAudience(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Jwt:Audience"]) ? DefaultAudience : configuration["Jwt:Audience"]!;

    public static string ResolveKey(IConfiguration configuration) =>
        string.IsNullOrWhiteSpace(configuration["Jwt:Key"]) ? PlaceholderKey : configuration["Jwt:Key"]!;
}
