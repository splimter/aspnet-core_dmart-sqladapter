using Dmart.SqlAdapter.Permissions;

namespace DmartMDWDemo.Middleware;

// Convert the SDK's permission-denied exception into a clean 403 response.
// Pattern is documented in Dmart.SqlAdapter/README.md § RBAC enforcement.
public sealed class PermissionDeniedMiddleware
{
    private readonly RequestDelegate _next;

    public PermissionDeniedMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await _next(ctx);
        }
        catch (DmartPermissionDeniedException ex)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new
            {
                error = "permission_denied",
                actor = ex.Actor,
                action = ex.Action,
                space = ex.SpaceName,
                subpath = ex.Subpath,
                shortname = ex.Shortname,
                resource_type = ex.ResourceType,
            });
        }
    }
}
