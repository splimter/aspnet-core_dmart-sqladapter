using System.Globalization;
using System.Text;
using System.Text.Json;
using Dmart.SqlAdapter.Helpers;
using Dmart.SqlAdapter.Models;
using Dmart.SqlAdapter.Permissions;
using Npgsql;
using NpgsqlTypes;

namespace Dmart.SqlAdapter;

// Direct PostgreSQL access to a dmart-managed database.
//
// This is the C# equivalent of dmart Python's `data_adapters/sql_adapter.py`.
// The method surface deliberately mirrors the Python adapter (Load, Save,
// Create, Update, Delete, Move, Query, IsEntryExist, FetchSpace, GetSpaces,
// LoadUserMeta, GetUserPermissions, InitializeSpaces) so a Python developer
// reading dmart's sources finds the same names with the same semantics.
//
// RBAC enforcement
// ----------------
// When the adapter is constructed with a PermissionEngine, every public
// method takes an `actor` shortname and is gated by the same role / ACL /
// query-policy contract that dmart's HTTP API enforces. Methods throw
// DmartPermissionDeniedException on a deny outcome — except QueryAsync,
// which silently filters unauthorized rows out (matching the API: the
// caller sees an empty page rather than an exception).
//
// When the adapter is constructed WITHOUT an engine, no RBAC is applied —
// "system context" mode for ETL, migrations, and other trusted callers.
// An explicit toggle, not an accident: the constructor that omits the
// engine is plainly different from the one that takes it.
//
// What it is NOT
// --------------
//   - AOT-friendly. JSONB serialization uses reflection-based STJ. Consumers
//     that need AOT should supply their own JsonSerializerOptions with a
//     source-gen JsonTypeInfoResolver.
//   - A schema validator. JSON Schema enforcement, workflow transitions,
//     and plugin dispatch live in the dmart server — calls that need those
//     should still go through the HTTP API.
public sealed class DmartSqlAdapter
{
    private readonly DmartDb _db;
    private readonly JsonSerializerOptions _json;
    private readonly PermissionEngine? _engine;

    public DmartSqlAdapter(DmartDb db, JsonSerializerOptions? jsonOptions = null,
        PermissionEngine? engine = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        _json = jsonOptions ?? new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        _engine = engine;
    }

    public DmartSqlAdapter(string connectionString)
        : this(new DmartDb(connectionString)) { }

