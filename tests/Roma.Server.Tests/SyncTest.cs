using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roma.Core.Days;
using Roma.Core.Sync;
using Roma.Core.Timers;
using Xunit;

namespace Roma.Server.Tests;

/// <summary>Devices that sync over HTTP with tokens from a real sign-in, against Postgres.</summary>
public abstract class SyncTest : PostgresDatabase
{
    protected static readonly DateOnly Today = new(2026, 12, 24);
    protected static readonly DateTime Start = DateTime.UtcNow.AddHours(-1);

    /// <summary>What the app will do: keep a copy of every row, and merge pulled rows into it with the shared rule.</summary>
    protected sealed class Device(HttpClient http, string token)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public Dictionary<Guid, SyncRow> Rows { get; } = [];
        public long Since { get; set; }

        /// <summary>Changes fields of a row in the local copy only, and returns just that change.</summary>
        public SyncRow Change(string table, Guid id, DateTime at, params (string Name, object? Value)[] fields)
        {
            var change = new SyncRow(SyncTable.All[table], id, fields.ToDictionary(f => f.Name, f => new FieldChange(f.Value, at, Id)));
            Rows[id] = SyncMerge.Merge(Rows.GetValueOrDefault(id), change);
            return change;
        }

        public SyncRow NewItem(string title, DateTime? at = null, Guid? id = null) => Change(
            "OneOffItem", id ?? Guid.NewGuid(), at ?? Start,
            ("SectionId", Guid.NewGuid()), ("Title", title), ("SortOrder", 0), ("Day", Today));

        public SyncRow NewSection(string name) => Change("Section", Guid.NewGuid(), Start, ("Name", name), ("SortOrder", 0));

        public SyncRow NewTimer(
            TimerRunState state = TimerRunState.Running, DateTime? endsAt = null, TimerSetup? setup = null, int phase = 0) => Change(
            "TimerRun", Guid.NewGuid(), Start,
            ("ItemId", Guid.NewGuid()), ("ItemKind", ItemKind.OneOff), ("Setup", setup ?? TimerSetup.Countdown(30)), ("StartedAtUtc", Start),
            ("PhaseIndex", phase), ("PhaseEndsAtUtc", endsAt ?? DateTime.UtcNow.AddMinutes(20)), ("PausedTotalSeconds", 0), ("State", state));

        public SyncRow NewEntry(int seconds = 60, Guid? itemId = null, Guid? id = null) => Change(
            "TimeEntry", id ?? Guid.NewGuid(), Start,
            ("ItemId", itemId ?? Guid.NewGuid()), ("ItemKind", ItemKind.OneOff), ("Day", Today), ("StartedAtUtc", Start),
            ("EndedAtUtc", Start.AddSeconds(seconds)), ("Seconds", seconds), ("Finished", true));

        public async Task<HttpResponseMessage> Send(HttpMethod method, string path, string? body = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Content = body is null ? null : new StringContent(body, Encoding.UTF8, "application/json");
            return await http.SendAsync(request, Cancel);
        }

        public string Body(params SyncRow[] rows) =>
            JsonSerializer.Serialize(new PushRequest(Id, [.. rows.Select(r => RowMessage.From(r))]), SyncJson.Options);

        public Task<HttpResponseMessage> TryPush(params SyncRow[] rows) => Send(HttpMethod.Post, "/sync/push", Body(rows));

        public async Task Push(params SyncRow[] rows)
        {
            var reply = await TryPush(rows);
            Assert.True(reply.StatusCode == HttpStatusCode.NoContent, $"{reply.StatusCode}: {await reply.Content.ReadAsStringAsync(Cancel)}");
        }

        /// <summary>Pushes the whole copy, without the timers and time entries of other devices.</summary>
        public Task PushAll() => Push([.. Rows.Values.Where(r => !r.Table.OneWriter || r.DeviceId == Id)]);

        /// <summary>Pulls every page, and returns the rows that came.</summary>
        public async Task<List<RowMessage>> Pull()
        {
            List<RowMessage> all = [];
            PullReply page;
            do
            {
                var reply = await Send(HttpMethod.Get, $"/sync/pull?since={Since}");
                var body = await reply.Content.ReadAsStringAsync(Cancel);
                Assert.True(reply.StatusCode == HttpStatusCode.OK, body);
                page = JsonSerializer.Deserialize<PullReply>(body, SyncJson.Options)!;
                Assert.InRange(page.Rows.Count, 0, PullReply.MaxRows);
                Assert.InRange(body.Length, 0, 6 * SyncStore.MaxPageText);
                all.AddRange(page.Rows);
                foreach (var row in page.Rows.Select(r => r.ToSyncRow()))
                {
                    Rows[row.Id] = SyncMerge.Merge(Rows.GetValueOrDefault(row.Id), row);
                }

                Since = page.ServerVersion;
            }
            while (page.HasMore);
            return all;
        }

        public T Row<T>(Guid id) => (T)Rows[id].ToRow();
    }

    /// <summary>Signs in through the browser flow and gives a device of that person.</summary>
    protected async Task<Device> SignIn(string email = TestServer.Owner, string subject = "1001")
    {
        await Sql($"""INSERT INTO "AllowedUser" ("Email") VALUES ({email}) ON CONFLICT DO NOTHING""");
        Google.Person = FakeGoogle.Someone(email, subject);
        var browser = SignInTests.Browser(Server);
        var tokens = await SignInTests.Exchange(browser, await SignInTests.Code(browser));
        return new Device(browser, SignInTests.Text(tokens, "access_token"));
    }

    protected Task Sql(FormattableString sql) => Use(context => context.Database.ExecuteSqlAsync(sql, Cancel));

    protected static async Task<SyncError> IsRefused(HttpStatusCode status, string error, HttpResponseMessage reply)
    {
        var body = await reply.Content.ReadAsStringAsync(Cancel);
        Assert.True(status == reply.StatusCode, $"{reply.StatusCode}: {body}");
        var answer = JsonSerializer.Deserialize<SyncError>(body, SyncJson.Options)!;
        Assert.Equal(error, answer.Error);
        return answer;
    }

    protected static void SameRows(Device a, Device b)
    {
        Assert.Equal(a.Rows.Keys.Order(), b.Rows.Keys.Order());
        Assert.All(a.Rows, row => Assert.Equal(
            row.Value.Fields.OrderBy(f => f.Key, StringComparer.Ordinal), b.Rows[row.Key].Fields.OrderBy(f => f.Key, StringComparer.Ordinal)));
    }
}
