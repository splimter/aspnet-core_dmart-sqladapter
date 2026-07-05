using System.Text.Json.Serialization;
using Dmart.SqlAdapter.Models;

namespace DmartMDWDemo.Models;

// Curated, public-facing projection of dmart's user row. Drops sensitive or
// system-only columns (`password`, `roles`, `groups`, `query_policies`,
// `acl`, `attempt_count`, etc.) so the /me endpoint can return what a
// profile-screen client actually wants without leaking auth-cache state.
public sealed record UserProfile
{
    [JsonPropertyName("shortname")]
    public required string Shortname { get; init; }

    [JsonPropertyName("displayname")]
    public DmartTranslation? Displayname { get; init; }

    [JsonPropertyName("description")]
    public DmartTranslation? Description { get; init; }

    [JsonPropertyName("email")]
    public string? Email { get; init; }

    [JsonPropertyName("msisdn")]
    public string? Msisdn { get; init; }

    [JsonPropertyName("language")]
    public DmartLanguage Language { get; init; }

    [JsonPropertyName("type")]
    public DmartUserType Type { get; init; }

    [JsonPropertyName("is_email_verified")]
    public bool IsEmailVerified { get; init; }

    [JsonPropertyName("is_msisdn_verified")]
    public bool IsMsisdnVerified { get; init; }

    [JsonPropertyName("is_active")]
    public bool IsActive { get; init; }

    [JsonPropertyName("created_at")]
    public DateTime CreatedAt { get; init; }

    [JsonPropertyName("updated_at")]
    public DateTime UpdatedAt { get; init; }

    public static UserProfile FromUser(DmartUser user) => new()
    {
        Shortname = user.Shortname,
        Displayname = user.Displayname,
        Description = user.Description,
        Email = user.Email,
        Msisdn = user.Msisdn,
        Language = user.Language,
        Type = user.Type,
        IsEmailVerified = user.IsEmailVerified,
        IsMsisdnVerified = user.IsMsisdnVerified,
        IsActive = user.IsActive,
        CreatedAt = user.CreatedAt,
        UpdatedAt = user.UpdatedAt,
    };
}
