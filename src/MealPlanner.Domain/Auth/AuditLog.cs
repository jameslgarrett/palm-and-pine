using System.Text.Json.Serialization;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// One thing that a master admin did, in Master Admin or while signed in as somebody else. Entries are only ever added: the
/// database refuses everything else (see <see cref="AuditTriggers"/>). Names and emails are copied in, so an entry still says who
/// it was after an account or a household has another name, or is gone.
/// </summary>
public sealed class AuditEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();   // in the order of time
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>The real person. Null: somebody without a sign-in, who had a link to choose a new password.</summary>
    public string? ActorId { get; set; }
    public string? Actor { get; set; }

    /// <summary>With a session, the account it was done as. Without one, the account it was done to. Null: it was about no account.</summary>
    public string? AccountId { get; set; }
    public string? Account { get; set; }

    /// <summary>Everything that was done in one go as somebody else has the same one.</summary>
    public Guid? SessionId { get; set; }

    /// <summary>When the session ends by itself. Only the entry that starts one has it, and that entry is the session.</summary>
    public DateTimeOffset? SessionEndsAt { get; set; }

    public Guid? HouseholdId { get; set; }
    public string? Household { get; set; }

    /// <summary>In words, or as the method and address of a request that has none.</summary>
    public required string What { get; set; }

    /// <summary>The server didn't let them.</summary>
    public bool Refused { get; set; }

    /// <summary>It came here with a backup that was made at this moment. Null: it happened here.</summary>
    public DateTimeOffset? FromBackup { get; set; }

    [JsonIgnore]
    public List<AuditChange> Changes { get; set; } = [];

    public const string Started = "Signed in as this person";
    public const string Ended = "Went back to their own account";
}

/// <summary>One row that changed because of an <see cref="AuditEntry"/>. Postgres writes these itself.</summary>
public sealed class AuditChange
{
    public Guid Id { get; set; }
    public Guid EntryId { get; set; }
    public required string Table { get; set; }
    public required string RowId { get; set; }

    /// <summary>What a person would call the row, if it has a name.</summary>
    public string? Name { get; set; }

    // Only the columns that are different, as JSON. No Before: the row is new. No After: it was deleted.
    public string? Before { get; set; }
    public string? After { get; set; }
}

/// <summary>What the work of this scope belongs to, such as a request. Without an entry nothing is written down.</summary>
public sealed class AuditContext
{
    public AuditEntry? Entry { get; set; }

    /// <summary>A master admin is signed in as somebody else.</summary>
    public bool IsAsSomebodyElse => Entry?.SessionId is not null;
}
