using Carina.Domain.Logs;
using Carina.Infrastructure.Logs;

namespace Carina.Infrastructure.Tests.Unit.Infra.Logs;

[Trait("Category", "Unit")]
public sealed class LogSubjectNamesTests
{
    private const string Recording = "0123456789abcdef0123456789abcdef";

    private const string Job = "fedcba9876543210fedcba9876543210";

    private const string Reservation = "00112233445566778899aabbccddeeff";

    [Fact(DisplayName = "FR-001: the values named Recording, Job and Reservation are a recording, an encode job and a reservation")]
    public void TheValuesNamedRecordingJobAndReservationAreSubjects()
    {
        IReadOnlyList<LogSubject> subjects = LogSubjectNames.In(Values(
            ("Recording", Recording),
            ("Job", Job),
            ("Reservation", Reservation),
            ("{OriginalFormat}", "Made-up {Recording} {Job} {Reservation}")));

        Assert.Equal(
            [
                new LogSubject(LogSubjectKind.Recording, Recording),
                new LogSubject(LogSubjectKind.EncodeJob, Job),
                new LogSubject(LogSubjectKind.Reservation, Reservation),
            ],
            subjects);
    }

    [Fact(DisplayName = "FR-001: values under other names, empty values and none are not subjects")]
    public void ValuesUnderOtherNamesAreNotSubjects()
    {
        Assert.Empty(LogSubjectNames.In(Values(
            ("Root", "made-up-root"),
            ("recording", Recording),
            ("RecordingId", Recording),
            ("Recording", null),
            ("Job", " "))));
    }

    [Fact(DisplayName = "FR-001: a subject named twice in one line is kept once")]
    public void ASubjectNamedTwiceIsKeptOnce()
    {
        Assert.Single(LogSubjectNames.In(Values(("Recording", Recording), ("Recording", Recording))));
    }

    [Fact(DisplayName = "FR-001: a line written without structured values names no subject")]
    public void ALineWithoutStructuredValuesNamesNoSubject()
    {
        Assert.Empty(LogSubjectNames.In("A made-up line."));
    }

    [Fact(DisplayName = "FR-001: a number is kept as it is written in text")]
    public void ANumberIsKeptAsItIsWrittenInText()
    {
        Assert.Equal(
            [new LogSubject(LogSubjectKind.Reservation, "1234")],
            LogSubjectNames.In(Values(("Reservation", 1234))));
    }

    [Fact(DisplayName = "FR-001: an id written with hyphens or in capitals is kept as the thirty-two digits the ledger uses")]
    public void AnIdWrittenWithHyphensIsKeptAsThirtyTwoDigits()
    {
        Assert.Equal(
            [
                new LogSubject(LogSubjectKind.EncodeJob, Job),
                new LogSubject(LogSubjectKind.Recording, Recording),
            ],
            LogSubjectNames.In(Values(
                ("Job", "fedcba98-7654-3210-fedc-ba9876543210"),
                ("Recording", Recording.ToUpperInvariant()))));
    }

    private static IReadOnlyList<KeyValuePair<string, object?>> Values(params (string Name, object? Value)[] values)
        => [.. values.Select(value => new KeyValuePair<string, object?>(value.Name, value.Value))];
}
