using Carina.Domain.Encodings;
using Carina.Domain.Recordings;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeFallingBehindDomainServiceTests
{
    private const int Cores = 4;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    private readonly HeldEncodePace pace = new();

    private readonly HeldEncodeProfiles profiles = new();

    private readonly HeldEncodeDestinations destinations = new();

    private EncodeFallingBehindDomainService Service => new(pace, profiles, destinations, new HandTurnedClock(Noon));

    [Fact(DisplayName = "the finished jobs looked at are those of the last seven days made with the profile the settings stand on now")]
    public async Task TheFinishedJobsLookedAtAreThoseMadeWithTheProfileOfNow()
    {
        EncodeProfile before = Profile(Noon.UtcDateTime.AddDays(-3));
        EncodeProfile now = Profile(Noon.UtcDateTime.AddDays(-1));
        Place(before, Noon.UtcDateTime.AddDays(-3));
        Place(now, Noon.UtcDateTime.AddDays(-1));

        await Service.JudgeAsync(EncodeQualityStanding.NotMeasured, Cores, Cancel);

        Assert.Equal(now.Id, pace.AskedFor);
        Assert.Equal(Noon.UtcDateTime.AddDays(-7), pace.AskedSince);
    }

    [Fact(DisplayName = "with no profile written yet no finished job counts, so no backlog is judged")]
    public async Task WithNoProfileWrittenYetNoBacklogIsJudged()
    {
        pace.Waiting.Add(new EncodeWaitingLength(EncodeJobId.New(), TimeSpan.FromHours(100)));
        pace.Finished.AddRange(Enumerable.Range(0, 3).Select(_ => new EncodeFinishedPace(EncodeJobId.New(), TimeSpan.FromHours(1), TimeSpan.FromHours(1))));

        Assert.Null(await Service.JudgeAsync(EncodeQualityStanding.NotMeasured, Cores, Cancel));
        Assert.Null(pace.AskedFor);
    }

    [Fact(DisplayName = "a backlog at the pace of the profile of now is judged")]
    public async Task ABacklogAtThePaceOfTheProfileOfNowIsJudged()
    {
        Place(Profile(Noon.UtcDateTime.AddDays(-1)), Noon.UtcDateTime.AddDays(-1));
        pace.Waiting.Add(new EncodeWaitingLength(EncodeJobId.New(), TimeSpan.FromHours(30)));
        pace.Finished.AddRange(Enumerable.Range(0, 3).Select(_ => new EncodeFinishedPace(EncodeJobId.New(), TimeSpan.FromHours(1), TimeSpan.FromHours(1))));

        Assert.Equal(
            new EncodeFallingBehind(EncodeFallingBehindReason.Backlog, 30),
            await Service.JudgeAsync(EncodeQualityStanding.NotMeasured, Cores, Cancel));
    }

    [Fact(DisplayName = "settings measured slower than the recording on the cores a run takes now say so, and on other cores do not")]
    public async Task SettingsMeasuredSlowerOnTheCoresOfNowSaySo()
    {
        EncodeQualityMeasurement measured = EncodeQualityMeasurement.Measured(OnTheCard, Noon.UtcDateTime, SearchedEncodeQuality.Held(24, 90), Cores);
        EncodeQualityStanding standing = new(EncodeQualityState.Measured, measured, null);

        Assert.Equal(
            new EncodeFallingBehind(EncodeFallingBehindReason.SlowerThanRealTime, null),
            await Service.JudgeAsync(standing, Cores, Cancel));
        Assert.Null(await Service.JudgeAsync(standing, Cores * 2, Cancel));
    }

    private EncodeProfile Profile(DateTime at)
    {
        EncodeProfile profile = EncodeProfile.Define(
            EncodeProfileId.New(),
            new EncodeLabel("Viewing"),
            EncodeCodec.H265,
            EncodeResolution.AsSource,
            Deinterlace.EveryField,
            new ConstantRateFactor(20),
            new ConstantQuantiser(25),
            at);
        profiles.Profiles.Add(profile);

        return profile;
    }

    private void Place(EncodeProfile profile, DateTime at)
        => destinations.Destinations.Add(EncodeDestination.Define(
            EncodeDestinationId.New(),
            new EncodeLabel("encodes"),
            new OutputRoot("encodes"),
            profile.Id,
            at));
}
