using System.Text;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;
using Carina.TestSupport;

namespace Carina.Domain.Tests.Unit.Segments;

[Trait("Category", "Unit")]
public sealed class NextProgrammeDomainServiceTests
{
    private const int Service = 60_001;

    private static readonly DateTime Starts = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DateTime Ends = Starts.AddMinutes(30);

    private readonly HeldProgrammes guide = new();

    private readonly HeldArchive archive;

    public NextProgrammeDomainServiceTests() => archive = new HeldArchive(guide);

    private NextProgrammeDomainService Following => new(guide, archive, new HeldGuideNames(guide, archive));

    [Theory(DisplayName = "BR-CD-032: the next programme starts on the same service within five minutes of the guide's end")]
    [InlineData(-301, false)]
    [InlineData(-300, true)]
    [InlineData(0, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public async Task TheNextProgrammeStartsNearTheEnd(int seconds, bool known)
    {
        guide.Programmes.Add(Announced("海辺食堂", Ends.AddSeconds(seconds)));

        Assert.Equal(known ? "海辺食堂" : null, await NameAsync());
    }

    [Fact(DisplayName = "BR-CD-032: of several programmes the one starting nearest to the guide's end is the next")]
    public async Task TheNearestIsTheNext()
    {
        guide.Programmes.AddRange([Announced("ミニ天気", Ends.AddMinutes(-3)), Announced("海辺食堂", Ends.AddMinutes(1)), Announced("深夜の旅", Ends.AddMinutes(4))]);

        Assert.Equal("海辺食堂", await NameAsync());
    }

    [Fact(DisplayName = "BR-CD-032: a next programme the guide has already put away is read from where it was kept")]
    public async Task ANextProgrammePutAwayIsStillKnown()
    {
        archive.Programmes.Add(Kept("海辺食堂", Ends));

        Assert.Equal("海辺食堂", await NameAsync());
    }

    [Fact(DisplayName = "BR-CD-032: another service's programme, the programme itself and one without a name are no next programme")]
    public async Task OthersAreNoNextProgramme()
    {
        guide.Programmes.AddRange([Announced("別の局の番組", Ends, Service + 1), Announced("架空の番組", Starts)]);

        Assert.Null(await NameAsync());
        Assert.Null(await NameAsync(ends: Starts.AddMinutes(4)));

        guide.Programmes.Add(Announced(" ", Ends));

        Assert.Null(await NameAsync());
    }

    [Fact(DisplayName = "BR-CD-032: where the guide tells no end no next programme is known")]
    public async Task WithoutAnEndNoneIsKnown()
    {
        guide.Programmes.Add(Announced("海辺食堂", Ends));

        Assert.Null(await Following.NameAsync(Copy(null), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Following.NameAsync(null!, CancellationToken.None));
    }

    [Theory(DisplayName = "BR-CD-034: the letters common in the names starting within three days of the guide's end, on any service, tell no next programme")]
    [InlineData(-259_201, false)]
    [InlineData(-259_200, true)]
    [InlineData(259_200, true)]
    [InlineData(259_201, false)]
    public async Task TheNamesOfThreeDaysTellWhatIsCommon(int seconds, bool common)
    {
        guide.Programmes.AddRange([Announced("海辺食堂", Ends), Announced("山の食堂", Ends.AddDays(1), Service + 1)]);
        archive.Programmes.Add(Kept("川の食堂", Ends.AddSeconds(seconds)));

        Assert.Equal(common, (await Following.CommonPairsAsync(Copy(Ends), CancellationToken.None)).Has((new Rune('食'), new Rune('堂'))));
    }

    [Fact(DisplayName = "BR-CD-034: where the guide tells no end no letters are common")]
    public async Task WithoutAnEndNothingIsCommon()
    {
        Assert.Same(CommonLetterPairs.None, await Following.CommonPairsAsync(Copy(null), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Following.CommonPairsAsync(null!, CancellationToken.None));
    }

    private Task<string?> NameAsync(DateTime? ends = null) => Following.NameAsync(Copy(ends ?? Ends), CancellationToken.None);

    private static ProgrammeCopy Copy(DateTime? ends)
        => new(new NetworkId(40_001), new ServiceId(Service), Starts, ends, Starts, "架空の番組", [], [], null, AudioMode.Stereo, null);

    private static Programme Announced(string name, DateTime starts, int service = Service)
        => Programme.Rehydrate(Id(service, starts), new TransportStreamId(50_001), starts, starts.AddMinutes(30), name, string.Empty, isShadow: false, Starts);

    private static ArchivedProgramme Kept(string name, DateTime starts)
        => ArchivedProgramme.Rehydrate(new NetworkId(40_001), new ServiceId(Service), Id(Service, starts).EventId, starts, starts.AddMinutes(30), name, string.Empty, false, [], [], starts.AddDays(1));

    private static ProgrammeId Id(int service, DateTime starts)
        => new(new NetworkId(40_001), new ServiceId(service), new EventId((int)(Math.Abs((starts - Starts).TotalSeconds) % 60_000) + 1));
}