    // Convenience constructor: builds the engine off the same Db so callers
    // don't have to wire it themselves. RBAC is ON.
    public static DmartSqlAdapter WithRbac(DmartDb db, JsonSerializerOptions? jsonOptions = null)
    {
        var json = jsonOptions ?? new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };
        var engine = new PermissionEngine(db, json);
        return new DmartSqlAdapter(db, json, engine);
    }

    public DmartDb Db => _db;
    public PermissionEngine? Engine => _engine;
    public bool RbacEnabled => _engine is not null;

    // ---------------------------------------------------------------------
    // Entry: load / save / update / create / delete / move
    // ---------------------------------------------------------------------

    private const string EntryColumns = """
        uuid, shortname, space_name, subpath, is_active, slug,
        displayname, description, tags, created_at, updated_at,
        owner_shortname, owner_group_shortname, acl, payload, relationships,
        last_checksum_history, resource_type,
        state, is_open, workflow_shortname, collaborators,
        resolution_reason, query_policies
        """;

    public async Task<DmartEntry?> LoadAsync(string spaceName, string subpath, string shortname,
        DmartResourceType? resourceType = null, string? actor = null, CancellationToken ct = default)
    {
        subpath = DmartLocator.NormalizeSubpath(subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        var sql = $"SELECT {EntryColumns} FROM entries WHERE space_name=$1 AND subpath=$2 AND shortname=$3";
        if (resourceType.HasValue) sql += " AND resource_type=$4";

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.Add(new() { Value = spaceName });
        cmd.Parameters.Add(new() { Value = subpath });
        cmd.Parameters.Add(new() { Value = shortname });
        if (resourceType.HasValue) cmd.Parameters.Add(new() { Value = EnumWire(resourceType.Value) });

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            // Python fallback: when type filter misses, retry without it. The
            // entries UNIQUE constraint is (shortname, space_name, subpath),
            // so resource_type is redundant for uniqueness.
            if (!resourceType.HasValue) return null;
            return await LoadAsync(spaceName, subpath, shortname, null, actor, ct).ConfigureAwait(false);
        }
        var entry = HydrateEntry(reader);

        // RBAC: after loading the row, check `view` with the resource context
        // so own/is_active conditions resolve correctly. Mirrors the dmart
        // API handler — load → check → return.
        if (_engine is not null)
        {
            await _engine.RequireAsync(actor, "view", new DmartLocator
            {
                SpaceName = entry.SpaceName,
                Subpath = entry.Subpath,
                Shortname = entry.Shortname,
                ResourceType = entry.ResourceType,
            }, ResourceContext.FromEntry(entry), null, ct).ConfigureAwait(false);
        }
        return entry;
    }

    public Task<DmartEntry?> LoadOrNoneAsync(DmartLocator locator, string? actor = null, CancellationToken ct = default)
        => LoadAsync(locator.SpaceName, locator.Subpath, locator.Shortname, locator.ResourceType, actor, ct);

    public async Task<DmartEntry?> GetEntryByCriteriaAsync(IReadOnlyDictionary<string, object?> criteria,
        string? actor = null, CancellationToken ct = default)
    {
        if (criteria.Count == 0) return null;
        var sb = new StringBuilder($"SELECT {EntryColumns} FROM entries WHERE ");
        var parts = new List<string>();
        var values = new List<object?>();
        var i = 1;
        foreach (var kv in criteria)
        {
            parts.Add($"{Quote(kv.Key)} = ${i.ToString(CultureInfo.InvariantCulture)}");
            values.Add(kv.Value);
            i++;
        }
        sb.Append(string.Join(" AND ", parts));
        sb.Append(" LIMIT 1");

        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sb.ToString(), conn);
        foreach (var v in values) cmd.Parameters.Add(new() { Value = v ?? DBNull.Value });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var entry = HydrateEntry(reader);

        // RBAC: drop the row if the actor can't view it. Matches QueryAsync's
        // "filter, don't throw" behavior — criteria lookups are search-like.
        if (_engine is not null)
        {
            var allowed = await _engine.CanAsync(actor, "view", new DmartLocator
            {
                SpaceName = entry.SpaceName,
                Subpath = entry.Subpath,
                Shortname = entry.Shortname,
                ResourceType = entry.ResourceType,
            }, ResourceContext.FromEntry(entry), null, ct).ConfigureAwait(false);
            if (!allowed) return null;
        }
        return entry;
    }

    public async Task SaveAsync(DmartEntry entry, string? actor = null, CancellationToken ct = default)
    {
        if (_engine is not null)
        {
            // Save is upsert — gate as "update" when the row exists, else "create".
            var exists = await IsEntryExistRawAsync(entry.SpaceName, entry.Subpath, entry.Shortname, ct).ConfigureAwait(false);
            var action = exists ? "update" : "create";
            ResourceContext? ctx = null;
            if (exists)
            {
                var existing = await LoadRawAsync(entry.SpaceName, entry.Subpath, entry.Shortname, ct).ConfigureAwait(false);
                if (existing is not null) ctx = ResourceContext.FromEntry(existing);
            }
            await _engine.RequireAsync(actor, action, LocatorFor(entry), ctx, null, ct).ConfigureAwait(false);
        }
        await UpsertEntryInternalAsync(entry, ct).ConfigureAwait(false);
    }

    public async Task CreateAsync(DmartEntry entry, string? actor = null, CancellationToken ct = default)
    {
        if (await IsEntryExistRawAsync(entry.SpaceName, entry.Subpath, entry.Shortname, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException(
                $"Entry already exists: {entry.SpaceName}{entry.Subpath}/{entry.Shortname}");
        }
        if (_engine is not null)
            await _engine.RequireAsync(actor, "create", LocatorFor(entry), null, null, ct).ConfigureAwait(false);
        await UpsertEntryInternalAsync(entry, ct).ConfigureAwait(false);
    }

    public async Task UpdateAsync(DmartEntry entry, string? actor = null, CancellationToken ct = default)
    {
        var existing = await LoadRawAsync(entry.SpaceName, entry.Subpath, entry.Shortname, ct).ConfigureAwait(false);
        if (existing is null)
        {
            throw new InvalidOperationException(
                $"Entry does not exist: {entry.SpaceName}{entry.Subpath}/{entry.Shortname}");
        }
        if (_engine is not null)
            await _engine.RequireAsync(actor, "update", LocatorFor(entry),
                ResourceContext.FromEntry(existing), null, ct).ConfigureAwait(false);
        await UpsertEntryInternalAsync(entry, ct).ConfigureAwait(false);
    }

    public async Task<bool> DeleteAsync(DmartLocator locator, string? actor = null, CancellationToken ct = default)
    {
        if (_engine is not null)
        {
            var existing = await LoadRawAsync(locator.SpaceName, locator.Subpath, locator.Shortname, ct).ConfigureAwait(false);
            if (existing is null) return false;  // Nothing to delete — short-circuit, no permission check needed.
            await _engine.RequireAsync(actor, "delete", locator,
                ResourceContext.FromEntry(existing), null, ct).ConfigureAwait(false);
        }

        var subpath = DmartLocator.NormalizeSubpath(locator.Subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "DELETE FROM entries WHERE space_name=$1 AND subpath=$2 AND shortname=$3 AND resource_type=$4",
            conn);
        cmd.Parameters.Add(new() { Value = locator.SpaceName });
        cmd.Parameters.Add(new() { Value = subpath });
        cmd.Parameters.Add(new() { Value = locator.Shortname });
        cmd.Parameters.Add(new() { Value = EnumWire(locator.ResourceType) });
        var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return rows > 0;
    }

    public async Task<bool> MoveAsync(DmartLocator source, DmartLocator target,
        string? actor = null, CancellationToken ct = default)
    {
        if (_engine is not null)
        {
            // Move = delete-at-source + create-at-target, matching the dmart
            // API's permission requirement for /managed/request type=move.
            var existing = await LoadRawAsync(source.SpaceName, source.Subpath, source.Shortname, ct).ConfigureAwait(false);
            if (existing is null) return false;
            var srcCtx = ResourceContext.FromEntry(existing);
            await _engine.RequireAsync(actor, "delete", source, srcCtx, null, ct).ConfigureAwait(false);
            await _engine.RequireAsync(actor, "create", target, null, null, ct).ConfigureAwait(false);
        }

        var srcSubpath = DmartLocator.NormalizeSubpath(source.Subpath);
        var tgtSubpath = DmartLocator.NormalizeSubpath(target.Subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            UPDATE entries
               SET space_name = $4, subpath = $5, shortname = $6, updated_at = NOW()
             WHERE space_name = $1 AND subpath = $2 AND shortname = $3
            """, conn);
        cmd.Parameters.Add(new() { Value = source.SpaceName });
        cmd.Parameters.Add(new() { Value = srcSubpath });
        cmd.Parameters.Add(new() { Value = source.Shortname });
        cmd.Parameters.Add(new() { Value = target.SpaceName });
        cmd.Parameters.Add(new() { Value = tgtSubpath });
        cmd.Parameters.Add(new() { Value = target.Shortname });
        var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        return rows > 0;
    }

    public async Task<bool> IsEntryExistAsync(DmartLocator locator, string? actor = null, CancellationToken ct = default)
    {
        // Existence is treated as a "view" — if the actor can't see the row,
        // they shouldn't be able to probe its existence either.
        var exists = await IsEntryExistRawAsync(locator.SpaceName, locator.Subpath, locator.Shortname, ct).ConfigureAwait(false);
        if (!exists) return false;
        if (_engine is null) return true;

        var existing = await LoadRawAsync(locator.SpaceName, locator.Subpath, locator.Shortname, ct).ConfigureAwait(false);
        if (existing is null) return false;
        return await _engine.CanAsync(actor, "view", locator,
            ResourceContext.FromEntry(existing), null, ct).ConfigureAwait(false);
    }

    // ----- Raw helpers (bypass RBAC; for internal pre/post checks only) -----

    private async Task<bool> IsEntryExistRawAsync(string spaceName, string subpath, string shortname, CancellationToken ct)
    {
        subpath = DmartLocator.NormalizeSubpath(subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT 1 FROM entries WHERE space_name=$1 AND subpath=$2 AND shortname=$3 LIMIT 1", conn);
        cmd.Parameters.Add(new() { Value = spaceName });
        cmd.Parameters.Add(new() { Value = subpath });
        cmd.Parameters.Add(new() { Value = shortname });
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private async Task<DmartEntry?> LoadRawAsync(string spaceName, string subpath, string shortname, CancellationToken ct)
    {
        subpath = DmartLocator.NormalizeSubpath(subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            $"SELECT {EntryColumns} FROM entries WHERE space_name=$1 AND subpath=$2 AND shortname=$3", conn);
        cmd.Parameters.Add(new() { Value = spaceName });
        cmd.Parameters.Add(new() { Value = subpath });
        cmd.Parameters.Add(new() { Value = shortname });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? HydrateEntry(reader) : null;
    }

    private static DmartLocator LocatorFor(DmartEntry e) => new()
    {
        SpaceName = e.SpaceName,
        Subpath = e.Subpath,
        Shortname = e.Shortname,
        ResourceType = e.ResourceType,
    };

    // ---------------------------------------------------------------------
    // Query (paged search over entries)
    // ---------------------------------------------------------------------

    public async Task<(int Total, List<DmartEntry> Records)> QueryAsync(DmartQuery query,
        string? actor = null, CancellationToken ct = default)
    {
        // RBAC: build the actor's user-query-policy list. Empty list ⇒ no
        // visibility ⇒ short-circuit, matching Python's `if not sql_query_policies:
        // return (0, [])`. The engine being null means RBAC is OFF and the
        // policy list isn't applied — every row is candidate.
        List<string>? policies = null;
        if (_engine is not null)
        {
            policies = await _engine.BuildUserQueryPoliciesAsync(
                actor, query.SpaceName, query.Subpath, ct).ConfigureAwait(false);
            if (policies.Count == 0) return (0, new List<DmartEntry>());
        }

        var subpath = DmartLocator.NormalizeSubpath(query.Subpath);
        var where = new List<string> { "space_name = @space" };
        var pars = new List<NpgsqlParameter> { new("@space", query.SpaceName) };

        // Subpath: ExactSubpath=true → equality match only. Otherwise the
        // previous hierarchical match (self + children). Mirrors
        // QueryHelper.BuildWhereClause:36-45.
        if (query.ExactSubpath)
        {
            where.Add("subpath = @subpath");
            pars.Add(new("@subpath", subpath));
        }
        else if (subpath != "/")
        {
            where.Add("(subpath = @subpath OR subpath LIKE @subpath_prefix)");
            pars.Add(new("@subpath", subpath));
            pars.Add(new("@subpath_prefix", subpath + "/%"));
        }

        if (query.Filter is { Count: > 0 })
        {
            var ph = string.Join(",", query.Filter.Select((_, idx) => $"@rt{idx}"));
            where.Add($"resource_type IN ({ph})");
            for (var i = 0; i < query.Filter.Count; i++)
                pars.Add(new($"@rt{i}", EnumWire(query.Filter[i])));
        }

        if (query.FilterShortnames is { Count: > 0 })
        {
            var ph = string.Join(",", query.FilterShortnames.Select((_, idx) => $"@sn{idx}"));
            where.Add($"shortname IN ({ph})");
            for (var i = 0; i < query.FilterShortnames.Count; i++)
                pars.Add(new($"@sn{i}", query.FilterShortnames[i]));
        }

        // Schema filter: prefer plural FilterSchemaNames when set, otherwise
        // honor the legacy singular FilterSchemaName. Mirrors
        // QueryHelper.BuildWhereClause:67-79.
        if (query.FilterSchemaNames is { Count: > 0 })
        {
            var ph = string.Join(",", query.FilterSchemaNames.Select((_, idx) => $"@schema{idx}"));
            where.Add($"payload->>'schema_shortname' IN ({ph})");
            for (var i = 0; i < query.FilterSchemaNames.Count; i++)
                pars.Add(new($"@schema{i}", query.FilterSchemaNames[i]));
        }
        else if (query.FilterSchemaName is { Length: > 0 })
        {
            where.Add("payload->>'schema_shortname' = @schema");
            pars.Add(new("@schema", query.FilterSchemaName));
        }

        // Tag filter: jsonb array overlap (`?|` operator). Mirrors
        // QueryHelper.BuildWhereClause:81-89.
        if (query.FilterTags is { Count: > 0 })
        {
            where.Add("tags ?| @tags");
            pars.Add(new("@tags", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
            {
                Value = query.FilterTags.ToArray(),
            });
        }

        if (query.FromDate.HasValue) { where.Add("created_at >= @from"); pars.Add(new("@from", query.FromDate.Value)); }
        if (query.ToDate.HasValue)   { where.Add("created_at <= @to");   pars.Add(new("@to", query.ToDate.Value)); }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // Full port of csdmart's RediSearch-style search expression:
            // selectors (`@field:v`), negation, alternations, ranges,
            // comparisons, payload paths (incl. arrays), and plain-word
            // free text. See Helpers/SearchExpressionParser.cs for the
            // grammar and per-shape SQL emission.
            var parsed = Helpers.SearchExpressionParser.Parse(query.Search, pars.Count);
            foreach (var clause in parsed.Clauses) where.Add(clause);
            foreach (var p in parsed.Parameters) pars.Add(p);
        }

        var whereClause = new StringBuilder(string.Join(" AND ", where));

        // RBAC: append the per-row visibility clause. Stays a no-op when
        // _engine is null OR actor is null — same short-circuit as the
        // server's QueryHelper.AppendAclFilter.
        if (_engine is not null && actor is not null)
        {
            PermissionFilter.Append(whereClause, pars, actor, "entries", policies);
        }

        var whereClauseStr = whereClause.ToString();

        // Total first (lets the caller render pagination without re-issuing
        // the query). Callers that don't need a total can set
        // query.RetrieveTotal=false — useful for endless-scroll UIs that
        // would otherwise pay for an unnecessary COUNT(*) per page. Null
        // → defaults to true (existing behavior); only an explicit false
        // skips. Mirrors csdmart Query.RetrieveTotal semantics.
        var total = 0;
        if (query.RetrieveTotal is not false)
        {
            await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand($"SELECT COUNT(*) FROM entries WHERE {whereClauseStr}", conn);
            foreach (var p in pars) cmd.Parameters.Add(Clone(p));
            var raw = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            total = raw is long l ? (int)l : Convert.ToInt32(raw, CultureInfo.InvariantCulture);
        }

        var records = new List<DmartEntry>(query.Limit);
        {
            var orderBy = string.IsNullOrEmpty(query.SortBy) ? "created_at" : Quote(query.SortBy!);
            var orderDir = string.Equals(query.SortType, "ascending", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
            var sql = $"""
                SELECT {EntryColumns} FROM entries
                 WHERE {whereClauseStr}
                 ORDER BY {orderBy} {orderDir}
                 LIMIT @limit OFFSET @offset
                """;
            await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand(sql, conn);
            foreach (var p in pars) cmd.Parameters.Add(Clone(p));
            cmd.Parameters.Add(new("@limit", query.Limit));
            cmd.Parameters.Add(new("@offset", query.Offset));
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
                records.Add(HydrateEntry(reader));
        }

        return (total, records);
    }

    // ---------------------------------------------------------------------
    // Space
    // ---------------------------------------------------------------------

    private const string SpaceColumns = """
        uuid, shortname, is_active, displayname, description,
        created_at, updated_at, owner_shortname, owner_group_shortname, acl,
        root_registration_signature, active_plugins, languages,
        capture_misses, check_health
        """;

    public async Task<DmartSpace?> FetchSpaceAsync(string spaceName, string? actor = null, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            $"SELECT {SpaceColumns} FROM spaces WHERE shortname=$1",
            conn);
        cmd.Parameters.Add(new() { Value = spaceName });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var space = HydrateSpace(reader);

        if (_engine is not null)
        {
            // Spaces use space_name = shortname for the permission key.
            await _engine.RequireAsync(actor, "view", new DmartLocator
            {
                SpaceName = space.Shortname,
                Subpath = "/",
                Shortname = space.Shortname,
                ResourceType = DmartResourceType.Space,
            }, ResourceContext.FromSpace(space), null, ct).ConfigureAwait(false);
        }
        return space;
    }

    public async Task<Dictionary<string, DmartSpace>> GetSpacesAsync(string? actor = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, DmartSpace>(StringComparer.Ordinal);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            $"SELECT {SpaceColumns} FROM spaces ORDER BY shortname",
            conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var all = new List<DmartSpace>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) all.Add(HydrateSpace(reader));

        if (_engine is null)
        {
            foreach (var s in all) result[s.Shortname] = s;
            return result;
        }

        // RBAC: drop spaces the actor can't view. Per-space check keeps fidelity
        // with the server's spaces listing (HasAnyAccessToSpaceAsync).
        foreach (var s in all)
        {
            var allowed = await _engine.CanAsync(actor, "view", new DmartLocator
            {
                SpaceName = s.Shortname,
                Subpath = "/",
                Shortname = s.Shortname,
                ResourceType = DmartResourceType.Space,
            }, ResourceContext.FromSpace(s), null, ct).ConfigureAwait(false);
            if (allowed) result[s.Shortname] = s;
        }
        return result;
    }

    // ---------------------------------------------------------------------
    // User
    // ---------------------------------------------------------------------

    private const string UserColumns = """
        uuid, shortname, space_name, subpath, is_active, displayname, description,
        created_at, updated_at, owner_shortname, owner_group_shortname, acl,
        password, roles, groups, type, language, email, msisdn,
        is_email_verified, is_msisdn_verified, force_password_change,
        google_id, facebook_id, attempt_count, query_policies
        """;

    public async Task<DmartUser?> LoadUserMetaAsync(string shortname, string? actor = null, CancellationToken ct = default)
    {
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            $"SELECT {UserColumns} FROM users WHERE shortname=$1",
            conn);
        cmd.Parameters.Add(new() { Value = shortname });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        var user = HydrateUser(reader);

        if (_engine is not null)
        {
            // A user reading their OWN row is treated as their own resource —
            // the "own" condition resolves naturally via the OwnerShortname
            // match. Reading other users requires a separate grant.
            await _engine.RequireAsync(actor, "view", new DmartLocator
            {
                SpaceName = user.SpaceName,
                Subpath = user.Subpath,
                Shortname = user.Shortname,
                ResourceType = DmartResourceType.User,
            }, ResourceContext.FromUser(user), null, ct).ConfigureAwait(false);
        }
        return user;
    }

    // Returns the merged role->permission set for a user as it lives in the
    // user_permissions_cache table. Python's get_user_permissions reads the
    // same cache; if it's empty for a user the caller should regenerate it
    // via the dmart server, since the cache is built from a graph traversal
    // (roles → permissions → acl) that's deliberately not duplicated here.
    //
    // RBAC: an actor can read THEIR own permission set freely; reading
    // someone else's requires a `view` grant on that user row.
    public async Task<Dictionary<string, object?>?> GetUserPermissionsAsync(string shortname,
        string? actor = null, CancellationToken ct = default)
    {
        if (_engine is not null && actor is not null && actor != shortname)
        {
            // Force a load → permission check on the target user before
            // returning their cached permission set.
            _ = await LoadUserMetaAsync(shortname, actor, ct).ConfigureAwait(false);
        }

        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            "SELECT permissions FROM user_permissions_cache WHERE user_shortname=$1",
            conn);
        cmd.Parameters.Add(new() { Value = shortname });
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false)) return null;
        if (reader.IsDBNull(0)) return null;
        var raw = reader.GetString(0);
        return JsonSerializer.Deserialize<Dictionary<string, object?>>(raw, _json);
    }

    public async Task InitializeSpacesAsync(string? actor = null, CancellationToken ct = default)
    {
        if (_engine is not null)
        {
            // Bootstrapping is privileged — require `create` on the
            // management space. Effectively limits this to super_admin.
            await _engine.RequireAsync(actor, "create", new DmartLocator
            {
                SpaceName = "management",
                Subpath = "/",
                Shortname = "management",
                ResourceType = DmartResourceType.Space,
            }, null, null, ct).ConfigureAwait(false);
        }
        // Idempotent: make sure the spaces table has at least the dmart admin
        // space row. Mirrors Python's initialize_spaces which creates the
        // bootstrap spaces folder. The full schema (tables, indexes, enums)
        // is owned by the dmart server's SchemaInitializer — this SDK
        // doesn't recreate it.
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO spaces (uuid, shortname, is_active, created_at, updated_at, owner_shortname, resource_type)
            VALUES (gen_random_uuid(), 'management', TRUE, NOW(), NOW(), 'dmart', 'space')
            ON CONFLICT (shortname) DO NOTHING
            """, conn);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------
    // Internal helpers
    // ---------------------------------------------------------------------

    private async Task UpsertEntryInternalAsync(DmartEntry e, CancellationToken ct)
    {
        var subpath = DmartLocator.NormalizeSubpath(e.Subpath);
        await using var conn = await _db.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO entries (uuid, shortname, space_name, subpath, is_active, slug,
                                 displayname, description, tags, created_at, updated_at,
                                 owner_shortname, owner_group_shortname, acl, payload, relationships,
                                 last_checksum_history, resource_type,
                                 state, is_open, workflow_shortname, collaborators,
                                 resolution_reason, query_policies)
            VALUES ($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12,$13,$14,$15,$16,$17,$18,$19,$20,$21,$22,$23,$24)
            ON CONFLICT (shortname, space_name, subpath) DO UPDATE SET
                is_active = EXCLUDED.is_active,
                slug = EXCLUDED.slug,
                displayname = EXCLUDED.displayname,
                description = EXCLUDED.description,
                tags = EXCLUDED.tags,
                updated_at = EXCLUDED.updated_at,
                owner_shortname = EXCLUDED.owner_shortname,
                owner_group_shortname = EXCLUDED.owner_group_shortname,
                acl = EXCLUDED.acl,
                payload = EXCLUDED.payload,
                relationships = EXCLUDED.relationships,
                last_checksum_history = EXCLUDED.last_checksum_history,
                resource_type = EXCLUDED.resource_type,
                state = EXCLUDED.state,
                is_open = EXCLUDED.is_open,
                workflow_shortname = EXCLUDED.workflow_shortname,
                collaborators = EXCLUDED.collaborators,
                resolution_reason = EXCLUDED.resolution_reason,
                query_policies = EXCLUDED.query_policies
            """, conn);

        cmd.Parameters.Add(new() { Value = Guid.Parse(e.Uuid) });
        cmd.Parameters.Add(new() { Value = e.Shortname });
        cmd.Parameters.Add(new() { Value = e.SpaceName });
        cmd.Parameters.Add(new() { Value = subpath });
        cmd.Parameters.Add(new() { Value = e.IsActive });
        cmd.Parameters.Add(new() { Value = (object?)e.Slug ?? DBNull.Value });
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@displayname", e.Displayname, _json));
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@description", e.Description, _json));
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@tags", e.Tags, _json));
        cmd.Parameters.Add(new() { Value = e.CreatedAt == default ? DateTime.UtcNow : e.CreatedAt });
        cmd.Parameters.Add(new() { Value = e.UpdatedAt == default ? DateTime.UtcNow : e.UpdatedAt });
        cmd.Parameters.Add(new() { Value = e.OwnerShortname });
        cmd.Parameters.Add(new() { Value = (object?)e.OwnerGroupShortname ?? DBNull.Value });
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@acl", e.Acl, _json));
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@payload", e.Payload, _json));
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@relationships", e.Relationships, _json));
        cmd.Parameters.Add(new() { Value = (object?)e.LastChecksumHistory ?? DBNull.Value });
        cmd.Parameters.Add(new() { Value = EnumWire(e.ResourceType) });
        cmd.Parameters.Add(new() { Value = (object?)e.State ?? DBNull.Value });
#pragma warning disable CA1508 // bool? boxed via (object?) cast IS null when source is null; the ?? is load-bearing.
        cmd.Parameters.Add(new() { Value = (object?)e.IsOpen ?? DBNull.Value });
#pragma warning restore CA1508
        cmd.Parameters.Add(new() { Value = (object?)e.WorkflowShortname ?? DBNull.Value });
        cmd.Parameters.Add(JsonbHelpers.ToJsonbParameter("@collaborators", e.Collaborators, _json));
        cmd.Parameters.Add(new() { Value = (object?)e.ResolutionReason ?? DBNull.Value });
        var qp = new NpgsqlParameter("@query_policies", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = (object?)e.QueryPolicies?.ToArray() ?? Array.Empty<string>(),
        };
        cmd.Parameters.Add(qp);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private DmartEntry HydrateEntry(NpgsqlDataReader r)
    {
        return new DmartEntry
        {
            Uuid = r.GetGuid(0).ToString(),
            Shortname = r.GetString(1),
            SpaceName = r.GetString(2),
            Subpath = r.GetString(3),
            IsActive = r.GetBoolean(4),
            Slug = r.IsDBNull(5) ? null : r.GetString(5),
            Displayname = r.ReadJsonb<DmartTranslation>(6, _json),
            Description = r.ReadJsonb<DmartTranslation>(7, _json),
            Tags = r.ReadJsonb<List<string>>(8, _json) ?? new(),
            CreatedAt = r.GetDateTime(9),
            UpdatedAt = r.GetDateTime(10),
            OwnerShortname = r.GetString(11),
            OwnerGroupShortname = r.IsDBNull(12) ? null : r.GetString(12),
            Acl = r.ReadJsonb<List<DmartAclEntry>>(13, _json),
            Payload = r.ReadJsonb<DmartPayload>(14, _json),
            Relationships = r.ReadJsonb<List<Dictionary<string, object?>>>(15, _json),
            LastChecksumHistory = r.IsDBNull(16) ? null : r.GetString(16),
            ResourceType = ParseEnum<DmartResourceType>(r.GetString(17)),
            State = r.IsDBNull(18) ? null : r.GetString(18),
            IsOpen = r.IsDBNull(19) ? null : r.GetBoolean(19),
            WorkflowShortname = r.IsDBNull(20) ? null : r.GetString(20),
            Collaborators = r.ReadJsonb<Dictionary<string, string>>(21, _json),
            ResolutionReason = r.IsDBNull(22) ? null : r.GetString(22),
            QueryPolicies = r.IsDBNull(23) ? null : ((string[])r.GetValue(23)).ToList(),
        };
    }

    private DmartSpace HydrateSpace(NpgsqlDataReader r)
    {
        return new DmartSpace
        {
            Uuid = r.GetGuid(0).ToString(),
            Shortname = r.GetString(1),
            IsActive = r.GetBoolean(2),
            Displayname = r.ReadJsonb<DmartTranslation>(3, _json),
            Description = r.ReadJsonb<DmartTranslation>(4, _json),
            CreatedAt = r.GetDateTime(5),
            UpdatedAt = r.GetDateTime(6),
            OwnerShortname = r.GetString(7),
            OwnerGroupShortname = r.IsDBNull(8) ? null : r.GetString(8),
            Acl = r.ReadJsonb<List<DmartAclEntry>>(9, _json),
            RootRegistrationSignature = r.IsDBNull(10) ? null : r.GetString(10),
            ActivePlugins = r.ReadJsonb<List<string>>(11, _json),
            Languages = r.ReadJsonb<List<string>>(12, _json),
            CaptureMisses = r.IsDBNull(13) ? null : r.GetBoolean(13),
            CheckHealth = r.IsDBNull(14) ? null : r.GetBoolean(14),
        };
    }

    private DmartUser HydrateUser(NpgsqlDataReader r)
    {
        return new DmartUser
        {
            Uuid = r.GetGuid(0).ToString(),
            Shortname = r.GetString(1),
            SpaceName = r.GetString(2),
            Subpath = r.GetString(3),
            IsActive = r.GetBoolean(4),
            Displayname = r.ReadJsonb<DmartTranslation>(5, _json),
            Description = r.ReadJsonb<DmartTranslation>(6, _json),
            CreatedAt = r.GetDateTime(7),
            UpdatedAt = r.GetDateTime(8),
            OwnerShortname = r.GetString(9),
            OwnerGroupShortname = r.IsDBNull(10) ? null : r.GetString(10),
            Acl = r.ReadJsonb<List<DmartAclEntry>>(11, _json),
            Password = r.IsDBNull(12) ? null : r.GetString(12),
            Roles = r.ReadJsonb<List<string>>(13, _json),
            Groups = r.ReadJsonb<List<string>>(14, _json),
            Type = ParseEnum<DmartUserType>(r.GetString(15)),
            Language = ParseEnum<DmartLanguage>(r.GetString(16)),
            Email = r.IsDBNull(17) ? null : r.GetString(17),
            Msisdn = r.IsDBNull(18) ? null : r.GetString(18),
            IsEmailVerified = r.GetBoolean(19),
            IsMsisdnVerified = r.GetBoolean(20),
            ForcePasswordChange = r.GetBoolean(21),
            GoogleId = r.IsDBNull(22) ? null : r.GetString(22),
            FacebookId = r.IsDBNull(23) ? null : r.GetString(23),
            AttemptCount = r.IsDBNull(24) ? null : r.GetInt32(24),
            QueryPolicies = r.IsDBNull(25) ? new() : ((string[])r.GetValue(25)).ToList(),
        };
    }

    // dmart stores enum values as snake_case strings (matching Python's
    // Enum wire format). CLR identifiers already use the underscore-bearing
    // form for compounds (Plugin_Wrapper), so a plain lower-case round-trip
    // produces the right wire string.
    private static string EnumWire(Enum value) => value.ToString().ToLowerInvariant();

    private static T ParseEnum<T>(string value) where T : struct, Enum
        => Enum.TryParse<T>(value, ignoreCase: true, out var v) ? v : default;

    private static NpgsqlParameter Clone(NpgsqlParameter p)
    {
        var c = new NpgsqlParameter(p.ParameterName, p.Value);
        // Preserve NpgsqlDbType when the source set it explicitly — otherwise
        // jsonb-typed parameters (e.g. payload @> $jsonb containment literals
        // built by SearchExpressionParser) get re-inferred as text on the
        // second-command clone and Postgres rejects `jsonb @> text`.
        if (p.NpgsqlDbType != NpgsqlTypes.NpgsqlDbType.Unknown)
            c.NpgsqlDbType = p.NpgsqlDbType;
        return c;
    }

    private static string Quote(string column)
    {
        // Whitelist: only allow [a-zA-Z0-9_] in column names passed through.
        // We deliberately don't double-quote because dmart's columns are all
        // lowercase snake_case and Postgres treats them as such unquoted.
        foreach (var c in column)
        {
            if (!(char.IsLetterOrDigit(c) || c == '_'))
                throw new ArgumentException($"Invalid column name: {column}", nameof(column));
        }
        return column;
    }
}
