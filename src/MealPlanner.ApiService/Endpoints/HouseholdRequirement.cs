using MealPlanner.Domain.Tenancy;

namespace MealPlanner.ApiService.Endpoints;

public static class HouseholdRequirement
{
    /// <summary>
    /// For addresses about a household: needs a signed-in user (401) who is a member of one (403). Without the second check
    /// the database would show nothing either, but things could be saved that belong to nobody.
    /// </summary>
    public static RouteGroupBuilder RequireHousehold(this RouteGroupBuilder group) =>
        group.RequireAuthorization().AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<ITenantContext>().HasTenant
                ? await next(context)
                : Results.Problem("This account is not a member of a household.", statusCode: StatusCodes.Status403Forbidden));
}
