using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Roma.Server;

/// <summary>
/// Sign-in for the desktop app: OpenIddict's authorization code flow with PKCE, where Google says who the person is.
/// The app opens the browser at <c>/connect/authorize</c>, the person picks a Google account, and the browser goes back
/// to the app's loopback address with a code, which the app exchanges at <c>/connect/token</c>.
/// </summary>
public static class SignIn
{
    // Holds Google's answer for the one redirect from Google's callback back to /connect/authorize.
    private const string GoogleAnswer = "GoogleAnswer";
    private const string EmailVerified = "email_verified";
    private const string ForRequest = "for";

    public static void AddSignIn(this IServiceCollection services)
    {
        services.AddScoped<Accounts>();

        // Protects only the cookies and state of a sign-in in progress, so losing the keys at a restart
        // costs one more click on "Sign in". The keys behind issued tokens come from Settings.
        services.AddDataProtection().UseEphemeralDataProtectionProvider();

        services.AddAuthentication()
            .AddCookie(GoogleAnswer, options =>
            {
                options.Cookie.Name = "roma-google-answer";
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                options.SlidingExpiration = false;
            })
            .AddGoogle(options =>
            {
                options.SignInScheme = GoogleAnswer;
                options.Scope.Remove("profile");
                options.ClaimActions.MapJsonKey(EmailVerified, EmailVerified);
                options.Events.OnRemoteFailure = async context =>
                {
                    context.HandleResponse();
                    await Page("Sign-in did not finish. Go back to Roma and try again.", StatusCodes.Status400BadRequest)
                        .ExecuteAsync(context.HttpContext);
                };
            });
        services.AddOptions<GoogleOptions>(GoogleDefaults.AuthenticationScheme).Configure<IConfiguration>((options, configuration) =>
        {
            options.ClientId = Settings.Get(configuration, Settings.GoogleClientId);
            options.ClientSecret = Settings.Get(configuration, Settings.GoogleClientSecret);
        });

        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<ServerDbContext>())
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris("connect/authorize")
                    .SetTokenEndpointUris("connect/token")
                    .SetRevocationEndpointUris("connect/revoke");
                options.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();
                options.RegisterScopes(Scopes.Email);
                options.RequireProofKeyForCodeExchange();
                options.Configure(server => server.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));
                // A refresh token works once. Using it again revokes every token from that sign-in.
                options.SetRefreshTokenReuseLeeway(null);
                options.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough();
            });
        services.AddOptions<OpenIddictServerOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            options.SigningCredentials.Add(new(Settings.ReadSigningKey(configuration), SecurityAlgorithms.RsaSha256));
            options.EncryptionCredentials.Add(new(
                Settings.ReadEncryptionKey(configuration), SecurityAlgorithms.Aes256KW, SecurityAlgorithms.Aes256CbcHmacSha512));
        });
    }

    public static void MapSignIn(this IEndpointRouteBuilder app)
    {
        // OpenIddict checks each request first, so these run only for the known client, its redirect address and a valid PKCE.
        app.MapGet("/connect/authorize", Authorize);
        app.MapPost("/connect/token", Token);
    }

    private static async Task<IResult> Authorize(HttpContext http, Accounts accounts, CancellationToken cancel)
    {
        var here = http.Request.GetEncodedPathAndQuery();
        var google = await http.AuthenticateAsync(GoogleAnswer);
        // An answer counts once and only for the request that asked, so every sign-in shows Google's account picker.
        if (!google.Succeeded || google.Properties.Items[ForRequest] != here)
        {
            return Results.Challenge(
                new GoogleChallengeProperties { RedirectUri = here, Items = { [ForRequest] = here }, Prompt = "select_account" },
                [GoogleDefaults.AuthenticationScheme]);
        }

        await http.SignOutAsync(GoogleAnswer);

        var email = google.Principal.FindFirstValue(ClaimTypes.Email);
        if (email is null || !bool.TryParse(google.Principal.FindFirstValue(EmailVerified), out var verified) || !verified)
        {
            return Page("Google has not verified this account's email address. Verify it with Google, then sign in again.", StatusCodes.Status403Forbidden);
        }

        var user = await accounts.SignIn(google.Principal.FindFirstValue(ClaimTypes.NameIdentifier)!, email, cancel);
        return user is null
            ? Page("Roma is not open for sign-up yet", StatusCodes.Status403Forbidden)
            : Tokens(user, http.GetOpenIddictServerRequest()!.GetScopes());
    }

    /// <summary>Runs for a code and for a refresh token, once OpenIddict has accepted it.</summary>
    private static async Task<IResult> Token(HttpContext http, Accounts accounts, CancellationToken cancel)
    {
        var ticket = await http.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var user = await accounts.Find(Guid.Parse(ticket.Principal!.GetClaim(Claims.Subject)!), cancel);
        if (user is null || !await accounts.IsAllowed(user.Email, cancel))
        {
            return Results.Forbid(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "This account cannot use Roma.",
                }),
                [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
        }

        return Tokens(user, ticket.Principal!.GetScopes());
    }

    private static IResult Tokens(User user, IEnumerable<string> scopes)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role)
            .SetClaim(Claims.Subject, user.Id.ToString())
            .SetClaim(Claims.Email, user.Email)
            .SetScopes(scopes);
        // The app shows the email, so it goes in the identity token. OpenIddict puts the subject in every token.
        identity.SetDestinations(claim =>
            claim.Type == Claims.Email && identity.HasScope(Scopes.Email) ? [Destinations.IdentityToken] : []);
        return Results.SignIn(new ClaimsPrincipal(identity), null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static IResult Page(string message, int status) => Results.Content(
        $"""
        <!doctype html>
        <html lang="en">
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width">
        <title>Roma</title>
        <p>{message}</p>
        </html>
        """,
        "text/html; charset=utf-8",
        statusCode: status);
}
