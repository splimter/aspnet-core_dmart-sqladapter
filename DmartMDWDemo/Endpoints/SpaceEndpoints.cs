using Dmart.SqlAdapter;
using Dmart.SqlAdapter.Models;
using DmartMDWDemo.Extensions;

namespace DmartMDWDemo.Endpoints;

public static class SpaceEndpoints
{
    public static RouteGroupBuilder MapSpaceEndpoints(this RouteGroupBuilder group)
    {
        // List spaces visible to the caller.
        group.MapGet("/spaces", async (HttpContext ctx, DmartSqlAdapter sql) =>
            Results.Ok(await sql.GetSpacesAsync(actor: ctx.GetActor())));

        // Paged query — rows the actor can't see are silently filtered.
        group.MapGet("/query/{space}/{subpath}",
            async (HttpContext ctx, string space, string subpath,
                int? limit, int? offset, DmartSqlAdapter sql) =>
            {
                var (total, records) = await sql.QueryAsync(new DmartQuery
                {
                    SpaceName = space,
                    Subpath = "/" + subpath.Replace('|', '/'),
                    Limit = limit is > 0 ? limit.Value : 20,
                    Offset = offset ?? 0,
                }, actor: ctx.GetActor());
                return Results.Ok(new { total, records });
            });

        return group;
    }
}
