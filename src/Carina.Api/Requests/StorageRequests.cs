namespace Carina.Api.Requests;

public sealed record UseStorageDiskRequest
{
    public string? Folder { get; init; }
}

public sealed record SwitchStorageDiskRequest
{
    public bool? InUse { get; init; }
}

public sealed record PutStorageDestinationRequest
{
    public string? Fixed { get; init; }
}

public sealed record PlanRecordingMovesRequest
{
    public string? From { get; init; }

    public IReadOnlyList<string>? Ids { get; init; }
}

public sealed record AskRecordingMovesRequest
{
    public string? From { get; init; }

    public IReadOnlyList<string>? Ids { get; init; }

    public string? To { get; init; }
}

public sealed record StopRecordingMovesRequest
{
    public string? From { get; init; }

    public IReadOnlyList<string>? Ids { get; init; }
}

public sealed record ForgetRecordingMovesRequest
{
    public string? From { get; init; }

    public IReadOnlyList<string>? Ids { get; init; }
}
