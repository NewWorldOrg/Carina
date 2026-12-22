using Carina.Domain.Encodings;
using Carina.Domain.Recordings;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeFileNameTests
{
    private static readonly RecordingId Recording = new(Guid.Parse("1872e6a8-80e9-4ac6-a8f9-3f740239ef00"));

    private static readonly EncodeJobId Job = new(Guid.Parse("5b1f2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d"));

    private static readonly EncodeProfileId Profile = new(Guid.Parse("0a1b2c3d-4e5f-4061-8283-8485868788a9"));

    [Fact(DisplayName = "a work file is named for the recording, the job and the attempt")]
    public void AWorkFileIsNamedForTheRecordingTheJobAndTheAttempt()
    {
        EncodeFileName working = EncodeFileName.Working(Recording, Job, 3);

        Assert.Equal(
            "1872e6a880e94ac6a8f93f740239ef00.5b1f2c3d4e5f4a6b8c7d9e0f1a2b3c4d.attempt3.encoding",
            working.Value);
        Assert.True(working.Names(Recording));
        Assert.True(working.Names(Job));
    }

    [Fact(DisplayName = "two attempts of one job, and two jobs on one recording, never share a work file")]
    public void TwoAttemptsOfOneJobAndTwoJobsOnOneRecordingNeverShareAWorkFile()
    {
        EncodeFileName first = EncodeFileName.Working(Recording, Job, 1);
        EncodeFileName second = EncodeFileName.Working(Recording, Job, 2);
        EncodeFileName another = EncodeFileName.Working(Recording, EncodeJobId.New(), 1);

        Assert.NotEqual(first, second);
        Assert.NotEqual(first, another);
        Assert.NotEqual(second, another);
    }

    [Fact]
    public void TheChaptersOfAnAttemptAreNamedTheWayItsWorkFileIs()
    {
        EncodeFileName chapters = EncodeFileName.Chapters(Recording, Job, 3);

        Assert.Equal(
            "1872e6a880e94ac6a8f93f740239ef00.5b1f2c3d4e5f4a6b8c7d9e0f1a2b3c4d.attempt3.chapters",
            chapters.Value);
        Assert.True(chapters.Names(Recording));
        Assert.True(chapters.Names(Job));
        Assert.NotEqual(EncodeFileName.Working(Recording, Job, 3), chapters);
    }

    [Fact]
    public void TwoAttemptsOfOneJobAndTwoJobsOnOneRecordingNeverShareTheirChapters()
    {
        EncodeFileName first = EncodeFileName.Chapters(Recording, Job, 1);
        EncodeFileName second = EncodeFileName.Chapters(Recording, Job, 2);
        EncodeFileName another = EncodeFileName.Chapters(Recording, EncodeJobId.New(), 1);

        Assert.NotEqual(first, second);
        Assert.NotEqual(first, another);
        Assert.NotEqual(second, another);
    }

    [Fact(DisplayName = "the chapters a standing artefact is written again with, and the copy written, are named also for the try, so no two tries share a name")]
    public void TheChaptersWrittenAgainAreNamedForTheTry()
    {
        EncodeScratchFileId tried = EncodeScratchFileId.New();
        EncodeFileName chapters = EncodeFileName.Chapters(Recording, Job, 3, tried);
        EncodeFileName chaptered = EncodeFileName.Chaptered(Recording, Job, 3, tried);

        Assert.EndsWith(EncodeFileName.ChaptersExtension, chapters.Value, StringComparison.Ordinal);
        Assert.EndsWith(EncodeFileName.ChapteredExtension, chaptered.Value, StringComparison.Ordinal);
        Assert.True(chaptered.Names(Recording) && chaptered.Names(Job));
        Assert.NotEqual(EncodeFileName.Chapters(Recording, Job, 3), chapters);
        Assert.NotEqual(chaptered, EncodeFileName.Chaptered(Recording, Job, 3, EncodeScratchFileId.New()));
    }

    [Fact]
    public void AnAttemptBeforeTheFirstNamesNoChapters()
        => Assert.Throws<ArgumentOutOfRangeException>(() => EncodeFileName.Chapters(Recording, Job, 0));

    [Fact(DisplayName = "an attempt before the first names no work file")]
    public void AnAttemptBeforeTheFirstNamesNoWorkFile()
        => Assert.Throws<ArgumentOutOfRangeException>(() => EncodeFileName.Working(Recording, Job, 0));

    [Fact(DisplayName = "the artefact is named from the recording and the profile, and from nothing a broadcaster wrote")]
    public void TheArtefactIsNamedFromTheRecordingAndTheProfileAndNothingElse()
    {
        EncodeFileName artefact = EncodeFileName.Artefact(Recording, Profile);

        Assert.Equal("1872e6a880e94ac6a8f93f740239ef00.0a1b2c3d4e5f406182838485868788a9.mp4", artefact.Value);
        Assert.Equal(artefact, EncodeFileName.Artefact(Recording, Profile));
        Assert.True(artefact.Names(Recording));
        Assert.False(artefact.Names(Job));
    }

    [Fact(DisplayName = "two jobs on one recording with one profile name the same artefact, which is what makes the second a collision")]
    public void TwoJobsOnOneRecordingWithOneProfileNameTheSameArtefact()
        => Assert.Equal(EncodeFileName.Artefact(Recording, Profile), EncodeFileName.Artefact(Recording, Profile));

    [Fact]
    public void TheOnlyWayToMakeANameOutOfTextIsToReadOneBack()
        => Assert.Equal(
            [typeof(string)],
            typeof(EncodeFileName).GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/b.mp4")]
    [InlineData("a\\b.mp4")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("a..b.mp4")]
    [InlineData(" a.mp4")]
    [InlineData("a.mp4 ")]
    [InlineData("a\0b.mp4")]
    [InlineData("a\nb.mp4")]
    public void ANameReadBackIsASingleNameAndNeverTheWayOutOfARoom(string value)
        => Assert.ThrowsAny<ArgumentException>(() => new EncodeFileName(value));

    [Fact]
    public void ANameLongerThanAFileSystemAllowsIsNotAName()
        => Assert.Throws<ArgumentException>(() => new EncodeFileName(new string('a', EncodeFileName.MaxLength + 1)));
    [Fact(DisplayName = "a measurement writes six files under names of its own: a sample, a baseline and a trial for each of its two samples")]
    public void AMeasurementWritesSixFilesUnderNamesOfItsOwn()
    {
        Assert.Equal(
            [
                "quality.sample1.measuring",
                "quality.sample2.measuring",
                "quality.baseline1.measuring",
                "quality.baseline2.measuring",
                "quality.trial1.measuring",
                "quality.trial2.measuring",
            ],
            EncodeFileName.OfAMeasurement.Select(name => name.Value));
        Assert.Equal("quality.trial2.measuring", EncodeFileName.Measuring(EncodeMeasuringPart.Trial, 2).Value);
        Assert.All(EncodeFileName.OfAMeasurement, name => Assert.True(name.IsOfAMeasurement));
    }

    [Fact(DisplayName = "no artefact, work file or file that only looks like one is a file of a measurement")]
    public void NoOtherFileIsAFileOfAMeasurement()
    {
        Assert.False(new EncodeFileName("quality.mp4").IsOfAMeasurement);
        Assert.False(new EncodeFileName("quality.sample3.measuring").IsOfAMeasurement);
        Assert.False(new EncodeFileName("a.b.attempt1.encoding").IsOfAMeasurement);
    }

    [Fact(DisplayName = "a file of a measurement is of a part that is named and of one of the two samples")]
    public void AFileOfAMeasurementIsOfANamedPartAndSample()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => EncodeFileName.Measuring((EncodeMeasuringPart)9, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 3));
    }
}
