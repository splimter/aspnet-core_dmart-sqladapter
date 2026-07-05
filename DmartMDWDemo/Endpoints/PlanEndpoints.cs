using Dmart.SqlAdapter;
using DmartMDWDemo.Extensions;
using DmartMDWDemo.Services;

namespace DmartMDWDemo.Endpoints;

public static class PlanEndpoints
{
    public static RouteGroupBuilder MapPlanEndpoints(this RouteGroupBuilder group)
    {
        // List every plan record bound to the caller's msisdn (active +
        // inactive history). No upstream equivalent in oodi_middleware —
        // the legacy /api/plan/user-plan only returned the current MyPlan;
        // this endpoint surfaces the full plan-row trail dmart now stores.
        // Response shape is List<Subscription> — entry metadata + typed
        // Plan body — so client code gets IntelliSense over plan_status,
        // plan_ref, etc., instead of hand-parsing raw JSONB.
        group.MapGet("/me/plans",
            async (HttpContext ctx, DmartSqlAdapter sql, PlanService plans) =>
            {
                var me = ctx.GetActor();
                if (string.IsNullOrEmpty(me)) return Results.Unauthorized();
                var user = await sql.LoadUserMetaAsync(me, actor: me);
                if (user is null) return Results.NotFound();
                if (string.IsNullOrEmpty(user.Msisdn))
                    return Results.UnprocessableEntity(new { error = "user_has_no_msisdn" });

                var subs = await plans.QueryUserPlansAsync(me, user.Msisdn, activeOnly: false);
                return Results.Ok(new { msisdn = user.Msisdn, count = subs.Count, plans = subs });
            });

        // Return the caller's current subscription — the ACTIVE plan record
        // for their msisdn. 404 when no active plan exists. Functional
        // counterpart to oodi_middleware's GET /api/plan/user-plan, but the
        // shape is a typed Subscription (entry meta + parsed Plan body),
        // not MyPlan.
        group.MapGet("/me/subscription",
            async (HttpContext ctx, DmartSqlAdapter sql, PlanService plans) =>
            {
                var me = ctx.GetActor();
                if (string.IsNullOrEmpty(me)) return Results.Unauthorized();
                var user = await sql.LoadUserMetaAsync(me, actor: me);
                if (user is null) return Results.NotFound();
                if (string.IsNullOrEmpty(user.Msisdn))
                    return Results.UnprocessableEntity(new { error = "user_has_no_msisdn" });

                var subs = await plans.QueryUserPlansAsync(me, user.Msisdn, activeOnly: true);
                return subs.Count == 0
                    ? Results.NotFound(new { error = "no_active_subscription", msisdn = user.Msisdn })
                    : Results.Ok(subs[0]);
            });

        return group;
    }
}
