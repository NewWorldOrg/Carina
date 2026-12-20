namespace Carina.Architecture.Tests;

public sealed class EncodeSettingRuleTests
{
    private const string Profile = "EncodeProfile";

    private const string Destination = "EncodeDestination";

    private static readonly string[] Kept =
    [
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.BreakShare double",
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.DecidedAt DateTime",
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.Detector ChapterDetectorName",
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.ModelVersion int?",
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.Verdict ChapterVerdict",
        "/Carina.Domain/Encodings/ChapterSegment.cs ChapterSegment.Ends TimeSpan",
        "/Carina.Domain/Encodings/ChapterSegment.cs ChapterSegment.Kind ChapterKind",
        "/Carina.Domain/Encodings/ChapterSegment.cs ChapterSegment.Starts TimeSpan",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Automatically bool",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Codec EncodeCodec?",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Deinterlace Deinterlace?",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Encoder EncodeEncoderChoice?",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Id int",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.MostCores int",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.OutputRoot OutputRoot?",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Resolution EncodeResolution?",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.UpdatedAt DateTime",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRunStanding.Automatically bool",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRunStanding.Encoder EncodeEncoderChoice",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRunStanding.MostCores int",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRunStanding.Stored bool",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRunStanding.UpdatedAt DateTime?",
        "/Carina.Domain/Encodings/EncodeCaptionTrackDomainService.cs EncodeCaptions.MadeAt DateTime",
        "/Carina.Domain/Encodings/EncodeCaptionTrackDomainService.cs EncodeCaptions.Record CaptionRecord",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.EndsAt TimeSpan",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.Id EncodeChapterId",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.JobId EncodeJobId",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.Kind ChapterKind",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.Ordinal int",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.StartsAt TimeSpan",
        "/Carina.Domain/Encodings/EncodeChapterChoice.cs EncodeChapterChoice.ModelVersion int",
        "/Carina.Domain/Encodings/EncodeChapterChoice.cs EncodeChapterChoice.Standing SegmentStanding",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.DefaultProfileId EncodeProfileId",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.DefinedAt DateTime",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.Id EncodeDestinationId",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.Label EncodeLabel",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.OutputRoot OutputRoot",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.RetiredAt DateTime?",
        "/Carina.Domain/Encodings/EncodeFailure.cs EncodeFailureDetail.Failure EncodeFailure",
        "/Carina.Domain/Encodings/EncodeFailure.cs EncodeFailureDetail.Note string",
        "/Carina.Domain/Encodings/EncodeFailure.cs EncodeFailureDetail.NoticedAt DateTime",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeFallingBehind.BacklogHours double?",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeFallingBehind.Reason EncodeFallingBehindReason",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeFinishedPace.Job EncodeJobId",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeFinishedPace.Length TimeSpan",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeFinishedPace.Took TimeSpan",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeMeasuredSpeed.Cores int?",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeMeasuredSpeed.SecondsPerMinute double",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodePace.Finished IReadOnlyList<EncodeFinishedPace>",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodePace.Waiting IReadOnlyList<EncodeWaitingLength>",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeWaitingLength.Job EncodeJobId",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeWaitingLength.Length TimeSpan",
        "/Carina.Domain/Encodings/EncodeHeadway.cs EncodeHeadway.At DateTime",
        "/Carina.Domain/Encodings/EncodeHeadway.cs EncodeHeadway.Left TimeSpan?",
        "/Carina.Domain/Encodings/EncodeHeadway.cs EncodeHeadway.Portion double?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.ArtefactName EncodeFileName?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Attempt int",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.CaptionTrack EncodeCaptionTrack?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.CaptionTrackAttempts int",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.CaptionTrackFrom DateTime?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Chapters ChapterReading?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.DestinationId EncodeDestinationId",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.EndedAt DateTime?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Failure EncodeFailureDetail?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Headway EncodeHeadway?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Id EncodeJobId",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.MakesItAgain bool",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.NameGivenUpAt DateTime?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.OutputRoot OutputRoot",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.ProfileId EncodeProfileId",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Programme RunningProgramme?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.QueuedAt DateTime",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.RecordingId RecordingId",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Remade EncodeRemake?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.ReplacedAt DateTime?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Route EncodeRoute?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.StartedAt DateTime?",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Status EncodeJobStatus",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Timeline EncodeTimeline?",
        "/Carina.Domain/Encodings/EncodeJobMovedMeanwhileException.cs EncodeJobMovedMeanwhileException.JobId EncodeJobId",
        "/Carina.Domain/Encodings/EncodeJobQuery.cs EncodeJobQuery.Page int",
        "/Carina.Domain/Encodings/EncodeJobQuery.cs EncodeJobQuery.PerPage int",
        "/Carina.Domain/Encodings/EncodeJobQuery.cs EncodeJobQuery.Recording RecordingId?",
        "/Carina.Domain/Encodings/EncodeJobQuery.cs EncodeJobQuery.Statuses IReadOnlyList<EncodeJobStatus>",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.Encoder EncodeEncoder?",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.Note string",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.Refused EncodeFailure?",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.Swerved EncodeSwerve?",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.Codec EncodeCodec",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.DefinedAt DateTime",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.Deinterlace Deinterlace",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.Id EncodeProfileId",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.Label EncodeLabel",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.Resolution EncodeResolution",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.RetiredAt DateTime?",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.SoftwareRateControl ConstantRateFactor",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.VaapiRateControl ConstantQuantiser",
        "/Carina.Domain/Encodings/EncodeProfileDefaults.cs EncodeProfileDefaults.Codec EncodeCodec",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Ended bool",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Reached TimeSpan",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Speed double",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Whole TimeSpan?",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Codec EncodeCodec",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Deinterlace Deinterlace",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Encoder EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Resolution EncodeResolution",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Codec EncodeCodec",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Cores int?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Deinterlace Deinterlace",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Encoder EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.FirstDelta double?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Id EncodeQualityMeasurementId",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.MeasuredAt DateTime",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Outcome EncodeQualityOutcome",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Quantiser int?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Reason EncodeQualityReason?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Resolution EncodeResolution",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Revision int",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.SecondDelta double?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.SecondsPerMinute double?",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.SizeRatio double?",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualityTrial.Deltas IReadOnlyList<double>",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualityTrial.Quantiser int",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualityTrial.SecondsPerMinute double",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualityTrial.SizeRatio double",
        "/Carina.Domain/Encodings/EncodeQualityStanding.cs EncodeQualityStanding.Reason EncodeQualityReason?",
        "/Carina.Domain/Encodings/EncodeQualityStanding.cs EncodeQualityStanding.Settled EncodeQualityMeasurement?",
        "/Carina.Domain/Encodings/EncodeQualityStanding.cs EncodeQualityStanding.State EncodeQualityState",
        "/Carina.Domain/Encodings/EncodeQueueDomainService.cs EncodeJobAsked.MakeItAgain bool",
        "/Carina.Domain/Encodings/EncodeQueueDomainService.cs EncodeJobAsked.RecordingId RecordingId",
        "/Carina.Domain/Encodings/EncodeQueueDomainService.cs EncodeQueueing.Earlier EncodeJob?",
        "/Carina.Domain/Encodings/EncodeQueueDomainService.cs EncodeQueueing.Recording Recording?",
        "/Carina.Domain/Encodings/EncodeQueueDomainService.cs EncodeQueueing.Refusal EncodeQueueRefusal?",
        "/Carina.Domain/Encodings/EncodeRateControl.cs ConstantQuantiser.Quantiser int",
        "/Carina.Domain/Encodings/EncodeRateControl.cs ConstantRateFactor.RateFactor int",
        "/Carina.Domain/Encodings/EncodeRemake.cs EncodeRate.Quantiser ConstantQuantiser",
        "/Carina.Domain/Encodings/EncodeRemake.cs EncodeRate.RateFactor ConstantRateFactor",
        "/Carina.Domain/Encodings/EncodeRootDeclarations.cs DeclaredOutputRoots.Declared IReadOnlyList<StorageRootDto>",
        "/Carina.Domain/Encodings/EncodeRootDeclarations.cs DeclaredOutputRoots.Shadowed IReadOnlyList<string>",
        "/Carina.Domain/Encodings/EncodeRoute.cs EncodeRoute.Asked EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeRoute.cs EncodeRoute.Ran EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeRoute.cs EncodeRoute.Swerved EncodeSwerve?",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.Fate EncodeScratchFate?",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.FileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.Id EncodeScratchFileId",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.JobId EncodeJobId",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.Kind EncodeScratchKind",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.OutputRoot OutputRoot",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.RemovedAt DateTime?",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.WrittenAt DateTime",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeEncoderOffer.Codecs IReadOnlyList<EncodeCodec>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeEncoderOffer.Encoder EncodeEncoderChoice",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.Codec EncodeCodec",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.Deinterlace Deinterlace",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.Encoder EncodeEncoderChoice",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.OutputRoot OutputRoot?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.Resolution EncodeResolution",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.DestinationsRetired IReadOnlyList<EncodeDestination>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.NewDestination EncodeDestination?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.NewProfile EncodeProfile?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.ProfilesRetired IReadOnlyList<EncodeProfile>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.Rows EncodeSetRows",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetChosen.Codec EncodeCodec?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetChosen.Deinterlace Deinterlace?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetChosen.Encoder EncodeEncoderChoice?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetChosen.OutputRoot OutputRoot?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetChosen.Resolution EncodeResolution?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.Codec EncodeCodec?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.Deinterlace Deinterlace?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.Encoder EncodeEncoderChoice?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.OutputRoot string?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.Resolution EncodeResolution?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.Can MachineCapabilities",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.Card CardKind",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.Held IReadOnlyList<OutputRoot>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.Prefer EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.Revision int",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetOffer.Codecs IReadOnlyList<EncodeCodec>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetOffer.Encoders IReadOnlyList<EncodeEncoderOffer>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetOffer.OutputRoots IReadOnlyList<OutputRoot>",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetPointer.Destination EncodeDestination?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetPointer.Profile EncodeProfile?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetRows.Destination EncodeDestination",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetRows.Profile EncodeProfile",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetStanding.Offer EncodeSetOffer",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetStanding.Rate EncodeRate",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetStanding.Set EncodeSet",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetAsked.Automatically bool",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetAsked.Draft EncodeSetDraft",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetAsked.MostCores int",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetSettling.Agreement EncodeSetAgreement?",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetSettling.Refusals IReadOnlyList<EncodeSetRefusal>",
        "/Carina.Domain/Encodings/EncodeSetDomainService.cs EncodeSetSettling.Standing EncodeSetStanding?",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.Automatically bool",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.BeforeFirstLook TimeSpan",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.BetweenLooks TimeSpan",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.MostAttempts int",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.MostCores int",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.OutputRoots IReadOnlyList<StorageRootPath>",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.Prefer EncodeEncoder",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.StalledAfter TimeSpan",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.WorkedIn string?",
        "/Carina.Domain/Encodings/EncodeSound.cs EncodeSound.OneChannel SoundPlacement?",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpell.EndedAt DateTime",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpell.Took TimeSpan",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpells.Average TimeSpan?",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpells.Counted int",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpells.Newest DateTime?",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpells.Oldest DateTime?",
        "/Carina.Domain/Encodings/EncodeSuccession.cs EncodeSuccession.Standing EncodeJob?",
        "/Carina.Domain/Encodings/EncodeSuccession.cs EncodeSuccession.ToReplace IReadOnlyList<EncodeJob>",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.ArtefactLength TimeSpan?",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.HeadSkip TimeSpan",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.SourceLength TimeSpan?",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.SourceStart TimeSpan",
        "/Carina.Domain/Encodings/ICaptionTrackWorklist.cs CaptionTrackSubject.CaptionsMadeAt DateTime",
        "/Carina.Domain/Encodings/ICaptionTrackWorklist.cs CaptionTrackSubject.Job EncodeJob",
        "/Carina.Domain/Encodings/IChapterRewriteWorklist.cs ChapterRewriteSubject.Detection RecordingDetection",
        "/Carina.Domain/Encodings/IChapterRewriteWorklist.cs ChapterRewriteSubject.Job EncodeJob",
        "/Carina.Domain/Encodings/IChapterRewriteWorklist.cs ChapterRewriteSubject.LastRewrittenAt DateTime?",
        "/Carina.Domain/Encodings/IEncodeJobRepository.cs EncodeClaim.Job EncodeJob?",
        "/Carina.Domain/Encodings/IEncodeJobRepository.cs EncodeClaim.Standing EncodeClaimStanding",
        "/Carina.Domain/Encodings/IRecordingEncodes.cs EncodesErased.FilesRemoved int",
        "/Carina.Domain/Encodings/IRecordingEncodes.cs EncodesErased.Left IReadOnlyList<EncodeFileName>",
        "/Carina.Domain/Encodings/RecordingEncodeDomainService.cs RecordingEncodeErasure.Ended IReadOnlyList<EncodeJob>",
        "/Carina.Domain/Encodings/RecordingEncodeDomainService.cs RecordingEncodeErasure.Standing IReadOnlyList<EncodeJob>",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.ExitCode int?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.Fault SourceHeadFault?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.FirstPicture TimeSpan?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.Note string",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.SoundsCarried IReadOnlyList<int>",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.SoundsUnread string?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.Start TimeSpan?",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.ExitCode int?",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.Fault SourceLengthFault?",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.Length TimeSpan?",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.Note string",
    ];

