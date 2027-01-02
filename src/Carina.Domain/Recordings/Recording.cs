using Carina.Domain.Base;
using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.DataBroadcast;
using Carina.Domain.Programmes;
using Carina.Domain.Quality;
using Carina.Domain.Reservations;

namespace Carina.Domain.Recordings;

public sealed class Recording
{
    public static readonly TimeSpan WindingUp = TimeSpan.FromMinutes(2);

    private List<Interruption> interruptions = [];

    private List<RecordingGap> gaps = [];

    private List<OutcomeDetail> outcomeDetail = [];

    private Recording()
    {
    }

    public RecordingId Id { get; private set; } = null!;

    public ReservationId? ReservationId { get; private set; }

    public NetworkId NetworkId { get; private set; } = null!;

    public ServiceId ServiceId { get; private set; } = null!;

    public EventId EventId { get; private set; } = null!;

    public DateTime ProgrammeStartsAt { get; private set; }

    public OutputRoot OutputRoot { get; private set; } = null!;

    public RecordingFileName FileName { get; private set; } = null!;

    public long? FileSizeObserved { get; private set; }

    public DateTime? ObservedAt { get; private set; }

    public DateTime StartedAtActual { get; private set; }

    public DateTime? StoppedAtActual { get; private set; }

    public DateTime? AbortedAt { get; private set; }

    public long WrittenDurationMs { get; private set; }

    public int ResumeCount { get; private set; }

    public IReadOnlyList<Interruption> Interruptions
    {
        get => interruptions;
        private set => interruptions = [.. value];
    }

    public IReadOnlyList<RecordingGap> Gaps
    {
        get => gaps;
        private set => gaps = [.. value];
    }

    public long MissedMs { get; private set; }

    public DateTime ExpectedWindowStart { get; private set; }

    public DateTime ExpectedWindowEnd { get; private set; }

    public DateTime PromisedWindowEnd { get; private set; }

    public RecordingOutcome? Outcome { get; private set; }

    public IReadOnlyList<OutcomeDetail> OutcomeDetail
    {
        get => outcomeDetail;
        private set => outcomeDetail = [.. value];
    }

    public bool CcMeasured { get; private set; }

    public long? CcDroppedPackets { get; private set; }

    public long? CcTotalPackets { get; private set; }

    public DropCounters Counters => DropCounters.Rehydrate(CcMeasured, CcDroppedPackets, CcTotalPackets);

    public DropTimeline Positions { get; private set; } = DropTimeline.Unlocated;

    public long? ScrambledPackets { get; private set; }

    public long EovfCount { get; private set; }

    public long? CarriedCcDroppedPackets { get; private set; }

    public long? CarriedCcTotalPackets { get; private set; }

    public DropTimeline CarriedPositions { get; private set; } = DropTimeline.Unlocated;

    public long? CarriedScrambledPackets { get; private set; }

    public long CarriedEovfCount { get; private set; }

    public CarriedCount Carried
        => new(
            DropCounters.Rehydrate(CarriedCcDroppedPackets is not null, CarriedCcDroppedPackets, CarriedCcTotalPackets),
            CarriedPositions,
            CarriedScrambledPackets,
            CarriedEovfCount);

    public DateTime? CountedSessionOpenedAt { get; private set; }

    public TunerDeviceId? TunerDeviceId { get; private set; }

    public ThumbnailState ThumbnailState { get; private set; } = ThumbnailState.Pending;

    public ThumbnailFault? ThumbnailFault { get; private set; }

    public CaptionState CaptionState { get; private set; } = CaptionState.Pending;

    public DateTime? CaptionsMadeAt { get; private set; }

    public int? CaptionPictures { get; private set; }

    public int CaptionAttempts { get; private set; }

    public DataBroadcastState DataBroadcastState { get; private set; } = DataBroadcastState.None;

    public DateTime? DataBroadcastMadeAt { get; private set; }

    public int? DataBroadcastModules { get; private set; }

    public int DataBroadcastAttempts { get; private set; }

    public DataBroadcastProgress DataBroadcast => new(DataBroadcastState, DataBroadcastAttempts, DataBroadcastModules);

    public DateTime? MeasuredUpdatedAt { get; private set; }

    public string SnapshotName { get; private set; } = string.Empty;

    public string SnapshotSummary { get; private set; } = string.Empty;

    public string SnapshotExtended { get; private set; } = string.Empty;

    public IReadOnlyList<ProgrammeGenre> SnapshotGenres { get; private set; } = [];

    public AudioMode SnapshotAudio { get; private set; }

    public int SnapshotSounds { get; private set; }

    public DateTime CapturedAt { get; private set; }

    public BroadcastGroupKey? BroadcastGroupKey { get; private set; }

    public BroadcastGroupRole BroadcastGroupRole { get; private set; }

    public DateTime? LeftBehindAt { get; private set; }

    public int? FilesLeftBehind { get; private set; }

    public DateTime? DescrambledAt { get; private set; }

    public bool EncodeWhenRecorded { get; private set; }

    public ProgrammeRef Programme => new(NetworkId, ServiceId, EventId, ProgrammeStartsAt);

    public bool IsInFlight => Outcome is null;

    public bool CanBeWatched => !IsInFlight;

    public RecordingEncodability Encodability
        => IsInFlight ? RecordingEncodability.StillBeingWritten
            : Outcome is RecordingOutcome.Failed ? RecordingEncodability.Failed
            : RecordingEncodability.Encodable;

    public bool LeftScrambled => !IsInFlight && EndedScrambled(outcomeDetail) && DescrambledAt is null;

    public bool ThumbnailShowsAnUnfinishedRecording
        => ThumbnailState is ThumbnailState.Ready && Outcome is RecordingOutcome.Truncated;

    public bool AwaitsAThumbnail => Outcome is not null && ThumbnailState is ThumbnailState.Pending;

    public bool AwaitsCaptions
        => Outcome is not null
           && (CaptionState is CaptionState.Pending
               || (CaptionState is CaptionState.Failed && CaptionAttempts < CaptionSettings.TriesAtMost)
               || DescrambledAt > CaptionsMadeAt);

