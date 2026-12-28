using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MealPlanner.Domain.Auth;

/// <summary>
/// Has Postgres write down what changes, because it is the only one that sees everything: also what is changed or deleted without
/// being loaded first, and what goes along with something else that is deleted. It does so only on a connection that says who is
/// behind the change (<see cref="AuditInterceptor"/>), so nothing is kept of what people do in their own account.
/// </summary>
public static class AuditTriggers
{
    /// <summary>The setting of a connection that has the <see cref="AuditEntry"/>.</summary>
    public const string Setting = "palm_and_pine.audit";

    /// <summary>The log's own tables.</summary>
    public static readonly string[] Tables = ["AuditEntries", "AuditChanges"];

    /// <summary>What opens something, or is too large to repeat. The log says that it changed, and never what it was or is.</summary>
    public static readonly string[] NeverShown =
    [
        "PasswordHash", "TokenHash", "LinkTokenHash", "KeyHash", "KitchenToken", "Token", "PhotoUrl", "Address", "PublicKey",
        "PrivateKey", "Secret", "Value", "ProviderKey", "PhotoBase64", "Jpeg",
    ];
    public const string Hidden = "•••";

    /// <summary>On every start, after the migrations. A table that is new since the last one gets its trigger too.</summary>
    public static Task EnsureAsync(DatabaseFacade database, CancellationToken ct = default) => database.ExecuteSqlRawAsync(Sql, ct);

    private static readonly string Sql = $$"""
        CREATE OR REPLACE FUNCTION audit_change() RETURNS trigger LANGUAGE plpgsql AS $body$
        DECLARE
            entry jsonb := current_setting('{{Setting}}')::jsonb;
            hidden text[] := ARRAY[{{Quoted(NeverShown)}}];
            noise text[] := ARRAY['Id', 'TenantId', 'CreatedAt', 'UpdatedAt', 'ConcurrencyStamp', 'SecurityStamp', 'NormalizedEmail', 'NormalizedUserName'];
            old_row jsonb; new_row jsonb; this_row jsonb; was jsonb; is_now jsonb;
        BEGIN
            IF TG_OP <> 'INSERT' THEN old_row := to_jsonb(OLD); END IF;
            IF TG_OP <> 'DELETE' THEN new_row := to_jsonb(NEW); END IF;
            this_row := coalesce(new_row, old_row);

            SELECT jsonb_object_agg(key, CASE WHEN key = ANY (hidden) THEN '"{{Hidden}}"' ELSE value END) INTO was
                FROM jsonb_each(old_row)
                WHERE value <> 'null' AND key <> ALL (noise) AND (new_row IS NULL OR value IS DISTINCT FROM new_row -> key);
            SELECT jsonb_object_agg(key, CASE WHEN key = ANY (hidden) THEN '"{{Hidden}}"' ELSE value END) INTO is_now
                FROM jsonb_each(new_row)
                WHERE value <> 'null' AND key <> ALL (noise) AND (old_row IS NULL OR value IS DISTINCT FROM old_row -> key);
            IF TG_OP = 'UPDATE' AND was IS NULL AND is_now IS NULL THEN RETURN NULL; END IF;

            -- A request that only reads isn't written down beforehand. If it changes something after all, it is now.
            INSERT INTO "AuditEntries" SELECT * FROM jsonb_populate_record(NULL::"AuditEntries", entry) ON CONFLICT ("Id") DO NOTHING;
            INSERT INTO "AuditChanges" ("Id", "EntryId", "Table", "RowId", "Name", "Before", "After") VALUES (
                uuidv7(), (entry ->> 'Id')::uuid, TG_TABLE_NAME, coalesce(this_row ->> 'Id', this_row ->> 'UserId', ''),
                coalesce(this_row ->> 'Name', this_row ->> 'ItemName', this_row ->> 'Text', this_row ->> 'UserName',
                    (SELECT "Email" FROM "AspNetUsers" WHERE "Id" = this_row ->> 'UserId'), this_row ->> 'Date', this_row ->> 'WeekStart'),
                CASE WHEN TG_OP <> 'INSERT' THEN coalesce(was, '{}') END, CASE WHEN TG_OP <> 'DELETE' THEN coalesce(is_now, '{}') END);
            RETURN NULL;
        END $body$;

        CREATE OR REPLACE FUNCTION audit_only_grows() RETURNS trigger LANGUAGE plpgsql AS $body$
        BEGIN
            RAISE EXCEPTION 'The log can only be added to.';
        END $body$;

        DO $body$
        DECLARE
            found record;
        BEGIN
            FOR found IN SELECT c.oid, c.relname, c.relname = ANY (ARRAY[{{Quoted(Tables)}}]) AS is_log FROM pg_class c
                WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace AND NOT starts_with(c.relname, '__EFMigrations')
                AND NOT EXISTS (SELECT FROM pg_trigger t WHERE t.tgrelid = c.oid AND t.tgname IN ('audit_change', 'audit_only_grows'))
            LOOP
                IF found.is_log THEN
                    EXECUTE format('CREATE TRIGGER audit_only_grows BEFORE UPDATE OR DELETE OR TRUNCATE ON %I FOR EACH STATEMENT EXECUTE FUNCTION audit_only_grows()', found.relname);
                ELSE
                    EXECUTE format('CREATE TRIGGER audit_change AFTER INSERT OR UPDATE OR DELETE ON %I FOR EACH ROW WHEN (current_setting(''{{Setting}}'', true) <> '''') EXECUTE FUNCTION audit_change()', found.relname);
                END IF;
            END LOOP;
        END $body$;
        """.Replace("{", "{{").Replace("}", "}}");   // ExecuteSqlRaw takes a brace for the start of a value

    private static string Quoted(string[] words) => string.Join(", ", words.Select(w => $"'{w}'"));
}

/// <summary>
/// Tells Postgres who is behind the changes on a connection. Npgsql takes every setting back before somebody else gets the same
/// connection.
/// </summary>
public sealed class AuditInterceptor(AuditContext audit) : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        if (audit.Entry is null) return;
        using var command = Command(connection, audit.Entry);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken ct = default)
    {
        if (audit.Entry is null) return;
        await using var command = Command(connection, audit.Entry);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static DbCommand Command(DbConnection connection, AuditEntry entry)
    {
        var command = connection.CreateCommand();
        command.CommandText = $"SELECT set_config('{AuditTriggers.Setting}', @entry, false)";
        var value = command.CreateParameter();
        (value.ParameterName, value.Value) = ("entry", JsonSerializer.Serialize(entry));
        command.Parameters.Add(value);
        return command;
    }
}
