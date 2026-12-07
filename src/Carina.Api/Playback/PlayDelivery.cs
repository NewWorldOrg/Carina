using System.Globalization;

using Carina.Api.Authentication;
using Carina.Api.Common;
using Carina.Api.Responder;
using Carina.Api.Responder.Playback;
using Carina.Api.Services;
using Carina.Domain.Captions;
using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Playback;
using Carina.Domain.Recordings;
using Carina.Domain.Streaming;
using Carina.Domain.Viewing;

using Microsoft.Net.Http.Headers;

namespace Carina.Api.Playback;

public static class PlayDelivery
{
    public const string Path = "/api/videos/{id}/play";

    public const string Position = "from";

    public const string Quality = "profile";

    public const string Sound = "sound";

    public const string Source = "source";

    public const string Decodes = "decodes";

    public const string Format = "format";

    public const string Json = "application/json";

    public const string NoSeeking = "none";

    public const string NeverCached = "no-store, private";

    public const string TheProfilesThereAre =
        "A picture is asked for by one of the profiles this application encodes, and by nothing else.";

    public const string ThePositionsThereAre =
        "A recording is played from a whole number of seconds into it, or from its beginning.";

    public static readonly string TheSoundsThereAre =
        $"A recording is played with one of the sounds {string.Join(", ", SoundTracks.Names)}, "
        + "or with the main one when none is named, and with no other.";

    public const string TheSourcesThereAre =
        "A recording is played from the artefact encoded of it or from the recording itself, and from "
        + "nothing else.";

    public const string TheDecodingsThereAre =
        "A browser says it decodes h264, h265 or av1, by naming each, and names nothing else.";

    public const string TheFormatsThereAre =
        "A picture transcoded as it plays is asked for in h264, h265 or av1, said once, or in h264 when none is named.";

    public const string NothingToChooseFrom =
        "A recording handed over as it is carries the one sound it was encoded with, so there is no sound "
        + "to choose. Ask for it without naming a sound.";

    public const string TheRecordingDoesNotCarryThatSound =
        "The broadcast this recording was made from did not carry the sound asked for, so there is nothing of it to play.";

    public const string TheSoundsCouldNotBeRead = "The sounds this recording carries could not be read";

    private static readonly IReadOnlyList<SoundTrack> TheMainSoundAlone = [SoundTrack.Main];

    public static async Task Invoke(
        HttpContext context,
        string id,
        PlaybackService playback,
        IOnTheFlyPlayer player,
        PlaybackChapterService chapters,
        IPlaybackPositionRepository positions,
        CaptionService captions,
        ILiveEncoderSelector encoders)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(captions);
        ArgumentNullException.ThrowIfNull(encoders);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(chapters);
        ArgumentNullException.ThrowIfNull(positions);

        context.Response.Headers.CacheControl = NeverCached;
        context.Response.Headers.Vary = HeaderNames.Accept;

