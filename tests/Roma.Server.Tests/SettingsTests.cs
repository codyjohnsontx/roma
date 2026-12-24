using System.Net;
using Xunit;

namespace Roma.Server.Tests;

public class SettingsTests
{
    private static string StartError(params (string Name, string? Value)[] changes)
    {
        using var server = TestServer.Create(TestServer.NoDatabase, changes);
        return Assert.Throws<InvalidOperationException>(() => server.CreateClient()).Message;
    }

    [Theory]
    [InlineData(Settings.Database, "ConnectionStrings__Roma")]
    [InlineData(Settings.GoogleClientId, "Google__ClientId")]
    [InlineData(Settings.GoogleClientSecret, "Google__ClientSecret")]
    [InlineData(Settings.OwnerEmail, "OwnerEmail")]
    [InlineData(Settings.SigningKey, "SigningKey")]
    [InlineData(Settings.EncryptionKey, "EncryptionKey")]
    public void A_missing_setting_stops_the_start_and_is_named(string setting, string variable) =>
        Assert.Equal(
            $"Roma.Server needs these environment variables: {variable}. README.md describes them.",
            StartError((setting, "")));

    [Fact]
    public void Every_missing_setting_is_named_at_once() =>
        Assert.Contains("Google__ClientId, Google__ClientSecret.", StartError((Settings.GoogleClientId, null), (Settings.GoogleClientSecret, " ")));

    [Theory]
    [InlineData(Settings.SigningKey, "not a key")]
    [InlineData(Settings.SigningKey, "bm90IGEga2V5")]
    [InlineData(Settings.EncryptionKey, "not a key")]
    [InlineData(Settings.EncryptionKey, "bm90IGEga2V5")]
    [InlineData(Settings.SignUpMode, "Opne")]
    [InlineData(Settings.PublicHost, "https://roma.example")]
    [InlineData(Settings.PublicHost, "roma.example/path")]
    [InlineData(Settings.MigrateOnStart, "yes")]
    public void A_setting_that_cannot_be_used_is_named_without_its_value(string setting, string value)
    {
        var error = StartError((setting, value));

        Assert.StartsWith(setting, error);
        Assert.DoesNotContain(value, error);
    }

    [Theory]
    [InlineData("postgresql://roma:hidden@db.example/roma?sslmode=require")]
    [InlineData("Host=db.example;Port=hidden")]
    [InlineData("Username=roma;Password=hidden")]
    [InlineData("hidden")]
    public void A_connection_string_in_another_form_is_refused_without_showing_it(string value)
    {
        var error = StartError((Settings.Database, value));

        Assert.StartsWith("ConnectionStrings__Roma must be a connection string in the .NET form", error);
        Assert.DoesNotContain("hidden", error);
    }

    [Fact]
    public void A_short_signing_key_is_refused() =>
        Assert.Contains("at least 2048 bits", StartError((Settings.SigningKey, TestServer.NewSigningKey(1024))));

    [Fact]
    public void A_public_key_cannot_sign() =>
        Assert.Contains("RSA private key", StartError((Settings.SigningKey, TestServer.NewSigningKey(2048, key => key.ExportSubjectPublicKeyInfoPem()))));

    [Fact]
    public async Task Either_layout_of_a_private_key_works()
    {
        await using var server = TestServer.Create(
            TestServer.NoDatabase, (Settings.SigningKey, TestServer.NewSigningKey(2048, key => key.ExportRSAPrivateKeyPem())));

        Assert.NotNull(server.CreateClient());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("AllowList")]
    [InlineData("Open")]
    public async Task The_server_starts_in_either_sign_up_mode(string? mode)
    {
        await using var server = TestServer.Create(TestServer.NoDatabase, (Settings.SignUpMode, mode));

        var reply = await server.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
    }
}
