using System.Text.Json;

namespace DmartMDWDemo.Models;

// Shared JsonSerializerOptions for model (de)serialization. Snake-case
// names match the wire shape dmart uses for payload bodies — the same
// convention the SDK applies when round-tripping JSONB columns — so the
// [JsonPropertyName] hints on individual properties and the policy here
// agree on every field automatically.
internal static class ModelJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
