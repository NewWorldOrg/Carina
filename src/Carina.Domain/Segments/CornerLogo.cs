namespace Carina.Domain.Segments;

public readonly record struct AdvertStretch(TimeSpan Starts, TimeSpan Ends);

public sealed class CornerLogo
{
    public const double LeastInTheProgramme = 0.6;

    public const double LeastOverAdverts = 0.3;

    public const double LeastLeftOfTheProgramme = 0.5;

    public const double InAdvertsUnseen = 0.1;

    public const int FewestAdvertSeconds = 20;

    public const int FewestBlocks = 8;

    public const double MostBelowTheSteadiest = 0.15;

    public const int BlocksAround = 2;

    public const double LeastLikeness = 0.3;

    public const double MostInTheProgrammeAround = 0.45;

    public const double RarestInTheProgramme = 0.02;

    public const double RarestInAdverts = 0.1;

    public const double MostOften = 0.98;

    public static readonly TimeSpan AwayFromTheEdges = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan MostTakenForTheProgramme = (SegmentGrid.Step * AdvertsByLength.LongestSteps) + AdvertsByLength.Tolerance;

    private static readonly TimeSpan ASecond = TimeSpan.FromSeconds(1);

    private readonly Weight[] weights;

    private readonly int[] around;

    private readonly double aroundUsually;

    private CornerLogo(int[] blocks, double[] inTheProgramme, double[] inAdverts)
    {
        int[] near = [.. CornerOutline.BlocksOffTheScreensEdge.Where(block => blocks.Any(drawn => CornerOutline.AreWithin(block, drawn, BlocksAround)))];

        weights = [.. near.Select(block => Weight.Of(block, inTheProgramme[block], inAdverts[block]))];
        around = [.. near.Except(blocks).Where(block => inTheProgramme[block] < MostInTheProgrammeAround)];
        aroundUsually = around.Select(block => inTheProgramme[block]).DefaultIfEmpty(0).Average();
        Blocks = Array.AsReadOnly(blocks);
    }

    public IReadOnlyList<int> Blocks { get; }

    public bool TellsAdverts { get; private set; }

    public static CornerLogo? Learn(ReadOnlySpan<byte> outlines, IReadOnlyList<AdvertStretch> adverts, AdvertStretch programme) => Learn(outlines, adverts, adverts, [], programme);

    public static CornerLogo? Learn(
        ReadOnlySpan<byte> outlines,
        IReadOnlyList<AdvertStretch> adverts,
        IReadOnlyList<AdvertStretch> pieces,
        IReadOnlyList<AdvertStretch> maybe,
        AdvertStretch programme)
    {
        ArgumentNullException.ThrowIfNull(adverts);
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(maybe);

        bool[] besideAdverts = InTheProgramme(Seconds(outlines), programme, adverts);
        bool[] besideEither = InTheProgramme(Seconds(outlines), programme, [.. adverts, .. maybe]);
        bool[] inTheProgramme = Counted(besideEither) >= Counted(besideAdverts) * LeastLeftOfTheProgramme ? besideEither : besideAdverts;

        return LearnedFrom(outlines, inTheProgramme, adverts)
            ?? LearnedWithoutTheProgrammesOwn(outlines, inTheProgramme, adverts)
            ?? LearnedWithoutTheProgrammesOwn(outlines, inTheProgramme, pieces);
    }

    public LogoSeconds Read(ReadOnlySpan<byte> outlines)
    {
        LogoSecond[] seconds = new LogoSecond[Seconds(outlines)];

        for (int second = 0; second < seconds.Length; second++)
        {
            ReadOnlySpan<byte> outline = outlines.Slice(second * CornerOutline.Bytes, CornerOutline.Bytes);

            seconds[second] = new LogoSecond(Likeness(outline) >= LeastLikeness, Share(outline, Blocks), Share(outline, around) - aroundUsually);
        }

        return new LogoSeconds(seconds);
    }

    private static CornerLogo? LearnedWithoutTheProgrammesOwn(ReadOnlySpan<byte> outlines, bool[] inTheProgramme, IReadOnlyList<AdvertStretch> pieces)
    {
        LogoSeconds? steady = LearnedFrom(outlines, inTheProgramme, [])?.Read(outlines);
        AdvertStretch[] own = [.. pieces.Where(piece => steady?.StaysAsUsual(piece.Starts, piece.Ends) is true)];
        TimeSpan total = own.Aggregate(TimeSpan.Zero, (sum, piece) => sum + (piece.Ends - piece.Starts));

        return total > TimeSpan.Zero && total <= MostTakenForTheProgramme ? LearnedFrom(outlines, inTheProgramme, [.. pieces.Except(own)]) : null;
    }

