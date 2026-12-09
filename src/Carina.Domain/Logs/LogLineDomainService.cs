using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.Domain.Reservations;

namespace Carina.Domain.Logs;

public sealed class LogLineDomainService(
    ILogLineRepository lines,
    IEncodeJobRepository jobs,
    ILogSubjectLabelReader labels,
    ILogRecordingReader recordings,
    TimeProvider clock)
{
    public static readonly TimeSpan AroundARecording = TimeSpan.FromMinutes(1);

    public async Task<LogLinePage> ListAsync(LogLineAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ask);

        LogLineChoice chosen = await ChooseAsync(ask.Filter, cancellationToken);
        IReadOnlyList<LogLine> read = await lines.ListAsync(chosen.Selection, ask.Before, ask.After, ask.Limit + 1, cancellationToken);
        bool more = read.Count > ask.Limit;
        IReadOnlyList<LogLine> page = !more ? read
            : ask.After is not null && ask.Before is null ? WithoutTheLastStored(read)
            : [.. read.Take(ask.Limit)];

        return new LogLinePage(await LabelledAsync(page, cancellationToken), more);
    }

    public async Task<LogExportSize> SizeAsync(LogLineFilter filter, LogExportLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        LogLineChoice chosen = await ChooseAsync(filter, cancellationToken);

        return LogExportSize.Of(await lines.MeasureAsync(chosen.Selection, cancellationToken), limits);
    }

    public async Task<LogLineExport> ExportAsync(
        LogLineFilter filter,
        LogExportLimits limits,
        LogRedactionTargets? redacting,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        LogLineChoice chosen = await ChooseAsync(filter, cancellationToken);
        LogLineMeasure measure = await lines.MeasureAsync(chosen.Selection, cancellationToken);
        LogExportSize size = LogExportSize.Of(measure, limits);
        LogLineSelection held = chosen.Selection with { UpTo = measure.LastId };

        if (size.TooLarge)
        {
            return new LogLineExport(size, filter, chosen.Recording, chosen.Windows, null, AsyncEnumerable.Empty<LogLine>());
        }

        LogRedaction? redaction = redacting is null
            ? null
            : new LogRedaction(await TitlesAsync(held, measure, chosen.Recording, cancellationToken), redacting.Hosts, redacting.Places);

        return new LogLineExport(
            size,
            filter,
            chosen.Recording,
            chosen.Windows,
            redaction,
            lines.ReadOldestFirstAsync(held, cancellationToken));
    }

    private static IReadOnlyList<LogLine> WithoutTheLastStored(IReadOnlyList<LogLine> read)
    {
        long last = read.Max(line => line.Id);

        return [.. read.Where(line => line.Id != last)];
    }

    private async Task<LogLineChoice> ChooseAsync(LogLineFilter filter, CancellationToken cancellationToken)
    {
        LogLineSelection selection = new()
        {
            Source = filter.Source,
            Levels = filter.LevelsKept(),
            Text = string.IsNullOrEmpty(filter.Text) ? null : filter.Text,
            From = filter.From,
            To = filter.To,
        };

        if (filter.Recording is not { } recording)
        {
            return new LogLineChoice(selection, null, []);
        }

        LogRecordingTimes? times = await recordings.FindAsync(recording, cancellationToken);
        IReadOnlyList<EncodeJob> made = await jobs.ListForRecordingAsync(recording, cancellationToken);
        IReadOnlyList<LogWindow> windows = times is null ? [] : WindowsOf(times, made);
        IReadOnlyList<LogSubject> naming =
        [
            new LogSubject(LogSubjectKind.Recording, recording.Wire),
            .. made.Select(job => new LogSubject(LogSubjectKind.EncodeJob, job.Id.Wire)),
        ];

        return new LogLineChoice(selection with { Within = windows, Naming = naming }, times, windows);
    }

    private IReadOnlyList<LogWindow> WindowsOf(LogRecordingTimes times, IReadOnlyList<EncodeJob> made)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        return
        [
            new LogWindow(times.StartedAt - AroundARecording, times.StoppedAt is { } stopped ? stopped + AroundARecording : now),
            .. made
                .Where(job => job.StartedAt is not null)
                .Select(job => new LogWindow(job.StartedAt!.Value, job.EndedAt ?? now)),
        ];
    }

    private async Task<IReadOnlyList<string>> TitlesAsync(
        LogLineSelection held,
        LogLineMeasure measure,
        LogRecordingTimes? chosen,
        CancellationToken cancellationToken)
    {
        IEnumerable<string> asked = chosen is null ? [] : [chosen.Name];

        if (measure.Lines is 0)
        {
            return [.. asked];
        }

        LogSubjectLabels named = await LabelsAsync(await lines.SubjectsAsync(held, cancellationToken), cancellationToken);
        IReadOnlyList<string> recorded = await recordings.NamesBetweenAsync(measure.Earliest, measure.Latest, cancellationToken);

        return
        [
            .. asked
                .Concat(named.Recordings.Values)
                .Concat(named.EncodeJobs.Values.Select(job => job.Name).OfType<string>())
                .Concat(named.Reservations.Values)
                .Concat(recorded)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    private async Task<IReadOnlyList<LabelledLogLine>> LabelledAsync(IReadOnlyList<LogLine> page, CancellationToken cancellationToken)
    {
        LogSubjectLabels read = await LabelsAsync([.. page.SelectMany(line => line.Subjects ?? [])], cancellationToken);

        return [.. page.Select(line => new LabelledLogLine(line, [.. (line.Subjects ?? []).Select(subject => Labelled(subject, read))]))];
    }

    private async Task<LogSubjectLabels> LabelsAsync(IReadOnlyList<LogSubject> subjects, CancellationToken cancellationToken)
    {
        LogSubject[] named = [.. subjects.Distinct()];

        return named.Length is 0
            ? LogSubjectLabels.None
            : await labels.ReadAsync(
                [.. IdsOf(named, LogSubjectKind.Recording).Select(id => new RecordingId(id))],
                [.. IdsOf(named, LogSubjectKind.EncodeJob).Select(id => new EncodeJobId(id))],
                [.. IdsOf(named, LogSubjectKind.Reservation).Select(id => new ReservationId(id))],
                cancellationToken);
    }

    private static IEnumerable<Guid> IdsOf(IEnumerable<LogSubject> named, LogSubjectKind kind)
        => named
            .Where(subject => subject.Kind == kind)
            .Select(subject => GuidIn(subject.Id))
            .OfType<Guid>()
            .Distinct();

    private static LabelledLogSubject Labelled(LogSubject subject, LogSubjectLabels read)
        => (subject.Kind, GuidIn(subject.Id)) switch
        {
            (LogSubjectKind.Recording, { } id) => Recording(new RecordingId(id), read),
            (LogSubjectKind.EncodeJob, { } id) => EncodeJob(new EncodeJobId(id), read),
            (LogSubjectKind.Reservation, { } id) => Reservation(new ReservationId(id), read),
            _ => new LabelledLogSubject(subject.Kind, subject.Id, null, null),
        };

    private static LabelledLogSubject Recording(RecordingId id, LogSubjectLabels read)
        => new(LogSubjectKind.Recording, id.Wire, read.Recordings.GetValueOrDefault(id), null);

    private static LabelledLogSubject EncodeJob(EncodeJobId id, LogSubjectLabels read)
        => read.EncodeJobs.TryGetValue(id, out LogJobRecording? owner)
            ? new LabelledLogSubject(LogSubjectKind.EncodeJob, id.Value.ToString(), owner.Name, owner.Recording.Wire)
            : new LabelledLogSubject(LogSubjectKind.EncodeJob, id.Value.ToString(), null, null);

    private static LabelledLogSubject Reservation(ReservationId id, LogSubjectLabels read)
        => new(LogSubjectKind.Reservation, id.Value.ToString(), read.Reservations.GetValueOrDefault(id), null);

    private static Guid? GuidIn(string id)
        => Guid.TryParse(id, out Guid read) && read != Guid.Empty ? read : null;

    private sealed record LogLineChoice(LogLineSelection Selection, LogRecordingTimes? Recording, IReadOnlyList<LogWindow> Windows);
}
