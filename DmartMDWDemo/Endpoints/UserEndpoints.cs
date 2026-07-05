using Dmart.SqlAdapter;
using DmartMDWDemo.Extensions;
using DmartMDWDemo.Models;

namespace DmartMDWDemo.Endpoints;

public static class UserEndpoints
{
    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder group)
    {
        // Return the caller's own profile (curated projection of the user
        // row — no password / roles / groups / acl / query_policies leak).
        group.MapGet("/me", async (HttpContext ctx, DmartSqlAdapter sql) =>
        {
            var me = ctx.GetActor();
            if (string.IsNullOrEmpty(me)) return Results.Unauthorized();
            var user = await sql.LoadUserMetaAsync(me, actor: me);
            return user is null
                ? Results.NotFound()
                : Results.Ok(UserProfile.FromUser(user));
        });

        // Load any user's metadata (gated by the SDK — only privileged actors
        // or the user themselves get a 200).
        group.MapGet("/user/{shortname}",
            async (HttpContext ctx, string shortname, DmartSqlAdapter sql) =>
            {
                var user = await sql.LoadUserMetaAsync(shortname, actor: ctx.GetActor());
                return user is null ? Results.NotFound() : Results.Ok(user);
            });

        return group;
    }
}