        if (RecordingIdText.Read(id) is not { } recordingId)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, RecordingIdText.Description);

            return;
        }

        AskedPosition asked = AskedPosition.Read(context.Request.Query[Position]);

        if (!asked.Understood)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, ThePositionsThereAre);

            return;
        }

        AskedProfile profile = AskedProfile.Read(context.Request.Query[Quality]);

        if (profile.Answer is ProfileAnswer.NotOneOfThese)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheProfilesThereAre);

            return;
        }

        AskedFormat format = AskedFormat.Read(context.Request.Query[Format]);

        if (format.Answer is FormatAnswer.NotOneOfThese)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheFormatsThereAre);

            return;
        }

        AskedSound sound = AskedSound.Read(context.Request.Query[Sound]);

        if (sound.Answer is SoundAnswer.NotOneOfThese)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheSoundsThereAre);

            return;
        }

        AskedSource source = AskedSource.Read(context.Request.Query[Source]);

        if (source.Answer is SourceAnswer.NotOneOfThese)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheSourcesThereAre);

            return;
        }

        AskedDecoding decoding = AskedDecoding.Read(context.Request.Query[Decodes]);

        if (decoding.Answer is DecodingAnswer.NotOneOfThese)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheDecodingsThereAre);

            return;
        }

        TimeSpan? leftOffAt = await WhereTheWatchingGotToAsync(context, recordingId, positions);
        TimeSpan from = asked.Named ?? leftOffAt ?? TimeSpan.Zero;

        ServiceResult<PlaybackOffer, PlaybackFailure> offered =
            await playback.OfferAsync(recordingId, sound.Track, source.Source, decoding.Audience, context.RequestAborted);

        if (!offered.IsSuccess)
        {
            if (AsksForThePlan(context.Request)
                && source.Source is PlaybackSource.Artefact
                && sound.Track is not SoundTrack.Main
                && await WhatIsStillWithinReachAsync(playback, recordingId, decoding.Audience, context.RequestAborted)
                    is { } narrowed)
            {
                PlaybackHeaders.Say(context.Response, narrowed.Plan);

                await TellAsync(
                    context,
                    narrowed,
                    leftOffAt,
                    TheMainSoundAlone,
                    await MarkedAsync(recordingId, narrowed, chapters, context.RequestAborted),
                    (await captions.StandingAsync(recordingId, narrowed, context.RequestAborted)).Data);

                return;
            }

            await RefuseAsync(context, PlaybackStatus.Of(offered.ErrorType), offered.ErrorMessage!);

            return;
        }

        PlaybackPlan plan = offered.Data!.Plan;
        PlaybackFile handover = offered.Data!.Handover;
        ServiceId service = offered.Data!.Service;
        AnnouncedSound announced = offered.Data!.Announced;

        if (plan.Transcodes && !(await encoders.FormatsAsync(context.RequestAborted)).Contains(format.Format))
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, AskedFormat.NotTranscodedHere(format.Format));

            return;
        }

        PlaybackHeaders.Say(context.Response, plan);

        if (AsksForThePlan(context.Request))
        {
            SoundsOffered offering = await OfferedAsync(plan, handover, service, announced, player, context.RequestAborted);

            if (offering.Unread is { } unread && sound.Track is not SoundTrack.Main)
            {
                await RefuseUnreadAsync(context, recordingId, unread);

                return;
            }

            await TellAsync(
                context,
                offered.Data!,
                leftOffAt,
                offering.Tracks,
                await MarkedAsync(recordingId, offered.Data!, chapters, context.RequestAborted),
                (await captions.StandingAsync(recordingId, offered.Data!, context.RequestAborted)).Data);

            return;
        }

        if (!plan.Transcodes)
        {
            if (sound.Track is not SoundTrack.Main)
            {
                await RefuseAsync(context, StatusCodes.Status400BadRequest, NothingToChooseFrom);

                return;
            }

            await StraightAsync(context, handover, playback);

            return;
        }

        SoundChoice chosen = await WhereTheSoundIsAsync(
            sound.Track,
            announced,
            handover,
            service,
            player,
            context.RequestAborted);

        if (chosen.Unreadable is { } unreadable)
        {
            await RefuseUnreadAsync(context, recordingId, unreadable);

            return;
        }

        if (chosen.Placement is not { } placement)
        {
            await RefuseAsync(context, StatusCodes.Status400BadRequest, TheRecordingDoesNotCarryThatSound);

            return;
        }

        await TranscodedAsync(
            context,
            new Played(recordingId, handover, service),
            from,
            new PictureAsked(profile.Named, format.Format),
            placement,
            player);
    }

    internal static async Task<SoundChoice> WhereTheSoundIsAsync(
        SoundTrack track,
        AnnouncedSound announced,
        PlaybackFile handover,
        ServiceId service,
        IOnTheFlyPlayer player,
        CancellationToken cancellationToken)
    {
        SoundArrangement arrangement = SoundArrangement.Of(announced);
        CarriedSounds? carried = null;

        if (announced.SaidNothing && track is not SoundTrack.Main)
        {
            carried = await player.SoundsAsync(handover, service, cancellationToken);

            if (!carried.Known)
            {
                return SoundChoice.Unread(carried);
            }

            arrangement = SoundArrangement.Of(carried);
        }

        if (!arrangement.Holds(track))
        {
            return SoundChoice.NotCarried;
        }

        SoundPlacement placement = arrangement.Placement(track);

        if (placement.IsAllOfTheFirstStream)
        {
            return SoundChoice.At(placement);
        }

        carried ??= await player.SoundsAsync(handover, service, cancellationToken);

        if (!carried.Known)
        {
            return SoundChoice.Unread(carried);
        }

        return carried.Carries(placement) ? SoundChoice.At(placement) : SoundChoice.NotCarried;
    }

    private static async Task<PlaybackOffer?> WhatIsStillWithinReachAsync(
        PlaybackService playback,
        RecordingId recording,
        PlaybackAudience audience,
        CancellationToken cancellationToken)
    {
        ServiceResult<PlaybackOffer, PlaybackFailure> asItWasEncoded =
            await playback.OfferAsync(recording, SoundTrack.Main, PlaybackSource.Artefact, audience, cancellationToken);

        return asItWasEncoded.IsSuccess && !asItWasEncoded.Data!.Plan.Transcodes
            ? asItWasEncoded.Data
            : null;
    }

    private static async Task TellAsync(
        HttpContext context,
        PlaybackOffer offer,
        TimeSpan? leftOffAt,
        IReadOnlyList<SoundTrack> sounds,
        PlayedChapters played,
        CaptionStanding captions)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;

        await context.Response.WriteAsJsonAsync(
            BaseResponder<PlaybackPlanResponder>.Success(
                PlaybackPlanResponder.Of(
                    offer.Plan,
                    offer.Handover,
                    offer.ExternalPlayerSources,
                    MediaTypeOf(offer.Plan, offer.Handover),
                    leftOffAt,
                    sounds,
                    PlaybackChapterResponder.Of(played.Chapters),
                    captions,
                    offer.ArtefactCodec,
                    played.Clock)),
            context.RequestAborted);
    }

    internal static async Task<TimeSpan?> WhereTheWatchingGotToAsync(
        HttpContext context,
        RecordingId recording,
        IPlaybackPositionRepository positions)
    {
        if (SessionClaims.SubjectOf(context.User) is not { } viewer)
        {
            return null;
        }

        PlaybackPosition? kept = await positions.FindAsync(recording, viewer, context.RequestAborted);

        return kept?.Position;
    }

    private static async Task<PlayedChapters> MarkedAsync(
        RecordingId recording,
        PlaybackOffer offer,
        PlaybackChapterService chapters,
        CancellationToken cancellationToken)
        => (await chapters.ChaptersAsync(recording, offer, cancellationToken)).Data!;

    private static async Task<SoundsOffered> OfferedAsync(
        PlaybackPlan plan,
        PlaybackFile handover,
        ServiceId service,
        AnnouncedSound announced,
        IOnTheFlyPlayer player,
        CancellationToken cancellationToken)
    {
        if (!announced.SaidNothing)
        {
            return new SoundsOffered(SoundArrangement.Of(announced).Tracks, null);
        }

        if (!plan.Transcodes)
        {
            return new SoundsOffered([], null);
        }

        CarriedSounds carried = await player.SoundsAsync(handover, service, cancellationToken);

        return carried.Known
            ? new SoundsOffered(SoundArrangement.Of(carried).Tracks, null)
            : new SoundsOffered(TheMainSoundAlone, carried);
    }

    private static Task RefuseUnreadAsync(HttpContext context, RecordingId recording, CarriedSounds unread)
    {
        context.RequestServices.GetRequiredService<PlaybackRecord>().SoundsUnread(recording, unread);

        return RefuseAsync(
            context,
            StatusCodes.Status503ServiceUnavailable,
            $"{TheSoundsCouldNotBeRead}: {unread.Note}");
    }

    private static async Task StraightAsync(HttpContext context, PlaybackFile file, PlaybackService playback)
    {
        context.Response.Headers.AcceptRanges = ByteRange.Unit;
        PlaybackHeaders.SayItStartsAtTheBeginning(context.Response);

        ByteRange asked = ByteRange.Read(context.Request.Headers.Range, file.Bytes);

        if (asked.Answer is RangeAnswer.OutOfReach)
        {
            RangedFile.Refuse(context, file.Bytes);

            return;
        }

        ServiceResult<Stream, PlaybackFailure> opened = playback.Open(file);

        if (!opened.IsSuccess)
        {
            await RefuseAsync(context, PlaybackStatus.Of(opened.ErrorType), opened.ErrorMessage!);

            return;
        }

        await using Stream reading = opened.Data!;

        RangedFile.Describe(context, PlaybackMediaType.Of(file.Name), asked, file.Bytes);
        reading.Seek(asked.From, SeekOrigin.Begin);

        RangedFile.HandedOver handed =
            await RangedFile.HandOverAsync(reading, context.Response.Body, asked.Count, context.RequestAborted);

        if (handed.CutShort)
        {
            context.Abort();
        }

        if (handed.Unread is { } unread)
        {
            context.RequestServices.GetRequiredService<PlaybackRecord>().ReadingFailedPartWay(file, unread);
        }
    }

    private static async Task TranscodedAsync(
        HttpContext context,
        Played played,
        TimeSpan from,
        PictureAsked picture,
        SoundPlacement sound,
        IOnTheFlyPlayer player)
    {
        context.Response.Headers.AcceptRanges = NoSeeking;

        PlaybackRecord record = context.RequestServices.GetRequiredService<PlaybackRecord>();
        OnTheFlyStart start = await player.StartAsync(
            played.Handover,
            played.Service,
            from,
            picture.Profile,
            picture.Format,
            sound,
            context.RequestAborted);

        if (start.Viewing is not { } viewing)
        {
            record.TurnedAway(played.Recording, start.Refusal!.Value, start.Note);
            PlaybackHeaders.SayWhyNot(context.Response, start.Refusal!.Value);

            await RefuseAsync(context, Of(start.Refusal!.Value), Said(start.Refusal!.Value));

            return;
        }

        PlaybackRecord.Playing playing;
        bool viewerLeft;

        await using (viewing)
        {
            playing = record.Began(played.Recording, viewing.Standing);

            PlaybackHeaders.Say(context.Response, viewing.Standing);

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = PlaybackMediaType.Mp4;

            viewerLeft = !await CopiedToTheEndAsync(context, viewing);
        }

        record.Ended(playing, viewing.Completion, viewerLeft);
    }

    private static async Task<bool> CopiedToTheEndAsync(HttpContext context, IOnTheFlyViewing viewing)
    {
        try
        {
            await viewing.Output.CopyToAsync(
                context.Response.Body,
                RangedFile.ChunkSize,
                context.RequestAborted);

            return true;
        }
        catch (Exception gone) when (gone is OperationCanceledException or IOException)
        {
            return false;
        }
    }

    private static bool AsksForThePlan(HttpRequest request)
        => request.Headers.Accept.Any(offered =>
            offered?.Contains(Json, StringComparison.OrdinalIgnoreCase) is true);

    private static string MediaTypeOf(PlaybackPlan plan, PlaybackFile handover)
        => plan.Transcodes ? PlaybackMediaType.Mp4 : PlaybackMediaType.Of(handover.Name);

    private static Task RefuseAsync(HttpContext context, int status, string said)
    {
        context.Response.StatusCode = status;

        return context.Response.WriteAsJsonAsync(
            BaseResponder<PlaybackPlanResponder>.Error(said),
            context.RequestAborted);
    }

    internal static int Of(OnTheFlyRefusal refusal) => refusal switch
    {
        OnTheFlyRefusal.NothingToPlay => StatusCodes.Status404NotFound,
        _ => StatusCodes.Status503ServiceUnavailable,
    };

    internal static string Said(OnTheFlyRefusal refusal) => refusal switch
    {
        OnTheFlyRefusal.NothingToPlay => "The recording holds no bytes to play.",
        OnTheFlyRefusal.TooManyAlready =>
            "As many recordings are being transcoded at once as this machine is asked to. Try again shortly.",
        OnTheFlyRefusal.TranscoderWouldNotStart => "The transcoder this recording needs would not start.",
        OnTheFlyRefusal.NothingCameOut => "The transcoder ended without producing a picture of this recording.",
        _ => "The transcoder produced nothing in the time it is given to start.",
    };

    private readonly record struct Played(RecordingId Recording, PlaybackFile Handover, ServiceId Service);

    internal readonly record struct AskedPosition(bool Understood, TimeSpan? Named)
    {
        public static readonly AskedPosition NotOneOfThese = new(false, null);

        public static readonly AskedPosition Unasked = new(true, null);

        public static AskedPosition At(TimeSpan position) => new(true, position);

        public static AskedPosition Read(string? position)
        {
            if (string.IsNullOrWhiteSpace(position))
            {
                return Unasked;
            }

            if (!double.TryParse(position, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds))
            {
                return NotOneOfThese;
            }

            return double.IsFinite(seconds) && seconds >= 0 && seconds <= TimeSpan.MaxValue.TotalSeconds
                ? At(TimeSpan.FromSeconds(seconds))
                : NotOneOfThese;
        }
    }

    internal readonly record struct SoundChoice(SoundPlacement? Placement, CarriedSounds? Unreadable)
    {
        public static readonly SoundChoice NotCarried = new(null, null);

        public static SoundChoice At(SoundPlacement placement) => new(placement, null);

        public static SoundChoice Unread(CarriedSounds read) => new(null, read);
    }

    private readonly record struct PictureAsked(LiveProfile? Profile, VideoCodec Format);

    private readonly record struct SoundsOffered(IReadOnlyList<SoundTrack> Tracks, CarriedSounds? Unread);
}