    private static readonly string[] WorkedOut =
    [
        "/Carina.Domain/Encodings/ChapterReading.cs ChapterReading.Marks bool",
        "/Carina.Domain/Encodings/ChapterSegment.cs ChapterSegment.Length TimeSpan",
        "/Carina.Domain/Encodings/EncodeAutoRun.cs EncodeAutoRun.Chosen EncodeSetChosen",
        "/Carina.Domain/Encodings/EncodeChapter.cs EncodeChapter.Segment ChapterSegment",
        "/Carina.Domain/Encodings/EncodeDestination.cs EncodeDestination.IsRetired bool",
        "/Carina.Domain/Encodings/EncodeDestinationId.cs EncodeDestinationId.Wire string",
        "/Carina.Domain/Encodings/EncodeFallingBehind.cs EncodeWaitingLength.SecondsLeft double",
        "/Carina.Domain/Encodings/EncodeFileName.cs EncodeFileName.IsOfAMeasurement bool",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.ArtefactItMakes EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.CaptionTrackFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.CaptionedFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.ChaptersFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.FileToPlace EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.HasEnded bool",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.KeptWorkFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.RemadeFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.Standing EncodeStanding",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.StandsAsTheArtefact bool",
        "/Carina.Domain/Encodings/EncodeJob.cs EncodeJob.WorkFileName EncodeFileName",
        "/Carina.Domain/Encodings/EncodeJobId.cs EncodeJobId.Wire string",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.CanRun bool",
        "/Carina.Domain/Encodings/EncodeProfile.cs EncodeProfile.IsRetired bool",
        "/Carina.Domain/Encodings/EncodeProfileDefaults.cs EncodeProfileDefaults.Deinterlace Deinterlace",
        "/Carina.Domain/Encodings/EncodeProfileDefaults.cs EncodeProfileDefaults.Resolution EncodeResolution",
        "/Carina.Domain/Encodings/EncodeProfileDefaults.cs EncodeProfileDefaults.SoftwareRateControl ConstantRateFactor",
        "/Carina.Domain/Encodings/EncodeProfileDefaults.cs EncodeProfileDefaults.VaapiRateControl ConstantQuantiser",
        "/Carina.Domain/Encodings/EncodeProfileId.cs EncodeProfileId.Wire string",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Left TimeSpan?",
        "/Carina.Domain/Encodings/EncodeProgress.cs EncodeProgress.Portion double?",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Baseline EncodeQualityCase",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.IsMeasured bool",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.IsRead bool",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.Revision int",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Case EncodeQualityCase",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.Deltas IReadOnlyList<double>",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualitySearch.Chosen EncodeQualityTrial?",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualitySearch.Next int?",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualitySearch.ReachedTheBaseline bool",
        "/Carina.Domain/Encodings/EncodeQualitySearch.cs EncodeQualityTrial.Holds bool",
        "/Carina.Domain/Encodings/EncodeRoute.cs EncodeRoute.WasDegraded bool",
        "/Carina.Domain/Encodings/EncodeScratchFile.cs EncodeScratchFile.IsOwedARemoval bool",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSet.AsChosen EncodeSetChosen",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetAgreement.Writes bool",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetStanding.WhereArtefactsGo EncodeUnaskedStanding",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.HoldsAnyRoot bool",
        "/Carina.Domain/Encodings/EncodeSpell.cs EncodeSpells.CanBeAveraged bool",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.CaptionShift TimeSpan",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.Drift TimeSpan?",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.Expected TimeSpan?",
        "/Carina.Domain/Encodings/EncodeTimeline.cs EncodeTimeline.LengthsAgree bool?",
        "/Carina.Domain/Encodings/IChapterRewriteWorklist.cs ChapterRewriteSubject.Standing SegmentStanding",
        "/Carina.Domain/Encodings/IRecordingEncodes.cs EncodesErased.EverythingIsGone bool",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.HeadSkip TimeSpan?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.Measured bool",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.Measured bool",
    ];

