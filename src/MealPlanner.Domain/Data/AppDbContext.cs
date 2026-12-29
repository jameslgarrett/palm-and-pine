using System.Text.Json;
using System.Reflection;
using MealPlanner.Domain.Entities;
using MealPlanner.Domain.Meals;
using MealPlanner.Domain.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace MealPlanner.Domain.Data;

public sealed class AppDbContext : DbContext
{
    private static readonly MethodInfo TenantFilterMethod = typeof(AppDbContext)
        .GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private readonly ITenantContext _tenant;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
        : base(options)
    {
        _tenant = tenant;
    }

    public DbSet<Household> Households => Set<Household>();
    public DbSet<HouseholdProfile> Profiles => Set<HouseholdProfile>();
    public DbSet<Appliance> ApplianceCatalog => Set<Appliance>();
    public DbSet<HouseholdMember> Members => Set<HouseholdMember>();
    public DbSet<MemberAwayDay> MemberAwayDays => Set<MemberAwayDay>();
    public DbSet<HouseholdInvitation> Invitations => Set<HouseholdInvitation>();
    public DbSet<Guest> Guests => Set<Guest>();
    public DbSet<GuestDinner> GuestDinners => Set<GuestDinner>();
    public DbSet<BarItem> BarItems => Set<BarItem>();
    public DbSet<DrinkPairing> DrinkPairings => Set<DrinkPairing>();
    public DbSet<ClaudeKey> ClaudeKeys => Set<ClaudeKey>();
    public DbSet<Recipe> Recipes => Set<Recipe>();
    public DbSet<RecipeIngredient> RecipeIngredients => Set<RecipeIngredient>();
    public DbSet<RecipeStep> RecipeSteps => Set<RecipeStep>();
    public DbSet<Staple> Staples => Set<Staple>();
    public DbSet<GroceryStore> GroceryStores => Set<GroceryStore>();
    public DbSet<ItemPlace> ItemPlaces => Set<ItemPlace>();
    public DbSet<ItemAisle> ItemAisles => Set<ItemAisle>();
    public DbSet<NeededItem> NeededItems => Set<NeededItem>();
    public DbSet<MealPlan> MealPlans => Set<MealPlan>();
    public DbSet<MealPlanEntry> MealPlanEntries => Set<MealPlanEntry>();
    public DbSet<PlanSuggestion> PlanSuggestions => Set<PlanSuggestion>();
    public DbSet<ShoppingList> ShoppingLists => Set<ShoppingList>();
    public DbSet<ShoppingListLine> ShoppingListLines => Set<ShoppingListLine>();
    public DbSet<OrderRecord> OrderRecords => Set<OrderRecord>();
    public DbSet<PurchasedItem> PurchasedItems => Set<PurchasedItem>();
    public DbSet<OrderRun> OrderRuns => Set<OrderRun>();
    public DbSet<OrderDecision> OrderDecisions => Set<OrderDecision>();
    public DbSet<RecipeFavorite> RecipeFavorites => Set<RecipeFavorite>();
    public DbSet<RecipeOpinion> RecipeOpinions => Set<RecipeOpinion>();
    public DbSet<RecipePhoto> RecipePhotos => Set<RecipePhoto>();
    public DbSet<CookedDay> CookedDays => Set<CookedDay>();
    public DbSet<HouseholdCalendar> HouseholdCalendars => Set<HouseholdCalendar>();
    public DbSet<UseUpItem> UseUpItems => Set<UseUpItem>();
    public DbSet<PlanRevision> PlanRevisions => Set<PlanRevision>();

    /// <summary>The households that people can open. Look here before anything from outside opens one, such as a link or a key.</summary>
    public IQueryable<Household> HouseholdsInUse => Households.Where(h => h.OutOfUseSince == null);

    /// <summary>The plan that counts for each week. Planning a week again keeps its earlier plans, which nobody sees any more.</summary>
    public IQueryable<MealPlan> CurrentPlans => MealPlans.AsNoTracking().Where(p => p.Status != PlanStatus.Archived
        && !MealPlans.Any(newer => newer.TenantId == p.TenantId && newer.WeekStart == p.WeekStart && newer.Status != PlanStatus.Archived && newer.CreatedAt > p.CreatedAt));

