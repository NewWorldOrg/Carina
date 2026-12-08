using Carina.Domain.Base;
using Carina.Domain.Recordings;

namespace Carina.Domain.Segments;

public sealed class LearningExtraction
{
    public const int MostRetries = 3;

    private static readonly LearningExtractionState[] Running = [LearningExtractionState.Following, LearningExtractionState.Reading];

    private List<LearningDataGap> gaps = [];

    private LearningExtraction()
    {
    }

    public RecordingId RecordingId { get; private set; } = null!;

    public LearningExtractionState State { get; private set; }

    public ExtractionVersion? Version { get; private set; }

    public TimeSpan ReadThrough { get; private set; }

    public IReadOnlyList<LearningDataGap> Gaps
    {
        get => gaps;
        private set => gaps = [.. value];
    }

    public ExtractionSound? Sound { get; private set; }

    public ExtractionFailureDetail? Failure { get; private set; }

    public int Failures { get; private set; }

    public ProgrammeCopy Programme { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    public DateTime? MatchedAt { get; private set; }

    public int MatchingFailures { get; private set; }

    public DateTime? MatchingFailedAt { get; private set; }

    public DateTime? MatchingRetryAt { get; private set; }

    public bool MatchingGivenUp => CatalogRetry.GivesUpAfter(MatchingFailures);

    public bool CanRetry => State is LearningExtractionState.Failed && Failures <= MostRetries;

    public bool AwaitsMatching
        => State is LearningExtractionState.Done or LearningExtractionState.Partial && (MatchedAt is null || MatchedAt < UpdatedAt);

    public bool AwaitsMatchingAt(DateTime at) => AwaitsMatching && (MatchingFailures == 0 || MatchingRetryAt <= at);

    public bool IsMatchedAtOnce => State is LearningExtractionState.Done && AwaitsMatching;

    public bool IsLearnedFrom => ReadThrough > TimeSpan.Zero && Version is not null;

    private bool MadeFromAReducedCopy => Version?.Origin is ExtractionOrigin.ReducedCopy;

    public static LearningExtraction Following(
        RecordingId recordingId,
        ProgrammeCopy programme,
        ExtractionVersion version,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(version);

        return Rehydrate(recordingId, LearningExtractionState.Following, version, TimeSpan.Zero, [], null, null, 0, programme, at, at);
    }

    public static LearningExtraction Waiting(RecordingId recordingId, ProgrammeCopy programme, DateTime at)
        => Rehydrate(recordingId, LearningExtractionState.Waiting, null, TimeSpan.Zero, [], null, null, 0, programme, at, at);

    public static LearningExtraction Rehydrate(
        RecordingId recordingId,
        LearningExtractionState state,
        ExtractionVersion? version,
        TimeSpan readThrough,
        IReadOnlyList<LearningDataGap> gaps,
        ExtractionSound? sound,
        ExtractionFailureDetail? failure,
        int failures,
        ProgrammeCopy programme,
        DateTime createdAt,
        DateTime updatedAt,
        DateTime? matchedAt = null,
        int matchingFailures = 0,
        DateTime? matchingFailedAt = null)
    {
        ArgumentNullException.ThrowIfNull(recordingId);
        ArgumentNullException.ThrowIfNull(gaps);
        ArgumentNullException.ThrowIfNull(programme);
        ArgumentOutOfRangeException.ThrowIfLessThan(readThrough, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegative(failures);
        ArgumentOutOfRangeException.ThrowIfNegative(matchingFailures);

        if (!Enum.IsDefined(state))
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "An extraction stands in one of the six states kept.");
        }

        string? fault = Fault(state, version, failure, failures) ?? Unordered(gaps);

        if (fault is not null)
        {
            throw new ArgumentException(fault);
        }

        DateTime created = UtcTimes.Required(createdAt, nameof(createdAt));
        DateTime updated = UtcTimes.Required(updatedAt, nameof(updatedAt));

        if (updated < created)
        {
            throw new ArgumentException("An extraction is changed no earlier than it was made.", nameof(updatedAt));
        }

        DateTime? matched = UtcTimes.Optional(matchedAt, nameof(matchedAt));

        if (matched < created)
        {
            throw new ArgumentException("An extraction is matched no earlier than it was made.", nameof(matchedAt));
        }

        DateTime? failedToMatch = UtcTimes.Optional(matchingFailedAt, nameof(matchingFailedAt));

        if ((matchingFailures == 0) != (failedToMatch is null) || failedToMatch < created)
        {
            throw new ArgumentException(
                "An extraction keeps when it last failed to be matched for as long as those failures are counted, and no earlier than it was made.",
                nameof(matchingFailedAt));
        }

        return new LearningExtraction
        {
            RecordingId = recordingId,
            State = state,
            Version = version,
            ReadThrough = readThrough,
            Gaps = gaps,
            Sound = sound,
            Failure = failure,
            Failures = failures,
            Programme = programme,
            CreatedAt = created,
            UpdatedAt = updated,
            MatchedAt = matched,
            MatchingFailures = matchingFailures,
            MatchingFailedAt = failedToMatch,
            MatchingRetryAt = failedToMatch is DateTime failedAt ? CatalogRetry.After(matchingFailures, failedAt) : null,
        };
    }