    private static readonly string[] TheOnlyFreeTextTakenIn =
    [
        "/Carina.Domain/Encodings/EncodeFailure.cs EncodeFailureDetail.Note string",
        "/Carina.Domain/Encodings/EncodePlan.cs EncodePlan.Note string",
        "/Carina.Domain/Encodings/EncodeQualityCase.cs EncodeQualityCase.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeQualityMeasurement.cs EncodeQualityMeasurement.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetDraft.OutputRoot string?",
        "/Carina.Domain/Encodings/EncodeSet.cs EncodeSetGround.FfmpegVersion string",
        "/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.WorkedIn string?",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.Note string",
        "/Carina.Domain/Encodings/SourceHeadReading.cs SourceHeadReading.SoundsUnread string?",
        "/Carina.Domain/Encodings/SourceLengthReading.cs SourceLengthReading.Note string",
    ];

    private static string Settings => Path.Combine(RepositoryLayout.SourceDirectory, "Carina.Domain", "Encodings");

    private static IEnumerable<string> AsItStandsToday
        => EncodeSettingRules.WhatASettingKeeps(RepositoryLayout.SourceDirectory, Settings);

    [Fact(DisplayName = "everything a profile or a destination keeps is written down here")]
    public void EverythingTheEncodeDomainKeepsIsWrittenDownHere()
    {
        Assert.Equal(Kept, EncodeSettingRules.WhatASettingKeeps(RepositoryLayout.SourceDirectory, Settings));
    }

