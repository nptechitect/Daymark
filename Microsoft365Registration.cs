using System.Reflection;

namespace Daymark;

internal static class Microsoft365Registration
{
    // Publisher configuration is embedded at build time, never entered by users.
    public static string? ClientId => NormalizeClientId(typeof(Microsoft365Registration).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "Microsoft365ClientId")?.Value);

    public static string? NormalizeClientId(string? value) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id.ToString() : null;

    public const string Authority = "https://login.microsoftonline.com/organizations";
    public const string RedirectUri = "http://localhost";
}
