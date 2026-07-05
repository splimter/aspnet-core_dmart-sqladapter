namespace DmartMDWDemo.Endpoints;

public static class DmartApiExtensions
{
    // Mounts every /dmart/* route under a single RouteGroupBuilder that
    // RequiresAuthorization, so individual endpoint files don't have to
    // repeat the auth requirement on every map call.
    public static IEndpointRouteBuilder MapDmartApi(this IEndpointRouteBuilder app)
    {
        var dmart = app.MapGroup("/dmart").RequireAuthorization();

        dmart.MapSpaceEndpoints();
        dmart.MapEntryEndpoints();
        dmart.MapUserEndpoints();
        dmart.MapPlanEndpoints();

        return app;
    }
}
