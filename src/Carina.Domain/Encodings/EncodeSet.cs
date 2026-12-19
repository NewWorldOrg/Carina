using Carina.Domain.Machines;
using Carina.Domain.Recordings;

namespace Carina.Domain.Encodings;

public sealed record EncodeSetChosen(
    EncodeCodec? Codec,
    EncodeEncoderChoice? Encoder,
    EncodeResolution? Resolution,
    Deinterlace? Deinterlace,
    OutputRoot? OutputRoot);

public sealed record EncodeSet(
    EncodeCodec Codec,
    EncodeEncoderChoice Encoder,
    EncodeResolution Resolution,
    Deinterlace Deinterlace,
    OutputRoot? OutputRoot)
{
    public EncodeSetChosen AsChosen => new(Codec, Encoder, Resolution, Deinterlace, OutputRoot);

    public bool IsWhatEncodesWith(EncodeProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return profile.Codec == Codec && profile.Resolution == Resolution && profile.Deinterlace == Deinterlace;
    }

    public bool GoesInto(IReadOnlyList<OutputRoot> held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return OutputRoot is { } root && held.Contains(root);
    }
}

public enum EncodeSetRefusal
{
    CodecUnknown = 1,

    EncoderUnknown = 2,

    ResolutionUnknown = 3,

    DeinterlaceUnknown = 4,

    EncoderNotOffered = 5,

    CodecNotOffered = 6,

    CodecNotOfferedByTheEncoder = 7,

    OutputRootNotOffered = 8,
}

public sealed record EncodeSetDraft(
    EncodeCodec? Codec,
    EncodeEncoderChoice? Encoder,
    EncodeResolution? Resolution,
    Deinterlace? Deinterlace,
    string? OutputRoot)
{
    public EncodeSet Over(EncodeSet standing)
    {
        ArgumentNullException.ThrowIfNull(standing);

        return new EncodeSet(
            Codec ?? standing.Codec,
            Encoder ?? standing.Encoder,
            Resolution ?? standing.Resolution,
            Deinterlace ?? standing.Deinterlace,
            OutputRoot is { } root ? new OutputRoot(root) : standing.OutputRoot);
    }
}

public sealed record EncodeSetGround(MachineCapabilities Can, CardKind Card, IReadOnlyList<OutputRoot> Held)
{
    public EncodeEncoder Prefer { get; init; } = EncodeEncoder.Software;

    public string FfmpegVersion { get; init; } = EncodeQualityCase.VersionUnread;

    public int Revision { get; init; } = EncodeQualityCase.FirstRevision;
}

public sealed record EncodeEncoderOffer(EncodeEncoderChoice Encoder, IReadOnlyList<EncodeCodec> Codecs);

