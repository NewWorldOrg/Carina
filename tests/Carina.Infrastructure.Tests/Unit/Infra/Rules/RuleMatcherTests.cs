using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Reservations;
using Carina.Domain.Rules;
using Carina.Infrastructure.Logs;
using Carina.Infrastructure.Rules;
using Carina.Infrastructure.Tests.Fixtures;
using Carina.Infrastructure.Tests.Fixtures.Reservations;
using Carina.TestSupport;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using EventId = Carina.Domain.Programmes.EventId;

namespace Carina.Infrastructure.Tests.Unit.Infra.Rules;

[Trait("Category", "Unit")]
public sealed class RuleMatcherTests
{
    private static readonly DateTime At = new(2026, 8, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private const int Network = 4;

    private const int Listed = 1049;

    private const int Beside = 1040;

    private const int Unlisted = 1032;

    [Fact]
    public async Task ARuleTakesTheProgrammesItsQueryAsksFor()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(
                Programme(Listed, 1, "hill walking"),
                Programme(Listed, 2, "the hill at dawn"),
                Programme(Listed, 3, "river fishing")),
            Cancel);

        Assert.Equal(["hill walking", "the hill at dawn"], Named(run));
        Assert.Empty(run.TurnedOff);
    }

    [Fact]
    public async Task ARuleThatIsOffTakesNothingThoughTheSameQueryWouldTakeThree()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        IReadOnlyList<ProgrammeMatch> guide = Guide(
            Programme(Listed, 1, "hill walking"),
            Programme(Listed, 2, "the hill at dawn"),
            Programme(Listed, 3, "hillside"));

        RuleMatchRun taken = await matcher.AgainstAsync([Written("keyword=hill", 10, 1)], guide, Cancel);
        RuleMatchRun left = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1, enabled: false)],
            guide,
            Cancel);

        Assert.Equal(3, taken.Matches.Count);
        Assert.Empty(left.Matches);
        Assert.Empty(left.TurnedOff);
    }

    [Fact]
    public async Task GenresAreReadOneOrTheOtherRatherThanAllTogether()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("genre=6&genre=8", 10, 1)],
            Guide(
                Filed(Listed, 1, "the news", 8),
                Filed(Listed, 2, "the play", 6),
                Filed(Listed, 3, "the game", 3)),
            Cancel);

        Assert.Equal(["the news", "the play"], Named(run));
    }

    [Fact]
    public async Task TheHigherPriorityRuleTakesItThoughTheOtherWasWrittenFirstAndSortsBeforeItById()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule first = Written("keyword=hill", 40, 1, name: "written first", at: At.AddDays(-9));
        Rule louder = Written("keyword=hill", 50, 15, name: "louder", at: At.AddDays(-1));

        RuleMatchRun run = await matcher.AgainstAsync(
            [first, louder],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("louder", Assert.Single(run.Matches).Rule.Name);
    }

    [Fact]
    public async Task TheRuleThatLostWouldHaveTakenItOnItsOwn()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule first = Written("keyword=hill", 40, 1, name: "written first", at: At.AddDays(-9));

        RuleMatchRun run = await matcher.AgainstAsync(
            [first],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("written first", Assert.Single(run.Matches).Rule.Name);
    }

    [Fact]
    public async Task RulesOfEqualWeightGoToTheOneWrittenEarlier()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule earlier = Written("keyword=hill", 30, 15, name: "earlier", at: At.AddDays(-9));
        Rule later = Written("keyword=hill", 30, 1, name: "later", at: At.AddDays(-2));

        RuleMatchRun run = await matcher.AgainstAsync(
            [later, earlier],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("earlier", Assert.Single(run.Matches).Rule.Name);
    }

    [Fact]
    public async Task RulesWrittenAtTheSameMomentGoToTheSmallerIdentifier()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule smaller = Written("keyword=hill", 30, 1, name: "smaller", at: At.AddDays(-9));
        Rule larger = Written("keyword=hill", 30, 15, name: "larger", at: At.AddDays(-9));

        RuleMatchRun run = await matcher.AgainstAsync(
            [larger, smaller],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("smaller", Assert.Single(run.Matches).Rule.Name);
    }

    [Fact]
    public async Task AQueryThatCannotBeReadTurnsItsRuleOffAndSaysSo()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule broken = Written("keyword=h", 10, 1, name: "one letter");

        RuleMatchRun run = await matcher.AgainstAsync(
            [broken],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("one letter", Assert.Single(run.TurnedOff).Name);
        Assert.False(broken.Enabled);
        Assert.Empty(run.Matches);
    }

    [Fact]
    public async Task AValueOutOfItsRangeIsAQueryThatCannotBeRead()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule broken = Written("keyword=hill&genre=99", 10, 1, name: "out of range");

        RuleMatchRun run = await matcher.AgainstAsync(
            [broken],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("out of range", Assert.Single(run.TurnedOff).Name);
        Assert.False(broken.Enabled);
    }

    [Fact]
    public async Task AQueryThatNarrowsNothingIsAQueryThatCannotBeRead()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule broken = Written("sort=Name&page=2&perPage=10", 10, 1, name: "narrows nothing");

        RuleMatchRun run = await matcher.AgainstAsync(
            [broken],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Equal("narrows nothing", Assert.Single(run.TurnedOff).Name);
        Assert.False(broken.Enabled);
    }

    [Fact]
    public async Task OneRuleThatCannotBeReadDoesNotSilenceTheRest()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule broken = Written("keyword=h", 90, 1, name: "loudest and broken");
        Rule sound = Written("keyword=hill", 10, 15, name: "quiet and sound");

        RuleMatchRun run = await matcher.AgainstAsync(
            [broken, sound],
            Guide(Programme(Listed, 1, "hill walking"), Programme(Listed, 2, "hillside")),
            Cancel);

        Assert.Equal("loudest and broken", Assert.Single(run.TurnedOff).Name);
        Assert.Equal(["hill walking", "hillside"], Named(run));
        Assert.All(run.Matches, match => Assert.Equal("quiet and sound", match.Rule.Name));
    }

    [Fact]
    public async Task HowManyFitOnAPageDoesNotDecideHowManyAreTaken()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill&perPage=1&page=3&sort=Name&descending=true", 10, 1)],
            Guide(
                Programme(Listed, 1, "hill walking"),
                Programme(Listed, 2, "the hill at dawn"),
                Programme(Listed, 3, "hillside")),
            Cancel);

        Assert.Equal(3, run.Matches.Count);
    }

    [Fact]
    public async Task WhatABroadcastTypeCarriesIsWorkedOutAgainOnEveryRun()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Rule rule = Written("keyword=hill&type=IsdbT", 10, 1);
        IReadOnlyList<ProgrammeMatch> guide = Guide(
            Programme(Listed, 1, "hill walking"),
            Programme(Beside, 2, "hillside"));

        RuleMatchRun before = await matcher.AgainstAsync([rule], guide, Cancel);

        streams.Carried.Clear();
        streams.Carried.Add(Terrestrial(Listed, Beside));

        RuleMatchRun after = await matcher.AgainstAsync([rule], guide, Cancel);

        Assert.Equal(["hill walking"], Named(before));
        Assert.Equal(["hill walking", "hillside"], Named(after));
    }

    [Fact]
    public async Task WhatTheGuideDoesNotListIsNotTaken()
    {
        var streams = new HeldStreams([Terrestrial(Listed, Unlisted)]);
        var catalogue = new HeldServices();
        catalogue.Services.Add(Service(Listed, ServiceCategory.Television));
        catalogue.Services.Add(Service(Unlisted, ServiceCategory.OneSeg));
        var matcher = new RuleMatcher(
            new ProgrammeSearchScopeDomainService(streams, catalogue),
            new FixedClock(At),
            new TroublesAlreadyTold(),
            NullLogger<RuleMatcher>.Instance);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(Programme(Listed, 1, "hill walking"), Programme(Unlisted, 2, "hillside")),
            Cancel);

        Assert.Equal(["hill walking"], Named(run));
    }

    [Fact]
    public async Task TwoChannelsCarryingTheSameEventNumberAreTwoProgrammes()
    {
        var streams = new HeldStreams([Terrestrial(Listed, Beside)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(Programme(Listed, 7, "hill walking"), Programme(Beside, 7, "hillside")),
            Cancel);

        Assert.Equal(["hill walking", "hillside"], Named(run));
    }

    [Fact]
    public async Task AnEventNumberUsedAgainLaterIsAnotherProgramme()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(
                Broadcast(Listed, 7, "hill walking", [], false, At.AddHours(1)),
                Broadcast(Listed, 7, "hillside", [], false, At.AddDays(7))),
            Cancel);

        Assert.Equal(["hill walking", "hillside"], Named(run));
    }

    [Fact]
    public async Task AnEventThatOnlyShadowsAnotherIsNotTaken()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(Programme(Listed, 1, "hill walking"), Shadowing(Listed, 2, "hillside")),
            Cancel);

        Assert.Equal(["hill walking"], Named(run));
    }

    private static string[] Named(RuleMatchRun run)
        => [.. run.Matches.Select(match => match.Programme.Name).Order(StringComparer.Ordinal)];

    private static RuleMatcher Matcher(HeldStreams streams, WrittenLines? log = null)
        => new(
            new ProgrammeSearchScopeDomainService(streams, new HeldServices()),
            new FixedClock(At),
            new TroublesAlreadyTold(),
            log?.For<RuleMatcher>() ?? NullLogger<RuleMatcher>.Instance);

    [Fact(DisplayName = "a rule whose reading throws is written down once as an error with the exception and its id, and the rules after it are still read")]
    public async Task ARuleWhoseReadingThrowsIsWrittenDownWithTheExceptionAndTheOthersAreStillRead()
    {
        WrittenLines log = new();
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams, log);
        Rule falling = Written("keyword=hill", 50, 1, name: "falls over");
        Rule standing = Written("keyword=river", 10, 2, name: "stands");
        var guide = new GuideThatFallsOver(Guide(Programme(Listed, 1, "river fishing")), 1);

        RuleMatchRun run = await matcher.AgainstAsync([falling, standing], guide, Cancel);

        RuleFault fault = Assert.Single(run.Faulted);
        WrittenLine line = Assert.Single(log.Kept);

        Assert.Equal(["river fishing"], Named(run));
        Assert.Equal(falling.Id, fault.Rule.Id);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Same(fault.Cause, line.Thrown);
        Assert.IsType<InvalidOperationException>(line.Thrown);
        Assert.Equal(falling.Id.Value, line.Value("Rule"));
        Assert.Equal("falls over", line.Value("Name"));
    }

    [Fact(DisplayName = "a pass in which every rule reads writes no line")]
    public async Task APassInWhichEveryRuleReadsWritesNoLine()
    {
        WrittenLines log = new();
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams, log);

        await matcher.AgainstAsync(
            [Written("keyword=hill", 10, 1)],
            Guide(Programme(Listed, 1, "hill walking")),
            Cancel);

        Assert.Empty(log.Everything);
    }

    [Fact(DisplayName = "a rule whose reading throws the same way pass after pass is an error once and quiet after that, and is written down again when it reads")]
    public async Task ARuleWhoseReadingKeepsThrowingIsAnErrorOnceAndIsWrittenDownWhenItReadsAgain()
    {
        WrittenLines log = new();
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams, log);
        Rule falling = Written("keyword=hill", 50, 1, name: "falls over");
        var guide = new GuideThatFallsOver(Guide(Programme(Listed, 1, "hill walking")), 2);

        await matcher.AgainstAsync([falling], guide, Cancel);
        await matcher.AgainstAsync([falling], guide, Cancel);

        WrittenLine failed = Assert.Single(log.Kept);
        WrittenLine again = Assert.Single(log.At(LogLevel.Debug));

        Assert.Equal(LogLevel.Error, failed.Level);
        Assert.IsType<InvalidOperationException>(failed.Thrown);
        Assert.IsType<InvalidOperationException>(again.Thrown);
        Assert.Equal(falling.Id.Value, again.Value("Rule"));

        RuleMatchRun read = await matcher.AgainstAsync([falling], guide, Cancel);
        await matcher.AgainstAsync([falling], guide, Cancel);

        WrittenLine back = Assert.Single(log.At(LogLevel.Information));

        Assert.Equal(["hill walking"], Named(read));
        Assert.Equal(2, log.Kept.Count);
        Assert.Null(back.Thrown);
        Assert.Equal(falling.Id.Value, back.Value("Rule"));
        Assert.Equal("falls over", back.Value("Name"));
        Assert.Contains("is read against the guide again", back.Text, StringComparison.Ordinal);
    }

    private sealed class GuideThatFallsOver(IReadOnlyList<ProgrammeMatch> guide, int times) : IReadOnlyList<ProgrammeMatch>
    {
        private int read;

        public int Count => guide.Count;

        public ProgrammeMatch this[int index] => guide[index];

        public IEnumerator<ProgrammeMatch> GetEnumerator()
            => Interlocked.Increment(ref read) <= times
                ? throw new InvalidOperationException("the guide fell over under this rule")
                : guide.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public async Task ARuleThatNarrowsToOneDayLeavesTheOtherDaysWhereTheyAre()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill&day=tuesday", 10, 1)],
            Guide(
                Broadcast(Listed, 1, "hill walking", [], false, At.AddHours(1)),
                Broadcast(Listed, 2, "the hill at dawn", [], false, At.AddDays(1).AddHours(1))),
            Cancel);

        Assert.Equal(["hill walking"], Named(run));
    }

    [Fact]
    public async Task AProgrammeAfterMidnightIsTakenByTheDayItsEveningBeganOn()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);
        Programme[] guide = [Broadcast(Listed, 1, "hill at half past one", [], false, At.AddHours(4).AddMinutes(30))];

        RuleMatchRun evening = await matcher.AgainstAsync(
            [Written("keyword=hill&day=tuesday", 10, 1)],
            Guide(guide),
            Cancel);
        RuleMatchRun clock = await matcher.AgainstAsync(
            [Written("keyword=hill&day=wednesday", 10, 1)],
            Guide(guide),
            Cancel);

        Assert.Equal(["hill at half past one"], Named(evening));
        Assert.Empty(Named(clock));
    }

    [Fact]
    public async Task ARuleThatNamesASubGenreLeavesTheRestOfThatGenreWhereItIs()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("subgenre=8-2", 10, 1)],
            Guide(
                Broadcast(Listed, 1, "hill walking", [new ProgrammeGenre(8, 0)], false),
                Broadcast(Listed, 2, "the hill at dawn", [new ProgrammeGenre(8, 2)], false),
                Broadcast(Listed, 3, "river fishing", [new ProgrammeGenre(6, 2)], false)),
            Cancel);

        Assert.Equal(["the hill at dawn"], Named(run));
    }

    [Fact]
    public async Task ARuleThatNamesAGenreGoesOnTakingEverythingUnderIt()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("genre=8", 10, 1)],
            Guide(
                Broadcast(Listed, 1, "hill walking", [new ProgrammeGenre(8, 0)], false),
                Broadcast(Listed, 2, "the hill at dawn", [new ProgrammeGenre(8, 2)], false),
                Broadcast(Listed, 3, "river fishing", [new ProgrammeGenre(6, 2)], false)),
            Cancel);

        Assert.Equal(["hill walking", "the hill at dawn"], Named(run));
    }

    [Fact]
    public async Task ARuleWrittenBeforeThereWereDaysOrSubGenresGoesOnTakingWhatItAlwaysTook()
    {
        var streams = new HeldStreams([Terrestrial(Listed)]);
        RuleMatcher matcher = Matcher(streams);

        RuleMatchRun run = await matcher.AgainstAsync(
            [Written("keyword=hill&genre=8", 10, 1)],
            Guide(
                Broadcast(Listed, 1, "hill walking", [new ProgrammeGenre(8, 0)], false, At.AddHours(1)),
                Broadcast(Listed, 2, "the hill at dawn", [new ProgrammeGenre(8, 2)], false, At.AddDays(1)),
                Broadcast(Listed, 3, "hill fishing", [new ProgrammeGenre(6, 2)], false, At.AddDays(2))),
            Cancel);

        Assert.Equal(["hill walking", "the hill at dawn"], Named(run));
        Assert.Empty(run.TurnedOff);
    }

    private static IReadOnlyList<ProgrammeMatch> Guide(params Programme[] programmes)
        => ProgrammeSearchMatching.Layered(programmes, []);

    private static Rule Written(
        string query,
        int priority,
        int identifier,
        string name = "a rule",
        bool enabled = true,
        DateTime? at = null)
        => Rule.Draft(
            new RuleId(new Guid($"{identifier:x8}-0000-0000-0000-000000000000")),
            name,
            new RuleQuery(query),
            new Priority(priority),
            enabled,
            Margin.None,
            Margin.None,
            at ?? At.AddDays(-30));

    private static Programme Programme(int service, int carried, string name)
        => Broadcast(service, carried, name, [], false);

    private static Programme Filed(int service, int carried, string name, int genre)
        => Broadcast(service, carried, name, [new ProgrammeGenre(genre, 0)], false);

    private static Programme Shadowing(int service, int carried, string name)
        => Broadcast(service, carried, name, [], true);

    private static Programme Broadcast(
        int service,
        int carried,
        string name,
        IReadOnlyList<ProgrammeGenre> genres,
        bool shadow,
        DateTime? began = null)
        => Domain.Programmes.Programme.Discover(
            new ProgrammeBroadcast(
                new ProgrammeId(new NetworkId(Network), new ServiceId(service), new EventId(carried)),
                new TransportStreamId(32_736),
                began ?? At.AddHours(1),
                (began ?? At.AddHours(1)).AddHours(1),
                name,
                "a summary",
                shadow)
            {
                Genres = genres,
            },
            At);

    private static BroadcastService Service(int service, ServiceCategory category)
        => BroadcastService.Discover(
            new NetworkId(Network),
            new ServiceId(service),
            "a service",
            category,
            At);

    private static BroadcastStream Terrestrial(params int[] services)
        => new(
            new NetworkId(Network),
            new TransportStreamId(32_736),
            TuningParameters.Terrestrial(22),
            [.. services.Select(service => new ServiceId(service))]);
}
