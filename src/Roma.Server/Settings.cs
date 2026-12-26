using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Roma.Server;

/// <summary>
/// The server's settings, read from the environment. In a variable name <c>:</c> is written <c>__</c>.
/// Messages name a setting and never show its value.
/// </summary>
public static class Settings
{
    public const string Database = "ConnectionStrings:Roma";
    public const string GoogleClientId = "Google:ClientId";
    public const string GoogleClientSecret = "Google:ClientSecret";
    public const string OwnerEmail = "OwnerEmail";
    public const string SigningKey = "SigningKey";
    public const string EncryptionKey = "EncryptionKey";

    /// <summary>AllowList (the default) or Open.</summary>
    public const string SignUpMode = "SignUpMode";

    /// <summary>The host name people reach the server at over HTTPS, when something in front of it handles HTTPS.</summary>
    public const string PublicHost = "PublicHost";

    /// <summary>True to create or update the tables before the server answers. Off by default.</summary>
    public const string MigrateOnStart = "MigrateOnStart";

    private static readonly string[] Required = [Database, GoogleClientId, GoogleClientSecret, OwnerEmail, SigningKey, EncryptionKey];

    /// <summary>Throws a message that names every missing setting, or the first one that cannot be used.</summary>
    public static void Check(IConfiguration configuration)
    {
        var missing = Required.Where(name => string.IsNullOrWhiteSpace(configuration[name])).ToList();
        if (missing.Count > 0)
        {
            throw Missing(missing);
        }

        CheckDatabase(configuration);
        ReadSigningKey(configuration);
        ReadEncryptionKey(configuration);
        if (configuration[PublicHost] is { Length: > 0 } host && Uri.CheckHostName(host) == UriHostNameType.Unknown)
        {
            throw new InvalidOperationException($"{PublicHost} must be only a host name, without https:// or a path.");
        }

        if (configuration[MigrateOnStart] is { Length: > 0 } migrate && !bool.TryParse(migrate, out _))
        {
            throw new InvalidOperationException($"{MigrateOnStart} must be true or false.");
        }

        if (!IsOpen(configuration) && configuration[SignUpMode] is { Length: > 0 } mode && !Is(mode, "AllowList"))
        {
            throw new InvalidOperationException($"{SignUpMode} must be AllowList or Open.");
        }
    }

    public static string Get(IConfiguration configuration, string name) =>
        configuration[name] is { } value && !string.IsNullOrWhiteSpace(value) ? value : throw Missing([name]);

    /// <summary>Anything but Open means the allow list.</summary>
    public static bool IsOpen(IConfiguration configuration) => Is(configuration[SignUpMode], "Open");

    public static RsaSecurityKey ReadSigningKey(IConfiguration configuration)
    {
        var rsa = RSA.Create();
        try
        {
            // OpenSSL versions differ in which private key layout they write, and the PEM label says which one it is.
            rsa.ImportFromPem(Encoding.ASCII.GetString(Convert.FromBase64String(Get(configuration, SigningKey))));
            // Fails if the file held only a public key.
            rsa.ExportParameters(includePrivateParameters: true);
        }
        catch (Exception error) when (error is FormatException or ArgumentException or CryptographicException)
        {
            throw new InvalidOperationException($"{SigningKey} must be an RSA private key in PEM form, written in base64.");
        }

        return rsa.KeySize >= 2048
            ? new RsaSecurityKey(rsa)
            : throw new InvalidOperationException($"{SigningKey} must be an RSA key of at least 2048 bits.");
    }

    public static SymmetricSecurityKey ReadEncryptionKey(IConfiguration configuration)
    {
        var key = new byte[32];
        return Convert.TryFromBase64String(Get(configuration, EncryptionKey), key, out var length) && length == key.Length
            ? new SymmetricSecurityKey(key)
            : throw new InvalidOperationException($"{EncryptionKey} must be 32 random bytes, written in base64.");
    }

    private static void CheckDatabase(IConfiguration configuration)
    {
        try
        {
            if (!string.IsNullOrEmpty(new NpgsqlConnectionStringBuilder(Get(configuration, Database)).Host))
            {
                return;
            }
        }
        catch (Exception error) when (error is ArgumentException or FormatException)
        {
            // Npgsql's own message can repeat the string, which holds the password.
        }

        throw new InvalidOperationException($"{Variable(Database)} must be a connection string in the .NET form: Host=...;Database=...;Username=...;Password=...");
    }

    private static string Variable(string name) => name.Replace(":", "__");

    private static bool Is(string? value, string expected) => string.Equals(value, expected, StringComparison.OrdinalIgnoreCase);

    private static InvalidOperationException Missing(IEnumerable<string> names) =>
        new($"Roma.Server needs these environment variables: {string.Join(", ", names.Select(Variable))}. README.md describes them.");
}