public sealed record EncodeSetOffer(
    IReadOnlyList<EncodeCodec> Codecs,
    IReadOnlyList<EncodeEncoderOffer> Encoders,
    IReadOnlyList<OutputRoot> OutputRoots)
{
    public static EncodeSetOffer On(EncodeSetGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);

        EncodeCodec[] onTheProcessor = [.. Made(ground.Can, Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH265OnTheProcessor)];
        EncodeCodec[] onTheCard = [.. Made(ground.Can, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard)];
        EncodeCodec[] anywhere = [.. onTheProcessor.Union(onTheCard).Order()];

        List<EncodeEncoderOffer> encoders = [new EncodeEncoderOffer(EncodeEncoderChoice.Auto, anywhere)];

        if (onTheProcessor.Length > 0)
        {
            encoders.Add(new EncodeEncoderOffer(EncodeEncoderChoice.Software, onTheProcessor));
        }

        if (onTheCard.Length > 0)
        {
            encoders.Add(new EncodeEncoderOffer(EncodeEncoders.Chosen(EncodeEncoders.On(ground.Card)), onTheCard));
        }

        return new EncodeSetOffer(anywhere, encoders, ground.Held);
    }

    public IReadOnlyList<EncodeSetRefusal> WhatRefuses(EncodeSetDraft draft, EncodeSet standing)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(standing);

        List<EncodeSetRefusal> refusals = [];

        if (draft.Codec is { } codec && !Enum.IsDefined(codec))
        {
            refusals.Add(EncodeSetRefusal.CodecUnknown);
        }

        if (draft.Encoder is { } encoder && !Enum.IsDefined(encoder))
        {
            refusals.Add(EncodeSetRefusal.EncoderUnknown);
        }

        if (draft.Resolution is { } resolution && !Enum.IsDefined(resolution))
        {
            refusals.Add(EncodeSetRefusal.ResolutionUnknown);
        }

        if (draft.Deinterlace is { } deinterlace && !Enum.IsDefined(deinterlace))
        {
            refusals.Add(EncodeSetRefusal.DeinterlaceUnknown);
        }

        if (refusals.Count is 0 && WhatRefusesTheEncoding(draft, standing) is { } unmade)
        {
            refusals.Add(unmade);
        }

        if (draft.OutputRoot is { } root && !OutputRoots.Any(held => string.Equals(held.Value, root, StringComparison.Ordinal)))
        {
            refusals.Add(EncodeSetRefusal.OutputRootNotOffered);
        }

        return refusals;
    }

    public bool Makes(EncodeEncoderChoice encoder, EncodeCodec codec)
        => Encoders.Any(offered => offered.Encoder == encoder && offered.Codecs.Contains(codec));

    public bool Has(EncodeEncoderChoice encoder) => Encoders.Any(offered => offered.Encoder == encoder);

    private EncodeSetRefusal? WhatRefusesTheEncoding(EncodeSetDraft draft, EncodeSet standing)
    {
        if (draft.Codec is null && draft.Encoder is null)
        {
            return null;
        }

        EncodeCodec codec = draft.Codec ?? standing.Codec;
        EncodeEncoderChoice encoder = draft.Encoder ?? standing.Encoder;

        if (!Has(encoder))
        {
            return EncodeSetRefusal.EncoderNotOffered;
        }

        if (!Codecs.Contains(codec))
        {
            return EncodeSetRefusal.CodecNotOffered;
        }

        return Makes(encoder, codec) ? null : EncodeSetRefusal.CodecNotOfferedByTheEncoder;
    }

    private static IEnumerable<EncodeCodec> Made(MachineCapabilities can, Faculty h264, Faculty h265)
    {
        if (can.Has(h264))
        {
            yield return EncodeCodec.H264;
        }

        if (can.Has(h265))
        {
            yield return EncodeCodec.H265;
        }
    }
}

public sealed record EncodeSetPointer(EncodeDestination? Destination, EncodeProfile? Profile);

public sealed record EncodeSetRows(EncodeProfile Profile, EncodeDestination Destination);

public sealed record EncodeSetAgreement(
    EncodeSetRows Rows,
    EncodeProfile? NewProfile,
    EncodeDestination? NewDestination,
    IReadOnlyList<EncodeProfile> ProfilesRetired,
    IReadOnlyList<EncodeDestination> DestinationsRetired)
{
    public bool Writes
        => NewProfile is not null || NewDestination is not null || ProfilesRetired.Count > 0 || DestinationsRetired.Count > 0;
}

public sealed record EncodeSetStanding(EncodeSet Set, EncodeRate Rate, EncodeSetOffer Offer)
{
    public EncodeUnaskedStanding WhereArtefactsGo
        => Set.GoesInto(Offer.OutputRoots) ? EncodeUnaskedStanding.Settled : EncodeUnaskedStanding.NothingIsDefined;
}

public static class EncodeSets
{
    public static EncodeSetPointer Pointed(
        IReadOnlyList<EncodeDestination> destinations,
        IReadOnlyList<EncodeProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(destinations);
        ArgumentNullException.ThrowIfNull(profiles);

        EncodeDestination? newest = destinations
            .Where(destination => !destination.IsRetired)
            .OrderByDescending(destination => destination.DefinedAt)
            .ThenByDescending(destination => destination.Id.Value)
            .FirstOrDefault();

        return new EncodeSetPointer(
            newest,
            newest is null ? null : profiles.FirstOrDefault(profile => profile.Id.Equals(newest.DefaultProfileId)));
    }