    public void Matched(DateTime at)
    {
        DateTime when = UtcTimes.Required(at, nameof(at));

        if (!AwaitsMatching)
        {
            throw new InvalidOperationException($"An extraction that is {State}, or already matched since it last changed, does not wait to be matched.");
        }

        MatchedAt = when > UpdatedAt ? when : UpdatedAt;
        ForgetMatchingFailures();
    }

    public bool MatchingFailed(DateTime readAsOf, DateTime at)
    {
        DateTime when = UtcTimes.Required(at, nameof(at));

        if (!AwaitsMatching || UpdatedAt != readAsOf || MatchingGivenUp)
        {
            return false;
        }

        MatchingFailures++;
        MatchingFailedAt = when;
        MatchingRetryAt = CatalogRetry.After(MatchingFailures, when);

        return true;
    }

    public bool MatchedAsRead(DateTime readAsOf, DateTime at)
    {
        if (!AwaitsMatching || UpdatedAt != readAsOf)
        {
            return false;
        }

        Matched(at);

        return true;
    }

    public bool CatalogChanged(DateTime at)
    {
        DateTime when = UtcTimes.Required(at, nameof(at));

        if (AwaitsMatching || MatchedAt is not DateTime matched || matched >= when)
        {
            return false;
        }

        MatchedAt = when;

        return true;
    }

    public void Follow(ExtractionVersion version, DateTime at)
    {
        DateTime when = Moving(at, "is followed", LearningExtractionState.Waiting);

        Restart(LearningExtractionState.Following, version, when);
    }

    public void Read(ExtractionVersion version, DateTime at)
    {
        DateTime when = Moving(at, "is read", LearningExtractionState.Waiting);

        Restart(LearningExtractionState.Reading, version, when);
    }

    public bool FollowFromTheHead(ExtractionVersion current, DateTime at)
    {
        switch (State)
        {
            case LearningExtractionState.Waiting:
                Follow(current, at);

                return true;
            case LearningExtractionState.Following:
                Recover(true, current, at);

                return true;
            default:
                return false;
        }
    }

    public bool PutBack(LearningExtractionState leftIn, ExtractionVersion current, DateTime at)
    {
        if (State != leftIn)
        {
            return false;
        }

        Recover(false, current, at);

        return true;
    }

    public bool FailLeftReading(ExtractionFailure failure, string reason, DateTime at)
    {
        if (State is not LearningExtractionState.Reading)
        {
            return false;
        }

        Fail(failure, reason, at);

        return true;
    }

    public bool StandsWhereLeft(LearningExtractionState held, ExtractionVersion version, TimeSpan readThrough, int gaps)
        => State == held && Equals(Version, version) && ReadThrough == readThrough && Gaps.Count == gaps;

    public void ReadOn(ExtractionSound? sound, IReadOnlyList<LearningDataGap> found, TimeSpan reached, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(found);

        if (Sound is null && sound is not null)
        {
            Opened(sound, at);
        }

        foreach (LearningDataGap gap in found)
        {
            Missed(gap, at);
        }

        if (reached > ReadThrough)
        {
            Reached(reached, at);
        }
    }

    public void Settle(bool readToTheEnd, DateTime at)
    {
        if (readToTheEnd)
        {
            Finish(at);

            return;
        }

        FinishPartway(at);
    }

    public bool AwaitsReading(ExtractionVersion current, DateTime? recordingEnded)
    {
        ArgumentNullException.ThrowIfNull(current);

        return State switch
        {
            LearningExtractionState.Waiting => true,
            LearningExtractionState.Failed => CanRetry,
            LearningExtractionState.Done => Version != current,
            LearningExtractionState.Partial => Version != current || UpdatedAt < recordingEnded,
            _ => false,
        };
    }

    public void ReadAwaited(ExtractionVersion current, DateTime? recordingEnded, DateTime at)
    {
        if (!AwaitsReading(current, recordingEnded))
        {
            throw new InvalidOperationException($"An extraction that is {State} does not wait to be read.");
        }

        switch (State)
        {
            case LearningExtractionState.Failed:
                Retry(at);
                break;
            case LearningExtractionState.Done:
                Outdate(current, at);
                break;
            case LearningExtractionState.Partial:
                Reopen(at);
                break;
        }

        Read(current, at);
    }

    public bool AwaitsImport(ExtractionVersion reduced)
    {
        FromAReducedCopy(reduced);

        return State switch
        {
            LearningExtractionState.Waiting => true,
            LearningExtractionState.Failed => CanRetry || !MadeFromAReducedCopy,
            LearningExtractionState.Done => MadeFromAReducedCopy && Version!.Number != reduced.Number,
            LearningExtractionState.Partial => !MadeFromAReducedCopy || Version!.Number != reduced.Number,
            _ => false,
        };
    }

    public void Import(ExtractionVersion reduced, DateTime at)
    {
        if (!AwaitsImport(reduced))
        {
            throw new InvalidOperationException($"An extraction that is {State} does not wait to be imported.");
        }

        Restart(LearningExtractionState.Reading, reduced, UtcTimes.Required(at, nameof(at)));
    }

