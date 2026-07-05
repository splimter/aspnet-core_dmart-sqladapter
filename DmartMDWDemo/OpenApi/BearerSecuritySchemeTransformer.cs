using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace DmartMDWDemo.OpenApi;

// Teaches the generated OpenAPI document about JWT bearer auth so Swagger
// UI renders the "Authorize" button. The user pastes a dmart JWT once,
// and Swagger sends "Authorization: Bearer <token>" on every request to
// an operation that declares the scheme.
//
// Security is attached to every operation in the document because every
// /dmart/* route is gated by RequireAuthorization() at the route-group
// level (see Endpoints/DmartApiExtensions.cs). The /openapi/* and
// /swagger/* paths aren't part of the document itself, so leaving the
// blanket apply in place doesn't lock those down.
public sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    private const string SchemeId = "Bearer";

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeId] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description =
                "Paste a dmart-issued JWT here (no 'Bearer ' prefix — Swagger adds it). " +
                "Mint one via the dmart server's /user/login, or with PyJWT against the " +
                "same JwtSecret the demo's appsettings.json carries.",
        };

        var requirement = new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference(SchemeId, document, null)] = new List<string>(),
        };

        foreach (var path in document.Paths.Values)
        {
            foreach (var operation in path.Operations!.Values)
            {
                operation.Security ??= new List<OpenApiSecurityRequirement>();
                operation.Security.Add(requirement);
            }
        }

        return Task.CompletedTask;
    }
}
