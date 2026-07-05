using System.Text;
using Dmart.SqlAdapter;
using Dmart.SqlAdapter.Permissions;
using DmartMDWDemo.Configuration;
using DmartMDWDemo.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace DmartMDWDemo.Extensions;

public static class ServiceCollectionExtensions
{
    // Bind the "Dmart" section, validate, and register every dependency
    // the demo needs against the dmart Postgres database: connection
    // factory, permission engine, SQL adapter, and the plan-service that
    // sits on top of them. JWT bearer auth is wired with the same
    // validation parameters the csdmart server uses (HS256, zero clock
    // skew, NameClaimType=sub).
    public static IServiceCollection AddDmart(
        this IServiceCollection services, IConfiguration configuration)
    {
        var cfg = new DmartConfig();
        configuration.GetSection("Dmart").Bind(cfg);
        cfg.Validate();
        services.AddSingleton(cfg);

        // Singletons across the board — the adapter is stateless and
        // thread-safe; pooling lives inside Npgsql.
        services.AddSingleton(_ => new DmartDb(cfg.ToDmartDbOptions()));
        services.AddSingleton<PermissionEngine>(sp =>
            new PermissionEngine(sp.GetRequiredService<DmartDb>()));
        services.AddSingleton<DmartSqlAdapter>(sp =>
            new DmartSqlAdapter(
                sp.GetRequiredService<DmartDb>(),
                jsonOptions: null,
                engine: sp.GetRequiredService<PermissionEngine>()));

        services.AddSingleton<PlanService>();

        AddDmartJwtAuthentication(services, cfg);

        return services;
    }

    // Validation parameters mirror csdmart/Auth/JwtBearerSetup.cs so a token
    // issued by a live csdmart server authenticates against the demo verbatim.
    // Note: this demo intentionally does NOT replicate csdmart's session-row
    // check (csdmart/Auth/JwtBearerSetup.cs:77-120) — token signature /
    // issuer / audience / lifetime is the validation surface here. Add that
    // hook in your own deployment if you need session revocation.
    private static void AddDmartJwtAuthentication(
        IServiceCollection services, DmartConfig cfg)
    {
        var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        var isDev = env == "Development" || env == "Testing";
        var signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg.JwtSecret));

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // csdmart parity — without these, .NET 9+'s JsonWebTokenHandler
                // silently maps the `sub` claim to nameidentifier, so the
                // NameClaimType="sub" lookup below finds nothing and the
                // principal's Name comes back null. Tokens that validate
                // cryptographically then still fail authorization further down.
                options.MapInboundClaims = false;
                // In Dev, surface the *real* reason auth fails in the 401 body
                // (e.g. "audience invalid", "signature does not match"). Off
                // outside Dev to avoid leaking secret-shaped error text.
                options.IncludeErrorDetails = isDev;
                options.RequireHttpsMetadata = !isDev;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = cfg.JwtIssuer,
                    ValidateAudience = true,
                    ValidAudience = cfg.JwtAudience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = signingKey,
                    // .NET 9+'s JsonWebTokenHandler looks keys up by kid; the
                    // tokens csdmart hand-rolls have no kid, so we always
                    // return the symmetric key directly. Matches csdmart's
                    // JwtBearerSetup.cs:46-49.
                    IssuerSigningKeys = new[] { signingKey },
                    IssuerSigningKeyResolver = (_, _, _, _) => new[] { signingKey },
                    ClockSkew = TimeSpan.Zero,
                    NameClaimType = "sub",
                };
            });
        services.AddAuthorization();
    }
}
