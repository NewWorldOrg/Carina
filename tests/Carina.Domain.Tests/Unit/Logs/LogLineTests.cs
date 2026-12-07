using Carina.Domain.Logs;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogLineTests
{
    private static readonly DateTime Noon = new(2031, 3, 4, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "FR-001: a line written keeps what it was written with, and is not yet numbered")]
    public void ALineWrittenKeepsWhatItWasWrittenWith()
    {
        LogSubject subject = new(LogSubjectKind.Recording, "0123456789abcdef0123456789abcdef");

        LogLine line = LogLine.Write(Noon, LogSource.Api, LogLevel.Warning, "Made.Up.Category", "A made-up line.", "A made-up failure", [subject]);

        Assert.Equal(
            (0L, Noon, LogSource.Api, LogLevel.Warning, "Made.Up.Category", "A made-up line.", (string?)"A made-up failure"),
            (line.Id, line.WrittenAt, line.Source, line.Level, line.Category, line.Message, line.Exception));
        Assert.Equal([subject], line.Subjects!);
    }

    [Fact(DisplayName = "FR-001: a line that names nothing holds no subjects at all rather than an empty list")]
    public void ALineThatNamesNothingHoldsNoSubjects()
    {
        LogLine line = LogLine.Write(Noon, LogSource.Api, LogLevel.Information, "Made.Up.Category", "A made-up line.", null, []);

        Assert.Null(line.Subjects);
    }

    [Fact(DisplayName = "FR-001: a line written holds no U+0000, which the database refuses, in its category, its text, its exception or the numbers it names")]
    public void ALineWrittenHoldsNoNul()
    {
        LogLine line = LogLine.Write(
            Noon,
            LogSource.Driver,
            LogLevel.Error,
            "Made.Up\0Category",
            "A made-up\0line.",
            "A made-up\0failure",
            [new LogSubject(LogSubjectKind.Recording, "0123\04567")]);

        Assert.Equal(
            ("Made.Up\ufffdCategory", "A made-up\ufffdline.", (string?)"A made-up\ufffdfailure"),
            (line.Category, line.Message, line.Exception));
        Assert.Equal([new LogSubject(LogSubjectKind.Recording, "0123\ufffd4567")], line.Subjects!);
    }

    [Fact(DisplayName = "FR-001: a line read back is what was stored, untouched")]
    public void ALineReadBackIsWhatWasStored()
    {
        LogLine line = LogLine.Rehydrate(7, Noon, LogSource.Api, LogLevel.Information, "Made.Up.Category", "A made-up\0line.", null, null);

        Assert.Equal("A made-up\0line.", line.Message);
    }

    [Fact(DisplayName = "FR-001: a line is written at a time in UTC")]
    public void ALineIsWrittenAtATimeInUtc()
    {
        Assert.Throws<ArgumentException>(() => LogLine.Write(
            DateTime.SpecifyKind(Noon, DateTimeKind.Local),
            LogSource.Api,
            LogLevel.Information,
            "Made.Up.Category",
            "A made-up line.",
            null,
            []));
    }

    [Fact(DisplayName = "FR-001: a subject names what it is and its number")]
    public void ASubjectNamesWhatItIsAndItsNumber()
    {
        Assert.Throws<ArgumentException>(() => new LogSubject(LogSubjectKind.EncodeJob, " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogSubject((LogSubjectKind)99, "1"));
    }
}