    [Fact(DisplayName = "everything the encode domain works out from what it keeps is written down here")]
    public void EverythingTheEncodeDomainWorksOutIsWrittenDownHere()
    {
        Assert.Equal(WorkedOut, EncodeSettingRules.WhatASettingWorksOut(RepositoryLayout.SourceDirectory, Settings));
    }

    [Fact(DisplayName = "neither a profile nor a destination keeps a piece of free text")]
    public void NeitherAProfileNorADestinationKeepsAPieceOfFreeText()
    {
        Assert.DoesNotContain(AsItStandsToday.Where(Settled), EncodeSettingRules.IsFreeText);
    }

    [Fact(DisplayName = "a profile and a destination are made of nothing but the kinds named here")]
    public void AProfileAndADestinationAreMadeOfNothingButTheKindsNamedHere()
    {
        Assert.Equal(
            [
                "ConstantQuantiser",
                "ConstantRateFactor",
                "DateTime",
                "DateTime?",
                "Deinterlace",
                "EncodeCodec",
                "EncodeDestinationId",
                "EncodeLabel",
                "EncodeProfileId",
                "EncodeResolution",
                "OutputRoot",
            ],
            AsItStandsToday.Where(Settled).Select(EncodeSettingRules.Kind).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the only free text the encode domain takes in at all is written down here")]
    public void TheOnlyFreeTextTheEncodeDomainTakesInAtAllIsWrittenDownHere()
    {
        Assert.Equal(TheOnlyFreeTextTakenIn, AsItStandsToday.Where(EncodeSettingRules.IsFreeText).ToArray());
    }

    [Fact(DisplayName = "the free text a draft carries is turned into something else before it is kept")]
    public void TheFreeTextADraftCarriesIsTurnedIntoSomethingElseBeforeItIsKept()
    {
        string[] typedIn =
        [
            .. TheOnlyFreeTextTakenIn
                .Where(entry => entry.Contains("Draft.", StringComparison.Ordinal))
                .Select(EncodeSettingRules.Named),
        ];

        Assert.Equal(["OutputRoot"], typedIn.Order(StringComparer.Ordinal));

        Assert.All(
            AsItStandsToday.Where(Settled).Where(kept => typedIn.Contains(EncodeSettingRules.Named(kept), StringComparer.Ordinal)),
            kept => Assert.False(EncodeSettingRules.IsFreeText(kept), kept));
    }

    [Fact(DisplayName = "nothing a person types reaches the place the command line is built")]
    public void NothingAPersonTypesReachesThePlaceTheCommandLineIsBuilt()
    {
        string builder = File.ReadAllText(Path.Combine(
            RepositoryLayout.SourceDirectory,
            "Carina.Infrastructure",
            "Encodings",
            "FfmpegEncodeInvocation.cs"));

        Assert.DoesNotContain(".Label", builder, StringComparison.Ordinal);
        Assert.DoesNotContain("Draft", builder, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the one piece of free text a setting keeps is where work files go, and no draft carries it")]
    public void TheOnePieceOfFreeTextASettingKeepsIsWhereWorkFilesGo()
    {
        Assert.Equal(
            ["/Carina.Domain/Encodings/EncodeSettings.cs EncodeSettings.WorkedIn string?"],
            Kept.Where(entry => entry.Contains(" EncodeSettings.", StringComparison.Ordinal)).Where(EncodeSettingRules.IsFreeText));

        Assert.DoesNotContain(TheOnlyFreeTextTakenIn, entry => entry.Contains("Draft.WorkedIn", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "nothing in the encode domain is named for a bitrate, so no card can be handed one")]
    public void NothingInTheEncodeDomainIsNamedForABitrate()
    {
        Assert.Empty(EncodeSettingRules.WhatIsNamedForABitrate(Settings));
    }

    private static bool Settled(string entry)
        => entry.Contains($" {Profile}.", StringComparison.Ordinal)
            || entry.Contains($" {Destination}.", StringComparison.Ordinal);
}
