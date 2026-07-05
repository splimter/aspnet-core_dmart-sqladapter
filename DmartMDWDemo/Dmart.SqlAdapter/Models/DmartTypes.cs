using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dmart.SqlAdapter.Models;

// Minimal, dependency-free DTOs that mirror the columns the dmart server
// persists. Kept in one file so the whole module is easy to copy-paste — the
// types you'll actually project rows into when consuming from outside dmart.
//
// Field names mirror dmart Python's SQLModel tables; column names map via
// snake_case at the SQL boundary inside SqlAdapter.cs.

public enum DmartResourceType
{
    User,
    Role,
    Permission,
    Space,
    Folder,
    Schema,
    Content,
    Ticket,
    Comment,
    Reaction,
    Reply,
    Media,
    Json,
    Notification,
    Plugin_Wrapper,
    Lock,
    History,
    Branch,
    Post,
    DataAsset,
    Sqlite,
    Duckdb,
    Csv,
    Jsonl,
    Parquet,
    Group,
    Acl,
    Relationship,
}

public enum DmartUserType
{
    Web,
    Mobile,
    Bot,
}

public enum DmartLanguage
{
    Ar,
    En,
    Ku,
    Fr,
    Tr,
}

public sealed record DmartLocator
{
    public required string SpaceName { get; init; }
    public string Subpath { get; init; } = "/";
    public required string Shortname { get; init; }
    public DmartResourceType ResourceType { get; init; } = DmartResourceType.Content;
    public string? SchemaShortname { get; init; }

    public static string NormalizeSubpath(string s)
    {
        if (string.IsNullOrEmpty(s)) return "/";
        var trimmed = s.Trim();
        if (trimmed == "/" || trimmed == "") return "/";
        if (!trimmed.StartsWith('/')) trimmed = "/" + trimmed;
        if (trimmed.Length > 1 && trimmed.EndsWith('/')) trimmed = trimmed[..^1];
        return trimmed;
    }
}

public sealed record DmartTranslation
{
    public string? Ar { get; init; }
    public string? En { get; init; }
    public string? Ku { get; init; }
}

public sealed record DmartPayload
{
    [JsonPropertyName("content_type")]
    public string? ContentType { get; init; }
    [JsonPropertyName("schema_shortname")]
    public string? SchemaShortname { get; init; }
    public string? Checksum { get; init; }
    // Mirrors csdmart's Dmart.Models.Core.Payload.Body. dmart stores either
    // an inline JSON value (object/array/scalar) or a filename string here,
    // depending on content_type and whether the body has been externalized.
    // JsonElement preserves both shapes losslessly without forcing a schema.
    public JsonElement? Body { get; init; }
    public long? Bytesize { get; init; }
}

// Per-row ACL grant. Stored in the `acl` JSONB column on entries / users /
// spaces / roles / permissions. RBAC consults it before walking permissions:
// an explicit allow short-circuits the walk, an explicit deny vetoes it.
public sealed record DmartAclEntry
{
    [JsonPropertyName("user_shortname")]
    public string? UserShortname { get; init; }
    [JsonPropertyName("allowed_actions")]
    public List<string>? AllowedActions { get; init; }
    [JsonPropertyName("denied")]
    public List<string>? Denied { get; init; }
}

public sealed record DmartEntry
{
    public required string Uuid { get; init; }
    public required string Shortname { get; init; }
    public required string SpaceName { get; init; }
    public string Subpath { get; init; } = "/";
    public bool IsActive { get; init; }
    public string? Slug { get; init; }
    public DmartTranslation? Displayname { get; init; }
    public DmartTranslation? Description { get; init; }
    public List<string> Tags { get; init; } = new();
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public required string OwnerShortname { get; init; }
    public string? OwnerGroupShortname { get; init; }
    public List<DmartAclEntry>? Acl { get; init; }
    public DmartPayload? Payload { get; init; }
    public List<Dictionary<string, object?>>? Relationships { get; init; }
    public string? LastChecksumHistory { get; init; }
    public DmartResourceType ResourceType { get; init; } = DmartResourceType.Content;

