using Aspire.Hosting.ApplicationModel;
using MealPlanner.Domain.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

/// <summary>
/// For a master admin who forgot their password, so nobody can make them a link in the app. Whoever can open the Aspire dashboard
/// runs the app on their own computer, and may choose a new one: in the dashboard, or in a terminal with
/// <c>aspire resource apiservice password-link --email admin@home.local</c>.
/// </summary>
internal static class PasswordLinkCommand
{
    public static IResourceBuilder<T> WithPasswordLinkCommand<T>(this IResourceBuilder<T> api, IResourceBuilder<IResourceWithConnectionString> database, int webPort)
        where T : IResource =>
        api.WithCommand("password-link", "Reset a Password", async context =>
        {
            var connectionString = await database.Resource.GetConnectionStringAsync(context.CancellationToken)
                ?? throw new InvalidOperationException("The database has no address yet.");
            await using var db = new AppIdentityDbContext(new DbContextOptionsBuilder<AppIdentityDbContext>().UseNpgsql(connectionString).Options);
            return await PasswordLink.MakeAsync(db, context.Arguments.GetString("email"), ct: context.CancellationToken) is { } made
                ? CommandResults.Success("Open this link within a day to choose a new password. It works once.",
                    $"http://localhost:{webPort}/new-password#{made.Token}", CommandResultFormat.Text, displayImmediately: true)
                : CommandResults.Failure("Nobody signs in with this email address.");
        },
        new CommandOptions
        {
            Description = "Makes a link to choose a new password for somebody who forgot theirs. The old one works until then.",
            IconName = "Key",
            Arguments =
            [
                new InteractionInput { Name = "email", Label = "Email", InputType = InputType.Text, Required = true, Placeholder = "admin@home.local", Description = "What they sign in with." },
            ],
            // The API makes the tables when it starts, so there are no accounts before it is healthy.
            UpdateState = context => context.ResourceSnapshot.HealthStatus == HealthStatus.Healthy ? ResourceCommandState.Enabled : ResourceCommandState.Disabled,
        });
}