    /// <summary>The meals that count: those of <see cref="CurrentPlans"/>, and not those of a plan that was replaced.</summary>
    public IQueryable<MealPlanEntry> CurrentMeals => CurrentPlans.SelectMany(p => p.Entries);

    /// <summary>
    /// What people typed in "Add a Last-Minute Item" for a week. It goes with the week and not with one plan, so it stays
    /// when the week is planned again and never turns up on another week's list after it was bought. Removing it from the list
    /// rejects it.
    /// </summary>
    public IQueryable<string> LastMinuteItems(DateOnly weekStart) =>
        PlanSuggestions.AsNoTracking()
            .Where(s => s.Type == SuggestionType.AddItem && s.Status != SuggestionStatus.Rejected
                        && s.Text != null && s.Text.Trim() != "" && s.MealPlan!.WeekStart == weekStart)
            .OrderBy(s => s.CreatedAt).Select(s => s.Text!);

    /// <summary>
    /// The shortcut items nobody has bought yet that belong on this week's list. An item is on one list at a time: it stays
    /// there until it is bought, or until it can be bought sooner with another week's list (see <see cref="IsShoppedSooner"/>).
    /// Put each one on the list with <see cref="PutOnList"/>.
    /// </summary>
    public async Task<List<NeededItem>> NeededItemsForListAsync(DateOnly weekStart)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var pending = await NeededItems.Include(n => n.ShoppingListLine!.ShoppingList!.MealPlan)
            .Where(n => n.Status == NeededItemStatus.Pending && n.Name.Trim() != "").OrderBy(n => n.CreatedAt).ToListAsync();
        return [.. pending.Where(n => n.ShoppingListLine?.ShoppingList?.MealPlan?.WeekStart is not { } current
                                      || current == weekStart || IsShoppedSooner(weekStart, current, today))];
    }

    /// <summary>The next week to begin comes first. A week that has begun was shopped for already, so those come last, newest first.</summary>
    private static bool IsShoppedSooner(DateOnly week, DateOnly other, DateOnly today) =>
        week >= today ? other < today || week < other : other < today && week > other;

    /// <summary>Puts an item on a line, and takes it off the list it was on so that nobody buys it twice.</summary>
    public void PutOnList(NeededItem item, ShoppingListLine line)
    {
        if (item.ShoppingListLine is { OnlyNeededItems: true } old && old != line) ShoppingListLines.Remove(old);
        item.ShoppingListLine = line;
    }

    /// <summary>What is cooked for a plan, and how much of it. The plan has to be loaded with its meals and their recipes.</summary>
    public async Task<List<Batch>> BatchesAsync(MealPlan plan, CancellationToken ct = default)
    {
        var days = plan.Entries.Select(e => e.Date).Distinct().ToList();
        var guests = await GuestDinners.AsNoTracking().Where(d => days.Contains(d.Date))
            .GroupBy(d => d.Date).Select(g => new { Date = g.Key, Guests = g.Count() }).ToDictionaryAsync(g => g.Date, g => g.Guests, ct);
        return Batch.Of(plan.Entries, await Members.AsNoTracking().Include(m => m.AwayDays).ToListAsync(ct), guests);
    }

    /// <summary>
    /// Who comes for dinner on these days, each with what they like and can't eat. For the household of this request, or for
    /// <paramref name="tenantId"/> where there is no request, as when a week is planned in the background.
    /// </summary>
    public async Task<List<DinnerGuest>> DinnerGuestsAsync(DateOnly from, DateOnly to, Guid? tenantId = null, CancellationToken ct = default)
    {
        var household = tenantId ?? CurrentTenantId;
        var dinners = await GuestDinners.IgnoreQueryFilters().AsNoTracking().Include(d => d.Guest)
            .Where(d => d.TenantId == household && d.Date >= from && d.Date <= to)
            .OrderBy(d => d.Date).ThenBy(d => d.Guest!.Name).ThenBy(d => d.GuestId).ToListAsync(ct);
        var preferences = await GuestPreferencesAsync([.. dinners.Select(d => d.Guest!).DistinctBy(g => g.Id)], ct);
        return [.. dinners.Select(d => new DinnerGuest(d.GuestId, d.Guest!.Name, d.Date, preferences[d.GuestId]))];
    }

    /// <summary>
    /// What counts for each of these guests: what they keep about themselves as a family member anywhere, once they connected
    /// their account, and otherwise what was typed in for them here. That also counts when the account says nothing: an empty card
    /// at home must not hide the allergy that somebody typed in here.
    /// </summary>
    public async Task<Dictionary<Guid, GuestPreferences>> GuestPreferencesAsync(IReadOnlyCollection<Guest> guests, CancellationToken ct = default)
    {
        var accounts = guests.Select(g => g.IdentityUserId).OfType<string>().Distinct().ToList();
        var asMember = accounts.Count == 0 ? null
            : (await Members.IgnoreQueryFilters().AsNoTracking().Where(m => accounts.Contains(m.IdentityUserId!)).ToListAsync(ct)).ToLookup(m => m.IdentityUserId!);
        return guests.ToDictionary(g => g.Id, g => g.IdentityUserId is { } account && GuestPreferences.OfAccount([.. asMember![account]]) is { SaysSomething: true } own
            ? own : GuestPreferences.TypedIn(g));
    }

    /// <summary>
    /// Who the drinks are for. With a day, the family members who are home then, and with <paramref name="withGuests"/> the
    /// guests who come for that dinner too. Without a day, the family.
    /// </summary>
    public async Task<List<Drinker>> DrinkersAsync(DateOnly? day = null, bool withGuests = false, CancellationToken ct = default)
    {
        var members = await Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ThenBy(m => m.Id).ToListAsync(ct);
        var home = day is null ? members : [.. members.Where(m => m.AwayDays.All(a => a.Date != day))];
        if (home.Count == 0) home = members;   // a meal on a day that everyone is away: they know better, as Batch says
        var table = home.Select(m => new Drinker(m.Name, m.IsOfDrinkingAge, m.DrinkNotes)).ToList();
        if (day is { } evening && withGuests)
            table.AddRange((await DinnerGuestsAsync(evening, evening, ct: ct))
                .Select(g => new Drinker(g.Name, g.Preferences.IsOfDrinkingAge, g.Preferences.DrinkNotes, IsGuest: true)));
        return table;
    }

    /// <summary>Who eats on these days, and what each of them doesn't eat.</summary>
    public async Task<WhoEats> WhoEatsAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        new(await Profiles.AsNoTracking().FirstOrDefaultAsync(ct),
            await Members.AsNoTracking().Include(m => m.AwayDays).OrderBy(m => m.Name).ThenBy(m => m.Id).ToListAsync(ct), await DinnerGuestsAsync(from, to, ct: ct));

    /// <summary>The drinks the household keeps with each of these recipes, in the order it chose them.</summary>
    public async Task<ILookup<Guid, DrinkPairing>> DrinksWithAsync(IEnumerable<Guid> recipeIds, CancellationToken ct = default)
    {
        var ids = recipeIds.Distinct().ToList();
        return (await DrinkPairings.AsNoTracking().Where(p => ids.Contains(p.RecipeId)).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).ToListAsync(ct))
            .ToLookup(p => p.RecipeId);
    }

    /// <summary>What is cooked for one meal, which can be an earlier meal that it is the leftovers of.</summary>
    public async Task<(Batch Batch, MealPlanEntry Meal)?> BatchOfAsync(Guid mealId, CancellationToken ct = default)
    {
        var plan = await MealPlans.AsNoTracking().Include(p => p.Entries).ThenInclude(e => e.Recipe)
            .FirstOrDefaultAsync(p => p.Entries.Any(e => e.Id == mealId), ct);
        if (plan is null) return null;
        foreach (var batch in await BatchesAsync(plan, ct))
            foreach (var (meal, _, _) in batch.Meals)
                if (meal.Id == mealId) return (batch, meal);
        return null;
    }

    /// <summary>
    /// The days on which each recipe was cooked. A planned meal counts once its day is over, unless somebody said that it wasn't
    /// cooked. Leftovers don't count, and neither does a plan that was replaced by a newer one for the same week.
    /// </summary>
    public async Task<ILookup<Guid, DateOnly>> CookedDaysAsync(DateOnly today, Guid? recipeId = null, CancellationToken ct = default)
    {
        var plans = CurrentPlans;
        var said = CookedDays.AsNoTracking().Where(c => recipeId == null || c.RecipeId == recipeId);
        var planned = MealPlanEntries.AsNoTracking().Where(e => (recipeId == null || e.RecipeId == recipeId)
            && !e.IsLeftover && e.Date < today && plans.Any(p => p.Id == e.MealPlanId)
            && !said.Any(c => c.RecipeId == e.RecipeId && c.Date == e.Date && !c.WasCooked));
        var days = await planned.Select(e => new { e.RecipeId, e.Date })
            .Union(said.Where(c => c.WasCooked).Select(c => new { c.RecipeId, c.Date })).ToListAsync(ct);
        return days.OrderByDescending(d => d.Date).ToLookup(d => d.RecipeId, d => d.Date);
    }

    /// <summary>
    /// The food to use up, what goes bad soonest first, with the meal that needs each. It includes what is gone (see <see cref="FoodAtHome.IsGone"/>).
    /// </summary>
    /// <param name="planning">A week that is being planned: what its meals from today on use is free again.</param>
    public async Task<List<FoodAtHome>> FoodAtHomeAsync(Guid tenantId, DateOnly today, DateOnly? planning = null, CancellationToken ct = default)
    {
        var items = await UseUpItems.IgnoreQueryFilters().AsNoTracking().Where(i => i.TenantId == tenantId)
            .OrderBy(i => i.UseBy ?? DateOnly.MaxValue).ThenBy(i => i.CreatedAt).ToListAsync(ct);
        if (items.Count == 0) return [];

        var (since, plans) = (items.Min(i => i.Since), CurrentPlans);
        var meals = await MealPlanEntries.IgnoreQueryFilters().AsNoTracking().Include(e => e.Recipe!.Ingredients)
            .Where(e => e.TenantId == tenantId && !e.IsLeftover && e.Date >= since && plans.Any(p => p.Id == e.MealPlanId)
                && (planning == null || e.Date < today || e.MealPlan!.WeekStart != planning)
                && !CookedDays.Any(c => c.TenantId == tenantId && c.RecipeId == e.RecipeId && c.Date == e.Date && !c.WasCooked))
            .ToListAsync(ct);
        return FoodAtHome.Of(items, meals);
    }

    /// <summary>How much of a thing on this plan's grocery list is at home, or null when it has to be bought.</summary>
    public async Task<Func<string, string?>> AtHomeAsync(Guid planId, DateOnly today, CancellationToken ct = default)
    {
        var here = (await FoodAtHomeAsync(CurrentTenantId, today, ct: ct)).FindAll(f => f.Meal?.MealPlanId == planId && !f.IsGone(today));
        return name => here.Find(f => GroceryName.IsSameThing(f.Item.Name, name))?.HowMuch;
    }

    /// <summary>Where this household buys what.</summary>
    public async Task<StoreMap> StoreMapAsync(CancellationToken ct = default) =>
        new(await GroceryStores.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync(ct), await ItemPlaces.AsNoTracking().ToListAsync(ct),
            await ItemAisles.AsNoTracking().ToListAsync(ct));

    /// <summary>What they keep adding to the grocery list by hand and could make a regular item.</summary>
    public async Task<IReadOnlyList<AddedAgain>> AddedAgainAsync(DateOnly today, TimeZoneInfo zone, CancellationToken ct = default)
    {
        var monday = KitchenClock.MondayOf(today);
        var (from, to) = (monday.AddDays(-7 * AddedAgain.MostWeeks), monday.AddDays(7 * AddedAgain.MostWeeks));
        var typed = await PlanSuggestions.AsNoTracking()
            .Where(s => s.Type == SuggestionType.AddItem && s.Status != SuggestionStatus.Rejected && s.Text != null && s.MealPlan!.WeekStart >= from && s.MealPlan.WeekStart <= to)
            .Select(s => new { Name = s.Text!, Week = s.MealPlan!.WeekStart, s.CreatedAt }).ToListAsync(ct);
        var since = new DateTimeOffset(from.AddDays(-1).ToDateTime(default), TimeSpan.Zero);
        var sent = await NeededItems.AsNoTracking().Where(n => n.Status != NeededItemStatus.Dismissed && n.CreatedAt >= since)
            .Select(n => new { n.Name, n.CreatedAt }).ToListAsync(ct);
        return AddedAgain.In(
            typed.Select(t => (t.Name, t.Week, t.CreatedAt))
                .Concat(sent.Select(n => (n.Name, Week: KitchenClock.MondayOf(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(n.CreatedAt, zone).DateTime)), n.CreatedAt)))
                .OrderBy(a => a.CreatedAt).Select(a => (a.Name, a.Week)),
            await Staples.Select(s => s.Name).ToListAsync(ct), today);
    }

    /// <summary>What the household spent, up to and with this month.</summary>
    public async Task<Spending> SpendingAsync(DateOnly today, TimeZoneInfo zone, int months, CancellationToken ct = default)
    {
        var since = new DateTimeOffset(today.AddMonths(-months).ToDateTime(default), TimeSpan.Zero);   // a little more than is shown
        var orders = await OrderRecords.AsNoTracking().Include(o => o.Items).Where(o => o.PlacedAt >= since).ToListAsync(ct);
        return Spending.Of(orders, await StoreMapAsync(ct), today, zone, months) with { Budget = await Profiles.Select(p => p.GroceryBudget).FirstOrDefaultAsync(ct) };
    }

    /// <summary>Remembers where somebody found these items, for every list from now on. Without an aisle an item is forgotten.</summary>
    /// <param name="found">With the household's own name for the store, and the aisle as <see cref="Aisles.Read"/> gives it.</param>
    public async Task SaveAislesAsync(IReadOnlyCollection<(string Store, string Item, string? Aisle)> found, CancellationToken ct = default)
    {
        var stores = found.Select(f => f.Store).Distinct().ToList();
        var known = await ItemAisles.Where(a => stores.Contains(a.Store)).ToDictionaryAsync(a => (a.Store, a.Item), ct);
        foreach (var (store, name, aisle) in found)
        {
            var item = StoreMap.KeyOf(name);
            if (aisle is null)
            {
                if (known.Remove((store, item), out var forgotten)) ItemAisles.Remove(forgotten);
            }
            else if (known.TryGetValue((store, item), out var before)) before.Aisle = aisle;
            else ItemAisles.Add(known[(store, item)] = new() { Store = store, Item = item, Aisle = aisle });
        }
        await SaveChangesAsync(ct);
    }

    /// <summary>Referenced by the per-entity tenant query filter; re-evaluated per query.</summary>
    public Guid CurrentTenantId => _tenant.TenantId ?? Guid.Empty;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Household>(e =>
        {
            e.HasIndex(h => h.Subdomain).IsUnique();
            e.Property(h => h.Name).HasMaxLength(200);
            e.Property(h => h.Subdomain).HasMaxLength(100);
            e.HasIndex(h => h.KitchenToken).IsUnique();
            e.Property(h => h.KitchenToken).HasMaxLength(64);
        });

        modelBuilder.Entity<HouseholdProfile>(e =>
        {
            e.HasIndex(p => p.TenantId).IsUnique();   // one profile per tenant
            e.Property(p => p.GroceryBudget).HasPrecision(10, 2);
        });

        modelBuilder.Entity<Appliance>()
            .HasIndex(a => a.Name).IsUnique();        // global catalog

        modelBuilder.Entity<HouseholdMember>()
            .HasMany(m => m.AwayDays).WithOne(a => a.Member!)
            .HasForeignKey(a => a.MemberId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<HouseholdInvitation>(e =>
        {
            e.HasOne(i => i.Member).WithMany().HasForeignKey(i => i.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => i.MemberId).IsUnique();   // one link at a time for each person
            e.HasIndex(i => i.TokenHash).IsUnique();
            e.Property(i => i.TokenHash).HasMaxLength(64);
        });

        modelBuilder.Entity<Guest>(e =>
        {
            e.Property(g => g.Name).HasMaxLength(GuestWords.MaxNameLength);
            e.HasMany(g => g.Dinners).WithOne(d => d.Guest!).HasForeignKey(d => d.GuestId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(g => g.LinkTokenHash).IsUnique();
            e.Property(g => g.LinkTokenHash).HasMaxLength(64);
        });

        modelBuilder.Entity<GuestDinner>()
            .HasIndex(d => new { d.GuestId, d.Date }).IsUnique();   // nobody comes twice on one evening

        modelBuilder.Entity<HouseholdMember>().Property(m => m.DrinkNotes).HasMaxLength(GuestWords.MaxNotesLength);
        modelBuilder.Entity<Guest>().Property(g => g.DrinkNotes).HasMaxLength(GuestWords.MaxNotesLength);

        modelBuilder.Entity<BarItem>().Property(b => b.Name).HasMaxLength(BarItem.MaxNameLength);

        modelBuilder.Entity<DrinkPairing>(e =>
        {
            e.Property(p => p.Name).HasMaxLength(BarItem.MaxNameLength);
            e.HasOne(p => p.Recipe).WithMany().HasForeignKey(p => p.RecipeId).OnDelete(DeleteBehavior.Cascade);   // goes with its recipe
        });

        modelBuilder.Entity<ClaudeKey>(e =>
        {
            e.HasIndex(k => k.KeyHash).IsUnique();
            e.Property(k => k.KeyHash).HasMaxLength(64);
            e.HasIndex(k => new { k.TenantId, k.IdentityUserId }).IsUnique();   // one each, per household
            e.HasOne(k => k.Member).WithMany().HasForeignKey(k => k.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Recipe>(e =>
        {
            e.Property(r => r.Name).HasMaxLength(300);
            e.HasMany(r => r.Ingredients).WithOne(i => i.Recipe!)
                .HasForeignKey(i => i.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(r => r.Steps).WithOne(s => s.Recipe!)
                .HasForeignKey(s => s.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MealPlan>(e =>
        {
            e.HasMany(p => p.Entries).WithOne(en => en.MealPlan!)
                .HasForeignKey(en => en.MealPlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Suggestions).WithOne(s => s.MealPlan!)
                .HasForeignKey(s => s.MealPlanId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MealPlanEntry>()
            .HasOne(en => en.Recipe).WithMany()
            .HasForeignKey(en => en.RecipeId).OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ShoppingList>()
            .HasMany(l => l.Lines).WithOne(li => li.ShoppingList!)
            .HasForeignKey(li => li.ShoppingListId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Recipe>().Property(r => r.Nutrition).HasColumnType("jsonb")
            .HasConversion(n => JsonSerializer.Serialize(n, JsonSerializerOptions.Web), json => JsonSerializer.Deserialize<Nutrition>(json, JsonSerializerOptions.Web));

        modelBuilder.Entity<GroceryStore>(e =>
        {
            e.HasIndex(s => new { s.TenantId, s.SortOrder }).IsUnique();   // two people can't save their stores into one list
            e.Property(s => s.Name).HasMaxLength(GroceryStore.MaxNameLength);
        });

        modelBuilder.Entity<Staple>(e =>
        {
            e.Property(s => s.EveryWeeks).HasDefaultValue(1);
            e.Property(s => s.FirstWeek).HasDefaultValue(new DateOnly(2024, 1, 1));   // a Monday, for what was there before it could be chosen
        });

        modelBuilder.Entity<ItemPlace>(e =>
        {
            e.HasIndex(p => new { p.TenantId, p.Item }).IsUnique();
            e.Property(p => p.Item).HasMaxLength(ItemPlace.MaxItemLength);
            e.Property(p => p.Store).HasMaxLength(GroceryStore.MaxNameLength);
        });

        modelBuilder.Entity<ItemAisle>(e =>
        {
            e.HasIndex(a => new { a.TenantId, a.Store, a.Item }).IsUnique();
            e.Property(a => a.Item).HasMaxLength(ItemPlace.MaxItemLength);
            e.Property(a => a.Store).HasMaxLength(GroceryStore.MaxNameLength);
            e.Property(a => a.Aisle).HasMaxLength(Aisles.MaxLength);
        });

        modelBuilder.Entity<ShoppingListLine>(e =>         // removing a member must not lose what is on the list
        {
            e.HasOne<HouseholdMember>().WithMany().HasForeignKey(l => l.ClaimedByMemberId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<HouseholdMember>().WithMany().HasForeignKey(l => l.GotByMemberId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<HouseholdMember>().WithMany().HasForeignKey(l => l.RemovedByMemberId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<NeededItem>()                  // deleting a list must not lose what nobody bought
            .HasOne(n => n.ShoppingListLine).WithMany()
            .HasForeignKey(n => n.ShoppingListLineId).OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<OrderRecord>(e =>
        {
            e.HasMany(o => o.Items).WithOne(i => i.OrderRecord!)
                .HasForeignKey(i => i.OrderRecordId).OnDelete(DeleteBehavior.Cascade);
            e.Property(o => o.Total).HasPrecision(10, 2);
        });
        modelBuilder.Entity<PurchasedItem>().Property(i => i.Price).HasPrecision(10, 2);

        modelBuilder.Entity<OrderRun>(e =>
        {
            e.HasMany(o => o.Decisions).WithOne(d => d.OrderRun!)
                .HasForeignKey(d => d.OrderRunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<OrderDecision>().Property(d => d.Price).HasPrecision(10, 2);

        modelBuilder.Entity<PlanRevision>()
            .HasOne(r => r.MealPlan).WithMany().HasForeignKey(r => r.MealPlanId).OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<RecipeFavorite>(e =>
        {
            e.HasIndex(f => new { f.RecipeId, f.MemberId }).IsUnique();
            e.HasOne(f => f.Recipe).WithMany().HasForeignKey(f => f.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.Member).WithMany().HasForeignKey(f => f.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecipeOpinion>(e =>
        {
            e.HasIndex(o => new { o.RecipeId, o.MemberId }).IsUnique();
            e.HasOne(o => o.Recipe).WithMany().HasForeignKey(o => o.RecipeId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(o => o.Member).WithMany().HasForeignKey(o => o.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RecipePhoto>(e =>
        {
            e.HasIndex(p => p.RecipeId).IsUnique();
            e.HasIndex(p => p.Token).IsUnique();
            e.Property(p => p.Token).HasMaxLength(64);
            e.HasOne(p => p.Recipe).WithMany().HasForeignKey(p => p.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<HouseholdCalendar>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.Address).HasMaxLength(2000);
        });

        modelBuilder.Entity<UseUpItem>(e =>
        {
            e.Property(i => i.Name).HasMaxLength(100);
            e.Property(i => i.Amount).HasMaxLength(50);
        });

        modelBuilder.Entity<CookedDay>(e =>
        {
            e.HasIndex(c => new { c.RecipeId, c.Date }).IsUnique();   // the last word counts
            e.HasOne(c => c.Recipe).WithMany().HasForeignKey(c => c.RecipeId).OnDelete(DeleteBehavior.Cascade);
        });

        // Apply a tenant isolation filter to every TenantEntity-derived type.
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(TenantEntity).IsAssignableFrom(entityType.ClrType))
            {
                TenantFilterMethod.MakeGenericMethod(entityType.ClrType)
                    .Invoke(this, [modelBuilder]);
            }
        }
    }

    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder) where TEntity : TenantEntity
    {
        modelBuilder.Entity<TEntity>().HasQueryFilter(e => e.TenantId == CurrentTenantId);
    }

    public override int SaveChanges()
    {
        Stamp();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void Stamp()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<TenantEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
                if (entry.Entity.TenantId == Guid.Empty && _tenant.TenantId is { } tid)
                    entry.Entity.TenantId = tid;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<Household>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