    public bool AwaitsItsDataBroadcast => Outcome is not null && DataBroadcastState is DataBroadcastState.Coming;

    public bool DataBroadcastNeverCameDue => Outcome is not null && DataBroadcastState is DataBroadcastState.None;

    public bool DataBroadcastIsDueAgain => DataBroadcast.IsRetryDue;

    public TimeSpan Written => TimeSpan.FromMilliseconds(WrittenDurationMs);

    public bool IsOver(DateTime now) => AbortedAt is not null || ExpectedWindowEnd <= now;

    public bool MayStillBeWritten(DateTime now) => IsInFlight && now < (AbortedAt ?? ExpectedWindowEnd) + WindingUp;

    public bool IsDueToStop(DateTime now) => AbortedAt is null && ExpectedWindowEnd <= now;

    public bool FollowsItsProgramme => AbortedAt is null && ReservationId is not null;

    public DateTime CountedUntil => MeasuredUpdatedAt ?? StartedAtActual;

    public bool IsInterrupted => interruptions.Count > 0 && interruptions[^1].IsOpen;

    public bool KeepsCountingAt(DateTime now) => !IsOver(now) && now > CountedUntil;

    public bool Follows(RecordingGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);

        return gap.From >= StartedAtActual && gaps.All(kept => kept.Until != gap.Until && gap.From >= kept.Until);
    }

    public DateTime StoppedWritingAt(DateTime? lastWritten, DateTime noticed)
    {
        if (lastWritten is not { } written || written >= noticed)
        {
            return noticed;
        }

        DateTime earliest = LatestMoment();

        return written > earliest ? written : earliest;
    }

    public static Recording Begin(
        RecordingId id,
        ReservationId? reservationId,
        ProgrammeRef programme,
        OutputRoot outputRoot,
        RecordingFileName fileName,
        DateTime expectedWindowStart,
        DateTime expectedWindowEnd,
        ProgrammeSnapshot snapshot,
        BroadcastGroupKey? broadcastGroupKey,
        BroadcastGroupRole broadcastGroupRole,
        DateTime at,
        TunerDeviceId? tunerDeviceId = null,
        bool encodeWhenRecorded = true)
        => Rehydrate(
            id,
            reservationId,
            programme,
            outputRoot,
            fileName,
            null,
            null,
            at,
            null,
            null,
            0,
            0,
            [],
            expectedWindowStart,
            expectedWindowEnd,
            expectedWindowEnd,
            null,
            [],
            DropCounters.Unmeasured,
            DropTimeline.Unlocated,
            null,
            0,
            null,
            tunerDeviceId,
            ThumbnailState.Pending,
            snapshot,
            broadcastGroupKey,
            broadcastGroupRole,
            encodeWhenRecorded: encodeWhenRecorded);

    public static Recording CarriedOver(
        RecordingId id,
        ProgrammeRef programme,
        string name,
        OutputRoot outputRoot,
        RecordingFileName fileName,
        long fileSizeObserved,
        DateTime endAt,
        DateTime at)
    {
        ArgumentNullException.ThrowIfNull(programme);

        DateTime startAt = programme.StartsAt;

        return Rehydrate(
            id,
            null,
            programme,
            outputRoot,
            fileName,
            fileSizeObserved,
            at,
            startAt,
            endAt,
            endAt,
            (long)(endAt - startAt).TotalMilliseconds,
            0,
            [],
            startAt,
            endAt,
            endAt,
            RecordingOutcome.Complete,
            [],
            DropCounters.Unmeasured,
            DropTimeline.Unlocated,
            null,
            0,
            null,
            null,
            ThumbnailState.Pending,
            ProgrammeSnapshot.Of(
                name,
                string.Empty,
                [],
                [],
                startAt,
                AudioMode.Undetermined,
                ProgrammeSnapshot.SoundsUnannounced),
            null,
            BroadcastGroupRole.Standalone);
    }

    public static Recording Rehydrate(
        RecordingId id,
        ReservationId? reservationId,
        ProgrammeRef programme,
        OutputRoot outputRoot,
        RecordingFileName fileName,
        long? fileSizeObserved,
        DateTime? observedAt,
        DateTime startedAtActual,
        DateTime? stoppedAtActual,
        DateTime? abortedAt,
        long writtenDurationMs,
        int resumeCount,
        IReadOnlyList<Interruption> interruptions,
        DateTime expectedWindowStart,
        DateTime expectedWindowEnd,
        DateTime promisedWindowEnd,
        RecordingOutcome? outcome,
        IReadOnlyList<OutcomeDetail> outcomeDetail,
        DropCounters counters,
        DropTimeline positions,
        long? scrambledPackets,
        long eovfCount,
        DateTime? measuredUpdatedAt,
        TunerDeviceId? tunerDeviceId,
        ThumbnailState thumbnailState,
        ProgrammeSnapshot snapshot,
        BroadcastGroupKey? broadcastGroupKey,
        BroadcastGroupRole broadcastGroupRole,
        ThumbnailFault? thumbnailFault = null,
        DateTime? leftBehindAt = null,
        int? filesLeftBehind = null,
        bool encodeWhenRecorded = true,
        DateTime? descrambledAt = null,
        IReadOnlyList<RecordingGap>? gaps = null,
        CarriedCount? carried = null,
        DateTime? countedSessionOpenedAt = null,
        CaptionState captionState = CaptionState.Pending,
        DateTime? captionsMadeAt = null,
        int? captionPictures = null,
        int captionAttempts = 0,
        DataBroadcastProgress? dataBroadcast = null,
        DateTime? dataBroadcastMadeAt = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(programme);
        ArgumentNullException.ThrowIfNull(outputRoot);
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(interruptions);
        ArgumentNullException.ThrowIfNull(outcomeDetail);
        ArgumentNullException.ThrowIfNull(counters);
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!fileName.Names(id))
        {
            throw new ArgumentException(
                "A recording file carries the id of the recording it holds, so the two can always find each other.",
                nameof(fileName));
        }

        if (expectedWindowEnd <= expectedWindowStart)
        {
            throw new ArgumentException("A recording window ends after it starts.", nameof(expectedWindowEnd));
        }

        if (promisedWindowEnd <= expectedWindowStart)
        {
            throw new ArgumentException(
                "The end a recording was promised comes after its window starts.",
                nameof(promisedWindowEnd));
        }

        if (promisedWindowEnd > expectedWindowEnd)
        {
            throw new ArgumentException(
                "Following a programme only ever moves a recording's end later, so the end it was promised is not after the one it has.",
                nameof(promisedWindowEnd));
        }

        if (writtenDurationMs < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(writtenDurationMs),
                writtenDurationMs,
                "A recording cannot have written a negative length.");
        }

        if (resumeCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(resumeCount), resumeCount, "A resume count is not negative.");
        }

        if (fileSizeObserved is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fileSizeObserved),
                fileSizeObserved,
                "A file is not smaller than empty.");
        }

        if (fileSizeObserved is null != observedAt is null)
        {
            throw new ArgumentException(
                "A size that was read off the disk says when it was read.",
                nameof(observedAt));
        }

        if (scrambledPackets is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scrambledPackets),
                scrambledPackets,
                "A count of packets left scrambled is not negative.");
        }

        if (eovfCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(eovfCount), eovfCount, "An overflow count is not negative.");
        }

        RefuseAPositionNothingCounted(counters, positions, scrambledPackets);
        RefuseACarryBeyondTheCount(carried ?? CarriedCount.Nothing, counters, scrambledPackets, eovfCount);
        RefuseAMeasurementFromNoTuner(counters, eovfCount, tunerDeviceId);
        RefuseAReasonFromNoTuner(outcomeDetail, tunerDeviceId);
        RefuseAReasonBeforeTheRecordingBegan(outcomeDetail, startedAtActual);

        RefuseAThumbnailForAFailure(outcome, thumbnailState);
        RefuseAPictureThatDoesNotSayWhyItIsMissing(thumbnailState, thumbnailFault);
        RefuseAHistoryThatDoesNotAddUp(interruptions, resumeCount, startedAtActual);
        RefuseGapsThatDoNotFollowOneAnother(gaps ?? [], startedAtActual);
        RefuseATimeBeforeTheRecordingBegan(startedAtActual, stoppedAtActual, nameof(stoppedAtActual));
        RefuseATimeBeforeTheRecordingBegan(startedAtActual, abortedAt, nameof(abortedAt));
        RefuseATimeBeforeTheRecordingBegan(startedAtActual, observedAt, nameof(observedAt));
        RefuseATimeBeforeTheRecordingBegan(startedAtActual, measuredUpdatedAt, nameof(measuredUpdatedAt));

        if (counters.Measured && measuredUpdatedAt is null)
        {
            throw new ArgumentException("Counted packets say when they were last counted.", nameof(measuredUpdatedAt));
        }

        if (!Enum.IsDefined(broadcastGroupRole))
        {
            throw new ArgumentOutOfRangeException(
                nameof(broadcastGroupRole),
                broadcastGroupRole,
                "A recording names a role it can hold.");
        }

        if (broadcastGroupRole is not Reservations.BroadcastGroupRole.Standalone && broadcastGroupKey is null)
        {
            throw new ArgumentException(
                $"A recording in the {broadcastGroupRole} role names the broadcast it belongs to.",
                nameof(broadcastGroupKey));
        }

        if (outcome is { } settled)
        {
            RefuseAnUnreachableOutcome(settled, abortedAt, fileSizeObserved, stoppedAtActual, outcomeDetail);
        }

        RefuseALeftoverThatDoesNotAddUp(outcome, leftBehindAt, filesLeftBehind);
        RefuseATimeBeforeTheRecordingBegan(startedAtActual, leftBehindAt, nameof(leftBehindAt));
        RefuseADescramblingThatDoesNotAddUp(outcome, outcomeDetail, stoppedAtActual, descrambledAt);
        RefuseCaptionsThatDoNotAddUp(captionState, captionPictures);
        RefuseCaptionsKeptThatDoNotAddUp(outcome, captionState, captionsMadeAt, captionAttempts);

        DataBroadcastProgress progress = dataBroadcast ?? DueOnceEnded(outcome);

        RefuseADataBroadcastThatDoesNotAddUp(outcome, progress, dataBroadcastMadeAt);

        return new Recording
        {
            Id = id,
            ReservationId = reservationId,
            NetworkId = programme.NetworkId,
            ServiceId = programme.ServiceId,
            EventId = programme.EventId,
            ProgrammeStartsAt = programme.StartsAt,
            OutputRoot = outputRoot,
            FileName = fileName,
            FileSizeObserved = fileSizeObserved,
            ObservedAt = UtcTimes.Optional(observedAt, nameof(observedAt)),
            StartedAtActual = UtcTimes.Required(startedAtActual, nameof(startedAtActual)),
            StoppedAtActual = UtcTimes.Optional(stoppedAtActual, nameof(stoppedAtActual)),
            AbortedAt = UtcTimes.Optional(abortedAt, nameof(abortedAt)),
            WrittenDurationMs = writtenDurationMs,
            ResumeCount = resumeCount,
            ExpectedWindowStart = UtcTimes.Required(expectedWindowStart, nameof(expectedWindowStart)),
            ExpectedWindowEnd = UtcTimes.Required(expectedWindowEnd, nameof(expectedWindowEnd)),
            PromisedWindowEnd = UtcTimes.Required(promisedWindowEnd, nameof(promisedWindowEnd)),
            Outcome = outcome,
            CcMeasured = counters.Measured,
            CcDroppedPackets = counters.Dropped,
            CcTotalPackets = counters.Total,
            Positions = positions,
            ScrambledPackets = scrambledPackets,
            EovfCount = eovfCount,
            CarriedCcDroppedPackets = carried?.Counters.Dropped,
            CarriedCcTotalPackets = carried?.Counters.Total,
            CarriedPositions = carried?.Positions ?? DropTimeline.Unlocated,
            CarriedScrambledPackets = carried?.ScrambledPackets,
            CarriedEovfCount = carried?.Overflows ?? 0,
            CountedSessionOpenedAt = ToTheMillisecond(
                UtcTimes.Optional(countedSessionOpenedAt, nameof(countedSessionOpenedAt))),
            MeasuredUpdatedAt = UtcTimes.Optional(measuredUpdatedAt, nameof(measuredUpdatedAt)),
            TunerDeviceId = tunerDeviceId,
            ThumbnailState = thumbnailState,
            ThumbnailFault = thumbnailFault,
            SnapshotName = snapshot.Name,
            SnapshotSummary = snapshot.Summary,
            SnapshotExtended = snapshot.Extended,
            SnapshotGenres = snapshot.Genres,
            SnapshotAudio = snapshot.Audio,
            SnapshotSounds = snapshot.Sounds,
            CapturedAt = snapshot.CapturedAt,
            BroadcastGroupKey = broadcastGroupKey,
            BroadcastGroupRole = broadcastGroupRole,
            LeftBehindAt = UtcTimes.Optional(leftBehindAt, nameof(leftBehindAt)),
            FilesLeftBehind = filesLeftBehind,
            DescrambledAt = UtcTimes.Optional(descrambledAt, nameof(descrambledAt)),
            CaptionState = captionState,
            CaptionsMadeAt = UtcTimes.Optional(captionsMadeAt, nameof(captionsMadeAt)),
            CaptionPictures = captionPictures,
            CaptionAttempts = captionAttempts,
            DataBroadcastState = progress.State,
            DataBroadcastMadeAt = UtcTimes.Optional(dataBroadcastMadeAt, nameof(dataBroadcastMadeAt)),
            DataBroadcastModules = progress.Modules,
            DataBroadcastAttempts = progress.Attempts,
            EncodeWhenRecorded = encodeWhenRecorded,
            Interruptions = interruptions,
            Gaps = gaps ?? [],
            MissedMs = MissedIn(gaps ?? []),
            OutcomeDetail = outcomeDetail,
        };
    }

    public void Extend(DateTime expectedWindowEnd)
    {
        RefuseUnlessInFlight();

        if (expectedWindowEnd <= ExpectedWindowEnd)
        {
            throw new ArgumentException(
                $"A recording only ever follows a programme later, so expected a time after {ExpectedWindowEnd:O}.",
                nameof(expectedWindowEnd));
        }

        ExpectedWindowEnd = UtcTimes.Required(expectedWindowEnd, nameof(expectedWindowEnd));
    }

    public void Wrote(TimeSpan written)
    {
        RefuseUnlessInFlight();

        if (written < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(written), written, "A recording writes forwards.");
        }

        WrittenDurationMs += (long)written.TotalMilliseconds;
    }

    public void WroteUntilStoppedByHand(DateTime sessionOpenedAt, DateTime? lastWritten)
    {
        RefuseUnlessInFlight();
        DateTime opened = UtcTimes.Required(sessionOpenedAt, nameof(sessionOpenedAt));

        if (FirstAskedToStopByHandAt() is not { } asked)
        {
            return;
        }

        WroteOnUntil(opened, StoppedWritingAt(lastWritten, asked));
    }

    public void WroteUntilItsEnd(DateTime sessionOpenedAt, DateTime? endHeld)
    {
        RefuseUnlessInFlight();
        DateTime opened = UtcTimes.Required(sessionOpenedAt, nameof(sessionOpenedAt));

        if (AbortedAt is not { } asked
            || UtcTimes.Optional(endHeld, nameof(endHeld)) is not { } held
            || FirstAskedToStopByHandAt() is not null)
        {
            return;
        }

        WroteOnUntil(opened, held < asked ? held : asked);
    }

    private void WroteOnUntil(DateTime opened, DateTime until)
    {
        DateTime from = opened > CountedUntil ? opened : CountedUntil;

        if (until > from)
        {
            Wrote(until - from);
        }
    }

    public void Illustrate(ThumbnailState thumbnailState, ThumbnailFault? thumbnailFault = null)
    {
        RefuseAThumbnailForAFailure(Outcome, thumbnailState);
        RefuseAPictureThatDoesNotSayWhyItIsMissing(thumbnailState, thumbnailFault);

        ThumbnailState = thumbnailState;
        ThumbnailFault = thumbnailFault;
    }

    public void MovedTo(OutputRoot disk)
    {
        ArgumentNullException.ThrowIfNull(disk);

        if (IsInFlight)
        {
            throw new InvalidOperationException(
                "A recording still being written stays on the disk it is written to, so it is never moved.");
        }

        if (disk.Equals(OutputRoot))
        {
            throw new InvalidOperationException(
                $"The recording is on '{disk.Value}' already; a move takes it to another disk.");
        }

        OutputRoot = disk;
    }

    public void Erased(RecordingErasure erasure, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(erasure);

        if (IsInFlight)
        {
            throw new InvalidOperationException(
                "A recording still being written is never thrown away, so no erasure of it is kept.");
        }

        DateTime attempted = UtcTimes.Required(at, nameof(at));

        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, attempted, nameof(at));

        if (erasure.EverythingIsGone)
        {
            LeftBehindAt = null;
            FilesLeftBehind = null;

            return;
        }

        if (erasure.LeftFilesBehind)
        {
            LeftBehindAt = attempted;
            FilesLeftBehind = erasure.FilesLeft;
        }
    }

    public void Descrambled(DateTime at)
    {
        if (!LeftScrambled)
        {
            throw new InvalidOperationException(
                IsInFlight
                    ? "A recording still being written has not ended scrambled."
                    : "Only a recording that ended with its scrambling unresolved, and has not been descrambled since, is descrambled.");
        }

        DateTime descrambled = UtcTimes.Required(at, nameof(at));

        RefuseATimeBeforeTheRecordingBegan(StoppedAtActual!.Value, descrambled, nameof(at));

        DescrambledAt = descrambled;

        if (DataBroadcastState is DataBroadcastState.Made or DataBroadcastState.Missing or DataBroadcastState.Failed)
        {
            Keep(DataBroadcast.Descrambled(), null);
        }
    }

    public void Caption(CaptionState captionState, int? captionPictures, DateTime at)
    {
        if (IsInFlight)
        {
            throw new InvalidOperationException(
                "Captions are taken from a recording once it has ended, never while it is being written.");
        }

        RefuseCaptionsThatDoNotAddUp(captionState, captionPictures);

        DateTime settled = UtcTimes.Required(at, nameof(at));

        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, settled, nameof(at));

        CaptionState = captionState;
        CaptionPictures = captionPictures;
        CaptionsMadeAt = captionState is CaptionState.Pending ? null : settled;
        CaptionAttempts = captionState is CaptionState.Failed ? CaptionAttempts + 1 : 0;
    }

    public void DataBroadcastTaken(int modules, DateTime at) => Keep(DataBroadcast.Taken(modules), Settled(at));

    public void DataBroadcastFailed(DateTime at) => Keep(DataBroadcast.Failed(), Settled(at));

    public void DataBroadcastAgain() => Keep(DueAgain(), null);

    public void Adopt(string deviceId)
    {
        RefuseUnlessInFlight();

        if (TunerDeviceId is null && deviceId is { Length: > 0 })
        {
            Acquire(new TunerDeviceId(deviceId));
        }
    }

    public void Acquire(TunerDeviceId tunerDeviceId)
    {
        ArgumentNullException.ThrowIfNull(tunerDeviceId);
        RefuseUnlessInFlight();

        TunerDeviceId = tunerDeviceId;
    }

    public void Measure(
        DropCounters counters,
        DropTimeline positions,
        long? scrambledPackets,
        long eovfCount,
        DateTime at,
        DateTime? sessionOpenedAt = null)
    {
        ArgumentNullException.ThrowIfNull(counters);
        ArgumentNullException.ThrowIfNull(positions);
        RefuseUnlessInFlight();

        if (scrambledPackets is < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scrambledPackets),
                scrambledPackets,
                "A count of packets left scrambled is not negative.");
        }

        if (eovfCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(eovfCount), eovfCount, "An overflow count is not negative.");
        }

        RefuseAPositionNothingCounted(counters, positions, scrambledPackets);
        RefuseAMeasurementFromNoTuner(counters, eovfCount, TunerDeviceId);
        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, at, nameof(at));

        DateTime? opened = ToTheMillisecond(UtcTimes.Optional(sessionOpenedAt, nameof(sessionOpenedAt)))
                           ?? CountedSessionOpenedAt;
        CarriedCount carried = CountedSessionOpenedAt is { } counted && counted != opened
            ? new CarriedCount(Counters, Positions, ScrambledPackets, EovfCount)
            : Carried;
        DropCounters whole = Sum(carried.Counters, counters);
        TimeSpan into = opened is { } session && session > StartedAtActual ? session - StartedAtActual : TimeSpan.Zero;

        CarriedCcDroppedPackets = carried.Counters.Dropped;
        CarriedCcTotalPackets = carried.Counters.Total;
        CarriedPositions = carried.Positions;
        CarriedScrambledPackets = carried.ScrambledPackets;
        CarriedEovfCount = carried.Overflows;
        CountedSessionOpenedAt = opened;
        CcMeasured = whole.Measured;
        CcDroppedPackets = whole.Dropped;
        CcTotalPackets = whole.Total;
        Positions = carried.Positions.Then(positions, into);
        ScrambledPackets = Sum(carried.ScrambledPackets, scrambledPackets);
        EovfCount = carried.Overflows + eovfCount;
        MeasuredUpdatedAt = UtcTimes.Required(at, nameof(at));
    }

    private static DropCounters Sum(DropCounters before, DropCounters later)
    {
        if (!before.Measured)
        {
            return later;
        }

        return later.Measured
            ? DropCounters.Counted(
                before.Dropped.GetValueOrDefault() + later.Dropped.GetValueOrDefault(),
                before.Total.GetValueOrDefault() + later.Total.GetValueOrDefault())
            : before;
    }

    private static long? Sum(long? before, long? later)
        => before is null ? later : before + later.GetValueOrDefault();

    private static DateTime? ToTheMillisecond(DateTime? at)
        => at is { } moment ? moment.AddTicks(-(moment.Ticks % TimeSpan.TicksPerMillisecond)) : null;

    public void Interrupt(RecordingFault fault, DateTime at)
    {
        RefuseUnlessInFlight();
        RecordingFaults.BreaksARecording(fault);

        if (IsInterrupted)
        {
            throw new InvalidOperationException("This recording is already interrupted.");
        }

        RefuseATimeBeforeTheRecordingBegan(LatestMoment(), at, nameof(at));

        interruptions.Add(new Interruption(fault, UtcTimes.Required(at, nameof(at)), null));
    }

    public void Resume(DateTime at)
    {
        RefuseUnlessInFlight();

        if (!IsInterrupted)
        {
            throw new InvalidOperationException("This recording was not interrupted.");
        }

        RefuseATimeBeforeTheRecordingBegan(interruptions[^1].OccurredAt, at, nameof(at));

        interruptions[^1] = new Interruption(
            interruptions[^1].Fault,
            interruptions[^1].OccurredAt,
            UtcTimes.Required(at, nameof(at)));
        ResumeCount++;
    }

    public void Missed(RecordingGap gap)
    {
        ArgumentNullException.ThrowIfNull(gap);
        RefuseUnlessInFlight();

        if (gaps.Any(kept => kept.Until == gap.Until))
        {
            return;
        }

        RefuseGapsThatDoNotFollowOneAnother([.. gaps, gap], StartedAtActual);

        gaps.Add(gap);
        MissedMs = MissedIn(gaps);
        PlaceTheInterruptionOn(gap);
    }

    private void PlaceTheInterruptionOn(RecordingGap gap)
    {
        int index = interruptions.FindLastIndex(one => one.OccurredAt < gap.Until);

        if (index < 0 || (interruptions[index].ResumedAt is { } resumed && resumed <= gap.From))
        {
            return;
        }

        Interruption during = interruptions[index];
        DateTime previous = index is 0 ? StartedAtActual : interruptions[index - 1].ResumedAt!.Value;

        interruptions[index] = new Interruption(
            during.Fault,
            gap.From > previous ? gap.From : previous,
            during.ResumedAt is null ? null : gap.Until);
    }

    public void Note(OutcomeDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        RefuseUnlessInFlight();
        RefuseAnUnnamedFault(detail.Fault);
        RefuseAReasonFromNoTuner([detail], TunerDeviceId);
        RefuseAReasonBeforeTheRecordingBegan([detail], StartedAtActual);

        outcomeDetail.Add(detail);
    }

    public void NoteEndUndecided(DateTime at)
    {
        RefuseUnlessInFlight();

        if (outcomeDetail.Any(detail => detail.Fault is RecordingFault.EndStillUndecided))
        {
            return;
        }

        Note(new OutcomeDetail(RecordingFault.EndStillUndecided, null, string.Empty, at));
    }

    public void Prechecked(DiskPrecheckVerdict verdict, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(verdict);
        RefuseUnlessInFlight();

        if (!verdict.HasRoom)
        {
            Note(verdict.Detail(at));
        }
    }

    public void Abort(DateTime at)
    {
        RefuseUnlessInFlight();
        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, at, nameof(at));

        AbortedAt = UtcTimes.Required(at, nameof(at));
    }

    public void Settle(RecordingOutcome outcome, long fileSizeObserved, DateTime at)
    {
        RefuseUnlessInFlight();

        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A recording ends in one of three ways.");
        }

        if (fileSizeObserved < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(fileSizeObserved),
                fileSizeObserved,
                "A file is not smaller than empty.");
        }

        DateTime stopped = UtcTimes.Required(at, nameof(at));

        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, stopped, nameof(at));
        RefuseAnUnreachableOutcome(outcome, AbortedAt, fileSizeObserved, stopped, outcomeDetail);
        RefuseAThumbnailForAFailure(outcome, ThumbnailState);

        Outcome = outcome;
        FileSizeObserved = fileSizeObserved;
        ObservedAt = stopped;
        StoppedAtActual = stopped;

        if (DataBroadcastState is DataBroadcastState.None)
        {
            Keep(DataBroadcast.RecordingEnded(), null);
        }
    }

    public void FailOnAFullDisk(long? weighed, DateTime at)
    {
        RefuseUnlessInFlight();

        NoteEach(RecordingFaults.OfAFullDisk(weighed), at);
        Settle(RecordingOutcome.Failed, weighed ?? 0, at);
    }

    public void SettleOnWhatWasLeft(bool driverIsAnotherInstance, long? weighed, QualityBands bands, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(bands);
        RefuseUnlessInFlight();

        NoteEach(OrphanRecovery.WhyItEndedWhereItDid(driverIsAnotherInstance, weighed, LeftScrambledAs(bands)), at);
        Settle(OrphanRecovery.WhatIsLeftOf(weighed), weighed ?? 0, at);
    }

    public void Conclude(long? weighed, ExpectedBitrate bitrate, QualityBands bands, DateTime at)
    {
        ArgumentNullException.ThrowIfNull(bitrate);
        ArgumentNullException.ThrowIfNull(bands);
        RefuseUnlessInFlight();

        RecordingVerdict verdict = CompletionEvaluator.Judge(
            new RecordingEvidence(
                weighed,
                Written,
                ExpectedWindowStart,
                ExpectedWindowEnd,
                AbortedAt,
                LeftScrambledAs(bands),
                FirstAskedToStopByHandAt()),
            bitrate,
            CompletionTolerance.Default);

        foreach (OutcomeDetail detail in verdict.Detail(at))
        {
            Note(detail);
        }

        Settle(verdict.Outcome, weighed ?? 0, at);
    }

    public void ReachedItsEnd(DateTime? endHeld, DateTime now)
    {
        RefuseUnlessInFlight();

        if (AbortedAt is not null)
        {
            return;
        }

        DateTime told = endHeld ?? now;
        DateTime reached = told > now ? now : told;

        if (reached >= StartedAtActual)
        {
            Abort(reached);
        }
    }

    private DateTime? FirstAskedToStopByHandAt()
        => outcomeDetail
            .Where(detail => detail.Fault is RecordingFault.StoppedByHand)
            .Select(detail => (DateTime?)detail.NoticedAt)
            .Min();

    private QualityLevel LeftScrambledAs(QualityBands bands)
        => RecordingQuality.Of(Counters, ScrambledPackets, MissedMs, bands).Scrambled;

    private void NoteEach(IReadOnlyList<RecordingFault> faults, DateTime at)
    {
        foreach (RecordingFault fault in faults)
        {
            Note(new OutcomeDetail(fault, null, string.Empty, at));
        }
    }

    private static void RefuseAnUnreachableOutcome(
        RecordingOutcome outcome,
        DateTime? abortedAt,
        long? fileSizeObserved,
        DateTime? stoppedAtActual,
        IReadOnlyList<OutcomeDetail> detail)
    {
        if (!Enum.IsDefined(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "A recording ends in one of three ways.");
        }

        if (stoppedAtActual is null)
        {
            throw new ArgumentException("A recording that has an outcome has stopped.", nameof(stoppedAtActual));
        }

        if (outcome is RecordingOutcome.Complete && abortedAt is null)
        {
            throw new ArgumentException(
                "A recording is complete only when this side asked it to stop, so an end nobody asked for is not one.",
                nameof(outcome));
        }

        if (fileSizeObserved is null)
        {
            throw new ArgumentException(
                "A recording that has an outcome was weighed against the file on disk.",
                nameof(fileSizeObserved));
        }

        if (fileSizeObserved is 0 && outcome is not RecordingOutcome.Failed)
        {
            throw new ArgumentException("An empty file is a failure, whatever else was observed.", nameof(outcome));
        }

        if (outcome is not RecordingOutcome.Complete && detail.Count is 0)
        {
            throw new ArgumentException(
                $"A recording that ended {outcome} says why, in the classes the ledger holds.",
                nameof(detail));
        }
    }

    private static void RefuseALeftoverThatDoesNotAddUp(
        RecordingOutcome? outcome,
        DateTime? leftBehindAt,
        int? filesLeftBehind)
    {
        if (filesLeftBehind is not null && leftBehindAt is null)
        {
            throw new ArgumentException(
                "A count of files a deletion left behind says when that deletion was asked for.",
                nameof(leftBehindAt));
        }

        if (filesLeftBehind is < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(filesLeftBehind),
                filesLeftBehind,
                "A deletion that left files behind left at least one.");
        }

        if (leftBehindAt is not null && outcome is null)
        {
            throw new ArgumentException(
                "A recording still being written is never thrown away, so nothing was left behind by it.",
                nameof(leftBehindAt));
        }
    }

    private static void RefuseAPositionNothingCounted(
        DropCounters counters,
        DropTimeline positions,
        long? scrambledPackets)
    {
        if (!positions.Located)
        {
            return;
        }

        if (!counters.Measured)
        {
            throw new ArgumentException(
                "Nothing counted these packets, so there is nowhere in the stream to put them.",
                nameof(positions));
        }

        if (positions.Continuity > counters.Dropped)
        {
            throw new ArgumentException(
                $"A timeline places {positions.Continuity} lost packets, but only {counters.Dropped} were counted.",
                nameof(positions));
        }

        if (positions.Scrambled > (scrambledPackets ?? 0))
        {
            throw new ArgumentException(
                $"A timeline places {positions.Scrambled} scrambled packets, but only {scrambledPackets ?? 0} were counted.",
                nameof(positions));
        }
    }

    private static void RefuseACarryBeyondTheCount(
        CarriedCount carried,
        DropCounters counters,
        long? scrambledPackets,
        long eovfCount)
    {
        RefuseAPositionNothingCounted(carried.Counters, carried.Positions, carried.ScrambledPackets);

        if (carried.Counters.Measured
            && (!counters.Measured || carried.Counters.Dropped > counters.Dropped || carried.Counters.Total > counters.Total))
        {
            throw new ArgumentException(
                "A recording counts what its earlier sessions counted and more, never less.",
                nameof(carried));
        }

        if (carried.ScrambledPackets > (scrambledPackets ?? 0) || carried.Overflows > eovfCount)
        {
            throw new ArgumentException(
                "A recording counts what its earlier sessions counted and more, never less.",
                nameof(carried));
        }
    }

    private static void RefuseAThumbnailForAFailure(RecordingOutcome? outcome, ThumbnailState thumbnailState)
    {
        if (!Enum.IsDefined(thumbnailState))
        {
            throw new ArgumentOutOfRangeException(
                nameof(thumbnailState),
                thumbnailState,
                "A thumbnail is in one of the four states the ledger holds.");
        }

        if (outcome is RecordingOutcome.Failed && thumbnailState is ThumbnailState.Ready)
        {
            throw new ArgumentException(
                "A recording that failed has no picture, because a picture of it would say it was recorded.",
                nameof(thumbnailState));
        }
    }

    private static void RefuseAPictureThatDoesNotSayWhyItIsMissing(
        ThumbnailState thumbnailState,
        ThumbnailFault? thumbnailFault)
    {
        if (thumbnailFault is { } named && !Enum.IsDefined(named))
        {
            throw new ArgumentOutOfRangeException(
                nameof(thumbnailFault),
                thumbnailFault,
                "A thumbnail fault is one the ledger holds.");
        }

        if (thumbnailState is ThumbnailState.Failed && thumbnailFault is null)
        {
            throw new ArgumentException(
                "A picture that could not be drawn says what stopped it, in the classes the ledger holds.",
                nameof(thumbnailFault));
        }

        if (thumbnailState is not ThumbnailState.Failed && thumbnailFault is not null)
        {
            throw new ArgumentException(
                $"A picture that is {thumbnailState} was not stopped by anything, so it names no fault.",
                nameof(thumbnailFault));
        }
    }

    private static DataBroadcastProgress DueOnceEnded(RecordingOutcome? outcome)
        => outcome is null ? DataBroadcastProgress.NotYet : DataBroadcastProgress.NotYet.RecordingEnded();

    private static void RefuseADataBroadcastThatDoesNotAddUp(
        RecordingOutcome? outcome,
        DataBroadcastProgress progress,
        DateTime? madeAt)
    {
        if (progress.State is not DataBroadcastState.None && outcome is null)
        {
            throw new ArgumentException(
                "The data broadcast is taken from a recording once it has ended, never while it is being written.",
                nameof(outcome));
        }

        if (progress.State is DataBroadcastState.None or DataBroadcastState.Coming != madeAt is null)
        {
            throw new ArgumentException(
                "A record of the data broadcast that was taken, found missing or failed says when, and one not yet due or coming does not.",
                nameof(madeAt));
        }
    }

    private DataBroadcastProgress DueAgain()
        => DataBroadcastState switch
        {
            DataBroadcastState.None when !IsInFlight => DataBroadcast.RecordingEnded(),
            DataBroadcastState.Made => DataBroadcast.Lost(),
            _ => DataBroadcast.Retried(),
        };

    private DateTime Settled(DateTime at)
    {
        DateTime settled = UtcTimes.Required(at, nameof(at));

        RefuseATimeBeforeTheRecordingBegan(StartedAtActual, settled, nameof(at));

        return settled;
    }

    private void Keep(DataBroadcastProgress progress, DateTime? madeAt)
    {
        DataBroadcastState = progress.State;
        DataBroadcastModules = progress.Modules;
        DataBroadcastAttempts = progress.Attempts;
        DataBroadcastMadeAt = madeAt;
    }

    private static void RefuseCaptionsThatDoNotAddUp(CaptionState captionState, int? captionPictures)
    {
        if (!Enum.IsDefined(captionState))
        {
            throw new ArgumentOutOfRangeException(
                nameof(captionState),
                captionState,
                "Captions are in one of the four states the ledger holds.");
        }

        if (captionState is CaptionState.Ready != captionPictures is not null)
        {
            throw new ArgumentException(
                "Captions that are ready say how many changes they keep, and nothing else counts any.",
                nameof(captionPictures));
        }

        if (captionPictures is < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(captionPictures),
                captionPictures,
                "Captions that kept nothing are absent rather than ready.");
        }
    }

    private static void RefuseCaptionsKeptThatDoNotAddUp(
        RecordingOutcome? outcome,
        CaptionState captionState,
        DateTime? captionsMadeAt,
        int captionAttempts)
    {
        if (captionState is not CaptionState.Pending && outcome is null)
        {
            throw new ArgumentException(
                "Captions are taken from a recording once it has ended, never while it is being written.",
                nameof(captionState));
        }

        if (captionState is CaptionState.Pending != captionsMadeAt is null)
        {
            throw new ArgumentException(
                "Captions that were taken say when, and captions still waiting were not taken.",
                nameof(captionsMadeAt));
        }

        if (captionAttempts < 0 || captionState is CaptionState.Failed != captionAttempts > 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(captionAttempts),
                captionAttempts,
                "Only captions that failed count the times in a row they failed.");
        }
    }

    private static long MissedIn(IReadOnlyList<RecordingGap> gaps)
        => gaps.Sum(gap => (long)Math.Ceiling(gap.Lasts.TotalMilliseconds));

    private static void RefuseGapsThatDoNotFollowOneAnother(IReadOnlyList<RecordingGap> gaps, DateTime startedAtActual)
    {
        DateTime previous = startedAtActual;

        foreach (RecordingGap gap in gaps)
        {
            if (gap.From < previous)
            {
                throw new ArgumentException(
                    "Gaps fall after the recording began, in the order they happened, and none of them overlap.",
                    nameof(gaps));
            }

            previous = gap.Until;
        }
    }

    private DateTime LatestMoment()
        => interruptions.Count is 0
            ? StartedAtActual
            : interruptions[^1].ResumedAt ?? interruptions[^1].OccurredAt;

    private static void RefuseAReasonBeforeTheRecordingBegan(
        IReadOnlyList<OutcomeDetail> outcomeDetail,
        DateTime startedAtActual)
    {
        foreach (OutcomeDetail detail in outcomeDetail)
        {
            RefuseATimeBeforeTheRecordingBegan(startedAtActual, detail.NoticedAt, nameof(outcomeDetail));
        }
    }

    private static void RefuseAReasonFromNoTuner(
        IReadOnlyList<OutcomeDetail> outcomeDetail,
        TunerDeviceId? tunerDeviceId)
    {
        if (tunerDeviceId is not null)
        {
            return;
        }

        foreach (OutcomeDetail detail in outcomeDetail)
        {
            if (RecordingFaults.ThatReachedTheTuner.Contains(detail.Fault))
            {
                throw new ArgumentException(
                    $"A recording that ended in {detail.Fault} had a tuner, so it names which one it had.",
                    nameof(tunerDeviceId));
            }
        }
    }

    private static void RefuseAMeasurementFromNoTuner(
        DropCounters counters,
        long eovfCount,
        TunerDeviceId? tunerDeviceId)
    {
        if (tunerDeviceId is not null || (!counters.Measured && eovfCount is 0))
        {
            return;
        }

        throw new ArgumentException(
            "A count came off a tuner, so the recording names which one it came off.",
            nameof(tunerDeviceId));
    }

    private static void RefuseAHistoryThatDoesNotAddUp(
        IReadOnlyList<Interruption> interruptions,
        int resumeCount,
        DateTime startedAtActual)
    {
        DateTime previous = startedAtActual;
        int closed = 0;

        foreach (Interruption interruption in interruptions)
        {
            if (interruption.OccurredAt < previous)
            {
                throw new ArgumentException(
                    "Interruptions are kept in the order they happened, and none of them overlap.",
                    nameof(interruptions));
            }

            if (interruption.ResumedAt is { } resumedAt)
            {
                closed++;
                previous = resumedAt;
            }
            else
            {
                previous = interruption.OccurredAt;
            }
        }

        if (interruptions.Take(Math.Max(interruptions.Count - 1, 0)).Any(interruption => interruption.IsOpen))
        {
            throw new ArgumentException(
                "Only the last interruption is still open.",
                nameof(interruptions));
        }

        if (closed != resumeCount)
        {
            throw new ArgumentException(
                $"A recording that closed {closed} interruptions resumed {closed} times, not {resumeCount}.",
                nameof(resumeCount));
        }
    }

    private static void RefuseATimeBeforeTheRecordingBegan(DateTime began, DateTime? at, string parameterName)
    {
        if (at is { } moment && moment < began)
        {
            throw new ArgumentException(
                $"A recording runs forwards, so nothing about it happens before {began:O}.",
                parameterName);
        }
    }

    private static bool EndedScrambled(IReadOnlyList<OutcomeDetail> detail)
        => detail.Any(one => one.Fault is RecordingFault.ScramblingUnresolved);

    private static void RefuseADescramblingThatDoesNotAddUp(
        RecordingOutcome? outcome,
        IReadOnlyList<OutcomeDetail> detail,
        DateTime? stoppedAtActual,
        DateTime? descrambledAt)
    {
        if (descrambledAt is not { } descrambled)
        {
            return;
        }

        if (outcome is null || !EndedScrambled(detail))
        {
            throw new ArgumentException(
                "Only a recording that ended with its scrambling unresolved says when it was descrambled.",
                nameof(descrambledAt));
        }

        if (stoppedAtActual is { } stopped && descrambled < stopped)
        {
            throw new ArgumentException(
                $"A recording is descrambled after it stopped at {stopped:O}.",
                nameof(descrambledAt));
        }
    }

    private static void RefuseAnUnnamedFault(RecordingFault fault)
    {
        if (!Enum.IsDefined(fault))
        {
            throw new ArgumentOutOfRangeException(nameof(fault), fault, "A fault is one the ledger holds.");
        }
    }

    private void RefuseUnlessInFlight()
    {
        if (!IsInFlight)
        {
            throw new InvalidOperationException($"This recording already ended {Outcome}.");
        }
    }
}
