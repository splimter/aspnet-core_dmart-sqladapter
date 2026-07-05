using Dmart.SqlAdapter;
using Dmart.SqlAdapter.Models;
using DmartMDWDemo.Models;

namespace DmartMDWDemo.Services;

// Reads from the `subscription` space's `plans` subpath using oodi_backend's
// schema (plan_status, plan_ref, plan_type, …; see
// WECAN_BE_sample_export/dmart/spaces/subscription/schema/plan.json).
//
// Goes through DmartSqlAdapter.QueryAsync only — no raw SQL — so RBAC,
// query-policy filtering, and subpath normalization are handled inside the
// SDK exactly the way the dmart HTTP API does. The filters ride in via the
// search mini-language:
//
//   @msisdn:<value>                       — owner-side join: resolves to
//                                           "plans whose owner is a user
//                                           with this msisdn" (msisdn lives
//                                           on `users`, not `entries`).
//   @payload.body.plan_status:ACTIVE      — jsonb predicate inside the plan
//                                           body.
public sealed class PlanService
{
    private const string SubscriptionSpace = "subscription";
    private const string PlansSubpath = "/plans";
    private const string PlanSchema = "plan";

    private readonly DmartSqlAdapter _sql;

    public PlanService(DmartSqlAdapter sql)
    {
        _sql = sql;
    }

    public async Task<List<Subscription>> QueryUserPlansAsync(
        string actor, string msisdn, bool activeOnly, CancellationToken ct = default)
    {
        var search = activeOnly
            ? $"@payload.body.msisdn:{msisdn} @payload.body.plan_status:ACTIVE"
            : $"@payload.body.msisdn:{msisdn}";
        Console.WriteLine($"Querying plans: {search}");
        var (_, rows) = await _sql.QueryAsync(new DmartQuery
        {
            SpaceName = SubscriptionSpace,
            Subpath = PlansSubpath,
            FilterSchemaName = PlanSchema,
            Search = search,
            SortBy = "updated_at",
            SortType = "descending",
        }, actor, ct).ConfigureAwait(false);

        return rows.Select(Subscription.FromEntry).ToList();
    }
}
