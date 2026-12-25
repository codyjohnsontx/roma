using System.Globalization;
using System.Text.Json;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;
using Roma.Core.Sync;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Roma.Server;

/// <summary>
/// <c>POST /sync/push</c> and <c>GET /sync/pull</c>. Both need an access token, and the account comes only from it.
/// A refused request changes nothing and gets a <see cref="SyncError"/>.
/// </summary>
public static class Sync
{
    public static void AddSync(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<SyncStore>();
        services.AddOpenIddict().AddValidation(options =>
        {
            // The keys and the issuer are this server's own.
            options.UseLocalServer();
            // Addresses end up in logs and browser history, so a token counts only in the Authorization header.
            options.UseAspNetCore().DisableAccessTokenExtractionFromQueryString().DisableAccessTokenExtractionFromBodyForm();
            // Looks the token up, so one from a sign-in that has ended stops working at once.
            options.EnableTokenEntryValidation();
        });
        services.AddAuthorization();
    }

    public static void MapSync(this IEndpointRouteBuilder app)
    {
        var sync = app.MapGroup("/sync").RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser());
        sync.MapPost("/push", (HttpContext http, SyncStore store, CancellationToken cancel) => Answer(async () =>
        {
            await store.Push(Account(http), await ReadPush(http.Request, cancel), cancel);
            return Results.NoContent();
        }));
        sync.MapGet("/pull", (HttpContext http, SyncStore store, string? since, CancellationToken cancel) => Answer(async () =>
            long.TryParse(since, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                ? Results.Json(await store.Pull(Account(http), version, cancel), SyncJson.Options)
                : throw new SyncException(new(SyncErrors.Malformed, "since must be a whole number, 0 for everything."))));
    }

    private static Guid Account(HttpContext http) => Guid.Parse(http.User.GetClaim(Claims.Subject)!);

    private static async Task<IResult> Answer(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (SyncException refused)
        {
            return Results.Json(refused.Error, SyncJson.Options, statusCode: refused.Error.Error switch
            {
                SyncErrors.NotAllowed => StatusCodes.Status403Forbidden,
                SyncErrors.TooLarge => StatusCodes.Status413PayloadTooLarge,
                SyncErrors.ClockAhead or SyncErrors.OtherDevice or SyncErrors.TimerRunning or SyncErrors.UnknownVersion =>
                    StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest,
            });
        }
    }

    private static async Task<PushRequest> ReadPush(HttpRequest request, CancellationToken cancel)
    {
        // One byte more than allowed, to tell a full body from one that is too large.
        var body = new byte[PushRequest.MaxBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, cancel);
        if (length > PushRequest.MaxBytes)
        {
            throw new SyncException(new(SyncErrors.TooLarge, $"A push can have at most {PushRequest.MaxBytes} bytes."));
        }

        try
        {
            var push = JsonSerializer.Deserialize<PushRequest>(body.AsSpan(0, length), SyncJson.Options);
            // The serializer checks everything but nulls inside a list or a map.
            return push is not null && push.Rows.All(r => r is not null && r.Fields.Values.All(f => f is not null))
                ? push
                : throw new JsonException();
        }
        catch (JsonException error)
        {
            throw new SyncException(new(SyncErrors.Malformed, $"The body is not a push that this server knows. Look at {error.Path ?? "$"}."), error);
        }
    }
}
