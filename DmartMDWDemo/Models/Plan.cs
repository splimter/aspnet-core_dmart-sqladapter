using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dmart.SqlAdapter.Models;

namespace DmartMDWDemo.Models;

// Strongly-typed projection of the `plan` schema body stored in dmart's
// subscription space. Field set + names mirror oodi_backend's
// WECAN_BE_sample_export/dmart/spaces/subscription/schema/plan.json so a
// caller gets compile-time access to the same shape the upstream schema
// validates against — no more guessing the key names off raw JSON.
public sealed record Plan
{
    [JsonPropertyName("msisdn")]
    public string? Msisdn { get; init; }

    [JsonPropertyName("plan_ref")]
    public string? PlanRef { get; init; }

    [JsonPropertyName("plan_status")]
    public PlanStatus? PlanStatus { get; init; }

    [JsonPropertyName("plan_type")]
    public PlanType? PlanType { get; init; }

    [JsonPropertyName("product_ref")]
    public string? ProductRef { get; init; }

    [JsonPropertyName("external_id")]
    public long? ExternalId { get; init; }

    [JsonPropertyName("enterprise_id")]
    public long? EnterpriseId { get; init; }

    [JsonPropertyName("end_time")]
    public string? EndTime { get; init; }

    [JsonPropertyName("note")]
    public string? Note { get; init; }

    [JsonPropertyName("sync_status")]
    public string? SyncStatus { get; init; }

    [JsonPropertyName("old_plan_ref")]
    public string? OldPlanRef { get; init; }

    [JsonPropertyName("plan_detail")]
    public JsonObject? PlanDetail { get; init; }

    // Deserializes the body of a `plan` entry's payload. The entry's payload
    // body lives in DmartPayload.Body as a JsonElement — when it's an object,
    // we round-trip it through STJ into this record. Returns null when the
    // body is missing, null, or not a JSON object (e.g., when dmart stored
    // it as a filename string after externalization).
    public static Plan? FromPayloadBody(JsonElement? body)
    {
        if (body is null) return null;
        var b = body.Value;
        if (b.ValueKind != JsonValueKind.Object) return null;
        return JsonSerializer.Deserialize<Plan>(b.GetRawText(), ModelJson.Options);
    }

    public static Plan? FromEntry(DmartEntry entry) => FromPayloadBody(entry.Payload?.Body);
}

// From the `plan_status` enum in plan.json. Wire form is upper-case so the
// enum names match exactly — JsonStringEnumConverter then round-trips
// without a custom naming policy.
[JsonConverter(typeof(JsonStringEnumConverter<PlanStatus>))]
public enum PlanStatus
{
    ACTIVE,
    INACTIVE,
}

// From the `plan_type` enum in plan.json. Sourced from the upstream
// Java enum `PlanType (matrix-adapter-common)`.
[JsonConverter(typeof(JsonStringEnumConverter<PlanType>))]
public enum PlanType
{
    ALL,
    MSISDN,
    PLAN,
    BOOSTER,
    ADD_ON,
    PROMOTION_CODE,
    TOP_UP,
    AUTO_RENEW,
    SIM_SWAP,
    OFFER,
}
