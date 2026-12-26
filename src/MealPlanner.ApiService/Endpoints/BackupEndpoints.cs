using System.Security.Claims;
using MealPlanner.ApiService.Backups;
using MealPlanner.Domain.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>Backups of the whole database, for the master admin only: they hold every household and every account.</summary>
public static class BackupEndpoints
{
    private const long LargestUpload = 1L << 30;   // 1 GB; a photo of a recipe takes about 0.3 MB, and years of plans take less than one photo each

    /// <param name="Missing">The Aspire parameters without a value. All four of them: Backblaze isn't set up.</param>
    /// <param name="Problem">Why Backblaze has no new backup, or why its list can't be read.</param>
    public sealed record BackblazeState(bool IsSetUp, string[] Missing, string Bucket, string? Problem, BackupRow[] Backups);

    /// <param name="FromHere">Made by this copy of the app, and not by another one that uses the same bucket.</param>
    public sealed record BackupRow(string Name, DateTimeOffset MadeAt, long Bytes, bool FromHere);

    /// <summary>What somebody sees before they choose to restore it.</summary>
    public sealed record BackupSummary(DateTimeOffset MadeAt, string[] Households, long Recipes, long Weeks);

    public static IEndpointRouteBuilder MapBackups(this IEndpointRouteBuilder app)
    {
        var backups = app.MapGroup("/api/backups").RequireAuthorization().AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var users = http.RequestServices.GetRequiredService<UserManager<AppUser>>();
            var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (id is null || await users.FindByIdAsync(id) is not { IsAdmin: true }) return Results.Forbid();
            try { return await next(context); }
            catch (UnusableBackupException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest); }
            catch (BackblazeException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway); }
        });

        // ---- On this device ----

        backups.MapGet("/download", async (BackupService all, CancellationToken ct) =>
        {
            var (file, contents) = await all.MakeAsync(ct);
            return Results.File(file, "application/zip", FileName(contents.MadeAt));
        });

        backups.MapPost("/file/check", async (HttpRequest request, CancellationToken ct) =>
        {
            await using var file = await ReceiveAsync(request, ct);
            return Results.Ok(Summary(await DatabaseBackup.ReadContentsAsync(file, ct)));
        }).WithMetadata(new RequestSizeLimitAttribute(LargestUpload));

        backups.MapPost("/file/restore", async (HttpRequest request, BackupService all, bool? saveFirst, CancellationToken ct) =>
        {
            await using var file = await ReceiveAsync(request, ct);
            return Results.Ok(Summary(await all.RestoreAsync(file, saveFirst ?? true, ct)));
        }).WithMetadata(new RequestSizeLimitAttribute(LargestUpload));

        // ---- In Backblaze ----

        backups.MapGet("", async (BackupService all, BackblazeStore store, CancellationToken ct) =>
        {
            if (!store.IsSetUp) return Results.Ok(new BackblazeState(false, store.Missing, store.Bucket, null, []));
            try
            {
                var here = await all.DatabaseIdAsync(ct);
                var found = (await store.ListAsync(ct)).Select(b => new BackupRow(b.Name, b.MadeAt, b.Bytes, b.Database == here));
                return Results.Ok(new BackblazeState(true, [], store.Bucket, all.LastProblem, [.. found]));
            }
            catch (BackblazeException ex) { return Results.Ok(new BackblazeState(true, [], store.Bucket, ex.Message, [])); }
        });

        backups.MapPost("", async (BackupService all, BackblazeStore store, CancellationToken ct) =>
        {
            if (!store.IsSetUp) return Results.Problem("Backblaze is not set up.", statusCode: StatusCodes.Status409Conflict);
            var made = await all.SendAsync(ct);
            return Results.Ok(new BackupRow(made.Name, made.MadeAt, made.Bytes, true));
        });

        backups.MapGet("/{name}", (BackblazeStore store, string name, CancellationToken ct) =>
            WithStoredAsync(store, name, async file => Results.Ok(Summary(await DatabaseBackup.ReadContentsAsync(file, ct))), ct));

        backups.MapGet("/{name}/download", async (BackblazeStore store, string name, CancellationToken ct) =>
            await FetchAsync(store, name, ct) is { } file
                ? Results.File(file, "application/zip", FileName(BackblazeStore.Read(name, 0)!.MadeAt)) : Results.NotFound());

        backups.MapPost("/{name}/restore", (BackupService all, BackblazeStore store, string name, bool? saveFirst, CancellationToken ct) =>
            WithStoredAsync(store, name, async file => Results.Ok(Summary(await all.RestoreAsync(file, saveFirst ?? true, ct))), ct));

        return app;
    }

    private static BackupSummary Summary(BackupContents contents) => new(contents.MadeAt, contents.Households, contents.Recipes, contents.Weeks);

    private static string FileName(DateTimeOffset madeAt) => $"palm-and-pine-{madeAt.UtcDateTime:yyyy-MM-dd-HHmm}.zip";

    private static async Task<FileStream> ReceiveAsync(HttpRequest request, CancellationToken ct)
    {
        var file = BackupService.TemporaryFile();
        try { await request.Body.CopyToAsync(file, ct); file.Position = 0; return file; }
        catch { await file.DisposeAsync(); throw; }
    }

    private static async Task<FileStream?> FetchAsync(BackblazeStore store, string name, CancellationToken ct)
    {
        if (!store.IsSetUp) return null;
        var file = BackupService.TemporaryFile();
        try
        {
            if (await store.LoadAsync(name, file, ct)) { file.Position = 0; return file; }
            await file.DisposeAsync();
            return null;
        }
        catch { await file.DisposeAsync(); throw; }
    }

    private static async Task<IResult> WithStoredAsync(BackblazeStore store, string name, Func<FileStream, Task<IResult>> use, CancellationToken ct)
    {
        await using var file = await FetchAsync(store, name, ct);
        return file is null ? Results.NotFound() : await use(file);
    }
}
