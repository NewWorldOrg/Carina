using System.Globalization;

using Carina.Domain.Encodings;
using Carina.Infrastructure.Encodings;

namespace Carina.Infrastructure.Tests.Fixtures.Encodings;

internal sealed class ScriptedQualityProgramme : IQualityProgramme
{
    public const double BaselineLuma = 44;

    public const double Misaligned = 30;

    public const int BaselineBytes = 1000;

    public int CoarsestThatHolds { get; set; } = 24;

    public double SecondSampleStandsLowerBy { get; set; }

    public int RightLead { get; set; } = 1;

    public string Named { get; set; } = "6.1";

    public TimeSpan EncodeTakes { get; set; } = TimeSpan.FromSeconds(12);

    public Func<IReadOnlyList<string>, QualityProgrammeSaid?>? Instead { get; set; }

    public Action<IReadOnlyList<string>>? WhenRunning { get; set; }

    public List<IReadOnlyList<string>> Ran { get; } = [];

    public IEnumerable<IReadOnlyList<string>> Cuts => Ran.Where(IsACut);

    public IEnumerable<IReadOnlyList<string>> Encodes => Ran.Where(arguments => !IsACut(arguments) && !IsAComparison(arguments));

    public IEnumerable<IReadOnlyList<string>> Comparisons => Ran.Where(IsAComparison);

    public static int BytesAt(int quantiser) => 2000 - (quantiser * 50);

    public static string After(IReadOnlyList<string> arguments, string flag)
        => arguments[arguments.ToList().IndexOf(flag) + 1];

    public Task<string> VersionAsync(CancellationToken cancellationToken) => Task.FromResult(Named);

    public Task<QualityProgrammeSaid> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Ran.Add(arguments);
        WhenRunning?.Invoke(arguments);
        cancellationToken.ThrowIfCancellationRequested();

        if (Instead?.Invoke(arguments) is { } said)
        {
            return Task.FromResult(said);
        }

        if (IsAComparison(arguments))
        {
            return Task.FromResult(Compared(arguments));
        }

        File.WriteAllText(arguments[^1], Written(arguments));

        return Task.FromResult(new QualityProgrammeSaid(0, string.Empty, IsACut(arguments) ? TimeSpan.FromSeconds(1) : EncodeTakes));
    }

    private static bool IsACut(IReadOnlyList<string> arguments) => arguments.Contains("copy");

    private static bool IsAComparison(IReadOnlyList<string> arguments) => arguments.Contains("-lavfi");

    private static string Written(IReadOnlyList<string> arguments)
    {
        if (IsACut(arguments))
        {
            return "a sample";
        }

        if (!arguments.Contains("-qp"))
        {
            return "baseline".PadRight(BaselineBytes, '.');
        }

        int quantiser = int.Parse(After(arguments, "-qp"), CultureInfo.InvariantCulture);

        return string.Create(CultureInfo.InvariantCulture, $"qp={quantiser};").PadRight(BytesAt(quantiser), '.');
    }

    private QualityProgrammeSaid Compared(IReadOnlyList<string> arguments)
    {
        string made = File.ReadAllText(After(arguments, "-i"));
        string sample = arguments[arguments.ToList().LastIndexOf("-i") + 1];
        bool aligned = After(arguments, "-lavfi").Contains(
            string.Create(CultureInfo.InvariantCulture, $"trim=start_frame={RightLead},"),
            StringComparison.Ordinal);
        double luma = aligned ? Luma(made, sample) : Misaligned;

        return new QualityProgrammeSaid(
            0,
            string.Create(
                CultureInfo.InvariantCulture,
                $"Input #0, mov\n[Parsed_psnr_5 @ 0x55d0c0] PSNR y:{luma:0.00} u:47.10 v:47.90 average:{luma + 1:0.00} min:39.00 max:51.00\n"),
            TimeSpan.FromSeconds(3));
    }

    private double Luma(string made, string sample)
    {
        if (!made.StartsWith("qp=", StringComparison.Ordinal))
        {
            return BaselineLuma;
        }

        int quantiser = int.Parse(made[3..made.IndexOf(';', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
        double lower = sample.EndsWith(EncodeFileName.Measuring(EncodeMeasuringPart.Sample, 2).Value, StringComparison.Ordinal) ? SecondSampleStandsLowerBy : 0;

        return BaselineLuma + ((CoarsestThatHolds - quantiser) * 0.25) - 0.3 - lower;
    }
}

internal sealed class OneQualitySource(EncodeQualitySource? source) : IEncodeQualitySamples
{
    public EncodeQualitySource? Source { get; set; } = source;

    public int Asked { get; private set; }

    public Task<EncodeQualitySource?> NewestAsync(CancellationToken cancellationToken)
    {
        Asked++;

        return Task.FromResult(Source);
    }
}
