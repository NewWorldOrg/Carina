using Carina.Domain.Base;

namespace Carina.Domain.Segments;

public sealed class CatalogEntry
{
    public const int MostFrames = SegmentMatcher.MostFrames;

    internal const int FewestOccurrences = 2;

    private CatalogEntry()
    {
    }

    public CatalogEntryId Id { get; private set; } = null!;

    public CatalogKind Kind { get; private set; }

    public double? Confidence { get; private set; }

    public CatalogDecision? DecidedBy { get; private set; }

    public TimeSpan Length { get; private set; }

    public byte[] Fingerprint { get; private set; } = [];

    public int OccurrenceCount { get; private set; }

    public int SeriesCount { get; private set; }

    public int StationCount { get; private set; }

    public DateTime FirstSeenAt { get; private set; }

    public DateTime LastSeenAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public int KindsVersion { get; private set; }

    public int ReestimationFailures { get; private set; }

    public DateTime? ReestimationFailedAt { get; private set; }

    public DateTime? ReestimationRetryAt { get; private set; }

    public int? ReestimationFailedVersion { get; private set; }

    public bool AwaitsReestimation => KindsVersion < CatalogKinds.Version;

    public bool ReestimationGivenUp => FailuresCount && CatalogRetry.GivesUpAfter(ReestimationFailures);

    private bool FailuresCount => ReestimationFailedVersion == CatalogKinds.Version;

    public static CatalogEntry Start(
        CatalogEntryId id,
        ReadOnlySpan<uint> frames,
        IReadOnlyList<PlacedOccurrence> occurrences,
        SeriesLinks links,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(links);

        CatalogEntry entry = Begun(id, frames);

        entry.Reestimate(occurrences, links, at);

        return entry;
    }

    internal static CatalogEntry Start(
        CatalogEntryId id,
        ReadOnlySpan<uint> frames,
        IReadOnlyList<PlacedOccurrence> occurrences,
        CatalogPattern pattern,
        DateTime at)
    {
        CatalogEntry entry = Begun(id, frames);

        entry.Take(occurrences, pattern, at);

        return entry;
    }

