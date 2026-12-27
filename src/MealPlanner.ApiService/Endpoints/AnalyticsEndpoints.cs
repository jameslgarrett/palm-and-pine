using MealPlanner.ApiService.Analytics;
using MealPlanner.Domain.Analytics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace MealPlanner.ApiService.Endpoints;

/// <summary>Counts how people use the app, for funnels and campaigns. Only there when the AppHost was started with ANALYTICS=true.</summary>
public static class AnalyticsEndpoints
{
    private const string Limit = "events";
    private const int MostPerMinute = 600;   // of everybody together. Nobody has to sign in for this, so there has to be an end to it
    private const int MostBytes = 2_000;

    public static bool CountsVisits(this IConfiguration configuration) => configuration["Analytics:Enabled"] == "true";

    public static IServiceCollection AddVisits(this IServiceCollection services) => services
        .AddSingleton<VisitQueue>()
        .AddHostedService<VisitSender>()
        .AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddFixedWindowLimiter(Limit, window => (window.PermitLimit, window.Window) = (MostPerMinute, TimeSpan.FromMinutes(1)));
        });

    /// <param name="Event">Nothing for a page that was opened.</param>
    public sealed record VisitDto(string? Visitor, string? Page, string? Event, string? Detail, Campaign? Campaign);

    public sealed record VisitorDto(string? Visitor);

    /// <summary>
    /// For people without a sign-in too, because a funnel starts before they have one. It never looks at who is signed in, and leaves
    /// their address out.
    /// </summary>
    public static IEndpointRouteBuilder MapVisits(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/events", (VisitDto dto, HttpContext ctx, VisitQueue queue, TimeProvider time) =>
        {
            var visit = new Visit(dto.Visitor ?? "", dto.Page ?? "", dto.Event, dto.Detail, dto.Campaign, ctx.Request.Headers.UserAgent.ToString(), time.GetUtcNow());
            if (visit.Problem() is { } problem) return Results.Problem(problem, statusCode: StatusCodes.Status400BadRequest);
            queue.Add(visit);
            return Results.Accepted();
        }).AllowAnonymous().RequireRateLimiting(Limit).WithMetadata(new RequestSizeLimitAttribute(MostBytes));

        // A POST although it changes nothing, so the visitor's number is in no address, and not in the logs and traces either.
        app.MapPost("/api/versions", async (VisitorDto dto, Versions versions, CancellationToken ct) =>
            Visit.IsVisitor(dto.Visitor) ? Results.Ok(await versions.ForAsync(dto.Visitor!, ct)) : Results.Problem(Visit.VisitorRule, statusCode: StatusCodes.Status400BadRequest)
        ).AllowAnonymous().RequireRateLimiting(Limit).WithMetadata(new RequestSizeLimitAttribute(MostBytes));
        return app;
    }
}
