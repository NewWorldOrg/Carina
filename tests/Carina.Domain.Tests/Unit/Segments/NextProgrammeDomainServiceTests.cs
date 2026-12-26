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

        Assert.Null(await new NextProgrammeDomainService(guide, archive).NameAsync(Copy(null), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new NextProgrammeDomainService(guide, archive).NameAsync(null!, CancellationToken.None));
    }

    private Task<string?> NameAsync(DateTime? ends = null) => new NextProgrammeDomainService(guide, archive).NameAsync(Copy(ends ?? Ends), CancellationToken.None);

    private static ProgrammeCopy Copy(DateTime? ends)
        => new(new NetworkId(40_001), new ServiceId(Service), Starts, ends, Starts, "架空の番組", [], [], null, AudioMode.Stereo, null);

    private static Programme Announced(string name, DateTime starts, int service = Service)
        => Programme.Rehydrate(Id(service, starts), new TransportStreamId(50_001), starts, starts.AddMinutes(30), name, string.Empty, isShadow: false, Starts);

    private static ArchivedProgramme Kept(string name, DateTime starts)
        => ArchivedProgramme.Rehydrate(new NetworkId(40_001), new ServiceId(Service), Id(Service, starts).EventId, starts, starts.AddMinutes(30), name, string.Empty, false, [], [], starts.AddDays(1));

    private static ProgrammeId Id(int service, DateTime starts)
        => new(new NetworkId(40_001), new ServiceId(service), new EventId(1000 + (int)(starts - Starts).TotalSeconds));
}
