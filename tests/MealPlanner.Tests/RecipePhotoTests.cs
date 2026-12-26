using System.Net.Http.Headers;
using System.Text;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace MealPlanner.Tests;

/// <summary>A household's own photo of a recipe. What the browser does with a photo first is in <see cref="CookingWebTests"/>.</summary>
public sealed class RecipePhotoTests(MealPlannerApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly byte[] First = [0xFF, 0xD8, 0xFF, 1, 2, 3], Second = [0xFF, 0xD8, 0xFF, 4, 5, 6];

    [Fact]
    public async Task A_photo_takes_the_place_of_the_pages_picture_until_it_is_removed()
    {
        using var client = await app.SignInAsync();
        using var picture = app.CreateApiClient();   // a picture on a page is asked for without a sign-in
        var page = app.RecipeSite.Url("photo.svg");
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Photographed Soup") with { ImageUrl = page });

        var first = await SaveAsync(client, recipe, First);
        var answer = await picture.GetAsync(first, Ct);
        Assert.Equal(First, await answer.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("image/jpeg", answer.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(answer.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal((first, page), await PicturesAsync(client, recipe));

        // Changing the recipe leaves its photo alone.
        (await client.PutAsJsonAsync($"/api/recipes/{recipe}", RecipeEditingTests.Recipe("Photographed Stew") with { ImageUrl = page }, Ct)).EnsureSuccessStatusCode();
        Assert.Equal((first, page), await PicturesAsync(client, recipe));

        // Another photo has another address. Otherwise browsers would go on showing the one they have.
        var second = await SaveAsync(client, recipe, Second);
        Assert.Equal(Second, await picture.GetByteArrayAsync(second, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(first, Ct)).StatusCode);

        (await client.DeleteAsync($"/api/recipes/{recipe}/photo", Ct)).EnsureSuccessStatusCode();
        Assert.Equal((null, page), await PicturesAsync(client, recipe));
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(second, Ct)).StatusCode);

        var last = await SaveAsync(client, recipe, First);
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(last, Ct)).StatusCode);
    }

    [Fact]
    public async Task Only_a_photo_of_a_sensible_size_is_kept()
    {
        using var client = await app.SignInAsync();
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("No Picture"));

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, recipe, [])).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(client, recipe, "<script>alert(1)</script>"u8.ToArray())).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await SendAsync(client, recipe, [.. First, .. new byte[5 << 20]])).StatusCode);

        Assert.Equal((null, null), await PicturesAsync(client, recipe));
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>A kitchen screen has neither the app nor a sign-in, and Safari reads the recipe's data by itself.</summary>
    [Fact]
    public async Task Kitchen_screens_get_the_whole_address_of_the_photo()
    {
        using var client = await app.SignInAsync();
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Kitchen Soup") with { ImageUrl = app.RecipeSite.Url("photo.svg") });
        var link = await (await client.PostAsync("/api/kitchen-link", null, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var photo = $"{app.WebUrl}{await SaveAsync(client, recipe, First)}";
        using var display = new HttpClient { BaseAddress = new(app.WebUrl) };   // through the web app, like the display

        var page = await display.GetStringAsync($"/kitchen/{link.GetProperty("token").GetString()}/recipe/{recipe}", Ct);
        Assert.Contains($"<img src=\"{photo}\"", page);
        Assert.Contains($"\"image\":\"{photo}\"", page);
        Assert.Equal(First, await display.GetByteArrayAsync(photo, Ct));

        display.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        var data = await display.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}/jsonld", Ct);
        Assert.Equal(photo, data.GetProperty("image").GetString());

        (await client.DeleteAsync("/api/kitchen-link", Ct)).EnsureSuccessStatusCode();
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cleaning_up_recipes_without_a_picture_keeps_the_ones_with_an_own_photo()
    {
        using var client = await app.SignInAsync("home");
        var photographed = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Found and Photographed"));
        var plain = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Found"));
        await SaveAsync(client, photographed, First);
        await app.ExecuteSqlAsync($"""UPDATE "Recipes" SET "Origin" = 0 WHERE "Id" IN ('{photographed}', '{plain}')""");   // as if Claude had found them

        (await client.DeleteAsync("/api/recipes/without-image", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/recipes/{photographed}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/recipes/{plain}", Ct)).StatusCode);
        (await client.DeleteAsync($"/api/recipes/{photographed}", Ct)).EnsureSuccessStatusCode();
    }

    // ---- Through Claude, which sends a photo as it came from the camera ----

    [Fact]
    public async Task Claude_gives_a_recipe_a_photo_and_takes_it_away_again()
    {
        using var client = await app.SignInAsync();
        using var picture = app.CreateApiClient();
        await using var claude = await McpTests.ConnectAsync(app, client);
        var page = app.RecipeSite.Url("photo.svg");
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Casserole for Claude") with { ImageUrl = page });
        var id = new Dictionary<string, object?> { ["recipeId"] = recipe };
        var tools = (await claude.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ToList();
        foreach (var tool in new[] { "set_recipe_photo", "get_recipe_photo_upload_link", "remove_recipe_photo" }) Assert.Contains(tool, tools);
        Assert.False(await OwnPhotoAsync(claude, recipe, "Casserole for Claude"));

        var first = await AskAsync(claude, "set_recipe_photo", new(id) { ["imageBase64"] = Convert.ToBase64String(PretendPhoto.Small(1)) });
        Assert.False(first.GetProperty("replaced").GetBoolean());
        var (photo, image) = await PicturesAsync(client, recipe);
        Assert.Equal(page, image);
        AssertKept(1, await picture.GetByteArrayAsync(photo, Ct));
        Assert.True(await OwnPhotoAsync(claude, recipe, "Casserole for Claude"));

        // Another one takes its place. This one is written the way a browser writes a file as text.
        var second = await AskAsync(claude, "set_recipe_photo", new(id) { ["imageBase64"] = $"data:image/jpeg;base64,{Convert.ToBase64String(PretendPhoto.Small(2))}" });
        Assert.True(second.GetProperty("replaced").GetBoolean());
        var (changed, _) = await PicturesAsync(client, recipe);
        AssertKept(2, await picture.GetByteArrayAsync(changed, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(photo, Ct)).StatusCode);

        // What can't be kept changes nothing, and Claude is told why.
        foreach (var (file, why) in new[]
        {
            (Convert.ToBase64String("<script>alert(1)</script>"u8), "not a JPEG"),
            ("Not a file at all!", "not base64"),
            (Convert.ToBase64String([.. PretendPhoto.Small(3), .. new byte[5 << 20]]), "too large"),
        })
            Assert.Contains(why, await RefusalAsync(claude, "set_recipe_photo", new(id) { ["imageBase64"] = file }));
        Assert.Equal((changed, page), await PicturesAsync(client, recipe));

        await AskAsync(claude, "remove_recipe_photo", id);
        Assert.Equal((null, page), await PicturesAsync(client, recipe));
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(changed, Ct)).StatusCode);
        Assert.Contains("no photo of its own", await RefusalAsync(claude, "remove_recipe_photo", id));
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    /// <summary>A model can't write a photo out in a tool call, so it asks for a link, and a program like curl sends the file there.</summary>
    [Fact]
    public async Task A_photo_file_goes_to_a_link_that_is_good_for_one_photo()
    {
        using var client = await app.SignInAsync();
        using var picture = app.CreateApiClient();
        using var curl = new HttpClient();   // it has the link and nothing else
        await using var claude = await McpTests.ConnectAsync(app, client);
        var recipe = await RecipeEditingTests.AddAsync(client, RecipeEditingTests.Recipe("Sent as a File"));
        var id = new Dictionary<string, object?> { ["recipeId"] = recipe };
        var uploads = new Uri(app.App.GetEndpoint("mcp", "http"), "mcp/recipe-photo-uploads/").ToString();

        var link = await AskAsync(claude, "get_recipe_photo_upload_link", id);
        var address = link.GetProperty("uploadUrl").GetString()!;
        Assert.StartsWith(uploads, address);
        Assert.Contains($"\"{address}\"", link.GetProperty("example").GetString());
        Assert.False(link.GetProperty("replaces").GetBoolean());
        Assert.InRange(link.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));

        // A wrong file leaves the link as it was, so the right one can still be sent.
        Assert.Equal((HttpStatusCode.UnsupportedMediaType, "not a JPEG"), await SendAsync(curl, address, new ByteArrayContent("<script>alert(1)</script>"u8.ToArray())));
        Assert.Equal((HttpStatusCode.RequestEntityTooLarge, "too large"), await SendAsync(curl, address, new ByteArrayContent([.. PretendPhoto.Small(1), .. new byte[5 << 20]])));
        Assert.Equal((null, null), await PicturesAsync(client, recipe));

        Assert.Equal((HttpStatusCode.OK, "Sent as a File"), await SendAsync(curl, address, new ByteArrayContent(PretendPhoto.Small(1))));
        var (photo, _) = await PicturesAsync(client, recipe);
        AssertKept(1, await picture.GetByteArrayAsync(photo, Ct));

        // The recipe has another photo now, so the link is used up. So is one that was made before the form changed the photo.
        Assert.Equal((HttpStatusCode.Unauthorized, ""), await SendAsync(curl, address, new ByteArrayContent(PretendPhoto.Small(2))));
        var early = (await AskAsync(claude, "get_recipe_photo_upload_link", id)).GetProperty("uploadUrl").GetString()!;
        var fromTheForm = await SaveAsync(client, recipe, First);
        Assert.Equal((HttpStatusCode.Unauthorized, ""), await SendAsync(curl, early, new ByteArrayContent(PretendPhoto.Small(2))));
        Assert.Equal((fromTheForm, null), await PicturesAsync(client, recipe));

        // A new link, and the file as a form sends it (curl -F).
        var next = await AskAsync(claude, "get_recipe_photo_upload_link", id);
        Assert.True(next.GetProperty("replaces").GetBoolean());
        using var form = new MultipartFormDataContent { { new ByteArrayContent(PretendPhoto.Small(2)), "file", "photo.jpg" } };
        Assert.Equal((HttpStatusCode.OK, "Sent as a File"), await SendAsync(curl, next.GetProperty("uploadUrl").GetString()!, form));
        var (changed, _) = await PicturesAsync(client, recipe);
        AssertKept(2, await picture.GetByteArrayAsync(changed, Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await picture.GetAsync(fromTheForm, Ct)).StatusCode);

        // Nobody can make a link up or change one, and a link is nothing without its recipe.
        var last = (await AskAsync(claude, "get_recipe_photo_upload_link", id)).GetProperty("uploadUrl").GetString()!;
        foreach (var wrong in new[] { $"{uploads}made-up", $"{uploads}{recipe:N}", last[..^1] + (last[^1] == 'A' ? 'B' : 'A'), last[..^4] })
            Assert.Equal((HttpStatusCode.Unauthorized, ""), await SendAsync(curl, wrong, new ByteArrayContent(PretendPhoto.Small(3))));
        Assert.Equal((changed, null), await PicturesAsync(client, recipe));
        (await client.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
        Assert.Equal((HttpStatusCode.Unauthorized, ""), await SendAsync(curl, last, new ByteArrayContent(PretendPhoto.Small(3))));
    }

    [Fact]
    public async Task Claude_changes_no_photo_in_another_household()
    {
        using var demo = await app.SignInAsync("demo");
        using var home = await app.SignInAsync("home");
        await using var claudeAtHome = await McpTests.ConnectAsync(app, home);
        var recipe = await RecipeEditingTests.AddAsync(demo, RecipeEditingTests.Recipe("Next Door's Pie"));
        var photo = await SaveAsync(demo, recipe, First);

        foreach (var (tool, more) in new (string, Dictionary<string, object?>)[]
        {
            ("set_recipe_photo", new() { ["imageBase64"] = Convert.ToBase64String(PretendPhoto.Small(1)) }),
            ("get_recipe_photo_upload_link", []),
            ("remove_recipe_photo", []),
        })
            Assert.Contains("no recipe with this id in this household", await RefusalAsync(claudeAtHome, tool, new(more) { ["recipeId"] = recipe }));

        Assert.Equal((photo, null), await PicturesAsync(demo, recipe));
        (await demo.DeleteAsync($"/api/recipes/{recipe}", Ct)).EnsureSuccessStatusCode();
    }

    // ---- Helpers ----

    /// <summary>What a tool answers. A refusal fails the test, with the tool's own words.</summary>
    internal static async Task<JsonElement> AskAsync(McpClient claude, string tool, Dictionary<string, object?> arguments)
    {
        var result = await claude.CallToolAsync(tool, arguments, cancellationToken: Ct);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.False(result.IsError ?? false, text);
        return JsonDocument.Parse(text).RootElement;
    }

    /// <summary>The words a tool refuses with.</summary>
    private static async Task<string> RefusalAsync(McpClient claude, string tool, Dictionary<string, object?> arguments)
    {
        var result = await claude.CallToolAsync(tool, arguments, cancellationToken: Ct);
        Assert.True(result.IsError);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
    }

    /// <summary>Whether Claude is told that the recipe has a photo of its own, by the recipe and by the list of recipes alike.</summary>
    private static async Task<bool> OwnPhotoAsync(McpClient claude, Guid recipe, string name)
    {
        var one = (await AskAsync(claude, "get_recipe", new() { ["id"] = recipe })).GetProperty("ownPhoto").GetBoolean();
        var found = (await AskAsync(claude, "search_recipes", new() { ["query"] = name })).EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == recipe);
        Assert.Equal(one, found.GetProperty("ownPhoto").GetBoolean());
        return one;
    }

    /// <summary>Sends a file to an upload link, as curl does. The answer is the name of the recipe, or why the file was not kept.</summary>
    private static async Task<(HttpStatusCode Status, string Said)> SendAsync(HttpClient curl, string link, HttpContent file)
    {
        using var answer = await curl.PostAsync(link, file, Ct);
        var body = await answer.Content.ReadAsStringAsync(Ct);
        if (body == "") return (answer.StatusCode, "");
        var said = JsonDocument.Parse(body).RootElement;
        Assert.Equal(answer.IsSuccessStatusCode, said.GetProperty("saved").GetBoolean());
        if (answer.IsSuccessStatusCode) return (answer.StatusCode, said.GetProperty("recipe").GetString()!);
        var problem = said.GetProperty("problem").GetString()!;
        return (answer.StatusCode, new[] { "not a JPEG", "too large" }.FirstOrDefault(problem.Contains) ?? problem);
    }

    /// <summary>The picture is all there, and of what the camera saved with it only the note to turn the photo.</summary>
    private static void AssertKept(byte picture, byte[] kept)
    {
        var sent = PretendPhoto.Small(picture);
        Assert.Equal(sent[^7..], kept[^7..]);
        Assert.InRange(kept.Length, 7, sent.Length - 1);
        Assert.Contains(PretendPhoto.Camera, Encoding.Latin1.GetString(sent));
        Assert.DoesNotContain(PretendPhoto.Camera, Encoding.Latin1.GetString(kept));
        Assert.Equal([0xFF, 0xE1, 0, 34], kept[2..6]);   // the note, 34 bytes long, right after the start
    }

    internal static async Task<string> SaveAsync(HttpClient client, Guid recipe, byte[] photo)
    {
        var answer = await SendAsync(client, recipe, photo);
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("photoUrl").GetString()!;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Guid recipe, byte[] photo) =>
        client.SendAsync(new(HttpMethod.Put, $"/api/recipes/{recipe}/photo")
        {
            Content = new ByteArrayContent(photo) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } },
            Headers = { ExpectContinue = true },   // ask before sending it all, because the answer to a large one comes at once
        }, Ct);

    /// <summary>The own photo and the page's picture, which the recipe and the list of recipes have to agree on.</summary>
    private static async Task<(string? Photo, string? Image)> PicturesAsync(HttpClient client, Guid recipe)
    {
        static (string?, string?) Of(JsonElement r) => (r.GetProperty("photoUrl").GetString(), r.GetProperty("imageUrl").GetString());
        var one = Of(await client.GetFromJsonAsync<JsonElement>($"/api/recipes/{recipe}", Ct));
        var all = await client.GetFromJsonAsync<JsonElement>("/api/recipes", Ct);
        Assert.Equal(one, Of(all.EnumerateArray().Single(r => r.GetProperty("id").GetGuid() == recipe)));
        return one;
    }
}
