using Carina.Domain.Encodings;
using Carina.Domain.Logs;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;
using Carina.TestSupport;

using LineLevel = Carina.Domain.Logs.LogLevel;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineDomainServiceTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly HeldLogLines lines = new();

    private readonly HeldEncodeJobs jobs = new();

    private readonly HeldLogSubjectLabels labels = new();

    private readonly HeldLogRecordings recordings = new();

    private readonly HandTurnedClock clock = new(new DateTimeOffset(Noon));

    [Fact(DisplayName = "FR-004: the lines come newest first, as many as asked for, saying whether older ones are left")]
    public async Task TheLinesComeNewestFirst()
    {
        lines.Hold([.. Enumerable.Range(1, 5).Select(id => Line(id))]);

        LogLinePage page = await Service().ListAsync(Ask(limit: 3), Cancel);

        Assert.Equal([5L, 4L, 3L], page.Lines.Select(line => line.Line.Id));
        Assert.True(page.More);
    }

    [Fact(DisplayName = "FR-004: the last page says nothing older is left")]
    public async Task TheLastPageSaysNothingOlderIsLeft()
    {
        lines.Hold([.. Enumerable.Range(1, 5).Select(id => Line(id))]);

        LogLinePage page = await Service().ListAsync(Ask(before: 3, limit: 2), Cancel);

        Assert.Equal([2L, 1L], page.Lines.Select(line => line.Line.Id));
        Assert.False(page.More);
    }

    [Fact(DisplayName = "FR-004: lines newer than one already read are the ones just after it, newest first, saying whether newer ones are left")]
    public async Task LinesNewerThanOneAlreadyReadAreTheOnesJustAfterIt()
    {
        lines.Hold([.. Enumerable.Range(1, 9).Select(id => Line(id))]);

        LogLinePage page = await Service().ListAsync(Ask(after: 3, limit: 2), Cancel);

        Assert.Equal([5L, 4L], page.Lines.Select(line => line.Line.Id));
        Assert.True(page.More);
    }

    [Fact(DisplayName = "FR-004: the newest lines after one already read leave nothing newer")]
    public async Task TheNewestLinesAfterOneAlreadyReadLeaveNothingNewer()
    {
        lines.Hold([.. Enumerable.Range(1, 5).Select(id => Line(id))]);

        LogLinePage page = await Service().ListAsync(Ask(after: 3, limit: 2), Cancel);

        Assert.Equal([5L, 4L], page.Lines.Select(line => line.Line.Id));
        Assert.False(page.More);
    }

    [Fact(DisplayName = "FR-004: the lines come by the time they were written, newest first, a line stored late under its own time and lines written at the same moment by their ids")]
    public async Task TheLinesComeByTheTimeTheyWereWritten()
    {
        lines.Hold(
            Line(1, at: Noon.AddSeconds(1)),
            Line(2, at: Noon.AddSeconds(4)),
            Line(3, source: LogSource.Driver, at: Noon.AddSeconds(3)),
            Line(4, source: LogSource.Driver, at: Noon.AddSeconds(3)),
            Line(5, at: Noon.AddSeconds(5)));

        LogLinePage page = await Service().ListAsync(Ask(), Cancel);

        Assert.Equal([5L, 2L, 4L, 3L, 1L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "FR-004: the lines before one are those older than it by time, then by id at the same moment, whatever their ids")]
    public async Task TheLinesBeforeOneAreOlderThanItByTime()
    {
        lines.Hold(
            Line(1, at: Noon.AddSeconds(1)),
            Line(2, at: Noon.AddSeconds(3)),
            Line(3, at: Noon.AddSeconds(5)),
            Line(4, source: LogSource.Driver, at: Noon.AddSeconds(2)),
            Line(5, source: LogSource.Driver, at: Noon.AddSeconds(3)),
            Line(6, source: LogSource.Driver, at: Noon.AddSeconds(4)));

        LogLinePage first = await Service().ListAsync(Ask(before: 5, limit: 2), Cancel);
        LogLinePage last = await Service().ListAsync(Ask(before: 4, limit: 2), Cancel);

        Assert.Equal([2L, 4L], first.Lines.Select(line => line.Line.Id));
        Assert.True(first.More);
        Assert.Equal([1L], last.Lines.Select(line => line.Line.Id));
        Assert.False(last.More);
    }

    [Fact(DisplayName = "FR-004: a line that is no longer held leaves nothing before it")]
    public async Task ALineNoLongerHeldLeavesNothingBeforeIt()
    {
        lines.Hold([.. Enumerable.Range(1, 5).Where(id => id is not 3).Select(id => Line(id))]);

        LogLinePage page = await Service().ListAsync(Ask(before: 3), Cancel);

        Assert.Empty(page.Lines);
        Assert.False(page.More);
    }

    [Fact(DisplayName = "FR-004: lines stored after one are the nearest stored after it, put in the order of their times, and the farthest stored is the one left for later")]
    public async Task LinesStoredAfterOneComeInTheOrderOfTheirTimes()
    {
        lines.Hold(
            Line(1, at: Noon.AddSeconds(10)),
            Line(2, at: Noon.AddSeconds(12)),
            Line(3, source: LogSource.Driver, at: Noon.AddSeconds(11)),
            Line(4, source: LogSource.Driver, at: Noon.AddSeconds(11)),
            Line(5, at: Noon.AddSeconds(9)),
            Line(6, at: Noon.AddSeconds(8)));

        LogLinePage some = await Service().ListAsync(Ask(after: 1, limit: 4), Cancel);
        LogLinePage rest = await Service().ListAsync(Ask(after: 5, limit: 4), Cancel);

        Assert.Equal([2L, 4L, 3L, 5L], some.Lines.Select(line => line.Line.Id));
        Assert.True(some.More);
        Assert.Equal([6L], rest.Lines.Select(line => line.Line.Id));
        Assert.False(rest.More);
    }

    [Fact(DisplayName = "FR-004: choosing errors keeps the critical lines too")]
    public async Task ChoosingErrorsKeepsTheCriticalLinesToo()
    {
        lines.Hold(
            Line(1, level: LineLevel.Information),
            Line(2, level: LineLevel.Warning),
            Line(3, level: LineLevel.Error),
            Line(4, level: LineLevel.Critical));

        LogLinePage page = await Service().ListAsync(Ask(new LogLineFilter { Levels = [LogLevelChoice.Error] }), Cancel);

        Assert.Equal([4L, 3L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "FR-004: the levels chosen are kept together, and the service chosen narrows them")]
    public async Task TheLevelsChosenAreKeptTogether()
    {
        lines.Hold(
            Line(1, level: LineLevel.Information),
            Line(2, level: LineLevel.Warning, source: LogSource.Driver),
            Line(3, level: LineLevel.Warning),
            Line(4, level: LineLevel.Error, source: LogSource.Driver));

        LogLinePage page = await Service().ListAsync(
            Ask(new LogLineFilter { Source = LogSource.Driver, Levels = [LogLevelChoice.Warning, LogLevelChoice.Error] }),
            Cancel);

        Assert.Equal([4L, 2L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "S-1: a recording chooses the lines of both services from a minute before it began to a minute after it stopped, and while each of its encode jobs ran")]
    public async Task ARecordingChoosesTheLinesOfItsTimes()
    {
        RecordingId recording = RecordingId.New();
        recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", Noon.AddMinutes(10), Noon.AddMinutes(40));
        EncodeJob ran = Queued(recording);
        ran.Start(Noon.AddMinutes(50));
        ran.Fail(EncodeFailure.FfmpegExitedNonZero, "made up", Noon.AddMinutes(55));
        EncodeJob running = Queued(recording);
        running.Start(Noon.AddMinutes(70));
        jobs.Jobs.AddRange([ran, running, Queued(recording)]);
        lines.Hold(
            Line(1, at: Noon.AddMinutes(9).AddTicks(-1)),
            Line(2, at: Noon.AddMinutes(9), source: LogSource.Driver),
            Line(3, at: Noon.AddMinutes(41)),
            Line(4, at: Noon.AddMinutes(41).AddTicks(1), source: LogSource.Driver),
            Line(5, at: Noon.AddMinutes(50)),
            Line(6, at: Noon.AddMinutes(55), source: LogSource.Driver),
            Line(7, at: Noon.AddMinutes(56)),
            Line(8, at: Noon.AddMinutes(70), source: LogSource.Driver),
            Line(9, at: Noon.AddMinutes(90)),
            Line(10, at: Noon.AddMinutes(90).AddTicks(1)));
        clock.Turn(TimeSpan.FromMinutes(90));

        LogLinePage page = await Service().ListAsync(Ask(new LogLineFilter { Recording = recording }), Cancel);

        Assert.Equal([9L, 8L, 6L, 5L, 3L, 2L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "S-1: a recording still being written chooses its lines up to now")]
    public async Task ARecordingStillBeingWrittenChoosesItsLinesUpToNow()
    {
        RecordingId recording = RecordingId.New();
        recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", Noon, null);
        lines.Hold(Line(1, at: Noon.AddMinutes(30)), Line(2, at: Noon.AddMinutes(30).AddTicks(1)));
        clock.Turn(TimeSpan.FromMinutes(30));

        LogLinePage page = await Service().ListAsync(Ask(new LogLineFilter { Recording = recording }), Cancel);

        Assert.Equal([1L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "FR-004: a recording also chooses the lines outside its times that name it or one of its encode jobs, and not those naming another")]
    public async Task ARecordingAlsoChoosesTheLinesThatNameIt()
    {
        RecordingId recording = RecordingId.New();
        recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", Noon, Noon.AddMinutes(30));
        EncodeJob queued = Queued(recording);
        jobs.Jobs.Add(queued);
        lines.Hold(
            Line(1, at: Noon.AddHours(-2), subjects: [new LogSubject(LogSubjectKind.EncodeJob, queued.Id.Wire)]),
            Line(2, at: Noon.AddMinutes(10), source: LogSource.Driver),
            Line(3, at: Noon.AddHours(5), subjects: [new LogSubject(LogSubjectKind.Recording, recording.Wire)]),
            Line(4, at: Noon.AddHours(5), subjects: [new LogSubject(LogSubjectKind.Recording, RecordingId.New().Wire)]),
            Line(5, at: Noon.AddHours(6)));
        clock.Turn(TimeSpan.FromHours(7));
        LogLineFilter chosen = new() { Recording = recording };

        LogLinePage page = await Service().ListAsync(Ask(chosen), Cancel);
        LogExportSize size = await Service().SizeAsync(chosen, LogExportLimits.Default, Cancel);
        LogLineExport export = await Service().ExportAsync(chosen, LogExportLimits.Default, null, Cancel);

        Assert.Equal([3L, 2L, 1L], page.Lines.Select(line => line.Line.Id));
        Assert.Equal(3, size.Lines);
        Assert.Equal([1L, 2L, 3L], (await export.Lines.ToListAsync()).Select(line => line.Id));
    }

    [Fact(DisplayName = "FR-004: a recording the ledger no longer holds chooses only the lines that name it")]
    public async Task ARecordingTheLedgerDoesNotHoldChoosesTheLinesThatNameIt()
    {
        RecordingId gone = RecordingId.New();
        lines.Hold(Line(1), Line(2, subjects: [new LogSubject(LogSubjectKind.Recording, gone.Wire)]));

        LogLinePage page = await Service().ListAsync(Ask(new LogLineFilter { Recording = gone }), Cancel);

        Assert.Equal([2L], page.Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "FR-004: a period chooses the lines written from its start to its end, and a recording narrows it further")]
    public async Task APeriodChoosesTheLinesWrittenWithinIt()
    {
        RecordingId recording = RecordingId.New();
        recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", Noon.AddSeconds(4), Noon.AddSeconds(20));
        lines.Hold([.. Enumerable.Range(1, 9).Select(id => Line(id))]);
        LogLineFilter period = new() { From = Noon.AddSeconds(3), To = Noon.AddSeconds(6) };

        Assert.Equal([6L, 5L, 4L, 3L], (await Service().ListAsync(Ask(period), Cancel)).Lines.Select(line => line.Line.Id));
        Assert.Equal([6L, 5L, 4L, 3L, 2L, 1L], (await Service().ListAsync(Ask(new LogLineFilter { To = Noon.AddSeconds(6) }), Cancel)).Lines.Select(line => line.Line.Id));
        Assert.Equal([9L, 8L, 7L], (await Service().ListAsync(Ask(new LogLineFilter { From = Noon.AddSeconds(7) }), Cancel)).Lines.Select(line => line.Line.Id));
        Assert.Equal(
            [6L, 5L, 4L, 3L],
            (await Service().ListAsync(Ask(period with { Recording = recording }), Cancel)).Lines.Select(line => line.Line.Id));
    }

    [Fact(DisplayName = "FR-005: a recording is labelled with its programme, and an encode job with its recording's programme and id")]
    public async Task SubjectsAreLabelledWithTheirProgrammes()
    {
        RecordingId recording = RecordingId.New();
        EncodeJobId job = EncodeJobId.New();
        ReservationId reservation = ReservationId.New();
        labels.Recordings[recording] = "Made-up Programme";
        labels.EncodeJobs[job] = new LogJobRecording(recording, "Made-up Programme");
        labels.Reservations[reservation] = "Made-up Reservation";
        lines.Hold(Line(1, subjects:
        [
            new LogSubject(LogSubjectKind.Recording, recording.Wire),
            new LogSubject(LogSubjectKind.EncodeJob, job.Wire),
            new LogSubject(LogSubjectKind.Reservation, reservation.Value.ToString()),
        ]));

        LogLinePage page = await Service().ListAsync(Ask(), Cancel);

        Assert.Equal(
            [
                new LabelledLogSubject(LogSubjectKind.Recording, recording.Wire, "Made-up Programme", null),
                new LabelledLogSubject(LogSubjectKind.EncodeJob, job.Value.ToString(), "Made-up Programme", recording.Wire),
                new LabelledLogSubject(LogSubjectKind.Reservation, reservation.Value.ToString(), "Made-up Reservation", null),
            ],
            Assert.Single(page.Lines).Subjects);
    }

    [Fact(DisplayName = "FR-005: subjects whose programme is gone keep only their ids")]
    public async Task SubjectsWhoseProgrammeIsGoneKeepOnlyTheirIds()
    {
        RecordingId recording = RecordingId.New();
        EncodeJobId job = EncodeJobId.New();
        lines.Hold(Line(1, subjects:
        [
            new LogSubject(LogSubjectKind.Recording, recording.Wire),
            new LogSubject(LogSubjectKind.EncodeJob, job.Wire),
            new LogSubject(LogSubjectKind.Recording, "not-an-id"),
        ]));

        LogLinePage page = await Service().ListAsync(Ask(), Cancel);

        Assert.Equal(
            [
                new LabelledLogSubject(LogSubjectKind.Recording, recording.Wire, null, null),
                new LabelledLogSubject(LogSubjectKind.EncodeJob, job.Value.ToString(), null, null),
                new LabelledLogSubject(LogSubjectKind.Recording, "not-an-id", null, null),
            ],
            Assert.Single(page.Lines).Subjects);
    }

    [Fact(DisplayName = "FR-005: a page that names nothing does not look up any programme")]
    public async Task APageThatNamesNothingDoesNotLookUpAnyProgramme()
    {
        lines.Hold(Line(1));

        await Service().ListAsync(Ask(), Cancel);

        Assert.Equal(0, labels.Reads);
    }

    [Fact(DisplayName = "FR-008: the export reads every line chosen oldest first by the time it was written, both services mixed, with nothing left out")]
    public async Task TheExportReadsEveryLineChosenOldestFirst()
    {
        lines.Hold(
            Line(1, level: LineLevel.Warning, at: Noon.AddSeconds(5)),
            Line(2, at: Noon.AddSeconds(1)),
            Line(3, level: LineLevel.Warning, source: LogSource.Driver, at: Noon.AddSeconds(2)),
            Line(4, level: LineLevel.Warning, at: Noon.AddSeconds(2)));
        lines.Hold([.. Enumerable.Range(5, 10_001).Select(id => Line(id, level: LineLevel.Warning, at: Noon.AddMinutes(1).AddSeconds(id)))]);

        LogLineExport export = await Service().ExportAsync(new LogLineFilter { Levels = [LogLevelChoice.Warning] }, LogExportLimits.Default, null, Cancel);

        long[] read = [.. (await export.Lines.ToListAsync()).Select(line => line.Id)];
        Assert.Equal([3L, 4L, 1L, 5L], read[..4]);
        Assert.Equal(10_004, read.Length);
        Assert.Equal(10_004, export.Size.Lines);
        Assert.Null(export.Redaction);
    }

    [Fact(DisplayName = "FR-008: lines written after the export was measured are left out, so the count it gives is the count it holds")]
    public async Task LinesWrittenAfterTheExportWasMeasuredAreLeftOut()
    {
        lines.Hold(Line(1), Line(2));

        LogLineExport export = await Service().ExportAsync(new LogLineFilter(), LogExportLimits.Default, null, Cancel);
        lines.Hold(Line(3));

        Assert.Equal([1L, 2L], (await export.Lines.ToListAsync()).Select(line => line.Id));
        Assert.Equal(2, export.Size.Lines);
    }

    [Fact(DisplayName = "FR-010: the size is the bytes of the category, the message and the exception of each line, a fixed width for the head of each, and the indent of every line after the first")]
    public async Task TheSizeIsTheBytesOfEachLineAndAFixedHead()
    {
        lines.Hold(
            LogLine.Rehydrate(1, Noon, LogSource.Api, LineLevel.Error, "Made.Up", "Écrit.\nAgain.", "System.Exception: x\n   at Made.Up()", null),
            LogLine.Rehydrate(2, Noon, LogSource.Driver, LineLevel.Information, "Made.Up", "line", null, null));

        LogExportSize size = await Service().SizeAsync(new LogLineFilter(), LogExportLimits.Default, Cancel);

        Assert.Equal(
            new LogExportSize(2, 7 + 14 + 35 + 7 + 4 + (2 * LogExportSize.HeadWidth) + 4 + (4 + 4 + 1), false, false),
            size);
    }

    [Fact(DisplayName = "FR-010: every kind of line break counts an indent, a carriage return and line feed together as one")]
    public void EveryKindOfLineBreakCountsAnIndent()
    {
        Assert.Equal(
            (4 * 6) + (4 * 2) + 1,
            LogExportSize.IndentsOf("A\rB\u2028C\u2029D\u0085E\fF\r\nG", "X\u2028Y"));
    }

    [Theory(DisplayName = "FR-008: above the first limit the export is compressed, and above the second it is refused")]
    [InlineData(99, false, false)]
    [InlineData(100, false, false)]
    [InlineData(101, true, false)]
    [InlineData(200, true, false)]
    [InlineData(201, true, true)]
    public async Task AboveTheLimitsTheExportIsCompressedOrRefused(int bytes, bool compressed, bool tooLarge)
    {
        lines.Hold(LogLine.Rehydrate(1, Noon, LogSource.Api, LineLevel.Information, string.Empty, new string('x', bytes - LogExportSize.HeadWidth), null, null));
        LogExportLimits limits = new(100, 200);

        LogExportSize size = await Service().SizeAsync(new LogLineFilter(), limits, Cancel);
        LogLineExport export = await Service().ExportAsync(new LogLineFilter(), limits, null, Cancel);

        Assert.Equal((bytes, compressed, tooLarge), (size.Bytes, size.Compressed, size.TooLarge));
        Assert.Equal(size, export.Size);
        Assert.Equal(tooLarge ? 0 : 1, (await export.Lines.ToListAsync()).Count);
    }

    [Fact(DisplayName = "S-4: redacting hides the programmes the lines name and the programmes recorded within the period, and the hosts handed in")]
    public async Task RedactingHidesTheProgrammesAndTheHosts()
    {
        RecordingId named = RecordingId.New();
        EncodeJobId job = EncodeJobId.New();
        labels.Recordings[named] = "Named Show";
        labels.EncodeJobs[job] = new LogJobRecording(RecordingId.New(), "Encoded Show");
        recordings.Recordings[RecordingId.New()] = new LogRecordingTimes("Recorded Show", Noon.AddMinutes(-30), Noon.AddSeconds(1));
        recordings.Recordings[RecordingId.New()] = new LogRecordingTimes("Earlier Show", Noon.AddMinutes(-30), Noon.AddMinutes(-1));
        lines.Hold(
            LogLine.Rehydrate(1, Noon.AddSeconds(1), LogSource.Api, LineLevel.Information, "Made.Up", "Named Show, Encoded Show, Recorded Show and Earlier Show at db.example.test.", null,
                [new LogSubject(LogSubjectKind.Recording, named.Wire), new LogSubject(LogSubjectKind.EncodeJob, job.Wire)]));

        LogLineExport export = await Service().ExportAsync(new LogLineFilter { From = Noon }, LogExportLimits.Default, new LogRedactionTargets(["db.example.test"], []), Cancel);

        Assert.Equal(
            "<title-1>, <title-2>, <title-3> and Earlier Show at <host-1>.",
            export.Redaction!.Redact(Assert.Single(await export.Lines.ToListAsync()).Message));
    }

    [Fact(DisplayName = "S-4: redacting the export of a recording hides the programmes recorded when a line naming it outside its times was written")]
    public async Task RedactingHidesTheProgrammesRecordedAroundALineThatNamesTheRecording()
    {
        RecordingId recording = RecordingId.New();
        recordings.Recordings[recording] = new LogRecordingTimes("Made-up Programme", Noon, Noon.AddMinutes(30));
        recordings.Recordings[RecordingId.New()] = new LogRecordingTimes("Later Show", Noon.AddHours(5), Noon.AddHours(6));
        lines.Hold(LogLine.Rehydrate(1, Noon.AddHours(5).AddMinutes(1), LogSource.Api, LineLevel.Information, "Made.Up", "Made-up Programme was removed while Later Show was written.", null,
            [new LogSubject(LogSubjectKind.Recording, recording.Wire)]));
        clock.Turn(TimeSpan.FromHours(7));

        LogLineExport export = await Service().ExportAsync(new LogLineFilter { Recording = recording }, LogExportLimits.Default, new LogRedactionTargets([], []), Cancel);

        Assert.Equal(
            "<title-1> was removed while <title-2> was written.",
            export.Redaction!.Redact(Assert.Single(await export.Lines.ToListAsync()).Message));
    }

    [Fact(DisplayName = "S-4: redacting hides the paths in the storage places handed in")]
    public async Task RedactingHidesThePathsInTheStoragePlaces()
    {
        lines.Hold(LogLine.Rehydrate(1, Noon, LogSource.Api, LineLevel.Information, "Made.Up", "Wrote /srv/made-up/one.ts and read /srv/other/two.ts.", null, null));

        LogLineExport export = await Service().ExportAsync(new LogLineFilter(), LogExportLimits.Default, new LogRedactionTargets([], ["/srv/made-up"]), Cancel);

        Assert.Equal(
            "Wrote <path-1>.ts and read /srv/other/two.ts.",
            export.Redaction!.Redact(Assert.Single(await export.Lines.ToListAsync()).Message));
    }

    [Fact(DisplayName = "S-1: the export of a recording says which recording and the times its lines were chosen from")]
    public async Task TheExportOfARecordingSaysItsTimes()
    {
        RecordingId recording = RecordingId.New();
        LogRecordingTimes times = new("Made-up Programme", Noon, Noon.AddMinutes(30));
        recordings.Recordings[recording] = times;

        LogLineExport export = await Service().ExportAsync(new LogLineFilter { Recording = recording }, LogExportLimits.Default, null, Cancel);

        Assert.Equal(times, export.Recording);
        Assert.Equal([new LogWindow(Noon.AddMinutes(-1), Noon.AddMinutes(31))], export.Windows);
    }

    private LogLineDomainService Service() => new(lines, jobs, labels, recordings, clock);

    private static LogLineAsk Ask(LogLineFilter? filter = null, long? before = null, long? after = null, int? limit = null)
        => LogLineAsk.For(filter ?? new LogLineFilter(), before, after, limit)!;

    private static LogLine Line(
        long id,
        LineLevel level = LineLevel.Information,
        LogSource source = LogSource.Api,
        IReadOnlyList<LogSubject>? subjects = null,
        DateTime? at = null)
        => LogLine.Rehydrate(id, at ?? Noon.AddSeconds(id), source, level, "Made.Up.Category", $"line {id}", null, subjects);

    private static EncodeJob Queued(RecordingId recording)
        => EncodeJob.Queue(
            EncodeJobId.New(),
            recording,
            EncodeProfileId.New(),
            EncodeDestinationId.New(),
            new OutputRoot("shelf"),
            Noon);
}
