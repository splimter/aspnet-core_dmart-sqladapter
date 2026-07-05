using System.Text;
using Dmart.SqlAdapter;

namespace DmartMDWDemo.Configuration;

// Mirrors csdmart/Config/DmartSettings.cs:12-44 so the demo's
// appsettings.json keys match the upstream server verbatim. Converts to
// the SDK's DmartDbOptions at boot.
public sealed class DmartConfig
{
    // Database
    public string DatabaseHost { get; set; } = "localhost";
    public int DatabasePort { get; set; } = 5432;
    public string DatabaseUsername { get; set; } = "dmart";
    public string DatabasePassword { get; set; } = "";
    public string DatabaseName { get; set; } = "dmart";
    public int DatabasePoolSize { get; set; } = 10;
    public int DatabaseMaxOverflow { get; set; } = 10;
    public int DatabasePoolTimeout { get; set; } = 30;
    public int DatabasePoolRecycle { get; set; } = 1800;
    public string? PostgresConnection { get; set; }

    // JWT
    public string JwtSecret { get; set; } = "";
    public string JwtIssuer { get; set; } = "dmart";
    public string JwtAudience { get; set; } = "dmart";
    public int JwtAccessExpires { get; set; } = 3600;
    public int JwtRefreshDays { get; set; } = 30;

    public DmartDbOptions ToDmartDbOptions() => new()
    {
        ConnectionString = PostgresConnection,
        Host = DatabaseHost,
        Port = DatabasePort,
        Username = DatabaseUsername,
        Password = DatabasePassword,
        Database = DatabaseName,
        PoolSize = DatabasePoolSize,
        MaxOverflow = DatabaseMaxOverflow,
        PoolTimeout = DatabasePoolTimeout,
        PoolRecycle = DatabasePoolRecycle,
    };

    public void Validate()
    {
        // Same floor csdmart/Config/DmartSettingsValidator.cs enforces:
        // HS256 requires a 32+ byte key.
        if (Encoding.UTF8.GetByteCount(JwtSecret) < 32)
            throw new InvalidOperationException(
                "Dmart:JwtSecret must be at least 32 bytes (HS256 signing key).");
        if (JwtAccessExpires <= 0)
            throw new InvalidOperationException("Dmart:JwtAccessExpires must be > 0.");
        if (string.IsNullOrEmpty(PostgresConnection) && string.IsNullOrEmpty(DatabaseHost))
            throw new InvalidOperationException(
                "Dmart: either PostgresConnection or DatabaseHost must be set.");
    }
}
