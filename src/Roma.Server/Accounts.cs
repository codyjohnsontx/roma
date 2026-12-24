using Microsoft.EntityFrameworkCore;

namespace Roma.Server;

/// <summary>A person with an account, made on their first allowed sign-in.</summary>
public sealed class User
{
    public Guid Id { get; init; }

    /// <summary>Google's fixed id for the person. Their email can change.</summary>
    public required string GoogleSubject { get; init; }

    /// <summary>The email Google gave at the last sign-in.</summary>
    public required string Email { get; init; }

    public DateTime CreatedAtUtc { get; init; }

    /// <summary>The highest <c>ServerVersion</c> given to one of this person's rows. <see cref="SyncStore"/> explains it.</summary>
    public long LastServerVersion { get; set; }
}

/// <summary>An email that may sign in while <see cref="Settings.SignUpMode"/> is AllowList.</summary>
public sealed class AllowedUser
{
    public required string Email { get; init; }

    public DateTime AddedAtUtc { get; init; }
}

/// <summary>Who may use the server.</summary>
public sealed class Accounts(ServerDbContext database, IConfiguration configuration)
{
    /// <summary>Checks the setting and the list each time, so a change to either applies to the next request.</summary>
    public async Task<bool> IsAllowed(string email, CancellationToken cancel) =>
        Settings.IsOpen(configuration)
        || await database.Set<AllowedUser>().AnyAsync(a => a.Email.ToLower() == email.ToLower(), cancel);

    public Task<User?> Find(Guid id, CancellationToken cancel) =>
        database.Set<User>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancel);

    /// <summary>The account for a Google sign-in, made if it is new. Null, with nothing stored, if the email is not allowed.</summary>
    public async Task<User?> SignIn(string googleSubject, string email, CancellationToken cancel)
    {
        if (!await IsAllowed(email, cancel))
        {
            return null;
        }

        // One statement, so two first sign-ins at the same moment still make one account.
        var users = await database.Set<User>().FromSql(
            $"""
            INSERT INTO "User" ("Id", "GoogleSubject", "Email") VALUES ({Guid.CreateVersion7()}, {googleSubject}, {email})
            ON CONFLICT ("GoogleSubject") DO UPDATE SET "Email" = excluded."Email"
            RETURNING *
            """).AsNoTracking().ToListAsync(cancel);
        return users.Single();
    }

    /// <summary>Puts the owner on the list. Runs whenever the database is migrated.</summary>
    public static void AddOwner(DbContext database, IConfiguration configuration)
    {
        var email = Settings.Get(configuration, Settings.OwnerEmail);
        database.Database.ExecuteSql($"""INSERT INTO "AllowedUser" ("Email") VALUES ({email}) ON CONFLICT DO NOTHING""");
    }
}