    public static EncodeSet Resolved(EncodeSetChosen? chosen, EncodeSetPointer pointed, EncodeSetGround ground)
    {
        ArgumentNullException.ThrowIfNull(pointed);
        ArgumentNullException.ThrowIfNull(ground);

        EncodeProfileDefaults defaults = EncodeProfileDefaults.For(ground.Can);

        return new EncodeSet(
            chosen?.Codec ?? pointed.Profile?.Codec ?? defaults.Codec,
            chosen?.Encoder ?? EncodeEncoderChoice.Auto,
            chosen?.Resolution ?? pointed.Profile?.Resolution ?? defaults.Resolution,
            chosen?.Deinterlace ?? pointed.Profile?.Deinterlace ?? defaults.Deinterlace,
            chosen?.OutputRoot ?? pointed.Destination?.OutputRoot ?? ground.Held.FirstOrDefault());
    }

    public static EncodeRate Rate(EncodeSetPointer pointed)
    {
        ArgumentNullException.ThrowIfNull(pointed);

        return pointed.Profile is { } profile ? EncodeRate.Of(profile) : EncodeRate.Unmeasured();
    }

    public static EncodeEncoder? Encoder(EncodeSet set, EncodeSetGround ground)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(ground);

        return EncodePlans.For(set.Codec, EncodeEncoders.Asked(set.Encoder, ground.Prefer, ground.Card), ground.Card, ground.Can).Encoder;
    }

    public static EncodeQualityCase? Measured(EncodeSet set, EncodeSetGround ground)
        => Encoder(set, ground) is { } encoder
            ? new EncodeQualityCase(ground.FfmpegVersion, encoder, set.Codec, set.Resolution, set.Deinterlace) { Revision = ground.Revision }
            : null;

    public static EncodeSetAgreement? Agreed(
        EncodeSet set,
        IReadOnlyList<OutputRoot> held,
        IReadOnlyList<EncodeDestination> destinations,
        IReadOnlyList<EncodeProfile> profiles,
        DateTime at,
        int? measured = null)
    {
        ArgumentNullException.ThrowIfNull(set);

        if (!set.GoesInto(held) || set.OutputRoot is not { } root)
        {
            return null;
        }

        EncodeSetPointer pointed = Pointed(destinations, profiles);
        EncodeRate rate = measured is { } quantiser ? Rate(pointed).With(new ConstantQuantiser(quantiser)) : Rate(pointed);
        EncodeProfile? standing = pointed.Profile is { IsRetired: false } offered && Encodes(offered, set, rate) ? offered : null;
        EncodeProfile profile = standing ?? Written(set, rate, at);
        EncodeDestination? placed = pointed.Destination is { } named && Places(named, root, profile) ? named : null;
        EncodeDestination destination = placed
            ?? EncodeDestination.Define(EncodeDestinationId.New(), new EncodeLabel(root.Value), root, profile.Id, at);

        EncodeProfile[] profilesRetired = [.. profiles.Where(each => !each.IsRetired && !ReferenceEquals(each, profile))];
        EncodeDestination[] destinationsRetired =
            [.. destinations.Where(each => !each.IsRetired && !ReferenceEquals(each, destination))];

        foreach (EncodeDestination retired in destinationsRetired)
        {
            retired.Retire(at);
        }

        foreach (EncodeProfile retired in profilesRetired)
        {
            retired.Retire(at);
        }

        return new EncodeSetAgreement(
            new EncodeSetRows(profile, destination),
            standing is null ? profile : null,
            placed is null ? destination : null,
            profilesRetired,
            destinationsRetired);
    }

    private static bool Encodes(EncodeProfile offered, EncodeSet set, EncodeRate rate)
        => set.IsWhatEncodesWith(offered) && offered.VaapiRateControl.Equals(rate.Quantiser);

    private static bool Places(EncodeDestination destination, OutputRoot root, EncodeProfile profile)
        => destination.OutputRoot.Equals(root) && destination.DefaultProfileId.Equals(profile.Id);

    private static EncodeProfile Written(EncodeSet set, EncodeRate rate, DateTime at)
        => EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel($"{set.Codec} {set.Resolution} {set.Deinterlace}"),
            set.Codec,
            set.Resolution,
            set.Deinterlace,
            rate.RateFactor,
            rate.Quantiser,
            at);
}
