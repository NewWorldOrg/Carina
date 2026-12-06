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

    [Fact(DisplayName = "FR-004: a recording names the lines about it and about its encode jobs")]
    public async Task ARecordingNamesTheLinesAboutItAndItsEncodeJobs()
    {
        RecordingId recording = RecordingId.New();
        EncodeJob job = Queued(recording);
        jobs.Jobs.Add(job);
        lines.Hold(
            Line(1, subjects: [new LogSubject(LogSubjectKind.Recording, recording.Wire)]),
            Line(2, subjects: [new LogSubject(LogSubjectKind.Recording, RecordingId.New().Wire)]),
            Line(3, subjects: [new LogSubject(LogSubjectKind.EncodeJob, job.Id.Wire)]),
            Line(4));

        LogLinePage page = await Service().ListAsync(Ask(new LogLineFilter { Recording = recording }), Cancel);

        Assert.Equal([3L, 1L], page.Lines.Select(line => line.Line.Id));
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

    [Fact(DisplayName = "FR-008: the export holds every line chosen, newest first, with nothing left out")]
    public async Task TheExportHoldsEveryLineChosen()
    {
        lines.Hold(Line(1, level: LineLevel.Warning), Line(2), Line(3, level: LineLevel.Warning));

        LogLineExport export = await Service().ExportAsync(new LogLineFilter { Levels = [LogLevelChoice.Warning] }, Cancel);

        Assert.Equal([3L, 1L], export.Lines.Select(line => line.Id));
        Assert.Equal(0, export.Omitted);
    }

    [Fact(DisplayName = "FR-008: an export of more than 10,000 lines keeps the newest 10,000 and counts the rest")]
    public async Task AnExportOfMoreThanTenThousandLinesCountsTheRest()
    {
        lines.Hold([.. Enumerable.Range(1, LogLineExport.MostExported + 3).Select(id => Line(id))]);

        LogLineExport export = await Service().ExportAsync(new LogLineFilter(), Cancel);

        Assert.Equal(10_000, LogLineExport.MostExported);
        Assert.Equal(LogLineExport.MostExported, export.Lines.Count);
        Assert.Equal(LogLineExport.MostExported + 3L, export.Lines[0].Id);
        Assert.Equal(4L, export.Lines[^1].Id);
        Assert.Equal(3, export.Omitted);
    }

    private LogLineDomainService Service() => new(lines, jobs, labels);

    private static LogLineAsk Ask(LogLineFilter? filter = null, long? before = null, long? after = null, int? limit = null)
        => LogLineAsk.For(filter ?? new LogLineFilter(), before, after, limit)!;

    private static LogLine Line(
        long id,
        LineLevel level = LineLevel.Information,
        LogSource source = LogSource.Api,
        IReadOnlyList<LogSubject>? subjects = null)
        => LogLine.Rehydrate(id, Noon.AddSeconds(id), source, level, "Made.Up.Category", $"line {id}", null, subjects);

    private static EncodeJob Queued(RecordingId recording)
        => EncodeJob.Queue(
            EncodeJobId.New(),
            recording,
            EncodeProfileId.New(),
            EncodeDestinationId.New(),
            new OutputRoot("shelf"),
            Noon);
}