    private static CornerLogo? LearnedFrom(ReadOnlySpan<byte> outlines, bool[] inTheProgramme, IReadOnlyList<AdvertStretch> adverts)
    {
        if (!inTheProgramme.Contains(true))
        {
            return null;
        }

        bool[] inAdverts = InAdverts(Seconds(outlines), adverts);
        bool compared = Counted(inAdverts) >= FewestAdvertSeconds;
        double[] shown = Shares(outlines, inTheProgramme);
        double[] advertised = compared ? Shares(outlines, inAdverts) : [.. shown.Select(_ => InAdvertsUnseen)];
        int[] blocks = [.. CornerOutline.BlocksOffTheScreensEdge.Where(block => shown[block] >= LeastInTheProgramme && shown[block] - advertised[block] >= LeastOverAdverts)];

        if (blocks.Length < FewestBlocks)
        {
            return null;
        }

        CornerLogo logo = new(Steadiest(blocks, shown), shown, advertised);
        logo.TellsAdverts = compared && logo.ReadShare(outlines, inTheProgramme) >= LeastInTheProgramme;

        return logo;
    }

    private double ReadShare(ReadOnlySpan<byte> outlines, bool[] counted)
        => Read(outlines).Shown.Zip(counted).Count(second => second is (true, true)) / (double)Counted(counted);

    private static bool[] InTheProgramme(int seconds, AdvertStretch programme, IReadOnlyList<AdvertStretch> besides)
        =>
        [
            .. EverySecond(seconds).Select(second => second >= programme.Starts && second + ASecond <= programme.Ends
                && besides.All(beside => second + ASecond <= beside.Starts - AwayFromTheEdges || second >= beside.Ends + AwayFromTheEdges)),
        ];

    private static bool[] InAdverts(int seconds, IReadOnlyList<AdvertStretch> adverts)
        => [.. EverySecond(seconds).Select(second => adverts.Any(advert => second >= advert.Starts + AwayFromTheEdges && second + ASecond <= advert.Ends - AwayFromTheEdges))];

    private static IEnumerable<TimeSpan> EverySecond(int seconds) => Enumerable.Range(0, seconds).Select(second => ASecond * second);

    private static int Counted(bool[] seconds) => seconds.Count(counted => counted);

    private static int[] Steadiest(int[] blocks, double[] shown)
    {
        double steady = blocks.Select(block => shown[block]).OrderDescending().ElementAt(FewestBlocks - 1);

        return [.. blocks.Where(block => shown[block] >= steady - MostBelowTheSteadiest)];
    }

    private static double Share(ReadOnlySpan<byte> outline, IReadOnlyList<int> blocks)
    {
        int on = 0;

        foreach (int block in blocks)
        {
            on += CornerOutline.IsOn(outline, block) ? 1 : 0;
        }

        return blocks.Count is 0 ? 0 : on / (double)blocks.Count;
    }

    private double Likeness(ReadOnlySpan<byte> outline)
    {
        double sum = 0;

        foreach (Weight weight in weights)
        {
            sum += CornerOutline.IsOn(outline, weight.Block) ? weight.On : weight.Off;
        }

        return sum / Blocks.Count;
    }

    private static int Seconds(ReadOnlySpan<byte> outlines)
        => outlines.Length % CornerOutline.Bytes is 0
            ? outlines.Length / CornerOutline.Bytes
            : throw new ArgumentException($"Corner outlines come {CornerOutline.Bytes} bytes a second.", nameof(outlines));

    private static double[] Shares(ReadOnlySpan<byte> outlines, bool[] counted)
    {
        int[] on = new int[CornerOutline.Bits];
        int[] seconds = [.. Enumerable.Range(0, counted.Length).Where(second => counted[second])];

        foreach (int second in seconds)
        {
            Count(outlines.Slice(second * CornerOutline.Bytes, CornerOutline.Bytes), on);
        }

        return [.. on.Select(count => count / (double)seconds.Length)];
    }

    private static void Count(ReadOnlySpan<byte> outline, int[] on)
    {
        for (int block = 0; block < on.Length; block++)
        {
            on[block] += CornerOutline.IsOn(outline, block) ? 1 : 0;
        }
    }

    private readonly record struct Weight(int Block, double On, double Off)
    {
        public static Weight Of(int block, double inTheProgramme, double inAdverts)
        {
            double programme = Math.Clamp(inTheProgramme, RarestInTheProgramme, MostOften);
            double adverts = Math.Clamp(inAdverts, RarestInAdverts, MostOften);

            return new Weight(block, Math.Log(programme / adverts), Math.Log((1 - programme) / (1 - adverts)));
        }
    }
}