    public string? State { get; init; }
    public bool? IsOpen { get; init; }
    public string? WorkflowShortname { get; init; }
    public Dictionary<string, string>? Collaborators { get; init; }
    public string? ResolutionReason { get; init; }
    public List<string>? QueryPolicies { get; init; }
}

public sealed record DmartUser
{
    public required string Uuid { get; init; }
    public required string Shortname { get; init; }
    public required string SpaceName { get; init; }
    public string Subpath { get; init; } = "/users";
    public bool IsActive { get; init; }
    public DmartTranslation? Displayname { get; init; }
    public DmartTranslation? Description { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public required string OwnerShortname { get; init; }
    public string? OwnerGroupShortname { get; init; }
    public List<DmartAclEntry>? Acl { get; init; }
    public string? Password { get; init; }
    public List<string>? Roles { get; init; }
    public List<string>? Groups { get; init; }
    public DmartUserType Type { get; init; } = DmartUserType.Web;
    public DmartLanguage Language { get; init; } = DmartLanguage.En;
    public string? Email { get; init; }
    public string? Msisdn { get; init; }
    public bool IsEmailVerified { get; init; }
    public bool IsMsisdnVerified { get; init; }
    public bool ForcePasswordChange { get; init; }
    public string? GoogleId { get; init; }
    public string? FacebookId { get; init; }
    public int? AttemptCount { get; init; }
    public List<string> QueryPolicies { get; init; } = new();
}

public sealed record DmartSpace
{
    public required string Uuid { get; init; }
    public required string Shortname { get; init; }
    public bool IsActive { get; init; }
    public DmartTranslation? Displayname { get; init; }
    public DmartTranslation? Description { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }
    public required string OwnerShortname { get; init; }
    public string? OwnerGroupShortname { get; init; }
    public List<DmartAclEntry>? Acl { get; init; }
    public string? RootRegistrationSignature { get; init; }
    public List<string>? ActivePlugins { get; init; }
    public List<string>? Languages { get; init; }
    public bool? CaptureMisses { get; init; }
    public bool? CheckHealth { get; init; }
}

public enum DmartQueryType
{
    Search,
    Subpath,
    Spaces,
    History,
    Tags,
    Counters,
    AttachmentsSearch,
    Aggregation,
    Events,
}

public sealed class DmartQuery
{
    public DmartQueryType Type { get; set; } = DmartQueryType.Search;
    public required string SpaceName { get; set; }
    public string Subpath { get; set; } = "/";

    // ExactSubpath=true narrows the WHERE to subpath = $subpath (no children).
    // Default false reproduces the previous hierarchical match (subpath
    // OR subpath LIKE '/x/%'). Mirrors csdmart Query.ExactSubpath.
    public bool ExactSubpath { get; set; }

    public string Search { get; set; } = "";

    // resource_type filter. Name kept as `Filter` for backward compatibility
    // with existing SDK consumers (the demo's SpaceEndpoints, PlanService).
    // csdmart's main Query model spells this `FilterTypes`; the two are
    // semantically identical.
    public List<DmartResourceType>? Filter { get; set; }
    public List<string>? FilterShortnames { get; set; }

    // Tag filter — applied via `tags ?| array[$1, $2, …]` (jsonb array
    // overlap operator). Honored by QueryAsync.
    public List<string>? FilterTags { get; set; }

    // Singular `FilterSchemaName` retained for back-compat; new code should
    // prefer the plural `FilterSchemaNames`. When both are set,
    // FilterSchemaNames wins. csdmart's main Query has `FilterSchemaNames`
    // default to `{"meta"}` to exclude meta entries by default — this SDK
    // does NOT replicate that default (kept null/empty) so callers stay in
    // control of the predicate.
    public string? FilterSchemaName { get; set; }
    public List<string>? FilterSchemaNames { get; set; }

    public string? SortBy { get; set; }
    public string? SortType { get; set; }

    public int Limit { get; set; } = 10;
    public int Offset { get; set; } = 0;
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }

    // When false, QueryAsync skips the COUNT(*) probe and returns Total=0.
    // Useful for endless-scroll UIs that don't need an accurate total. Null
    // defaults to true (matching the existing behavior).
    public bool? RetrieveTotal { get; set; }
}
