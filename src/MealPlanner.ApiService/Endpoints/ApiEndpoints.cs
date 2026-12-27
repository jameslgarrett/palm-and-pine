using System.Security.Claims;
using MealPlanner.ApiService.Kitchen;
using MealPlanner.ApiService.Notifications;
using MealPlanner.ApiService.Pdf;
using MealPlanner.ApiService.Planning;
using MealPlanner.ApiService.Shopping;
using MealPlanner.Domain.Auth;
using MealPlanner.Domain.Data;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Seeding;
using MealPlanner.Domain.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>REST surface for the React PWA (cook-mode, plan review, inventory intake).</summary>
public static class ApiEndpoints
{
    public sealed record SuggestionDto(string Type, string? Text, Guid? TargetEntryId, Guid? ProposedRecipeId, Guid? MemberId);
    public sealed record NeededItemDto(string Name, string? Category, string Source, string? RawCapture);
    public sealed record GenerateDto(string? WeekStart, string? Instructions);
    public sealed record RefineDto(string Feedback);
    /// <param name="IsOfDrinkingAge">21 or older. Left out, it stays as it is, and so do the notes.</param>
    public sealed record MemberDto(string Name, string? Email, string[] Likes, string[] Dislikes, string[] DietaryRestrictions,
        bool? IsOfDrinkingAge = null, string? DrinkNotes = null);
    public sealed record AwayDto(string Date);
    public sealed record CookedDto(bool Cooked);
    public sealed record PhotoDto(string? Photo);
    public sealed record ApplianceDto(string Name);
    public sealed record ProfileDto(bool LowCarb, bool IncludeLunch, bool IncludeBreakfast,
        bool StoreBrandByDefault, string[] Dislikes, string[] Appliances, string? Notes, string? SalesAdUrl, string[] PantryStaples,
        TimeOnly? DinnerTime = null);   // left out, it stays as it is
    /// <param name="IsOfDrinkingAge">21 or older, for their own card under Family Members. Left out, it stays as it is, and so do the notes.</param>
    /// <param name="Likes">What they like to eat, for the same card. Left out, it stays as it is, and so do the other two lists.</param>
    public sealed record MeUpdateDto(string? FirstName, string? LastName, string? Email, bool? IsOfDrinkingAge = null, string? DrinkNotes = null,
        string[]? Likes = null, string[]? Dislikes = null, string[]? DietaryRestrictions = null);
    public sealed record DiningOutDto(string Date, bool DiningOut);
    public sealed record SwapDto(Guid RecipeId);
    public sealed record ManualPlanDto(string WeekStart, ManualEntryDto[] Entries);
    public sealed record ManualEntryDto(string Date, string Slot, Guid RecipeId, bool IsEasyNight);

