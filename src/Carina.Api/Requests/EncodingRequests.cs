using Carina.Domain.Encodings;

namespace Carina.Api.Requests;

public sealed record QueueEncodeJobRequest
{
    public string? RecordingId { get; init; }

    public bool? MakeItAgain { get; init; }
}

public sealed record RerunEncodeJobsRequest
{
    public IReadOnlyList<Guid>? Ids { get; init; }
}

public sealed record PutEncodeSettingsRequest
{
    public bool? Automatically { get; init; }

    public int? MostCores { get; init; }

    public EncodeCodec? Codec { get; init; }

    public EncodeEncoderChoice? Encoder { get; init; }

    public EncodeResolution? Resolution { get; init; }

    public Deinterlace? Deinterlace { get; init; }

    public string? OutputRoot { get; init; }
}
