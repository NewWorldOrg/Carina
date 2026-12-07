using Carina.Api.Playback;
using Carina.Api.Tests.Support;
using Carina.Domain.Integrity;
using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;

namespace Carina.Api.Tests.Unit.App.Playback;

[Trait("Category", "Unit")]
public sealed class PlaybackRecordTests
{
    private static readonly RecordingId Played = RecordingId.New();

    private readonly RecordedStartup said = new();

    [Theory]
    [InlineData(OnTheFlyRefusal.TooManyAlready, LogLevel.Information)]
    [InlineData(OnTheFlyRefusal.NothingToPlay, LogLevel.Information)]
    [InlineData(OnTheFlyRefusal.TranscoderWouldNotStart, LogLevel.Warning)]
    public void WhyARecordingWasTurnedAwayDecidesTheLevelOfItsLine(OnTheFlyRefusal refusal, LogLevel level)
    {
        Record().TurnedAway(Played, refusal, "the first line\nthe second line");

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(level, told.Level);
        Assert.StartsWith("Recording ", told.Text, StringComparison.Ordinal);
        Assert.Equal(Played.Wire, told.Only("Recording"));
        Assert.Equal(refusal.ToString(), told.Only("Refusal"));
        Assert.Contains("the first line", told.Only("Note"), StringComparison.Ordinal);
        Assert.Contains("the second line", told.Only("Note"), StringComparison.Ordinal);
        Assert.DoesNotContain("\n", told.Only("Note"), StringComparison.Ordinal);
        Assert.Empty(told.Thrown);
    }

    [Fact]
    public void ARecordingThatBeginsToBePlayedSaysFromWhereAndWithWhat()
    {
        Record().Began(Played, Standing());

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Information, told.Level);
        Assert.Equal(Played.Wire, told.Only("Recording"));
        Assert.Equal("12", told.Only("FromSeconds"));
        Assert.Equal(nameof(LiveEncoder.Software), told.Only("Encoder"));
        Assert.Equal(LiveProfile.Hd30.Name, told.Only("Profile"));
    }

    [Fact]
    public void ATranscoderThatStoppedPartWayLeavesOneWarningWithItsExitCodeAndWhatItKept()
    {
        PlaybackRecord record = Record();
        PlaybackRecord.Playing playing = record.Began(Played, Standing());

        record.Ended(playing, Task.FromResult(TranscoderExit.Refused(3, "the input broke\nat the fourth packet")), viewerLeft: false);

        SaidLine told = Assert.Single(said.By<PlaybackRecord>(LogLevel.Warning));

        Assert.StartsWith("Transcoding recording ", told.Text, StringComparison.Ordinal);
        Assert.Equal(Played.Wire, told.Only("Recording"));
        Assert.Equal("3", told.Only("ExitCode"));
        Assert.Contains("the input broke", told.Only("KeptErrorLines"), StringComparison.Ordinal);
        Assert.Contains("at the fourth packet", told.Only("KeptErrorLines"), StringComparison.Ordinal);
    }

    [Fact]
    public void AViewerWhoLeftIsAnOrdinaryEndingWhateverTheTranscoderExitedWith()
    {
        PlaybackRecord record = Record();
        PlaybackRecord.Playing playing = record.Began(Played, Standing());

        record.Ended(playing, Task.FromResult(TranscoderExit.Refused(255, "stopped by a signal")), viewerLeft: true);

        Assert.Empty(said.By<PlaybackRecord>(LogLevel.Warning));
        Assert.Empty(said.By<PlaybackRecord>(LogLevel.Error));
        Assert.Equal(nameof(OnTheFlyEnding.ViewerLeft), said.Everything[^1].Only("Ending"));
        Assert.Equal(LogLevel.Information, said.Everything[^1].Level);
    }

    [Fact]
    public void ARecordingPlayedToItsEndSaysSoAtInformation()
    {
        PlaybackRecord record = Record();
        PlaybackRecord.Playing playing = record.Began(Played, Standing());

        record.Ended(playing, Task.FromResult(TranscoderExit.Finished()), viewerLeft: false);

        Assert.Equal(nameof(OnTheFlyEnding.Whole), said.Everything[^1].Only("Ending"));
        Assert.Equal(LogLevel.Information, said.Everything[^1].Level);
        Assert.Equal(Played.Wire, said.Everything[^1].Only("Recording"));
    }

    [Fact]
    public void SoundsThatCouldNotBeReadLeaveOneWarningSayingWhy()
    {
        Record().SoundsUnread(Played, CarriedSounds.Unread("the programme was still reading the stream"));

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal(Played.Wire, told.Only("Recording"));
        Assert.Equal("the programme was still reading the stream", told.Only("Note"));
    }

    [Fact]
    public void AFileThatStoppedBeingReadPartWayLeavesOneWarningCarryingWhatWasThrown()
    {
        Record().ReadingFailedPartWay(
            new PlaybackFile(new OutputRoot("bulk"), new RecordingFileName("a1b2c3.ts"), 40_000),
            new IOException("the disk stopped answering"));

        SaidLine told = Assert.Single(said.Everything);

        Assert.Equal(LogLevel.Warning, told.Level);
        Assert.Equal("a1b2c3.ts", told.Only("File"));
        Assert.Equal("bulk", told.Only("Root"));
        Assert.Contains(nameof(IOException), told.Thrown, StringComparison.Ordinal);
        Assert.Contains("the disk stopped answering", told.Thrown, StringComparison.Ordinal);
    }

    private PlaybackRecord Record() => new(new HandTurnedClock(), said.For<PlaybackRecord>());

    private static OnTheFlyStanding Standing()
        => new(
            TimeSpan.FromSeconds(12),
            TimeSpan.FromMilliseconds(140),
            LiveProfile.Hd30,
            LiveEncoderChoice.Asked(LiveEncoder.Software),
            attributesWereMeasured: true,
            1,
            2);
}
