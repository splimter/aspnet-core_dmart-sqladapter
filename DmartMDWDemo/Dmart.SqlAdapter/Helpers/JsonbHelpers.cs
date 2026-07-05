using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Dmart.SqlAdapter.Helpers;

// JSONB read/write helpers used at the SQL boundary.
//
// dmart's schema stores most loose / variant data in JSONB columns (acl, tags,
// relationships, payload, displayname, description, roles, groups, ...). The
// server side has full source-gen JsonSerializerContext support; this module
// is host-agnostic so we lean on reflection-based serialization.
//
// AOT note: reflection-based STJ defeats AOT trimming. Consumers that need
// AOT support should pass their own JsonSerializerOptions with a
// JsonTypeInfoResolver — these helpers accept that path.

public static class JsonbHelpers
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public static T? ReadJsonb<T>(this NpgsqlDataReader r, int ordinal,
        JsonSerializerOptions? options = null) where T : class
    {
        if (r.IsDBNull(ordinal)) return null;
        var raw = r.GetString(ordinal);
        if (string.IsNullOrEmpty(raw) || raw == "null") return null;
        return JsonSerializer.Deserialize<T>(raw, options ?? DefaultOptions);
    }

    public static NpgsqlParameter ToJsonbParameter<T>(string name, T? value,
        JsonSerializerOptions? options = null)
    {
        var p = new NpgsqlParameter(name, NpgsqlDbType.Jsonb);
        p.Value = value is null
            ? DBNull.Value
            : JsonSerializer.Serialize(value, options ?? DefaultOptions);
        return p;
    }
}
