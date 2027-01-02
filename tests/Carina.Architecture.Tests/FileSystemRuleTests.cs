namespace Carina.Architecture.Tests;

public sealed class FileSystemRuleTests
{
    private static readonly string[] Inventory =
    [
        "/Carina.Api/Authentication/SessionAuthenticationHandler.cs .Delete(",
        "/Carina.Api/Controllers/Auth/LogOutAction.cs .Delete(",
        "/Carina.Api/Events/ProgrammeFeedStream.cs newStreamWriter",
        "/Carina.Api/Services/SpeechModelService.cs .Delete(",
        "/Carina.Broadcast/Descriptors/ExtendedEventDescription.cs .CopyTo(",
        "/Carina.Broadcast/DsmCc/DataBroadcastTap.cs .CopyTo(",
        "/Carina.Broadcast/DsmCc/PendingModule.cs .CopyTo(",
        "/Carina.Broadcast/Images/AribLogoImage.cs .CopyTo(",
        "/Carina.Broadcast/Sections/SectionAssembler.cs .CopyTo(",
        "/Carina.Domain/Logs/LogLine.cs .Replace(",
        "/Carina.Domain/Logs/LogRedaction.cs .Replace(",
        "/Carina.Domain/Programmes/ProgrammeSearchText.cs .Replace(",
        "/Carina.Domain/Segments/CornerReader.cs .CopyTo(",
        "/Carina.Domain/Segments/LearningDataTimeline.cs .CopyTo(",
        "/Carina.Domain/Segments/PictureReader.cs .CopyTo(",
        "/Carina.Domain/Segments/ProgrammeNames.cs .Replace(",
        "/Carina.Domain/Segments/SeriesNames.cs .Replace(",
        "/Carina.Domain/Segments/SoundSpectrum.cs .CopyTo(",
        "/Carina.Domain/Segments/SoundTrack.cs .CopyTo(",
        "/Carina.Domain/Streaming/LiveCaptions.cs .CopyTo(",
        "/Carina.Domain/Streaming/LiveFrame.cs .CopyTo(",
        "/Carina.Infrastructure/Auth/SigningKeys.cs .Create()",
        "/Carina.Infrastructure/Captions/CaptionRecordFormat.cs .CopyTo(",
        "/Carina.Infrastructure/Captions/CaptionShelf.cs Directory.CreateDirectory",
        "/Carina.Infrastructure/Captions/CaptionShelf.cs File.Delete",
        "/Carina.Infrastructure/Captions/CaptionShelf.cs File.Move",
        "/Carina.Infrastructure/Captions/CaptionShelf.cs File.WriteAllBytesAsync",
        "/Carina.Infrastructure/Collection/StreamHarvest.cs .CopyTo(",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastFrames.cs .CopyTo(",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastRecordFormat.cs .CopyTo(",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastShelf.cs Directory.CreateDirectory",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastShelf.cs File.Create",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastShelf.cs File.Delete",
        "/Carina.Infrastructure/DataBroadcast/DataBroadcastShelf.cs File.Move",
        "/Carina.Infrastructure/Encodings/CaptionTrackMux.cs File.WriteAllTextAsync",
        "/Carina.Infrastructure/Encodings/ChapterMetadataFile.cs File.WriteAllTextAsync",
        "/Carina.Infrastructure/Encodings/EncodeArtefactPlacer.cs File.Move",
        "/Carina.Infrastructure/Encodings/EncodeQualityRoom.cs File.Delete",
        "/Carina.Infrastructure/Encodings/EncodeScratchCleaner.cs File.Delete",
        "/Carina.Infrastructure/Encodings/Mp4TrackFlags.cs FileMode.",
        "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.CreateDirectory",
        "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.Delete",
        "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.Move",
        "/Carina.Infrastructure/Integrity/LocalRecordingFileSurvey.cs .Replace(",
        "/Carina.Infrastructure/Integrity/LocalStrayFileEraser.cs File.Delete",
        "/Carina.Infrastructure/Logos/LogoHarvest.cs .CopyTo(",
        "/Carina.Infrastructure/Machines/AnotherProgramme.cs Process.Start",
        "/Carina.Infrastructure/Machines/AnotherProgramme.cs ProcessStartInfo",
        "/Carina.Infrastructure/Machines/MachineCapabilityReader.cs File.Open",
        "/Carina.Infrastructure/Machines/MachineCapabilityReader.cs FileMode.",
        "/Carina.Infrastructure/Migration/HardLinkMigrationCarrier.cs DllImport",
        "/Carina.Infrastructure/Migration/HardLinkMigrationCarrier.cs File.Delete",
        "/Carina.Infrastructure/Notifications/NoticeLine.cs .Encrypt(",
        "/Carina.Infrastructure/Notifications/PushEncryption.cs .CopyTo(",
        "/Carina.Infrastructure/Notifications/PushEncryption.cs .Encrypt(",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs Directory.CreateDirectory",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs File.CreateHardLink",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Delete",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Move",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Open",
        "/Carina.Infrastructure/Notifications/PushServerKey.cs FileMode.",
        "/Carina.Infrastructure/Programmes/ProgrammeSearchQuery.cs .Replace(",
        "/Carina.Infrastructure/Recordings/DriverRecordingFileEraser.cs File.Delete",
        "/Carina.Infrastructure/Scanning/TableHarvest.cs .CopyTo(",
        "/Carina.Infrastructure/Segments/FfmpegSponsorLettersReader.cs Directory.CreateTempSubdirectory",
        "/Carina.Infrastructure/Segments/FfmpegSponsorLettersReader.cs Directory.Delete",
        "/Carina.Infrastructure/Segments/LowestPriorityScheduler.cs DllImport",
        "/Carina.Infrastructure/Segments/SpeechModelBoard.cs .Delete(",
        "/Carina.Infrastructure/Segments/SpeechModelFolder.cs Directory.CreateDirectory",
        "/Carina.Infrastructure/Segments/SpeechModelFolder.cs File.Delete",
        "/Carina.Infrastructure/Segments/SpeechModelFolder.cs File.Move",
        "/Carina.Infrastructure/Segments/SpeechModelPart.cs File.Open",
        "/Carina.Infrastructure/Segments/SpeechModelPart.cs FileMode.",
        "/Carina.Infrastructure/Segments/WhisperWordsListener.cs Directory.CreateTempSubdirectory",
        "/Carina.Infrastructure/Segments/WhisperWordsListener.cs Directory.Delete",
        "/Carina.Infrastructure/Streaming/Fmp4Fragment.cs .CopyTo(",
        "/Carina.Infrastructure/Streaming/HlsSegmenter.cs .CopyTo(",
        "/Carina.Infrastructure/Streaming/LiveHandedOverReading.cs .CopyTo(",
        "/Carina.Infrastructure/Streaming/NutFrames.cs .CopyTo(",
        "/Carina.Infrastructure/Thumbnails/FfmpegThumbnailRenderer.cs Directory.CreateDirectory",
    ];

    [Fact]
    public void EveryWayThisRepositoryCouldChangeWhatIsOnDiskIsWrittenDownHere()
    {
        Assert.Equal(Inventory, FileSystemRules.WhatCouldChangeWhatIsOnDisk(RepositoryLayout.SourceDirectory));
    }

    [Fact]
    public void NothingHereOpensAFileStreamOfItsOwnBecauseRecordingsAreWrittenByTheDriver()
    {
        Assert.DoesNotContain(Inventory, entry => entry.EndsWith("newFileStream", StringComparison.Ordinal));
    }

    [Fact]
    public void TheLedgerCheckWritesNothingAndOnlyRemovesAFileNothingClaimsFromAPlaceThisProcessWrites()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Integrity/LocalRecordingFileSurvey.cs .Replace(",
                "/Carina.Infrastructure/Integrity/LocalStrayFileEraser.cs File.Delete",
            ],
            Inventory.Where(entry => entry.Contains("/Integrity/", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void TheOneBareCreateLeftIsAKeyFactoryAndNotAFile()
    {
        Assert.Equal(
            ["/Carina.Infrastructure/Auth/SigningKeys.cs .Create()"],
            Inventory.Where(entry => entry.EndsWith(".Create()", StringComparison.Ordinal)).ToArray());

        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Auth",
            "SigningKeys.cs"));

        Assert.Equal([".Create()"], FileSystemRules.WhatCouldChangeWhatIsOnDiskIn(source));
        Assert.Contains("using RSA rsa = RSA.Create();", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOnlyWaysTheMigrationReachesTheDiskAreTheLinkItMakesAndTheOneItAsksWith()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Migration/HardLinkMigrationCarrier.cs DllImport",
                "/Carina.Infrastructure/Migration/HardLinkMigrationCarrier.cs File.Delete",
            ],
            Inventory.Where(entry => entry.Contains("/Migration/", StringComparison.Ordinal)).ToArray());
    }

