using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Captions;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeJobRunner(
    IEncodeJobRepository jobs,
    IEncodeProfileRepository profiles,
    IRecordingRepository recordings,
    RecordingSources sources,
    EncodeScratchFiles scratch,
    EncodeArtefactPlacer placer,
    EncodeArtefactSuccession succession,
    EncodeScratchCleaner cleaner,
    IMachineCapabilityReader machine,
    ISourceLengthReader lengths,
    ISourceHeadReader heads,
    EncodeChapterChoices choices,
    IEncodeChapterRepository chapters,
    EncodeCaptionTrackDomainService captioning,
    CaptionTrackMux captionTracks,
    MachineSettings programmes,
    EncodeSettings settings,
    IEncodeAutoRunReader autoRun,
    TimeProvider clock,
    ILogger<EncodeJobRunner> logger)
{
    public const int Tenths = 10;

    private const int LongestComplaint = 500;

    public static readonly TimeSpan HeartbeatEvery = TimeSpan.FromSeconds(10);

    public async Task<EncodeJobStatus> RunAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (job.Status is not EncodeJobStatus.Running)
        {
            throw new InvalidOperationException($"Only a job the ledger holds as running is run, and this one stands at {job.Status}.");
        }

        EncodeProfile profile = await profiles.FindAsync(job.ProfileId, cancellationToken)
            ?? throw new InvalidOperationException($"Job {job.Id.Wire} was queued with a profile the ledger no longer holds.");

        if (await recordings.FindAsync(job.RecordingId, cancellationToken) is not { } recording)
        {
            return await RefuseAsync(job, EncodeFailure.SourceMissing, "the ledger holds no recording for this job", cancellationToken);
        }

        using RecordingRead reading = sources.Reads.Begin(recording.Id, recording.OutputRoot);
        RecordingSource found = await sources.FindAsync(reading.Root, recording.FileName, cancellationToken);

        if (found.Standing is RecordingSourceStanding.OutOfReach)
        {
            return await WaitForTheSourceAsync(job, recording, cancellationToken);
        }

        if (found.File is not { } source)
        {
            return await RefuseAsync(
                job,
                EncodeFailure.SourceMissing,
                $"the recording file is not where the ledger says under output root '{recording.OutputRoot.Value}'",
                cancellationToken);
        }

        if (source.Length is 0)
        {
            return await RefuseAsync(
                job,
                EncodeFailure.SourceMissing,
                $"the recording file under output root '{recording.OutputRoot.Value}' holds nothing",
                cancellationToken);
        }

        EncodeAutoRunStanding standing = await autoRun.ReadAsync(cancellationToken);
        EncodeEncoder asked = standing.Asks(settings.Prefer, programmes);
        EncodePlan plan = EncodePlans.For(profile, asked, programmes.Card, await machine.ReadAsync(cancellationToken));

        if (plan.Encoder is not { } encoder)
        {
            return await RefuseAsync(job, plan.Refused ?? EncodeFailure.CapabilityUnavailable, plan.Note, cancellationToken);
        }

        job.Routed(EncodeRoute.Of(asked, plan));

        if (plan.Swerved is { } swerve)
        {
            logger.LogWarning(
                "Job {Job} asked for the {Asked} and runs on the {Ran} instead ({Swerve}): {Note}",
                job.Id.Wire,
                asked,
                encoder,
                swerve,
                plan.Note);
        }

        SourceHeadReading head = await heads.ReadAsync(source.FullName, recording.ServiceId, cancellationToken);

        if (head.HeadSkip is not { } headSkip)
        {
            return await RefuseAsync(job, WhatAnUnreadHeadIsCalled(head), WhyTheHeadWentUnread(head), cancellationToken);
        }

        if (!EncodeTimeline.WithinReach(headSkip))
        {
            return await RefuseAsync(
                job,
                EncodeFailure.HeadTooFar,
                $"the first picture that can be decoded lies {headSkip.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture)} s into the source, further than the {EncodeTimeline.MostHeadSkip.TotalSeconds:0} s a run skips",
                cancellationToken);
        }

        if (head.SoundsUnread is { } unread)
        {
            logger.LogWarning(
                "Job {Job} could not read which sound streams its source carries, so every one is mapped: {Note}",
                job.Id.Wire,
                unread);
        }

        bool onlyWhatArrivedWhole = head.PassedOver > TimeSpan.Zero;

        if (onlyWhatArrivedWhole)
        {
            logger.LogWarning(
                "Job {Job} passes over a broken packet at the head of its source, stamped {PassedOver} s before everything else",
                job.Id.Wire,
                head.PassedOver.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture));
        }

        SourceLengthReading whole = await lengths.ReadAsync(source.FullName, onlyWhatArrivedWhole, cancellationToken);

        if (!whole.Measured)
        {
            logger.LogWarning(
                "Job {Job} runs without a whole to measure against ({Fault}): {Note}",
                job.Id.Wire,
                whole.Fault,
                whole.Note);
        }

        var timeline = new EncodeTimeline(head.Start!.Value, headSkip, whole.Length, null);
        job.Aligned(timeline);

        int cores = standing.CoresARunTakes(programmes);

        EncodeChapterChoice choice = await choices.ReadAsync(recording.Id, cancellationToken);
        string? metadata = await ChosenAsync(job, choice, timeline, cancellationToken);
        string? breaks = null;

        if (metadata is not null)
        {
            if (await scratch.RecordAsync(job, EncodeScratchKind.Chapters, job.ChaptersFileName, cancellationToken) is not { } written)
            {
                return await RefuseAsync(
                    job,
                    EncodeFailure.CapabilityUnavailable,
                    $"nothing tells this process where output root '{job.OutputRoot.Value}' is mounted",
                    cancellationToken);
            }

            await ChapterMetadataFile.WriteAsync(written, metadata, cancellationToken);
            breaks = written;
        }

        if (await scratch.RecordAsync(job, EncodeScratchKind.WorkFile, job.WorkFileName, cancellationToken) is not { } work)
        {
            return await RefuseAsync(
                job,
                EncodeFailure.CapabilityUnavailable,
                $"nothing tells this process where output root '{job.OutputRoot.Value}' is mounted",
                cancellationToken);
        }

        logger.LogInformation(
            "Job {Job} starts attempt {Attempt} on the {Encoder} over {Cores} core(s), {Whole} of source to get through after skipping {HeadSkip} s of head; the artefact's zero is {CaptionShift} s on the source's clock.",
            job.Id.Wire,
            job.Attempt,
            encoder,
            cores,
            timeline.Expected is { } expected ? expected.ToString("c", CultureInfo.InvariantCulture) : "an unmeasured length",
            headSkip.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture),
            timeline.CaptionShift.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture));

        EncodeSound sound = EncodeSound.Of(recording.SnapshotAudio, recording.SnapshotSounds);
        EncodeRate rate = EncodeRate.Of(profile);

        Task<EncodeRunOutcome> EncodeAsync(EncodeRate at, string into)
        {
            var heard = new Heartbeat();

            return FfmpegEncodeRun.RunAsync(
                programmes.Programme,
                [
                    .. FfmpegEncodeInvocation.Arguments(
                        recording.ServiceId,
                        profile,
                        encoder,
                        programmes,
                        source.FullName,
                        cores,
                        headSkip,
                        sound,
                        breaks,
                        at,
                        head.SoundsCarried,
                        onlyWhatArrivedWhole),
                    .. FfmpegEncodeInvocation.Delivery(into),
                ],
                timeline.Expected,
                settings.StalledAfter,
                spawned => SpawnedAsync(job, spawned, cancellationToken),
                progress => TellAsync(job, progress, heard, cancellationToken),
                clock,
                cancellationToken);
        }

        EncodeRunOutcome ran = await EncodeAsync(rate, work);

        if (ran.Fault is EncodeRunFault.ProgrammeMissing)
        {
            return await RefuseAsync(job, EncodeFailure.CapabilityUnavailable, ran.Complained, cancellationToken);
        }

        if (ran.Fault is EncodeRunFault.Stalled)
        {
            return await RefuseAsync(
                job,
                EncodeFailure.TimedOut,
                Said($"no headway was made for {settings.StalledAfter}, so the programme was stopped where it stood", ran.Complained),
                cancellationToken);
        }

        if (ran.ExitCode is not 0)
        {
            return await RefuseAsync(
                job,
                FfmpegComplaint.Classified(ran.ExitCode, ran.Complained),
                Exited(ran.ExitCode, string.Empty, ran.Complained),
                cancellationToken);
        }

        string kept = await NoLargerThanTheSourceAsync(job, new EncodeRemakeRun(source.FullName, work, rate, encoder, EncodeAsync), cancellationToken);

        await MeasureAsync(job, kept, cancellationToken);
        await CaptionAsync(job, kept, cancellationToken);

        EncodePlacementOutcome placed = await placer.PlaceAsync(job, cancellationToken);
        EncodeJobStatus ended;

        try
        {
            ended = await SweptAsync(job, cancellationToken);
        }
        finally
        {
            ToldTheEnd(job, placed);
        }

        if (ended is EncodeJobStatus.Completed)
        {
            await SucceedAsync(job, cancellationToken);
        }

        return ended;
    }

    private void ToldTheEnd(EncodeJob job, EncodePlacementOutcome placed)
    {
        if (job.Failure is { } failure)
        {
            logger.LogError("Job {Job} fails as {Failure}: {Note}", job.Id.Wire, failure.Failure, failure.Note);

            return;
        }

        logger.LogInformation("Job {Job} ends {Status}; its artefact was {Placed}.", job.Id.Wire, job.Status, placed);
    }

    private static string Said(string what, string complained) => Said(what, ": ", complained);

    private static string Said(string what, string between, string complained)
    {
        int room = ProgrammeNote.Longest - what.Length - between.Length;

        return room < 1 || complained.Length is 0 ? what : $"{what}{between}{ProgrammeNote.Of(complained, room)}";
    }

    private static string Exited(int? code, string during, string complained)
    {
        string what = $"the programme exited {(code is { } told ? ProgrammeExit.Of(told) : string.Empty)}{during}";

        return code is { } signalled && ProgrammeExit.Signalled(signalled)
            ? Said(what, "; what it wrote last: ", complained)
            : Said(what, complained);
    }

    private async Task SucceedAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        try
        {
            await succession.SettleAsync(job.RecordingId, cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            logger.LogError(
                failure,
                "Job {Job} completed, and what earlier jobs of recording {Recording} made could not be replaced; it is settled at the next start.",
                job.Id.Wire,
                job.RecordingId.Wire);
        }
    }

    private async Task<string?> ChosenAsync(
        EncodeJob job,
        EncodeChapterChoice choice,
        EncodeTimeline timeline,
        CancellationToken cancellationToken)
    {
        PlaybackFileClock onTheArtefact = PlaybackFileClock.Of(timeline);
        IReadOnlyList<SegmentSpan> embedded = choice.Embedded(onTheArtefact);

        job.Judged(choice.Reading(choice.Standing.Detection?.DetectedAt ?? clock.GetUtcNow().UtcDateTime));
        await jobs.SaveAsync(job, cancellationToken);
        await chapters.RecordAsync(job.Id, EncodeChapter.Mark(job.Id, choice.Chapters(onTheArtefact)), cancellationToken);

        if (choice.Standing.Detection is { } detection)
        {
            logger.LogInformation(
                "Job {Job} takes its chapters from the detection of its recording by version {Version}, which came to {State}: {Chapters} chapter(s) embedded.",
                job.Id.Wire,
                detection.ModelVersion,
                detection.State,
                embedded.Count);
        }
        else
        {
            logger.LogInformation(
                "Job {Job} is encoded with no chapters, because its recording has not been detected yet; they are written into the artefact once it has.",
                job.Id.Wire);
        }

        return embedded.Count is 0 ? null : ChapterMetadataFile.InRecordingTime(embedded);
    }

    private async Task<string> NoLargerThanTheSourceAsync(EncodeJob job, EncodeRemakeRun run, CancellationToken cancellationToken)
    {
        long recorded = BytesOf(run.Source);
        long first = BytesOf(run.Work);

        if (!EncodeRemakes.Outgrew(first, recorded))
        {
            return run.Work;
        }

        if (!run.Rate.CanGoCoarserOn(run.Encoder))
        {
            logger.LogWarning(
                "Job {Job} made {Made} bytes, larger than its recording of {Recorded} bytes, at {Rate} on the {Encoder}, the coarsest there is, so it is not made again.",
                job.Id.Wire,
                first,
                recorded,
                run.Rate.On(run.Encoder),
                run.Encoder);

            return run.Work;
        }

        if (await scratch.RecordAsync(job, EncodeScratchKind.WorkFile, job.RemadeFileName, cancellationToken) is not { } again)
        {
            logger.LogWarning(
                "Job {Job} made {Made} bytes, larger than its recording of {Recorded} bytes, and nothing tells this process where output root '{Root}' is mounted to make it again.",
                job.Id.Wire,
                first,
                recorded,
                job.OutputRoot.Value);

            return run.Work;
        }

        EncodeRate coarser = run.Rate.Coarser();
        job.Remaking();
        await jobs.SaveAsync(job, cancellationToken);

        logger.LogWarning(
            "Job {Job} made {Made} bytes, larger than its recording of {Recorded} bytes, and makes it again at {Coarser} on the {Encoder} in place of {Rate}.",
            job.Id.Wire,
            first,
            recorded,
            coarser.On(run.Encoder),
            run.Encoder,
            run.Rate.On(run.Encoder));

        EncodeRunOutcome ran = await run.EncodeAsync(coarser, again);
        long? second = ran.Succeeded && File.Exists(again) ? BytesOf(again) : null;

        job.MadeAgain(EncodeRemakes.Judge(recorded, first, second));
        await jobs.SaveAsync(job, cancellationToken);

        bool keepsTheSecond = job.KeptWorkFileName.Equals(job.RemadeFileName);
        EncodeScratchFate? cleared = await cleaner.ClearOneAsync(
            job,
            keepsTheSecond ? job.WorkFileName : job.RemadeFileName,
            cancellationToken);

        if (second is not { } made)
        {
            logger.LogWarning(
                "Job {Job} could not make it again ({Why}), keeps the first of {Made} bytes against a recording of {Recorded} bytes, and what the second run left is {Cleared}.",
                job.Id.Wire,
                WhyTheSecondRunMadeNothing(ran),
                first,
                recorded,
                cleared);
        }
        else
        {
            logger.Log(
                job.Remade is EncodeRemake.LargerThanTheSource ? LogLevel.Information : LogLevel.Warning,
                "Job {Job} made it again to {Second} bytes against a recording of {Recorded} bytes, comes to {Remade}, and the one it does not keep is {Cleared}.",
                job.Id.Wire,
                made,
                recorded,
                job.Remade,
                cleared);
        }

        return keepsTheSecond ? again : run.Work;
    }

    private static string WhyTheSecondRunMadeNothing(EncodeRunOutcome ran)
        => ran.Fault switch
        {
            EncodeRunFault.ProgrammeMissing => $"{EncodeFailure.CapabilityUnavailable}: {ran.Complained}",
            EncodeRunFault.Stalled => $"{EncodeFailure.TimedOut}: {ran.Complained}",
            _ when ran.ExitCode is not 0 =>
                $"{FfmpegComplaint.Classified(ran.ExitCode, ran.Complained)}: {Exited(ran.ExitCode, string.Empty, ran.Complained)}",
            _ => "the programme exited 0 and wrote no file",
        };

    private static long BytesOf(string path)
    {
        var file = new FileInfo(path);

        return file.Exists ? file.Length : 0;
    }

    private static EncodeFailure WhatAnUnreadHeadIsCalled(SourceHeadReading head)
        => head.Fault switch
        {
            SourceHeadFault.SaidNothing => EncodeFailure.HeadTooFar,
            SourceHeadFault.Refused => EncodeFailure.FfmpegExitedNonZero,
            _ => EncodeFailure.CapabilityUnavailable,
        };

    private static string WhyTheHeadWentUnread(SourceHeadReading head)
        => head.Fault is SourceHeadFault.Refused
            ? Exited(head.ExitCode, " while reading the head of the source", head.Note)
            : Said($"the head of the source could not be read ({head.Fault}), so nothing says where the artefact's clock would begin", head.Note);

    private async Task MeasureAsync(EncodeJob job, string work, CancellationToken cancellationToken)
    {
        SourceLengthReading made = await lengths.ReadAsync(work, false, cancellationToken);

        if (made.Length is not { } length)
        {
            logger.LogWarning(
                "Job {Job} wrote an artefact whose length could not be measured ({Fault}), so its clock goes unchecked against the source's: {Note}",
                job.Id.Wire,
                made.Fault,
                made.Note);

            return;
        }

        job.Measured(length);
        EncodeTimeline timeline = job.Timeline!;

        if (timeline.LengthsAgree is false)
        {
            logger.LogWarning(
                "Job {Job} wrote an artefact of {Made} where the source had {Expected} left after the head skip: {Drift} s apart, more than the {Tolerance} s the two clocks are allowed. The job completes; a caption near the end may land off its picture.",
                job.Id.Wire,
                length.ToString("c", CultureInfo.InvariantCulture),
                timeline.Expected!.Value.ToString("c", CultureInfo.InvariantCulture),
                timeline.Drift!.Value.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture),
                EncodeTimeline.Tolerance.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture));

            return;
        }

        logger.LogInformation(
            "Job {Job} wrote an artefact of {Made}; the source had {Expected} left after the head skip ({Drift} s apart).",
            job.Id.Wire,
            length.ToString("c", CultureInfo.InvariantCulture),
            timeline.Expected is { } expected ? expected.ToString("c", CultureInfo.InvariantCulture) : "an unmeasured length",
            timeline.Drift is { } drift ? drift.TotalSeconds.ToString(FfmpegEncodeInvocation.Seconds, CultureInfo.InvariantCulture) : "an unknown distance");
    }

    private async Task CaptionAsync(EncodeJob job, string work, CancellationToken cancellationToken)
    {
        if (await captioning.CaptionsToCarryAsync(job.RecordingId, cancellationToken) is not { Record: { } record, MadeAt: DateTime madeAt })
        {
            logger.LogInformation(
                "Job {Job} places its artefact with no text track of captions, because the recording's captions with their text are not taken yet; the track is put in once they are.",
                job.Id.Wire);

            return;
        }

        CaptionTrackMade made = await CaptionedAsync(job, work, record, cancellationToken);

        job.Tracked(made.Outcome, madeAt);
        await jobs.SaveAsync(job, cancellationToken);

        logger.Log(
            made.Outcome is EncodeCaptionTrack.Failed ? LogLevel.Warning : LogLevel.Information,
            made.Cause,
            "Job {Job} came to {Outcome} for the text track of captions in its artefact. {Note}",
            job.Id.Wire,
            made.Outcome,
            made.Note);
    }

    private async Task<CaptionTrackMade> CaptionedAsync(EncodeJob job, string work, CaptionRecord record, CancellationToken cancellationToken)
    {
        try
        {
            return await captionTracks.MakeAsync(job, work, record, CaptionTrackNames.Making(job), cancellationToken);
        }
        catch (Exception failure) when (failure is not EncodeJobMovedMeanwhileException && !cancellationToken.IsCancellationRequested)
        {
            return CaptionTrackMade.Broke(
                $"putting it in ended in {failure.GetType().Name}: {ProgrammeNote.Of(failure.Message, LongestComplaint)}",
                failure);
        }
    }

    private async Task SpawnedAsync(EncodeJob job, RunningProgramme spawned, CancellationToken cancellationToken)
    {
        job.Spawned(spawned);
        await jobs.SaveAsync(job, cancellationToken);

        logger.LogInformation("Job {Job} runs as process {Process}, begun {Began:O}.", job.Id.Wire, spawned.ProcessId, spawned.StartedAt);
    }

    private async Task TellAsync(EncodeJob job, EncodeProgress progress, Heartbeat heard, CancellationToken cancellationToken)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        job.Reached(progress, now);

        int tenths = progress.Portion is { } portion ? (int)Math.Floor(portion * Tenths) : -1;
        bool anotherTenth = tenths != heard.TenthsTold && progress.Portion is not null;
        bool dueAnyway = heard.SavedAt is not { } saved || now - saved >= HeartbeatEvery;

        if (!anotherTenth && !dueAnyway && !progress.Ended)
        {
            return;
        }

        heard.SavedAt = now;
        await jobs.SaveAsync(job, cancellationToken);

        if (progress.Portion is not { } done || (!anotherTenth && !progress.Ended))
        {
            return;
        }

        heard.TenthsTold = tenths;
        logger.LogInformation(
            "Job {Job} is {Percent}% of the way through at {Speed}x, {Left} left.",
            job.Id.Wire,
            (int)Math.Round(done * 100),
            progress.Speed.ToString("0.00", CultureInfo.InvariantCulture),
            progress.Left is { } left ? left.ToString("c", CultureInfo.InvariantCulture) : "an unknown time");
    }

    private async Task<EncodeJobStatus> WaitForTheSourceAsync(EncodeJob job, Recording recording, CancellationToken cancellationToken)
    {
        job.WaitForItsSource();
        await jobs.SaveAsync(job, cancellationToken);

        logger.LogWarning(
            "Job {Job} goes back to waiting on attempt {Attempt}: output root {Root}, which holds its recording, is not "
            + "within reach of this process, and the job is not tried until it is.",
            job.Id.Wire,
            job.Attempt,
            recording.OutputRoot.Value);

        return job.Status;
    }

    private async Task<EncodeJobStatus> RefuseAsync(
        EncodeJob job,
        EncodeFailure failure,
        string note,
        CancellationToken cancellationToken)
    {
        job.Fail(failure, note, clock.GetUtcNow().UtcDateTime);
        await jobs.SaveAsync(job, cancellationToken);

        try
        {
            return await SweptAsync(job, cancellationToken);
        }
        finally
        {
            logger.LogError("Job {Job} fails as {Failure}: {Note}", job.Id.Wire, failure, job.Failure!.Note);
        }
    }

    private async Task<EncodeJobStatus> SweptAsync(EncodeJob job, CancellationToken cancellationToken)
    {
        if (job.HasEnded)
        {
            await cleaner.ClearAsync(job, cancellationToken);
        }

        return job.Status;
    }

    private sealed record EncodeRemakeRun(
        string Source,
        string Work,
        EncodeRate Rate,
        EncodeEncoder Encoder,
        Func<EncodeRate, string, Task<EncodeRunOutcome>> EncodeAsync);

    private sealed class Heartbeat
    {
        public int TenthsTold { get; set; } = -1;

        public DateTime? SavedAt { get; set; }
    }
}
