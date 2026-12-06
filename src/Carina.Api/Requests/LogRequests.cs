using System.Text.Json.Serialization;

namespace Carina.Api.Requests;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PatchLogSettingsRequest
{
    [JsonRequired]
    public int? RetentionDays { get; init; }
}