    public static CatalogEntry Rehydrate(
        CatalogEntryId id,
        CatalogKind kind,
        double? confidence,
        CatalogDecision? decidedBy,
        TimeSpan length,
        byte[] fingerprint,
        int occurrenceCount,
        int seriesCount,
        int stationCount,
        DateTime firstSeenAt,
        DateTime lastSeenAt,
        DateTime updatedAt,
        int kindsVersion,
        int reestimationFailures = 0,
        DateTime? reestimationFailedAt = null,
        int? reestimationFailedVersion = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(fingerprint);
        ArgumentOutOfRangeException.ThrowIfLessThan(kindsVersion, CatalogKinds.Unsettled);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(length, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(occurrenceCount, FewestOccurrences);
        ArgumentOutOfRangeException.ThrowIfLessThan(seriesCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(stationCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(reestimationFailures);

        if (fingerprint.Length is 0 || fingerprint.Length % sizeof(uint) is not 0 || fingerprint.Length > MostFrames * sizeof(uint))
        {
            throw new ArgumentException($"A fingerprint holds 1 to {MostFrames} frames of four bytes each.", nameof(fingerprint));
        }

        CatalogEntry entry = new()
        {
            Id = id,
            Length = length,
            Fingerprint = fingerprint,
        };

        entry.Set(new CatalogEstimate(kind, confidence, decidedBy), occurrenceCount, seriesCount, stationCount, firstSeenAt, lastSeenAt, updatedAt);
        entry.KindsVersion = kindsVersion;
        entry.SetAside(reestimationFailures, UtcTimes.Optional(reestimationFailedAt, nameof(reestimationFailedAt)), reestimationFailedVersion);

        return entry;
    }

    public bool AwaitsReestimationAt(DateTime at) => AwaitsReestimation && (!FailuresCount || ReestimationRetryAt <= at);

    public CatalogEntryAsRead AsRead()
        => new(KindsVersion, UpdatedAt, ReestimationFailures, ReestimationFailedAt, ReestimationFailedVersion);

    public bool ReestimationFailed(CatalogEntryAsRead asRead, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(asRead);
        DateTime when = UtcTimes.Required(at, nameof(at));

        if (!AwaitsReestimation || ReestimationGivenUp || AsRead() != asRead)
        {
            return false;
        }

        SetAside((FailuresCount ? ReestimationFailures : 0) + 1, when, CatalogKinds.Version);

        return true;
    }

    public uint[] Frames() => CatalogFingerprint.Read(Fingerprint);

    public void Reestimate(IReadOnlyList<PlacedOccurrence> occurrences, SeriesLinks links, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(occurrences);
        ArgumentNullException.ThrowIfNull(links);

        Refuse(occurrences);
        Take(occurrences, CatalogKinds.Estimate(Length, occurrences, links), at);
    }

    internal void Take(IReadOnlyList<PlacedOccurrence> occurrences, CatalogPattern pattern, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(occurrences);
        ArgumentNullException.ThrowIfNull(pattern);

        Refuse(occurrences);

        if (pattern.Overrides.Count != occurrences.Count)
        {
            throw new ArgumentException("A pattern says what each stretch alone is taken for.", nameof(pattern));
        }

        DateTime[] seen = [.. occurrences.Select(placed => placed.Occurrence.RecordingStartedAt)];

        Set(pattern.Estimate, occurrences.Count, pattern.SeriesCount, pattern.StationCount, seen.Min(), seen.Max(), at);
        KindsVersion = CatalogKinds.Version;
        SetAside(0, null, null);

        for (int each = 0; each < occurrences.Count; each++)
        {
            occurrences[each].Occurrence.Override(pattern.Overrides[each]);
        }
    }

    private static CatalogEntry Begun(CatalogEntryId id, ReadOnlySpan<uint> frames)
    {
        if (frames.Length is < 1 or > MostFrames)
        {
            throw new ArgumentException($"A fingerprint holds 1 to {MostFrames} frames.", nameof(frames));
        }

        return new CatalogEntry
        {
            Id = id ?? throw new ArgumentNullException(nameof(id)),
            Length = SegmentMatcher.Frame * frames.Length,
            Fingerprint = CatalogFingerprint.Write(frames),
        };
    }

    private void SetAside(int failures, DateTime? failedAt, int? failedVersion)
    {
        if ((failures == 0) != (failedAt is null) || (failures == 0) != (failedVersion is null))
        {
            throw new ArgumentException(
                "An entry keeps when it last failed to be estimated again, and under which version of the estimation, for as long as those failures are counted.",
                nameof(failedAt));
        }

        if (failedVersion < CatalogKinds.FirstVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(failedVersion), "Failures are counted under a version of the estimation.");
        }

        ReestimationFailures = failures;
        ReestimationFailedAt = failedAt;
        ReestimationFailedVersion = failedVersion;
        ReestimationRetryAt = failedAt is DateTime failed ? CatalogRetry.After(failures, failed) : null;
    }

    private void Refuse(IReadOnlyList<PlacedOccurrence> occurrences)
    {
        if (occurrences.Count < FewestOccurrences || occurrences.Any(placed => !placed.Occurrence.EntryId.Equals(Id)))
        {
            throw new ArgumentException($"An entry is estimated from at least {FewestOccurrences} stretches, all of its own.", nameof(occurrences));
        }
    }

    private void Set(
        CatalogEstimate estimate,
        int occurrenceCount,
        int seriesCount,
        int stationCount,
        DateTime firstSeenAt,
        DateTime lastSeenAt,
        DateTime updatedAt)
    {
        if (!Enum.IsDefined(estimate.Kind))
        {
            throw new ArgumentOutOfRangeException(nameof(estimate), estimate.Kind, "An entry is taken for one of the kinds the catalog knows.");
        }

        if (estimate.DecidedBy is CatalogDecision decision && !Enum.IsDefined(decision))
        {
            throw new ArgumentOutOfRangeException(nameof(estimate), decision, "An entry's kind is decided by its pattern.");
        }

        if (estimate.Confidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(estimate), estimate.Confidence, "A confidence is 0 to 1.");
        }

        bool unknown = estimate.Kind is CatalogKind.Unknown;

        if (unknown != (estimate.Confidence is null) || unknown != (estimate.DecidedBy is null))
        {
            throw new ArgumentException("An entry not yet known has neither a confidence nor what decided it, and every other has both.", nameof(estimate));
        }

        DateTime first = UtcTimes.Required(firstSeenAt, nameof(firstSeenAt));
        DateTime last = UtcTimes.Required(lastSeenAt, nameof(lastSeenAt));

        if (last < first)
        {
            throw new ArgumentException("An entry is last seen no earlier than it was first seen.", nameof(lastSeenAt));
        }

        Kind = estimate.Kind;
        Confidence = estimate.Confidence;
        DecidedBy = estimate.DecidedBy;
        OccurrenceCount = occurrenceCount;
        SeriesCount = seriesCount;
        StationCount = stationCount;
        FirstSeenAt = first;
        LastSeenAt = last;
        UpdatedAt = UtcTimes.Required(updatedAt, nameof(updatedAt));
    }
}