    public void Opened(ExtractionSound sound, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(sound);

        DateTime when = Moving(at, "takes a sound", Running);

        Sound = sound;
        Touch(when);
    }

    public void Reached(TimeSpan readThrough, DateTime at)
    {
        DateTime when = Moving(at, "reads on", Running);

        if (readThrough < ReadThrough)
        {
            throw new ArgumentOutOfRangeException(
                nameof(readThrough),
                readThrough,
                $"Reading only goes forwards, and this one has read to {ReadThrough}.");
        }

        ReadThrough = readThrough;
        Touch(when);
    }

    public void Missed(LearningDataGap gap, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(gap);

        DateTime when = Moving(at, "finds a gap", Running);

        if (gaps.Count > 0 && gap.From < gaps[^1].Until)
        {
            throw new ArgumentException("Gaps are found in the order they fall, and do not overlap.", nameof(gap));
        }

        gaps.Add(gap);
        Touch(when);
    }

    public void Finish(DateTime at) => Settle(LearningExtractionState.Done, "is read to the end", at);

    public void FinishPartway(DateTime at) => Settle(LearningExtractionState.Partial, "stops partway", at);

    public void Fail(ExtractionFailure failure, string reason, DateTime at)
    {
        DateTime when = Moving(at, "fails", Running);
        var detail = new ExtractionFailureDetail(failure, reason);

        State = LearningExtractionState.Failed;
        Failure = detail;
        Failures++;
        Touch(when);
    }

    public void Outdate(ExtractionVersion current, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(current);

        DateTime when = Moving(at, "waits to be read again for a new way of reading", LearningExtractionState.Done);

        if (current == Version)
        {
            throw new InvalidOperationException("Data made the way it is made now is not read again.");
        }

        State = LearningExtractionState.Waiting;
        Touch(when);
    }

    public void Reopen(DateTime at)
    {
        DateTime when = Moving(at, "waits to be read again", LearningExtractionState.Partial);

        State = LearningExtractionState.Waiting;
        Touch(when);
    }

    public void Retry(DateTime at)
    {
        DateTime when = Moving(at, "is tried again", LearningExtractionState.Failed);

        if (!CanRetry)
        {
            throw new InvalidOperationException($"A failed extraction is tried again at most {MostRetries} times.");
        }

        State = LearningExtractionState.Waiting;
        Touch(when);
    }

    public void Recover(bool stillRecording, ExtractionVersion version, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(version);

        DateTime when = Moving(at, "is picked up again after a start", Running);

        if (stillRecording)
        {
            Restart(LearningExtractionState.Following, version, when);

            return;
        }

        State = LearningExtractionState.Waiting;
        Touch(when);
    }

    private static string? Fault(
        LearningExtractionState state,
        ExtractionVersion? version,
        ExtractionFailureDetail? failure,
        int failures)
    {
        if (version is null && state is not LearningExtractionState.Waiting)
        {
            return "Only an extraction that has not been read is without a version.";
        }

        if ((failure is null) != (failures == 0))
        {
            return "The last failure is kept for as long as failures are counted.";
        }

        if (state is LearningExtractionState.Failed && failure is null)
        {
            return "A failed extraction says why.";
        }

        return state is LearningExtractionState.Done or LearningExtractionState.Partial && failures > 0
            ? "An extraction that read through counts no failures."
            : null;
    }

    private static void FromAReducedCopy(ExtractionVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (version.Origin is not ExtractionOrigin.ReducedCopy)
        {
            throw new ArgumentException("A reduced copy is imported with a version made from a reduced copy.", nameof(version));
        }
    }

    private static string? Unordered(IReadOnlyList<LearningDataGap> gaps)
    {
        for (int at = 1; at < gaps.Count; at++)
        {
            if (gaps[at].From < gaps[at - 1].Until)
            {
                return "Gaps are kept in the order they fall, and do not overlap.";
            }
        }

        return null;
    }

    private DateTime Moving(DateTime at, string what, params LearningExtractionState[] from)
    {
        DateTime when = UtcTimes.Required(at, nameof(at));

        if (!from.Contains(State))
        {
            throw new InvalidOperationException(
                $"An extraction {what} only when it is {string.Join(" or ", from)}, and this one is {State}.");
        }

        return when;
    }

    private void Settle(LearningExtractionState state, string what, DateTime at)
    {
        DateTime when = Moving(at, what, Running);

        State = state;
        Failure = null;
        Failures = 0;
        Touch(when);
    }

    private void Restart(LearningExtractionState state, ExtractionVersion version, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(version);

        State = state;
        Version = version;
        ReadThrough = TimeSpan.Zero;
        gaps = [];
        Sound = null;
        ForgetMatchingFailures();
        Touch(at);
    }

    private void ForgetMatchingFailures()
    {
        MatchingFailures = 0;
        MatchingFailedAt = null;
        MatchingRetryAt = null;
    }

    private void Touch(DateTime at)
    {
        if (at > UpdatedAt)
        {
            UpdatedAt = at;
        }
    }
}