    [Fact(DisplayName = "the only place that starts a programme is the one that gives it an environment of its own")]
    public void TheOnlyPlaceThatStartsAProgrammeIsTheOneThatGivesItAnEnvironmentOfItsOwn()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Machines/AnotherProgramme.cs Process.Start",
                "/Carina.Infrastructure/Machines/AnotherProgramme.cs ProcessStartInfo",
            ],
            Inventory.Where(entry => entry.Contains("Process", StringComparison.Ordinal)).ToArray());
    }

    [Fact(DisplayName = "the one file the notifications write is the Web Push server key, made as a draft only its owner reads and put in place without ever replacing a key already there")]
    public void TheOneFileTheNotificationsWriteIsTheWebPushServerKey()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Notifications/PushServerKey.cs Directory.CreateDirectory",
                "/Carina.Infrastructure/Notifications/PushServerKey.cs File.CreateHardLink",
                "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Delete",
                "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Move",
                "/Carina.Infrastructure/Notifications/PushServerKey.cs File.Open",
                "/Carina.Infrastructure/Notifications/PushServerKey.cs FileMode.",
            ],
            Inventory
                .Where(entry => entry.Contains("/Notifications/", StringComparison.Ordinal))
                .Where(OpensSomething)
                .Where(entry => !entry.EndsWith(".Encrypt(", StringComparison.Ordinal))
                .ToArray());

        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Notifications",
            "PushServerKey.cs"));

        Assert.Contains("Mode = FileMode.CreateNew", source, StringComparison.Ordinal);
        Assert.Contains("File.Delete(draft);", source, StringComparison.Ordinal);
        Assert.Contains("File.Move(draft, file, overwrite: false);", source, StringComparison.Ordinal);
        Assert.DoesNotContain("overwrite: true", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatReadsAStreamsAttributesReadsAndWritesNoFileOfItsOwn()
    {
        Assert.DoesNotContain(
            Inventory,
            entry => entry.Contains("FfprobeStreamAttributeReader", StringComparison.Ordinal));
    }

    private static bool OpensSomething(string entry)
        => !entry.Contains("Process", StringComparison.Ordinal)
           && !entry.Contains(".CopyTo(", StringComparison.Ordinal);

    [Fact]
    public void TheLivePathOpensNoFileOfItsOwn()
    {
        Assert.DoesNotContain(
            Inventory.Where(entry => entry.Contains("/Streaming/", StringComparison.Ordinal)),
            OpensSomething);
    }

    [Fact]
    public void TheOnlyFileOpenedToAskAboutTheCardIsTheRenderNode()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Machines/MachineCapabilityReader.cs File.Open",
                "/Carina.Infrastructure/Machines/MachineCapabilityReader.cs FileMode.",
            ],
            Inventory
                .Where(entry => entry.Contains("/Machines/", StringComparison.Ordinal))
                .Where(OpensSomething)
                .ToArray());

        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Machines",
            "MachineCapabilityReader.cs"));

        Assert.Contains(
            "File.Open(settings.RenderNode, FileMode.Open, FileAccess.ReadWrite)",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void WhatDrawsThumbnailsMakesTheRoomForThemAndOpensNoFileOfTheRecordingItself()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Thumbnails/FfmpegThumbnailRenderer.cs Directory.CreateDirectory",
            ],
            Inventory.Where(entry => entry.Contains("/Thumbnails/", StringComparison.Ordinal)).ToArray());
    }

    [Fact(DisplayName = "the encode feature moves a work file once, writes the chapters and the text of captions it recorded as scratch and turns off a subtitle track's flag in a copy, deletes only by the ledger or by the names a quality measurement writes under, and probes a rename with an empty directory")]
    public void TheEncodeFeatureMovesOnceDeletesByTheLedgerAndProbesARenameWithAnEmptyDirectory()
    {
        Assert.Equal(
            [
                "/Carina.Infrastructure/Encodings/CaptionTrackMux.cs File.WriteAllTextAsync",
                "/Carina.Infrastructure/Encodings/ChapterMetadataFile.cs File.WriteAllTextAsync",
                "/Carina.Infrastructure/Encodings/EncodeArtefactPlacer.cs File.Move",
                "/Carina.Infrastructure/Encodings/EncodeQualityRoom.cs File.Delete",
                "/Carina.Infrastructure/Encodings/EncodeScratchCleaner.cs File.Delete",
                "/Carina.Infrastructure/Encodings/Mp4TrackFlags.cs FileMode.",
                "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.CreateDirectory",
                "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.Delete",
                "/Carina.Infrastructure/Encodings/RenameProbe.cs Directory.Move",
            ],
            Inventory.Where(entry => entry.Contains("/Encodings/", StringComparison.Ordinal)).ToArray());

        string placer = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Encodings",
            "EncodeArtefactPlacer.cs"));

        Assert.Contains("File.Move(work, artefact, overwrite: replacing)", placer, StringComparison.Ordinal);
        Assert.Contains("bool replacing = verdict is EncodePlacementVerdict.Replace;", placer, StringComparison.Ordinal);
        Assert.DoesNotContain("overwrite: true", placer, StringComparison.Ordinal);
    }

    [Fact]
    public void TheOneEntryTheLedgerCheckHasIsTextAndNotAFile()
    {
        string source = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Integrity",
            "LocalRecordingFileSurvey.cs"));

        Assert.Equal([".Replace("], FileSystemRules.WhatCouldChangeWhatIsOnDiskIn(source));
        Assert.Contains("Path.GetRelativePath(root, entry).Replace(", source, StringComparison.Ordinal);
    }
}
