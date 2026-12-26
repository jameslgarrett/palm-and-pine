using System.Net.Http.Headers;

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

    // ---- Helpers ----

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