    // Platform "master admin" gate — only such users may mutate global catalogs.
    private static async Task<bool> IsAdminAsync(HttpContext ctx, UserManager<AppUser> users)
    {
        var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null) return false;
        var user = await users.FindByIdAsync(userId);
        return user?.IsAdmin ?? false;
    }

    // The household member tied to the signed-in user in the active tenant (tenant query filter applies).
    internal static async Task<HouseholdMember?> CurrentMemberAsync(HttpContext ctx, AppDbContext db)
    {
        var uid = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
        return uid is null ? null : await db.Members.FirstOrDefaultAsync(m => m.IdentityUserId == uid);
    }

    /// <summary>
    /// What Your Profile shows of the signed-in person's own card: whether they are 21, and their drink notes. It is the card
    /// in this household, the one Family Members shows. Null: no household, so no card.
    /// </summary>
    private static object? OwnDrinks(HouseholdMember? card) => card is null ? null : new { card.IsOfDrinkingAge, card.DrinkNotes };

    /// <summary>The same for what they eat: the three lists of that card, which the planner goes by on the days they are home.</summary>
    private static object? OwnFood(HouseholdMember? card) => card is null ? null : new { card.Likes, card.Dislikes, card.DietaryRestrictions };

    /// <summary>A list as somebody typed it, without the empty places. Left out, it stays as it is.</summary>
    private static List<string> Typed(string[]? words, List<string> asItIs) =>
        words is null ? asItIs : [.. words.Select(w => (w ?? "").Trim()).Where(w => w.Length > 0)];

    // Ordering opens ~a week before the cooking week — past/current/next week only (prevents far-ahead orders → food waste).
    private static bool IsOrderable(DateOnly weekStart) =>
        weekStart <= DateOnly.FromDateTime(DateTime.UtcNow).AddDays(8);

    private static DateOnly NextMonday()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var delta = ((int)DayOfWeek.Monday - (int)today.DayOfWeek + 7) % 7;
        return today.AddDays(delta == 0 ? 7 : delta);
    }

    // The weekly grocery list for a plan, as the plan is now. Everything that shows the list asks here, so it follows every
    // change of the plan, its recipes, the staples and the shortcut items, and nobody has to remember to update it.
    // Rebuild starts it over: that also forgets what was checked off as being at home. The lines don't include what somebody removed.
    internal static async Task<(Guid listId, List<ShoppingListLine> lines)?> GetOrBuildShoppingListAsync(
        AppDbContext db, Guid planId, bool rebuild)
    {
        // One at a time: a page that asks twice at once would otherwise build two lists, with the shortcut items on
        // the one nobody sees.
        await BuildingList.WaitAsync();
        try
        {
            return await GetOrBuildShoppingListCoreAsync(db, planId, rebuild) is var (id, lines) ? (id, lines.FindAll(l => l.RemovedAt is null)) : null;
        }
        finally { BuildingList.Release(); }
    }

    internal static readonly SemaphoreSlim BuildingList = new(1, 1);

    private static async Task<(Guid listId, List<ShoppingListLine> lines)?> GetOrBuildShoppingListCoreAsync(
        AppDbContext db, Guid planId, bool rebuild)
    {
        var plan = await db.MealPlans.AsNoTracking()
            .Include(p => p.Entries).ThenInclude(e => e.Recipe!).ThenInclude(r => r.Ingredients)
            .FirstOrDefaultAsync(p => p.Id == planId);
        if (plan is null) return null;

        var existing = await db.ShoppingLists
            .Include(l => l.Lines)
            .Where(l => l.MealPlanId == planId)
            .OrderByDescending(l => l.GeneratedAt)
            .FirstOrDefaultAsync();

        List<ShoppingListLine> before = [];
        if (rebuild && existing is not null)   // refresh after plan tweaks / re-consolidate
        {
            before = existing.Lines;
            db.ShoppingLists.Remove(existing);
            await db.SaveChangesAsync();
            existing = null;
        }

        // A week that is over keeps the list it was shopped with, also when somebody changes one of its recipes later. A day
        // later than that, because it is still Sunday in some places.
        if (existing is not null && plan.WeekStart.AddDays(7) < DateOnly.FromDateTime(DateTime.UtcNow))
            return (existing.Id, existing.Lines.ToList());

        var profile = await db.Profiles.AsNoTracking().FirstOrDefaultAsync();
        var storeBrand = profile?.StoreBrandByDefault ?? true;
        IEnumerable<string> pantry = profile is { PantryStaples.Count: > 0 } ? profile.PantryStaples : ShoppingListConsolidator.DefaultPantry;
        // Only seasonings/dry-goods can be "on hand" — never produce/meat/bread (e.g. bell peppers ≠ pepper).
        // By what the item is, because the household may keep it in another part of its list.
        bool IsPantry(ShoppingListLine l) => (ItemCategories.Guess(l.Name) ?? l.Category) is ItemCategory.SpicesSeasonings or ItemCategory.PantryDry or ItemCategory.Other
            && ShoppingListConsolidator.IsPantry(l.Name, pantry);
        var raw = new List<ShoppingListConsolidator.RawItem>();
        // Only buy for days that are actually being cooked (dining-out days are already entry-free), and as much as the people who
        // are home will eat. Always in the same order, because names and amounts are put together in it.
        foreach (var batch in await db.BatchesAsync(plan))
            foreach (var ing in batch.Recipe.Ingredients.Where(i => !GroceryName.IsTapWater(i.Name)).OrderBy(i => i.Order).ThenBy(i => i.Id))
                raw.Add(new(ing.Name, ing.Amount, ing.Category, batch.Times));
        foreach (var s in await db.Staples.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync())
            raw.Add(new(s.Name, s.DefaultAmount, s.Category, Store: s.PreferredStore));

        var stores = await db.StoreMapAsync();
        var lines = ShoppingListConsolidator.Consolidate(raw, stores, storeBrand);   // merge duplicates, sum quantities
        foreach (var l in lines.Where(IsPantry)) l.AlreadyHave = true;
        foreach (var text in await db.LastMinuteItems(plan.WeekStart).ToListAsync())
            ShoppingListConsolidator.AddRequested(lines, text, stores, storeBrand);
        var needed = (await db.NeededItemsForListAsync(plan.WeekStart))
            .Select(n => (Item: n, Line: ShoppingListConsolidator.AddNeeded(lines, n, stores, storeBrand))).ToList();

        if (existing is not null)
        {
            var known = new Dictionary<ShoppingListLine, ShoppingListLine>();
            foreach (var (item, line) in needed)
                if (item.ShoppingListLine is { } on && on.ShoppingListId == existing.Id) known.TryAdd(line, on);
            // What somebody checked off stays, although nothing needs it any more: it is in the cart, or was a mistake to undo.
            // What somebody removed stays too, or it would be back as soon as another change of the plan needs it again.
            var (onList, gone) = ShoppingListConsolidator.Follow(existing.Lines, lines, known,
                askedAgain: needed.Where(n => n.Item.ShoppingListLine?.ShoppingListId != existing.Id).Select(n => n.Line).ToHashSet(),
                stays: l => l.RemovedAt is not null || l.AlreadyHave && (l.GotByMemberId is not null || l.OnlyNeededItems || !IsPantry(l)));
            foreach (var line in onList.Values.Except(existing.Lines).ToList())
            {
                line.ShoppingListId = existing.Id;
                db.ShoppingListLines.Add(line);
            }
            foreach (var (item, line) in needed) db.PutOnList(item, onList[line]);
            db.ShoppingListLines.RemoveRange(gone);
            await db.SaveChangesAsync();
            return (existing.Id, existing.Lines.ToList());
        }

        ShoppingListConsolidator.KeepShopping(lines, before, askedAgain: needed.Select(n => n.Line).ToHashSet());

        var list = new ShoppingList { MealPlanId = planId, GeneratedAt = DateTimeOffset.UtcNow, Lines = lines };
        db.ShoppingLists.Add(list);
        foreach (var (item, line) in needed) db.PutOnList(item, line);
        await db.SaveChangesAsync();
        return (list.Id, lines);
    }

    /// <summary>
    /// Keeps what people say about a plan. An item to add goes with the plan's week, and straight onto the grocery list that is
    /// there, as "Add a Last-Minute Item" does: only now is it known that somebody wants it although it may be checked off.
    /// </summary>
    internal static async Task SuggestAsync(AppDbContext db, ShoppingListUpdates updates, Guid planId, IReadOnlyCollection<PlanSuggestion> suggestions)
    {
        db.PlanSuggestions.AddRange(suggestions);
        await BuildingList.WaitAsync();   // or a list that is updated right now would get the item a second time
        try
        {
            var items = suggestions.Where(s => s.Type == SuggestionType.AddItem).ToList();
            if (items.Count > 0)
            {
                var storeBrand = (await db.Profiles.AsNoTracking().FirstOrDefaultAsync())?.StoreBrandByDefault ?? true;
                var list = await db.ShoppingLists.Include(l => l.Lines).Where(l => l.MealPlanId == planId)
                    .OrderByDescending(l => l.GeneratedAt).FirstOrDefaultAsync();
                var stores = list is null ? null : await db.StoreMapAsync();
                foreach (var item in items)
                    if (list is not null && ShoppingListConsolidator.AddRequested(list.Lines, item.Text!, stores!, storeBrand) is { } line)
                        db.ShoppingListLines.Add(line);
            }
            await db.SaveChangesAsync();
        }
        finally { BuildingList.Release(); }
        updates.Changed(planId);
    }

    public static IEndpointRouteBuilder MapMealPlannerApi(this IEndpointRouteBuilder app)
    {
        // The signed-in person's own account, which works without a household. Everything else belongs to one.
        var account = app.MapGroup("/api").RequireAuthorization();
        var api = app.MapGroup("/api").RequireHousehold();

        account.MapGet("/me", async (ITenantContext tenant, HttpContext ctx, UserManager<AppUser> users, AppDbContext db) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var user = userId is null ? null : await users.FindByIdAsync(userId);
            var card = await CurrentMemberAsync(ctx, db);
            return Results.Ok(new
            {
                tenantId = tenant.TenantId,
                authenticated = ctx.User.Identity?.IsAuthenticated ?? false,
                email = user?.Email ?? ctx.User.Identity?.Name,
                photo = user?.PhotoBase64,
                isAdmin = user?.IsAdmin ?? false,
                firstName = user?.FirstName,
                lastName = user?.LastName,
                drinks = OwnDrinks(card),
                food = OwnFood(card),
            });
        });

        // Update the signed-in user's own profile: name + email, and what they eat and drink.
        account.MapPut("/me", async (HttpContext ctx, UserManager<AppUser> users, AppDbContext db, MeUpdateDto dto) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Unauthorized();
            var user = await users.FindByIdAsync(userId);
            if (user is null) return Results.NotFound();

            user.FirstName = string.IsNullOrWhiteSpace(dto.FirstName) ? null : dto.FirstName.Trim();
            user.LastName = string.IsNullOrWhiteSpace(dto.LastName) ? null : dto.LastName.Trim();
            var updateResult = await users.UpdateAsync(user);
            if (!updateResult.Succeeded) return Results.BadRequest(updateResult.Errors.Select(e => e.Description));

            // Kept in one place: their own card, where the rest of the household sees it, the week is planned from and the
            // drinks are chosen from.
            var card = await CurrentMemberAsync(ctx, db);
            if (card is not null)
            {
                card.IsOfDrinkingAge = dto.IsOfDrinkingAge ?? card.IsOfDrinkingAge;
                card.DrinkNotes = dto.DrinkNotes is { } notes ? GuestWords.Tidy(notes, GuestWords.MaxNotesLength) : card.DrinkNotes;
                (card.Likes, card.Dislikes, card.DietaryRestrictions) =
                    (Typed(dto.Likes, card.Likes), Typed(dto.Dislikes, card.Dislikes), Typed(dto.DietaryRestrictions, card.DietaryRestrictions));
                await db.SaveChangesAsync();   // nothing, when everything was left out
            }

            var newEmail = dto.Email?.Trim();
            if (!string.IsNullOrWhiteSpace(newEmail) && !string.Equals(newEmail, user.Email, StringComparison.OrdinalIgnoreCase))
            {
                var setEmail = await users.SetEmailAsync(user, newEmail);
                if (!setEmail.Succeeded) return Results.BadRequest(setEmail.Errors.Select(e => e.Description));
                await users.SetUserNameAsync(user, newEmail);   // username == email in this app
                await users.UpdateAsync(user);
            }
            return Results.Ok(new { user.FirstName, user.LastName, user.Email, drinks = OwnDrinks(card), food = OwnFood(card) });
        });

        account.MapPut("/me/photo", async (HttpContext ctx, UserManager<AppUser> users, PhotoDto dto) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Unauthorized();
            var user = await users.FindByIdAsync(userId);
            if (user is null) return Results.NotFound();
            var (photo, problem) = dto.Photo is null ? (null, null) : ProfilePhoto.Ready(dto.Photo);
            if (problem is not null) return Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest);
            user.PhotoBase64 = photo;
            await users.UpdateAsync(user);
            return Results.Ok();
        });

        // Households the signed-in user belongs to (for the tenant switcher).
        account.MapGet("/my-tenants", async (AppDbContext db, ITenantContext tenant, HttpContext ctx) =>
        {
            var userId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (userId is null) return Results.Ok(Array.Empty<object>());

            var tenantIds = await db.Members.IgnoreQueryFilters()
                .Where(m => m.IdentityUserId == userId).Select(m => m.TenantId).Distinct().ToListAsync();

            var households = await db.Households.IgnoreQueryFilters()
                .Where(h => tenantIds.Contains(h.Id))
                .OrderBy(h => h.Name)
                .Select(h => new { h.Id, h.Name, h.Subdomain, isActive = tenant.TenantId == h.Id })
                .ToListAsync();

            return Results.Ok(households);
        });

        // Household (tenant) settings: meal preferences + dietary restrictions.
        api.MapGet("/profile", async (AppDbContext db) =>
        {
            var p = await db.Profiles.AsNoTracking().FirstOrDefaultAsync();
            if (p is not null)
                return Results.Ok(new ProfileDto(p.LowCarb, p.IncludeLunch, p.IncludeBreakfast,
                    p.StoreBrandByDefault, [.. p.Dislikes], [.. p.AvailableAppliances], p.Notes, p.SalesAdUrl,
                    p.PantryStaples.Count > 0 ? [.. p.PantryStaples] : ShoppingListConsolidator.DefaultPantry, p.DinnerTime));

            var catalog = await db.ApplianceCatalog.AsNoTracking().OrderBy(a => a.SortOrder).Select(a => a.Name).ToListAsync();
            return Results.Ok(new ProfileDto(true, true, false, true, [], [.. catalog], null, null, ShoppingListConsolidator.DefaultPantry, HouseholdProfile.UsualDinnerTime));
        });

        // ---- Appliance catalog (admin-managed, global) ----
        api.MapGet("/appliances", async (AppDbContext db) =>
            await db.ApplianceCatalog.AsNoTracking().OrderBy(a => a.SortOrder).ThenBy(a => a.Name)
                .Select(a => new { a.Id, a.Name }).ToListAsync());

        api.MapPost("/appliances", async (AppDbContext db, HttpContext ctx, UserManager<AppUser> users, ApplianceDto dto) =>
        {
            if (!await IsAdminAsync(ctx, users)) return Results.Forbid();
            var name = dto.Name.Trim();
            if (string.IsNullOrEmpty(name)) return Results.BadRequest("Name required.");
            if (await db.ApplianceCatalog.AnyAsync(a => a.Name == name)) return Results.Conflict("Already exists.");
            var max = await db.ApplianceCatalog.MaxAsync(a => (int?)a.SortOrder) ?? 0;
            var a = new Appliance { Name = name, SortOrder = max + 1 };
            db.ApplianceCatalog.Add(a);
            await db.SaveChangesAsync();
            return Results.Ok(new { a.Id, a.Name });
        });

        api.MapDelete("/appliances/{id:guid}", async (AppDbContext db, HttpContext ctx, UserManager<AppUser> users, Guid id) =>
        {
            if (!await IsAdminAsync(ctx, users)) return Results.Forbid();
            var a = await db.ApplianceCatalog.FindAsync(id);
            if (a is null) return Results.NotFound();
            db.ApplianceCatalog.Remove(a);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPut("/profile", async (AppDbContext db, ITenantContext tenant, ProfileDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var p = await db.Profiles.FirstOrDefaultAsync();
            if (p is null) { p = new HouseholdProfile { TenantId = tid }; db.Profiles.Add(p); }
            p.LowCarb = dto.LowCarb;
            p.IncludeLunch = dto.IncludeLunch;
            p.IncludeBreakfast = dto.IncludeBreakfast;
            p.StoreBrandByDefault = dto.StoreBrandByDefault;
            p.Dislikes = [.. dto.Dislikes];
            p.AvailableAppliances = [.. dto.Appliances];
            p.Notes = dto.Notes;
            p.SalesAdUrl = string.IsNullOrWhiteSpace(dto.SalesAdUrl) ? null : dto.SalesAdUrl.Trim();
            p.PantryStaples = [.. dto.PantryStaples.Select(s => s.Trim()).Where(s => s.Length > 0)];
            p.DinnerTime = dto.DinnerTime ?? p.DinnerTime;
            await db.SaveChangesAsync();
            return Results.Ok(dto with { DinnerTime = p.DinnerTime });
        });

        api.MapGet("/staples", async (AppDbContext db) =>
            Results.Ok(await db.Staples.AsNoTracking().Where(s => s.IsActive)
                .OrderBy(s => s.Category).ThenBy(s => s.Name).ToListAsync()));

        // Recipe library — browse/search/filter by name and ingredients, tag, primary protein, total time (prep + cook), days it was
        // cooked, favorited-by. With useUp, what can be cooked with the food under Use Up First.
        api.MapGet("/recipes", async (AppDbContext db, IConfiguration cfg, string? query, string? tag, string? protein,
            int? maxMinutes, DateOnly? cookedFrom, DateOnly? cookedTo, Guid? favoritedBy, bool useUp = false) =>
        {
            // Leftovers are plan entries now, not library recipes — never show legacy "(Leftovers)" rows.
            var q = db.Recipes.AsNoTracking().Where(r => !EF.Functions.ILike(r.Name, "%(leftovers)%"));
            if (!string.IsNullOrWhiteSpace(tag)) q = q.Where(r => r.Tags.Contains(tag));
            if (!string.IsNullOrWhiteSpace(protein)) q = q.Where(r => r.PrimaryProtein == protein);
            if (maxMinutes is { } mm and > 0) q = q.Where(r => r.PrepMinutes + r.CookMinutes > 0 && r.PrepMinutes + r.CookMinutes <= mm);
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            var cooked = await db.CookedDaysAsync(today);
            if (cookedFrom is not null || cookedTo is not null)
            {
                var between = cooked.Where(r => r.Any(day => day >= (cookedFrom ?? day) && day <= (cookedTo ?? day))).Select(r => r.Key).ToList();
                q = q.Where(r => between.Contains(r.Id));
            }
            if (favoritedBy is { } fb) q = q.Where(r => db.RecipeFavorites.Any(f => f.RecipeId == r.Id && f.MemberId == fb));

            // What goes into a recipe is read only when somebody asks for it.
            var why = new Dictionary<Guid, (IReadOnlyList<string> With, List<string> UsesUp)>();
            if (useUp || !string.IsNullOrWhiteSpace(query))
            {
                var search = new RecipeSearch(query ?? "");
                var food = useUp ? (await db.FoodAtHomeAsync(db.CurrentTenantId, today)).Where(f => !f.IsGone(today)).Select(f => f.Item.Name).ToList() : [];
                foreach (var r in await q.Select(r => new { r.Id, r.Name, Ingredients = r.Ingredients.OrderBy(i => i.Order).Select(i => i.Name).ToList() }).ToListAsync())
                {
                    var usesUp = food.FindAll(f => r.Ingredients.Exists(i => GroceryName.IsSameThing(i, f)));
                    if (search.Find(r.Name, r.Ingredients) is { } with && (!useUp || usesUp.Count > 0)) why[r.Id] = (with, usesUp);
                }
                var found = why.Keys.ToList();
                q = q.Where(r => found.Contains(r.Id));
            }
            return Results.Ok((await q.OrderBy(r => r.Name)
                .Select(r => new
                {
                    r.Id, r.Name, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, r.PrimaryProtein, r.Tags, r.SourceUrl, r.ImageUrl, r.PhotoUrl, r.Nutrition, r.PageReadAt,
                    favoritedBy = db.RecipeFavorites.Where(f => f.RecipeId == r.Id).Select(f => f.Member!.Name).ToList(),
                })
                .ToListAsync())
                .Select(r => new
                {
                    r.Id, r.Name, r.PrepMinutes, r.CookMinutes, r.IsLowCarb, r.PrimaryProtein, r.Tags, r.SourceUrl, r.ImageUrl, r.PhotoUrl, r.favoritedBy, r.Nutrition, r.PageReadAt,
                    timesCooked = cooked[r.Id].Count(), lastCooked = cooked[r.Id].Select(day => (DateOnly?)day).FirstOrDefault(),
                    with = why.GetValueOrDefault(r.Id).With ?? [], usesUp = why.GetValueOrDefault(r.Id).UsesUp ?? [],
                })
                // What uses up the most first, and what is called like that before what only has it inside.
                .OrderByDescending(r => r.usesUp.Count).ThenBy(r => r.with.Count > 0));
        });

        // The days a recipe was cooked, the latest first.
        api.MapGet("/recipes/{id:guid}/cooked", async (AppDbContext db, IConfiguration cfg, Guid id, CancellationToken ct) =>
            await db.Recipes.AnyAsync(r => r.Id == id, ct)
                ? Results.Ok((await db.CookedDaysAsync(KitchenClock.Today(cfg[KitchenClock.Setting]), id, ct))[id]) : Results.NotFound());

        // Say that it was cooked on a day it wasn't planned for, or wasn't on one it was.
        api.MapPut("/recipes/{id:guid}/cooked/{date}", async (AppDbContext db, IConfiguration cfg, Guid id, DateOnly date, CookedDto dto, CancellationToken ct) =>
        {
            var today = KitchenClock.Today(cfg[KitchenClock.Setting]);
            if (date > today) return Results.BadRequest("That day is still to come.");
            if (!await db.Recipes.AnyAsync(r => r.Id == id, ct)) return Results.NotFound();
            var said = await db.CookedDays.FirstOrDefaultAsync(c => c.RecipeId == id && c.Date == date, ct);
            if (said is null) db.CookedDays.Add(said = new() { RecipeId = id, Date = date });
            said.WasCooked = dto.Cooked;
            await db.SaveChangesAsync(ct);
            return Results.Ok((await db.CookedDaysAsync(today, id, ct))[id]);
        });

        // Recipe ids the current user's member has favorited (to render filled hearts).
        api.MapGet("/recipes/favorites", async (AppDbContext db, HttpContext ctx) =>
        {
            var member = await CurrentMemberAsync(ctx, db);
            if (member is null) return Results.Ok(Array.Empty<Guid>());
            return Results.Ok(await db.RecipeFavorites.Where(f => f.MemberId == member.Id).Select(f => f.RecipeId).ToListAsync());
        });

        // Toggle the current user's "favorite" on a recipe.
        api.MapPost("/recipes/{id:guid}/favorite", async (AppDbContext db, HttpContext ctx, Guid id) =>
        {
            var member = await CurrentMemberAsync(ctx, db);
            if (member is null) return Results.BadRequest("No member for the current user in this household.");
            if (await db.Recipes.AnyAsync(r => r.Id == id) is false) return Results.NotFound();

            var fav = await db.RecipeFavorites.FirstOrDefaultAsync(f => f.RecipeId == id && f.MemberId == member.Id);
            bool favorited;
            if (fav is null) { db.RecipeFavorites.Add(new RecipeFavorite { RecipeId = id, MemberId = member.Id }); favorited = true; }
            else { db.RecipeFavorites.Remove(fav); favorited = false; }
            await db.SaveChangesAsync();
            return Results.Ok(new { favorited });
        });

        // Delete stray "(Leftovers)"-named recipes (legacy cruft) not used by any plan — leftovers are entries now, not recipes.
        api.MapDelete("/recipes/leftover-named", async (AppDbContext db) =>
        {
            var candidates = await db.Recipes.Where(r => EF.Functions.ILike(r.Name, "%(leftovers)%")).Select(r => r.Id).ToListAsync();
            var inUse = await db.MealPlanEntries.Where(e => candidates.Contains(e.RecipeId)).Select(e => e.RecipeId).Distinct().ToListAsync();
            var deletable = await db.Recipes.Where(r => candidates.Contains(r.Id) && !inUse.Contains(r.Id)).ToListAsync();
            db.Recipes.RemoveRange(deletable);
            await db.SaveChangesAsync();
            return Results.Ok(new { deleted = deletable.Count, skippedInUse = inUse.Count });
        });

        // Delete recipes that have no image, but never one that someone typed in or edited: those seldom have an image.
        // With ?force=true, also delete the plans that reference the deleted ones.
        api.MapDelete("/recipes/without-image", async (AppDbContext db, bool? force) =>
        {
            var imageless = await db.Recipes.Where(r => r.ImageUrl == null && r.PhotoUrl == null && r.Origin != RecipeOrigin.Custom).Select(r => r.Id).ToListAsync();
            var plansDeleted = 0;
            if (force == true)
            {
                var planIds = await db.MealPlanEntries.Where(e => imageless.Contains(e.RecipeId))
                    .Select(e => e.MealPlanId).Distinct().ToListAsync();
                var lists = await db.ShoppingLists.Where(l => planIds.Contains(l.MealPlanId)).ToListAsync();
                db.ShoppingLists.RemoveRange(lists);                       // remove FK dependents first
                var runs = await db.OrderRuns.Where(r => planIds.Contains(r.MealPlanId)).ToListAsync();
                db.OrderRuns.RemoveRange(runs);
                var plans = await db.MealPlans.Where(p => planIds.Contains(p.Id)).ToListAsync();
                db.MealPlans.RemoveRange(plans);                           // entries + suggestions cascade
                plansDeleted = plans.Count;
                await db.SaveChangesAsync();
            }
            var inUse = await db.MealPlanEntries.Where(e => imageless.Contains(e.RecipeId)).Select(e => e.RecipeId).Distinct().ToListAsync();
            var deletable = await db.Recipes.Where(r => imageless.Contains(r.Id) && !inUse.Contains(r.Id)).ToListAsync();
            db.Recipes.RemoveRange(deletable);
            await db.SaveChangesAsync();
            return Results.Ok(new { deleted = deletable.Count, skippedInUse = inUse.Count, plansDeleted });
        });

        // Distinct primary proteins present in the library — powers the filter dropdown.
        api.MapGet("/recipes/proteins", async (AppDbContext db) =>
            Results.Ok(await db.Recipes.AsNoTracking()
                .Where(r => r.PrimaryProtein != null && !EF.Functions.ILike(r.Name, "%(leftovers)%"))
                .Select(r => r.PrimaryProtein!).Distinct().OrderBy(p => p).ToListAsync()));

        // Backfill real featured images, prep/cook times and nutrition from the source page for recipes missing one of them.
        // Also picks up recipes missing a cook-time split so a separate cook time can be filled in.
        // Runs one small batch per call: pass the returned `next` back as `after` until it is null. Pages that list
        // no cook time stay "missing", so without the cursor every call would re-scan the same recipes.
        api.MapPost("/recipes/enrich-images", async (AppDbContext db, RecipeImageEnricher enricher, Guid? after, CancellationToken ct) =>
        {
            const int batchSize = 10;
            // Reset implausible cook times (e.g. overnight marination parsed as the total) so they get re-fetched/cleared.
            if (after is null)
                await db.Recipes.Where(r => r.PrepMinutes > 600).ExecuteUpdateAsync(s => s.SetProperty(r => r.PrepMinutes, 0), ct);
            var missing = db.Recipes
                .Where(r => r.SourceUrl != null && (r.ImageUrl == null || r.PrepMinutes == 0 || r.CookMinutes == 0 || r.PageReadAt == null));
            if (after is { } cursor) missing = missing.Where(r => r.Id > cursor);
            var recipes = await missing.OrderBy(r => r.Id).Take(batchSize).ToListAsync(ct);

            // Only the page fetches run in parallel; the DbContext is not thread-safe.
            var pages = await Task.WhenAll(recipes.Select(r => enricher.FetchAsync(r.SourceUrl!, ct)));
            int images = 0, times = 0, nutrition = 0;
            foreach (var (r, page) in recipes.Zip(pages))
            {
                var found = RecipeImageEnricher.Apply(r, page, DateTimeOffset.UtcNow);
                if (found.Image) images++;
                if (found.Times) times++;
                if (found.Nutrition) nutrition++;
            }
            await db.SaveChangesAsync(ct);
            Guid? next = recipes.Count == batchSize ? recipes[^1].Id : null;
            return Results.Ok(new { scanned = recipes.Count, images, times, nutrition, next });
        });

        api.MapGet("/recipes/{id:guid}", async (AppDbContext db, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients.OrderBy(i => i.Order)).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r ? Results.Ok(r) : Results.NotFound());

        // Printable recipe (PDF) — full ingredients + numbered steps.
        api.MapGet("/recipes/{id:guid}/pdf", async (AppDbContext db, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients.OrderBy(i => i.Order)).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r
                ? Results.File(MealPdf.Recipe(r, [.. (await db.DrinksWithAsync([id]))[id]]), "application/pdf", $"{MealPdf.Slug(r.Name)}.pdf")
                : Results.NotFound());

        // schema.org Recipe data, which cook mode adds to its page so Safari can recognize the recipe.
        api.MapGet("/recipes/{id:guid}/jsonld", async (AppDbContext db, HttpRequest request, Guid id) =>
            await db.Recipes.AsNoTracking().Include(r => r.Ingredients).Include(r => r.Steps)
                .FirstOrDefaultAsync(r => r.Id == id) is { } r
                ? Results.Content(RecipeJsonLd.Build(r.WithOwnPhoto(request)), "application/ld+json") : Results.NotFound());

        // Meal history — filter by week (from) / recipe name; backs "review past meals + cook again".
        api.MapGet("/history", async (AppDbContext db, DateOnly? from, string? recipe) =>
        {
            var q = db.MealPlanEntries.AsNoTracking().Include(e => e.Recipe).AsQueryable();
            if (from is { } f) q = q.Where(e => e.Date >= f);
            if (!string.IsNullOrWhiteSpace(recipe)) q = q.Where(e => EF.Functions.ILike(e.Recipe!.Name, $"%{recipe}%"));
            return Results.Ok(await q.OrderByDescending(e => e.Date)
                .Select(e => new { e.Id, recipeId = e.RecipeId, recipe = e.Recipe!.Name, date = e.Date, slot = e.Slot.ToString() })
                .Take(200).ToListAsync());
        });

        // Plan for a specific week (past or future) — for week navigation.
        api.MapGet("/plans/week/{weekStart}", async (AppDbContext db, string weekStart) =>
        {
            if (!DateOnly.TryParse(weekStart, out var ws)) return Results.BadRequest("Bad date.");
            var plan = await db.MealPlans.AsNoTracking()
                .Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Where(p => p.WeekStart == ws && p.Status != PlanStatus.Archived)
                .OrderByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
            return plan is null ? Results.NoContent() : Results.Ok(plan);
        });

        api.MapGet("/plans/current", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db) =>
        {
            var plan = await db.MealPlans.AsNoTracking()
                .Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Where(p => p.Status != PlanStatus.Archived)
                .OrderByDescending(p => p.WeekStart).ThenByDescending(p => p.CreatedAt).FirstOrDefaultAsync();
            return plan is null ? Results.NoContent() : Results.Ok(plan);
        });

        api.MapGet("/plans/{id:guid}", [SeedWith(Scenario.PlannedWeek), SeedWith(Scenario.ReviewOver)] async (AppDbContext db, Guid id) =>
            await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .Include(p => p.Suggestions).FirstOrDefaultAsync(p => p.Id == id) is { } p
                ? Results.Ok(p) : Results.NotFound());

        // Printable weekly meal plan (PDF). Server sets the download filename via Content-Disposition.
        api.MapGet("/plans/{id:guid}/pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
            await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .FirstOrDefaultAsync(p => p.Id == id) is { } plan
                ? Results.File(MealPdf.WeeklyPlan(plan, await db.DrinksWithAsync(plan.Entries.Select(e => e.RecipeId))), "application/pdf", $"meal-plan-{plan.WeekStart:yyyy-MM-dd}.pdf")
                : Results.NotFound());

        // Printable weekly menu (PDF) — same days but annotated with who's away.
        api.MapGet("/plans/{id:guid}/menu-pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
        {
            var plan = await db.MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
                .FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();
            var members = await db.Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ToListAsync();
            return Results.File(MealPdf.Menu(plan, members, await db.DrinksWithAsync(plan.Entries.Select(e => e.RecipeId))), "application/pdf", $"menu-{plan.WeekStart:yyyy-MM-dd}.pdf");
        });

        // Autonomously generate a Draft plan via the headless claude CLI (subscription).
        // Kick off generation in the background; the Redis lock lets a refresh keep showing progress.
        api.MapPost("/plans/generate", async (GenerationQueue queue, GenerationStatus status, ITenantContext tenant, ClaimsPrincipal user, GenerateDto? dto, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var weekStart = !string.IsNullOrWhiteSpace(dto?.WeekStart) ? DateOnly.Parse(dto.WeekStart) : NextMonday();
            var ws = weekStart.ToString("yyyy-MM-dd");

            if (await status.GetAsync(tid, ct) is not null)
                return Results.Accepted(value: new { generating = true, weekStart = ws, note = "already generating" });

            await status.SetAsync(tid, ws, ct);
            await queue.EnqueueAsync(new GenerationJob(tid, weekStart, user.FindFirstValue(ClaimTypes.NameIdentifier)!, dto?.Instructions), ct);
            return Results.Accepted(value: new { generating = true, weekStart = ws });
        });

        // Hand-picked plan — create a Draft directly from chosen library recipes (no AI).
        api.MapPost("/plans/manual", async (AppDbContext db, ITenantContext tenant, ManualPlanDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (!DateOnly.TryParse(dto.WeekStart, out var ws)) return Results.BadRequest("Bad week start.");
            if (dto.Entries is null || dto.Entries.Length == 0) return Results.BadRequest("Pick at least one meal.");

            var plan = new MealPlan { TenantId = tid, WeekStart = ws, Status = PlanStatus.Draft };
            db.MealPlans.Add(plan);
            foreach (var e in dto.Entries)
            {
                db.MealPlanEntries.Add(new MealPlanEntry
                {
                    TenantId = tid,
                    MealPlan = plan,
                    Date = DateOnly.TryParse(e.Date, out var d) ? d : ws,
                    Slot = Enum.TryParse<MealSlot>(e.Slot, true, out var s) ? s : MealSlot.Dinner,
                    RecipeId = e.RecipeId,
                    IsEasyNight = e.IsEasyNight,
                });
            }
            await db.SaveChangesAsync();
            return Results.Ok(new { planId = plan.Id });
        });

        api.MapGet("/plans/generation-status", async (GenerationStatus status, GenerationProgress progress, ITenantContext tenant, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.Ok(new { generating = false, weekStart = (string?)null, progress = Array.Empty<string>(), failed = false });
            var ws = await status.GetAsync(tid, ct);
            var notes = await progress.GetAsync(tid, ct);   // after the lock, so a job that has just ended has already said how
            return Results.Ok(new { generating = ws is not null, weekStart = ws, progress = notes.Lines, failed = ws is null && notes.Failed });
        });

        // Refine a plan with free-text feedback — runs in the background worker with the same live progress + lock as generate.
        api.MapPost("/plans/{id:guid}/refine", async (AppDbContext db, GenerationQueue queue, GenerationStatus status, ITenantContext tenant, ClaimsPrincipal user, Guid id, RefineDto dto, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (await status.GetAsync(tid, ct) is not null)
                return Results.Accepted(value: new { generating = true, note = "already working" });

            var ws = await db.MealPlans.Where(p => p.Id == id).Select(p => (DateOnly?)p.WeekStart).FirstOrDefaultAsync(ct);
            if (ws is null) return Results.NotFound();

            await status.SetAsync(tid, ws.Value.ToString("yyyy-MM-dd"), ct);
            await queue.EnqueueAsync(new GenerationJob(tid, ws.Value, user.FindFirstValue(ClaimTypes.NameIdentifier)!, null, RefinePlanId: id, Feedback: dto.Feedback), ct);
            return Results.Accepted(value: new { generating = true, planId = id });
        });

        // Tweak history — the "chat" of what you asked and what changed.
        api.MapGet("/plans/{id:guid}/revisions", async (AppDbContext db, Guid id) =>
            Results.Ok(await db.PlanRevisions.AsNoTracking()
                .Where(r => r.MealPlanId == id)
                .OrderBy(r => r.CreatedAt)
                .Select(r => new { r.Feedback, r.Summary, r.CreatedAt })
                .ToListAsync()));

        // Swap a single meal to a chosen library recipe (direct, deterministic — picked from the recipe picker).
        api.MapPut("/plans/{id:guid}/entries/{entryId:guid}/recipe", async (AppDbContext db, ShoppingListUpdates updates, Guid id, Guid entryId, SwapDto dto) =>
        {
            var entry = await db.MealPlanEntries.FirstOrDefaultAsync(e => e.Id == entryId && e.MealPlanId == id);
            if (entry is null) return Results.NotFound();
            var recipe = await db.Recipes.FindAsync(dto.RecipeId);
            if (recipe is null) return Results.BadRequest("Recipe not found.");
            entry.RecipeId = recipe.Id;
            entry.IsLeftover = false;
            entry.IsEasyNight = recipe.IsEasyWeeknight;
            await db.SaveChangesAsync();
            updates.Changed(id);
            return Results.Ok(new { entry.Id, recipe = recipe.Name });
        });

        // How much of the recipe to cook for this meal: the same as the grocery list buys.
        api.MapGet("/meals/{id:guid}/batch", async (AppDbContext db, Guid id, CancellationToken ct) =>
            await db.BatchOfAsync(id, ct) is var (batch, meal)
                ? Results.Ok(new { batch.Times, about = batch.About(meal), isLeftover = meal != batch.Meals[0].Entry })
                : Results.NotFound());

        // Mark/unmark a specific day as dining-out/away (independent of member profiles).
        api.MapPost("/plans/{id:guid}/dining-out", async (AppDbContext db, ShoppingListUpdates updates, Guid id, DiningOutDto dto) =>
        {
            if (!DateOnly.TryParse(dto.Date, out var day)) return Results.BadRequest("Bad date.");
            var plan = await db.MealPlans.Include(p => p.Entries).FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();

            if (dto.DiningOut)
            {
                if (!plan.DiningOutDates.Contains(day)) plan.DiningOutDates.Add(day);
                var drop = plan.Entries.Where(e => e.Date == day).ToList();   // no meal needed that day
                db.MealPlanEntries.RemoveRange(drop);
            }
            else
            {
                plan.DiningOutDates.Remove(day);
            }
            await db.SaveChangesAsync();
            updates.Changed(id);
            return Results.Ok(new { date = dto.Date, diningOut = dto.DiningOut });
        });

        // Delete a plan's week entirely (start over) — never locked in. Planning a week again keeps its earlier plans, so they
        // all go: otherwise the one before would come back, with its last-minute items. Recipes stay in the library.
        api.MapDelete("/plans/{id:guid}", async (AppDbContext db, Guid id) =>
        {
            var week = await db.MealPlans.Where(p => p.Id == id).Select(p => (DateOnly?)p.WeekStart).FirstOrDefaultAsync();
            if (week is null) return Results.NotFound();
            await db.MealPlans.Where(p => p.WeekStart == week).ExecuteDeleteAsync();   // meals, suggestions and lists cascade
            return Results.NoContent();
        });

        // ---- Family members (per-member preferences + away days) ----
        api.MapGet("/members", async (AppDbContext db, UserManager<AppUser> users) =>
        {
            var members = await db.Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ToListAsync();
            var accounts = members.Select(m => m.IdentityUserId).OfType<string>().ToList();
            var emails = await users.Users.Where(u => accounts.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email);
            var invited = await db.Invitations.Where(i => i.ExpiresAt > DateTimeOffset.UtcNow).ToDictionaryAsync(i => i.MemberId, i => i.ExpiresAt);
            return members.Select(m => new
            {
                m.Id, m.Name, m.Email, m.Likes, m.Dislikes, m.DietaryRestrictions, m.IsOfDrinkingAge, m.DrinkNotes,
                awayDays = m.AwayDays.Select(a => a.Date).OrderBy(d => d),
                signInEmail = m.IdentityUserId is { } account ? emails.GetValueOrDefault(account) : null,   // null: can't sign in
                invitedUntil = invited.TryGetValue(m.Id, out var until) ? until : (DateTimeOffset?)null,
            });
        });

        api.MapPost("/members", async (AppDbContext db, ITenantContext tenant, MemberDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var m = new HouseholdMember
            {
                TenantId = tid, Name = dto.Name, Email = dto.Email,
                Likes = [.. dto.Likes], Dislikes = [.. dto.Dislikes], DietaryRestrictions = [.. dto.DietaryRestrictions],
                IsOfDrinkingAge = dto.IsOfDrinkingAge ?? false, DrinkNotes = GuestWords.Tidy(dto.DrinkNotes, GuestWords.MaxNotesLength),
            };
            db.Members.Add(m);
            await db.SaveChangesAsync();
            return Results.Ok(new { m.Id });
        });

        api.MapPut("/members/{id:guid}", async (AppDbContext db, Guid id, MemberDto dto) =>
        {
            var m = await db.Members.FindAsync(id);
            if (m is null) return Results.NotFound();
            m.Name = dto.Name; m.Email = dto.Email;
            m.Likes = [.. dto.Likes]; m.Dislikes = [.. dto.Dislikes]; m.DietaryRestrictions = [.. dto.DietaryRestrictions];
            m.IsOfDrinkingAge = dto.IsOfDrinkingAge ?? m.IsOfDrinkingAge;
            m.DrinkNotes = dto.DrinkNotes is { } notes ? GuestWords.Tidy(notes, GuestWords.MaxNotesLength) : m.DrinkNotes;
            await db.SaveChangesAsync();
            return Results.Ok();
        });

        api.MapDelete("/members/{id:guid}", async (AppDbContext db, Guid id) =>
        {
            var m = await db.Members.FindAsync(id);
            if (m is null) return Results.NotFound();
            if (m.IdentityUserId is { } account)
            {
                // Only a member can invite, so without this nobody could ever get in again.
                if (!await db.Members.AnyAsync(other => other.Id != id && other.IdentityUserId != null))
                    return Results.Problem("This is the only person who can sign in to the household.", statusCode: StatusCodes.Status409Conflict);
                db.Invitations.RemoveRange(await db.Invitations.Where(i => i.CreatedByUserId == account).ToListAsync());
            }
            db.Members.Remove(m);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        api.MapPost("/members/{id:guid}/away", async (AppDbContext db, ITenantContext tenant, Guid id, AwayDto dto) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            if (await db.Members.FindAsync(id) is null) return Results.NotFound();
            var date = DateOnly.Parse(dto.Date);
            if (!await db.MemberAwayDays.AnyAsync(a => a.MemberId == id && a.Date == date))
            {
                db.MemberAwayDays.Add(new MemberAwayDay { TenantId = tid, MemberId = id, Date = date });
                await db.SaveChangesAsync();
            }
            return Results.Ok();
        });

        api.MapDelete("/members/{id:guid}/away/{date}", async (AppDbContext db, Guid id, string date) =>
        {
            var d = DateOnly.Parse(date);
            var away = await db.MemberAwayDays.FirstOrDefaultAsync(a => a.MemberId == id && a.Date == d);
            if (away is not null) { db.MemberAwayDays.Remove(away); await db.SaveChangesAsync(); }
            return Results.NoContent();
        });

        // Submit a Draft to the household review window.
        api.MapPost("/plans/{id:guid}/submit-review", async (AppDbContext db, Notifier notifier, ClaimsPrincipal user, Guid id) =>
        {
            var plan = await db.MealPlans.FindAsync(id);
            if (plan is null) return Results.NotFound();
            var hh = await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.Id == plan.TenantId);
            var hours = hh?.ReviewWindowHours ?? 24;
            plan.Status = PlanStatus.InReview;
            plan.ReviewOpensAt = DateTimeOffset.UtcNow;
            plan.ReviewClosesAt = DateTimeOffset.UtcNow.AddHours(hours);
            await db.SaveChangesAsync();
            notifier.TellOthers(plan.TenantId, user.FindFirstValue(ClaimTypes.NameIdentifier), Notice.ReadyToReview(plan.WeekStart));
            return Results.Ok(new { plan.Id, status = plan.Status.ToString(), plan.ReviewClosesAt });
        });

        api.MapPost("/plans/{id:guid}/finalize", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, Guid id) =>
        {
            var plan = await db.MealPlans.FindAsync(id);
            if (plan is null) return Results.NotFound();
            plan.Status = PlanStatus.Finalized;
            await db.SaveChangesAsync();
            return Results.Ok(new { plan.Id, status = plan.Status.ToString() });
        });

        // Printable grocery list (PDF) — same consolidated lines as the on-screen list.
        api.MapGet("/plans/{id:guid}/shopping-list/pdf", [SeedWith(Scenario.PlannedWeek)] async (AppDbContext db, IConfiguration cfg, Guid id) =>
        {
            var plan = await db.MealPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
            if (plan is null) return Results.NotFound();
            if (await GetOrBuildShoppingListAsync(db, id, rebuild: false) is not { } sl)
                return Results.NotFound();
            return Results.File(MealPdf.GroceryList(plan.WeekStart, (await db.StoreMapAsync()).ByStore(sl.lines), await db.AtHomeAsync(id, KitchenClock.Today(cfg[KitchenClock.Setting]))), "application/pdf",
                $"grocery-list-{plan.WeekStart:yyyy-MM-dd}.pdf");
        });

        // Start ordering — only within ~1 week of the cooking week (avoid buying too early → food waste).
        api.MapPost("/plans/{id:guid}/order", async (AppDbContext db, IOrderPlacer placer, ITenantContext tenant, Guid id, CancellationToken ct) =>
        {
            if (tenant.TenantId is not { } tid) return Results.BadRequest("No tenant resolved.");
            var plan = await db.MealPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
            if (plan is null) return Results.NotFound();
            if (!IsOrderable(plan.WeekStart))
                return Results.BadRequest($"This week starts {plan.WeekStart:MMM d} — ordering opens about a week before to avoid food waste. You can review the grocery list now.");
            try
            {
                await GetOrBuildShoppingListAsync(db, id, rebuild: false);
                var runId = await placer.StartAsync(tid, id, ct);
                return Results.Ok(new { runId });
            }
            catch (InvalidOperationException ex) { return Results.BadRequest(ex.Message); }
        });

        // Audit trail — the latest order run for a plan and the rationale for every buying decision.
        api.MapGet("/plans/{id:guid}/order", async (AppDbContext db, Guid id) =>
        {
            var run = await db.OrderRuns.AsNoTracking()
                .Include(r => r.Decisions)
                .Where(r => r.MealPlanId == id)
                .OrderByDescending(r => r.StartedAt)
                .FirstOrDefaultAsync();
            if (run is null) return Results.NoContent();
            return Results.Ok(new
            {
                runId = run.Id,
                status = run.Status.ToString(),
                run.StartedAt,
                run.FinishedAt,
                run.Summary,
                decisions = run.Decisions.Select(d => new
                {
                    d.ItemName, d.Store, d.ChoseStoreBrand, d.Price, d.Reason,
                }).ToList(),
            });
        });

        // Household review input — add an item to the grocery list or propose a replacement.
        api.MapPost("/plans/{id:guid}/suggestions", async (AppDbContext db, ShoppingListUpdates updates, Guid id, SuggestionDto dto) =>
        {
            if (await db.MealPlans.FindAsync(id) is null) return Results.NotFound();
            var s = new PlanSuggestion
            {
                MealPlanId = id,
                Type = Enum.TryParse<SuggestionType>(dto.Type, true, out var t) ? t : SuggestionType.AddItem,
                Text = dto.Text,
                TargetEntryId = dto.TargetEntryId,
                ProposedRecipeId = dto.ProposedRecipeId,
                MemberId = dto.MemberId,
            };
            if (s.Type == SuggestionType.AddItem && string.IsNullOrWhiteSpace(s.Text)) return Results.BadRequest("Name the item.");
            await SuggestAsync(db, updates, id, [s]);
            return Results.Ok(new { s.Id });
        });

        // Inventory intake — Apple Shortcut posts here (voice / camera barcode / camera photo / manual).
        api.MapGet("/needed-items", async (AppDbContext db) =>
            Results.Ok(await db.NeededItems.AsNoTracking().Where(n => n.Status == NeededItemStatus.Pending)
                .OrderBy(n => n.Category).ThenBy(n => n.Name)
                .Select(n => new { n.Id, n.Name, category = n.Category.ToString(), source = n.Source.ToString(), n.RawCapture })
                .ToListAsync()));

        api.MapPost("/needed-items", async (AppDbContext db, NeededItemDto dto) =>
        {
            var item = new NeededItem
            {
                Name = dto.Name,
                Category = Enum.TryParse<ItemCategory>(dto.Category, true, out var c) ? c : ItemCategory.Other,
                Source = Enum.TryParse<NeededItemSource>(dto.Source, true, out var s) ? s : NeededItemSource.Manual,
                RawCapture = dto.RawCapture,
            };
            db.NeededItems.Add(item);
            await db.SaveChangesAsync();
            return Results.Created($"/api/needed-items/{item.Id}", new { item.Id });
        });

        // In-app inbox (derived from what is there, so nothing in it has to be marked as read).
        api.MapGet("/inbox", async (AppDbContext db) =>
        {
            var inReview = await db.MealPlans.AsNoTracking()
                .Where(p => p.Status == PlanStatus.InReview)
                .Select(p => new { p.Id, p.WeekStart, p.ReviewClosesAt }).ToListAsync();
            var pendingCamera = await db.NeededItems
                .CountAsync(n => n.Source == NeededItemSource.CameraPhoto && n.Status == NeededItemStatus.Pending);
            return Results.Ok(new { plansInReview = inReview, pendingCameraItems = pendingCamera });
        });

        return app;
    }
}
