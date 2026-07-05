using System.Text.Json.Serialization;
using Dmart.SqlAdapter.Models;

namespace DmartMDWDemo.Models;

// A user's subscription row — one row in subscription/plans. Carries the
// dmart entry metadata (so callers can render "subscribed since",
// "last updated", etc.) alongside the strongly-typed Plan body. Used for
// both the /me/plans list and the /me/subscription single-active lookup —
// "subscription" is just a plan row from the caller's history with status
// = ACTIVE.
public sealed record Subscription
{
    [JsonPropertyName("shortname")]
    public required string Shortname { get; init; }

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; init; }

    [JsonPropertyName("updated_at")]
    public DateTime UpdatedAt { get; init; }

    [JsonPropertyName("owner_shortname")]
    public required string OwnerShortname { get; init; }

    [JsonPropertyName("state")]
    public string? State { get; init; }

    [JsonPropertyName("plan")]
    public Plan? Plan { get; init; }

    public static Subscription FromEntry(DmartEntry entry) => new()
    {
        Shortname = entry.Shortname,
        CreatedAt = entry.CreatedAt,
        UpdatedAt = entry.UpdatedAt,
        OwnerShortname = entry.OwnerShortname,
        State = entry.State,
        Plan = Plan.FromEntry(entry),
    };
}
