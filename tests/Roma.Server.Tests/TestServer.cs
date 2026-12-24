using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Roma.Server.Tests;

/// <summary>The real server with every setting filled in with a throwaway value.</summary>
internal static class TestServer
{
    public const string Owner = "owner@example.com";
    public const string NoDatabase = "Host=127.0.0.1;Port=1;Database=nothing-listens-here";

    // The same for every server in a test run, as the real ones are the same after a restart.
    public static readonly string SigningKey = NewSigningKey(2048);
    private static readonly string EncryptionKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string NewSigningKey(int bits, Func<RSA, string>? toPem = null)
    {
        using var rsa = RSA.Create(bits);
        return Convert.ToBase64String(Encoding.ASCII.GetBytes((toPem ?? (key => key.ExportPkcs8PrivateKeyPem()))(rsa)));
    }

    public static WebApplicationFactory<Program> Create(string connectionString, params (string Name, string? Value)[] changes) =>
        Create(connectionString, new FakeGoogle(), changes);

    public static WebApplicationFactory<Program> Create(string connectionString, FakeGoogle google, params (string Name, string? Value)[] changes) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting(Settings.Database, connectionString);
            host.UseSetting(Settings.GoogleClientId, FakeGoogle.ClientId);
            host.UseSetting(Settings.GoogleClientSecret, FakeGoogle.ClientSecret);
            host.UseSetting(Settings.OwnerEmail, Owner);
            host.UseSetting(Settings.SigningKey, SigningKey);
            host.UseSetting(Settings.EncryptionKey, EncryptionKey);
            foreach (var (name, value) in changes)
            {
                host.UseSetting(name, value);
            }

            host.ConfigureTestServices(services =>
                services.Configure<GoogleOptions>(GoogleDefaults.AuthenticationScheme, options => options.BackchannelHttpHandler = google));
        });
}

/// <summary>
/// Google's side of a sign-in. The server's own Google handler runs unchanged and its requests end here,
/// so no test reaches the network. Only this test project can put it in place.
/// </summary>
public sealed class FakeGoogle : HttpMessageHandler
{
    public const string ClientId = "test-client-id";
    public const string ClientSecret = "test-client-secret";
    public const string Code = "google-code";

    private const string Token = "google-token";

    /// <summary>What Google says about the person who signs in next.</summary>
    public object Person { get; set; } = Someone(TestServer.Owner);

    public static object Someone(string email, string subject = "1001", bool verified = true) =>
        new { sub = subject, email, email_verified = verified };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var uri = request.RequestUri!.ToString();
        if (uri == GoogleDefaults.TokenEndpoint)
        {
            var form = await request.Content!.ReadAsStringAsync(cancel);
            return form.Contains($"code={Code}") && form.Contains($"client_secret={ClientSecret}") && form.Contains("code_verifier=")
                ? Reply(new { access_token = Token, token_type = "Bearer", expires_in = 3600 })
                : throw new InvalidOperationException("The server sent Google an unexpected token request.");
        }

        return uri == GoogleDefaults.UserInformationEndpoint && request.Headers.Authorization?.Parameter == Token
            ? Reply(Person)
            : throw new InvalidOperationException($"The server sent Google an unexpected request: {uri}");
    }

    private static HttpResponseMessage Reply(object body) => new() { Content = JsonContent.Create(body) };
}
