using Carina.Domain.Captions;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.Integrity;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Integrity;

[Trait("Category", "Unit")]
public sealed class LocalWrittenFileSurveyTests
{
    private static readonly OutputRoot Primary = new("primary");

    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact]
    public void TheRootsThisProcessEncodesIntoAndTheThumbnailsAreTheOnesItWalks()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();
        using var pictures = new TempTree();

        LocalWrittenFileSurvey survey = Survey(recordings.Root, encodes.Root, pictures.Root);

        Assert.Equal(["encodes", "thumbnails"], survey.Places.Select(place => place.Value).ToArray());
    }

    [Fact]
    public void BrKd025TheDirectoryCaptionsAreKeptInIsWalkedBesideTheOthers()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();
        using var pictures = new TempTree();
        using var captions = new TempTree();

        LocalWrittenFileSurvey survey = Survey(recordings.Root, encodes.Root, pictures.Root, captions.Root);

        Assert.Equal(["encodes", "thumbnails", "captions"], survey.Places.Select(place => place.Value).ToArray());
    }

    [Fact]
    public async Task BrKd025AWalkOfTheCaptionsSaysItListedTheCaptions()
    {
        using var recordings = new TempTree();
        using var captions = new TempTree();
        captions.Holding("one.captions", 9);

        RootListing listed = await Survey(recordings.Root, null, null, captions.Root).ListAsync(LocalWrittenFileSurvey.CaptionPlace, Cancel);

        Assert.Equal(StoragePlace.Captions, listed.Place);
        Assert.Equal(["one.captions"], listed.Files.Select(file => file.Path).ToArray());
    }

    [Fact]
    public void BrKd025EveryRecordingTheLedgerHoldsClaimsItsCaptionsAndTheRecordOfItsDataBroadcastAndNothingElseOnTheirShelf()
    {
        using var recordings = new TempTree();
        using var captions = new TempTree();

        IReadOnlyList<DeclaredFile> claimed = Survey(recordings.Root, null, null, captions.Root).Claimed([Row], []);

        Assert.Equal(
            [
                new DeclaredFile(LocalWrittenFileSurvey.CaptionPlace, Recorded.Wire + ".captions"),
                new DeclaredFile(LocalWrittenFileSurvey.CaptionPlace, Recorded.Wire + ".databroadcast"),
            ],
            claimed);
        Assert.Empty(Survey(recordings.Root, null, null, captions.Root).Drawn([Row]));
    }

    [Fact(DisplayName = "BR-BS-001: the record of a recording's data broadcast kept inside the recording root is claimed there")]
    public void TheRecordOfTheDataBroadcastKeptInsideTheRecordingRootIsClaimedThere()
    {
        using var recordings = new TempTree();
        recordings.HoldingDirectory("captions");

        LocalWrittenFileSurvey survey = Survey(recordings.Root, null, null, recordings.Under("captions"));

        Assert.Contains(new DeclaredFile(Primary, "captions/" + Recorded.Wire + ".databroadcast"), survey.Claimed([Row], []));
    }

    [Fact]
    public void BrKd025CaptionsKeptInsideTheRecordingRootAreNotWalkedAndAreClaimedThere()
    {
        using var recordings = new TempTree();
        recordings.HoldingDirectory("captions");

        LocalWrittenFileSurvey survey = Survey(recordings.Root, null, null, recordings.Under("captions"));

        Assert.DoesNotContain(LocalWrittenFileSurvey.CaptionPlace, survey.Places);
        Assert.Contains(new DeclaredFile(Primary, "captions/" + Recorded.Wire + ".captions"), survey.Claimed([Row], []));
    }

    [Fact]
    public void CaptionsKeptInTheDirectoryThumbnailsAreDrawnIntoAreClaimedThere()
    {
        using var recordings = new TempTree();
        using var shared = new TempTree();

        LocalWrittenFileSurvey survey = Survey(recordings.Root, null, shared.Root, shared.Root);

        Assert.Equal(["thumbnails"], survey.Places.Select(place => place.Value).ToArray());
        Assert.Contains(new DeclaredFile(LocalWrittenFileSurvey.ThumbnailPlace, Recorded.Wire + ".captions"), survey.Claimed([Row], []));
    }

    [Fact]
    public void NothingIsWalkedWhenThisProcessWritesNowhere()
    {
        using var recordings = new TempTree();

        Assert.Empty(Survey(recordings.Root, null, null).Places);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("/inside")]
    public void AnEncodeRootOnTheRecordingRootOrInsideItIsNotWalked(string below)
    {
        using var recordings = new TempTree();
        recordings.HoldingDirectory("inside");

        LocalWrittenFileSurvey survey = Survey(recordings.Root, recordings.Root + below, null);

        Assert.Empty(survey.Places);
    }

    [Fact]
    public void AnEncodeRootAroundTheRecordingRootIsNotWalked()
    {
        using var outer = new TempTree();
        outer.HoldingDirectory("recordings");

        Assert.Empty(Survey(outer.Under("recordings"), outer.Root, null).Places);
    }

    [Fact(DisplayName = "a place this process writes into that lies on a disk that does not answer is out of reach, and is not waited for")]
    public async Task APlaceOnADiskThatDoesNotAnswerIsOutOfReach()
    {
        using TempTree encodes = new();
        encodes.Holding("kept.mp4", 9);
        using DiskThatDoesNotAnswer silent = await DiskThatDoesNotAnswer.OfAsync(Encodes);
        LocalWrittenFileSurvey survey = new(
            new HeldOutputRootMounts(),
            new EncodeSettings { OutputRoots = [new StorageRootPath(Encodes, encodes.Root)] },
            new ThumbnailSettings(),
            new CaptionSettings(),
            silent.Reads,
            NullLogger<LocalWrittenFileSurvey>.Instance);

        RootListing listed = await survey.ListAsync(Encodes, Cancel);

        Assert.Equal((false, StoragePlace.Encodes), (listed.Reachable, listed.Place));
    }

    [Fact]
    public void AnEncodeRootNamedLikeARecordingRootIsNotWalked()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();

        LocalWrittenFileSurvey survey = new(
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Primary, recordings.Root)] }),
            new EncodeSettings { OutputRoots = [new StorageRootPath(Primary, encodes.Root)] },
            new ThumbnailSettings(),
            new CaptionSettings(),
            new BoundedDiskReads(TimeProvider.System),
            NullLogger<LocalWrittenFileSurvey>.Instance);

        Assert.Empty(survey.Places);
    }

    [Fact(DisplayName = "a place left unwalked because it lies on a recording root is one warning, written when the survey is made and not again each time it is asked")]
    public async Task APlaceLeftUnwalkedIsSaidOnceWhenTheSurveyIsMade()
    {
        using TempTree recordings = new();
        using TempTree pictures = new();
        WrittenLines lines = new();

        LocalWrittenFileSurvey survey = new(
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Primary, recordings.Root)] }),
            new EncodeSettings { OutputRoots = [new StorageRootPath(Encodes, recordings.Root)] },
            new ThumbnailSettings { WrittenTo = pictures.Root },
            new CaptionSettings(),
            new BoundedDiskReads(TimeProvider.System),
            lines.For<LocalWrittenFileSurvey>());

        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.Equal(("encodes", "primary"), (told.Only("Root"), told.Only("OtherRoot")));

        Assert.Equal(["thumbnails"], survey.Places.Select(place => place.Value).ToArray());
        Assert.Null(survey.WhereIs(Encodes));
        Assert.Empty(survey.Claimed([], []));
        Assert.Empty(survey.Drawn([]));
        await survey.ListAsync(LocalWrittenFileSurvey.ThumbnailPlace, Cancel);

        Assert.Single(lines.At(LogLevel.Warning));
    }

    [Fact(DisplayName = "a place a recording root comes to lie on after the survey was made is left unwalked from then on, and that is one warning")]
    public void APlaceARecordingRootComesToLieOnLaterIsLeftUnwalkedFromThenOn()
    {
        using TempTree encodes = new();
        HeldOutputRootMounts mounts = new();
        WrittenLines lines = new();
        LocalWrittenFileSurvey survey = new(
            mounts,
            new EncodeSettings { OutputRoots = [new StorageRootPath(Encodes, encodes.Root)] },
            new ThumbnailSettings(),
            new CaptionSettings(),
            new BoundedDiskReads(TimeProvider.System),
            lines.For<LocalWrittenFileSurvey>());
        string[] before = [.. survey.Places.Select(place => place.Value)];

        mounts.Hold(new StorageRootPath(Primary, encodes.Root));

        Assert.Equal(["encodes"], before);
        Assert.Empty(survey.Places);
        Assert.Null(survey.WhereIs(Encodes));
        WrittenLine told = Assert.Single(lines.At(LogLevel.Warning));
        Assert.Equal(("encodes", "primary"), (told.Only("Root"), told.Only("OtherRoot")));
    }

    [Fact]
    public void ThumbnailsDrawnIntoAnEncodeRootAreNotWalkedTwice()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();

        Assert.Equal(
            ["encodes"],
            Survey(recordings.Root, encodes.Root, encodes.Root).Places.Select(place => place.Value).ToArray());
    }

    [Fact]
    public async Task AWalkSaysWhichKindOfPlaceItListed()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();
        using var pictures = new TempTree();
        encodes.Holding("one.mp4", 5);
        pictures.Holding("one.jpg", 3);
        LocalWrittenFileSurvey survey = Survey(recordings.Root, encodes.Root, pictures.Root);

        RootListing artefacts = await survey.ListAsync(Encodes, Cancel);
        RootListing drawn = await survey.ListAsync(LocalWrittenFileSurvey.ThumbnailPlace, Cancel);

        Assert.Equal(StoragePlace.Encodes, artefacts.Place);
        Assert.Equal(5, artefacts.At("one.mp4")?.SizeBytes);
        Assert.Equal(StoragePlace.Thumbnails, drawn.Place);
        Assert.Equal(3, drawn.At("one.jpg")?.SizeBytes);
    }

    [Fact]
    public async Task APlaceNotThereYetIsOutOfReach()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();

        RootListing listing = await Survey(recordings.Root, encodes.Under("not-yet"), null).ListAsync(Encodes, Cancel);

        Assert.False(listing.Reachable);
        Assert.Equal(StoragePlace.Encodes, listing.Place);
    }

    [Fact(DisplayName = "a place a recording root has come to lie on since it was offered is out of reach when it is listed, as the kind of place it is, and nothing under it is read")]
    public async Task APlaceARecordingRootHasComeToLieOnIsOutOfReachWhenItIsListed()
    {
        using TempTree encodes = new();
        encodes.Holding("one.mp4", 5);
        HeldOutputRootMounts mounts = new();
        LocalWrittenFileSurvey survey = new(
            mounts,
            new EncodeSettings { OutputRoots = [new StorageRootPath(Encodes, encodes.Root)] },
            new ThumbnailSettings(),
            new CaptionSettings(),
            new BoundedDiskReads(TimeProvider.System),
            NullLogger<LocalWrittenFileSurvey>.Instance);
        OutputRoot offered = Assert.Single(survey.Places);

        mounts.Hold(new StorageRootPath(Primary, encodes.Root));
        RootListing listing = await survey.ListAsync(offered, Cancel);

        Assert.False(listing.Reachable);
        Assert.Equal(StoragePlace.Encodes, listing.Place);
        Assert.Empty(listing.Files);
    }

    [Fact]
    public async Task APlaceItDoesNotWalkIsRefused()
    {
        using var recordings = new TempTree();

        await Assert.ThrowsAsync<ArgumentException>(
            () => Survey(recordings.Root, null, null).ListAsync(Primary, Cancel));
    }

    private static readonly RecordingId Recorded = new(new Guid("7a3e5c1b-0000-0000-0000-000000000001"));

    private static readonly LedgerFile Row =
        LedgerFile.StillWriting(Recorded, Primary, new RecordingFileName(Recorded.Wire + ".ts"));

    private static readonly string Picture = Recorded.Wire + ".jpg";

    [Fact]
    public void EveryRecordingTheLedgerHoldsClaimsItsPicture()
    {
        using var recordings = new TempTree();
        using var pictures = new TempTree();

        DeclaredFile claimed = Assert.Single(Survey(recordings.Root, null, pictures.Root).Claimed([Row], []));

        Assert.Equal(new DeclaredFile(LocalWrittenFileSurvey.ThumbnailPlace, Picture), claimed);
        Assert.Empty(Survey(recordings.Root, null, null).Claimed([Row], []));
    }

    [Fact]
    public void EveryRecordingWhoseRowSaysItsPictureIsDrawnIsLookedForInTheThumbnailPlace()
    {
        using var recordings = new TempTree();
        using var pictures = new TempTree();
        LedgerFile drawn = LedgerFile.Ended(
            Recorded,
            Primary,
            new RecordingFileName(Recorded.Wire + ".ts"),
            LedgerClaim.EverythingLanded,
            100,
            thumbnailDrawn: true);

        DrawnPicture picture = Assert.Single(Survey(recordings.Root, null, pictures.Root).Drawn([drawn, Row]));

        Assert.Equal(Recorded, picture.Recording);
        Assert.Equal(LocalWrittenFileSurvey.ThumbnailPlace, picture.Place);
        Assert.Equal(Picture, picture.Path);
        Assert.Empty(Survey(recordings.Root, null, null).Drawn([drawn]));
    }

    [Fact]
    public void PicturesDrawnIntoTheEncodeRootAreClaimedThereEvenThoughTheirOwnPlaceIsNotWalked()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();
        LocalWrittenFileSurvey survey = Survey(recordings.Root, encodes.Root, encodes.Root);

        IReadOnlyList<DeclaredFile> claimed = survey.Claimed([Row], []);

        Assert.DoesNotContain(LocalWrittenFileSurvey.ThumbnailPlace, survey.Places);
        Assert.Contains(new DeclaredFile(Encodes, Picture), claimed);
    }

    [Fact]
    public void PicturesDrawnIntoADirectoryInsideTheEncodeRootAreClaimedByTheirPathUnderIt()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();
        encodes.HoldingDirectory("thumbs");

        IReadOnlyList<DeclaredFile> claimed =
            Survey(recordings.Root, encodes.Root, encodes.Under("thumbs")).Claimed([Row], []);

        Assert.Contains(new DeclaredFile(Encodes, "thumbs/" + Picture), claimed);
    }

    [Fact]
    public void PicturesDrawnInsideTheRecordingRootAreClaimedThereToo()
    {
        using var recordings = new TempTree();
        recordings.HoldingDirectory("thumbs");

        IReadOnlyList<DeclaredFile> claimed =
            Survey(recordings.Root, null, recordings.Under("thumbs")).Claimed([Row], []);

        Assert.Contains(new DeclaredFile(Primary, "thumbs/" + Picture), claimed);
    }

    [Fact]
    public void AnArtefactClaimedInAnEncodeRootSetOnTheRecordingRootIsClaimedUnderTheRecordingRoot()
    {
        using var recordings = new TempTree();

        IReadOnlyList<DeclaredFile> claimed = Survey(recordings.Root, recordings.Root, null)
            .Claimed([], [new DeclaredFile(Encodes, "one.mp4")]);

        Assert.Contains(new DeclaredFile(Primary, "one.mp4"), claimed);
        Assert.Contains(new DeclaredFile(Encodes, "one.mp4"), claimed);
    }

    [Fact]
    public void AClaimOutsideEveryWalkedPlaceIsHandedBackAsItCame()
    {
        using var recordings = new TempTree();
        using var encodes = new TempTree();

        Assert.Equal(
            [new DeclaredFile(Encodes, "one.mp4")],
            Survey(recordings.Root, encodes.Root, null).Claimed([], [new DeclaredFile(Encodes, "one.mp4")]));
    }

    private static LocalWrittenFileSurvey Survey(string recordings, string? encodes, string? pictures, string? captions = null)
        => new(
            new OutputRootMounts(new IntegritySettings { OutputRoots = [new StorageRootPath(Primary, recordings)] }),
            new EncodeSettings
            {
                OutputRoots = encodes is null ? [] : [new StorageRootPath(Encodes, encodes)],
            },
            new ThumbnailSettings { WrittenTo = pictures },
            new CaptionSettings { WrittenTo = captions },
            new BoundedDiskReads(TimeProvider.System),
            NullLogger<LocalWrittenFileSurvey>.Instance);
}
