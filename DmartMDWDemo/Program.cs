using DmartMDWDemo.Endpoints;
using DmartMDWDemo.Extensions;
using DmartMDWDemo.Middleware;
using DmartMDWDemo.OpenApi;

// =====================================================================
// DmartMDWDemo — minimal ASP.NET Core 10 host demonstrating direct
// integration with a dmart Postgres database via the Dmart.SqlAdapter
// SDK. JWT validation is wired to match the csdmart server (HS256,
// zero clock skew, NameClaimType=sub) so a token issued by a live
// dmart server authenticates demo requests verbatim.
//
// See README.md for the end-to-end walkthrough.
// =====================================================================

var builder = WebApplication.CreateSlimBuilder(args);

builder.Services.AddDmart(builder.Configuration);
builder.Services.AddOpenApi(options =>
{
    // Adds the Bearer security scheme + per-operation requirement so the
    // Swagger UI "Authorize" button shows up and injects the token.
    options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // OpenAPI spec at /openapi/v1.json (built-in via Microsoft.AspNetCore.
    // OpenApi). Swagger UI is layered on top — it only renders the doc,
    // doesn't generate one. Visit /swagger for the interactive explorer.
    app.MapOpenApi();
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "DmartMDWDemo v1");
        o.RoutePrefix = "swagger";
    });
}

app.UseMiddleware<PermissionDeniedMiddleware>();
app.UseAuthentication();
app.UseAuthorization();

app.MapDmartApi();

app.Run();
