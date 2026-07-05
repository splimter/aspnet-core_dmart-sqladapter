using Dmart.SqlAdapter;
using Dmart.SqlAdapter.Models;
using DmartMDWDemo.Extensions;

namespace DmartMDWDemo.Endpoints;

public static class EntryEndpoints
{
    public static RouteGroupBuilder MapEntryEndpoints(this RouteGroupBuilder group)
    {
        // Load a single entry. Subpath is `|`-separated (path-friendly).
        group.MapGet("/entry/{space}/{subpath}/{shortname}",
            async (HttpContext ctx, string space, string subpath, string shortname,
                DmartSqlAdapter sql) =>
            {
                var entry = await sql.LoadAsync(
                    space, "/" + subpath.Replace('|', '/'), shortname,
                    actor: ctx.GetActor());
                return entry is null ? Results.NotFound() : Results.Ok(entry);
            });

        // Upsert an entry. SaveAsync gates as "create" or "update" depending on
        // whether the row exists, matching the dmart API.
        group.MapPost("/entry",
            async (HttpContext ctx, DmartEntry entry, DmartSqlAdapter sql) =>
            {
                await sql.SaveAsync(entry, actor: ctx.GetActor());
                return Results.Created(
                    $"/dmart/entry/{entry.SpaceName}/{entry.Subpath.TrimStart('/').Replace('/', '|')}/{entry.Shortname}",
                    entry);
            });

        // Delete an entry by locator. Returns 404 when the row doesn't exist,
        // 403 when the actor lacks permission, 204 on success.
        group.MapDelete("/entry/{space}/{subpath}/{shortname}",
            async (HttpContext ctx, string space, string subpath, string shortname,
                DmartResourceType? type, DmartSqlAdapter sql) =>
            {
                var deleted = await sql.DeleteAsync(new DmartLocator
                {
                    SpaceName = space,
                    Subpath = "/" + subpath.Replace('|', '/'),
                    Shortname = shortname,
                    ResourceType = type ?? DmartResourceType.Content,
                }, actor: ctx.GetActor());
                return deleted ? Results.NoContent() : Results.NotFound();
            });

        return group;
    }
}
