using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Encodings;

public sealed class EncodeQualityRunException(EncodeQualityReason reason, string why) : InvalidOperationException(why)
{
    public EncodeQualityReason Reason { get; } = reason;
}

public sealed class EncodeQualityMeasurer(
    IEncodeQualitySamples samples,
    IQualityProgramme programme,
    EncodeQualityRoom room,
    IEncodeAutoRunReader autoRun,
    MachineSettings machine,
    TimeProvider clock,
    ILogger<EncodeQualityMeasurer> logger)
{
    public const int LongestComplaint = 250;

    public async Task<EncodeQualityMeasurement?> MeasureAsync(
        EncodeQualityCase measured,
        OutputRoot root,
        Func<CancellationToken, Task<bool>> givesWay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(measured);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(givesWay);

        if (room.Of(root) is not { } worked)
        {
            logger.LogWarning(
                "The quality of {Codec} on the {Encoder} was not measured, because nothing tells this process where work under output root {Root} goes.",
                measured.Codec,
                measured.Encoder,
                root.Value);

            return EncodeQualityMeasurement.Failed(measured, Now(), EncodeQualityReason.NoWorkPlace);
        }

        room.Sweep();

        if (await samples.NewestAsync(cancellationToken) is not { } source)
        {
            return EncodeQualityMeasurement.NoSample(measured, Now());
        }

        using EncodeQualitySource reading = source;

        int cores = (await autoRun.ReadAsync(cancellationToken)).CoresARunTakes(machine);
        var bench = new Bench(measured, worked, cores, givesWay);

        logger.LogInformation(
            "The quality of {Codec} on the {Encoder} at {Resolution}, {Deinterlace} is being measured against the baseline, on {Cores} core(s).",
            measured.Codec,
            measured.Encoder,
            measured.Resolution,
            measured.Deinterlace,
            cores);

        try
        {
            return await SearchAsync(bench, source, cancellationToken);
        }
        catch (EncodeQualityRunException failure)
        {
            logger.LogWarning(
                "Measuring the quality of {Codec} on the {Encoder} stopped ({Reason}): {Detail}",
                measured.Codec,
                measured.Encoder,
                failure.Reason,
                failure.Message);

            return EncodeQualityMeasurement.Failed(measured, Now(), failure.Reason);
        }
        finally
        {
            room.Sweep();
        }
    }

    private async Task<EncodeQualityMeasurement?> SearchAsync(Bench bench, EncodeQualitySource source, CancellationToken cancellationToken)
    {
        List<Baseline> baselines = [];

        for (int sample = 1; sample <= FfmpegQualityInvocation.SampleStarts.Count; sample++)
        {
            baselines.Add(await BaselineAsync(bench, source, sample, cancellationToken));

            if (await bench.GivesWay(cancellationToken))
            {
                return null;
            }
        }

        EncodeQualitySearch search = EncodeQualitySearch.Begin();

        while (search.Next is { } quantiser)
        {
            EncodeQualityTrial trial = await TrialAsync(bench, baselines, quantiser, cancellationToken);

            if (await bench.GivesWay(cancellationToken))
            {
                return null;
            }

            search = search.After(trial);
        }

        return EncodeQualityMeasurement.Measured(bench.Measured, Now(), search, bench.Cores);
    }

    private async Task<Baseline> BaselineAsync(Bench bench, EncodeQualitySource source, int sample, CancellationToken cancellationToken)
    {
        string cut = EncodeQualityRoom.Place(bench.Room, EncodeMeasuringPart.Sample, sample);

        await RanAsync(
            FfmpegQualityInvocation.Cut(source.Path, source.Service, FfmpegQualityInvocation.SampleStarts[sample - 1], cut),
            $"cutting sample {sample}",
            cancellationToken);

        if (room.Weigh(cut) is 0)
        {
            throw new EncodeQualityRunException(EncodeQualityReason.NothingMade, $"cutting sample {sample} made nothing");
        }

        EncodeProfile shape = bench.Measured.Baseline.Encoding(EncodeRate.Unmeasured(), Now());
        Made made = await MadeAsync(
            bench,
            cut,
            shape,
            EncodeEncoder.Software,
            EncodeQualityRoom.Place(bench.Room, EncodeMeasuringPart.Baseline, sample),
            $"encoding the baseline of sample {sample}",
            cancellationToken);

        return new Baseline(cut, made.Luma, made.Bytes);
    }

    private async Task<EncodeQualityTrial> TrialAsync(Bench bench, List<Baseline> baselines, int quantiser, CancellationToken cancellationToken)
    {
        EncodeProfile tried = bench.Measured.Encoding(EncodeRate.Unmeasured().With(new ConstantQuantiser(quantiser)), Now());
        List<Made> made = [];

        for (int sample = 1; sample <= baselines.Count; sample++)
        {
            made.Add(await MadeAsync(
                bench,
                baselines[sample - 1].Sample,
                tried,
                bench.Measured.Encoder,
                EncodeQualityRoom.Place(bench.Room, EncodeMeasuringPart.Trial, sample),
                $"encoding sample {sample} at {quantiser}",
                cancellationToken));
        }

        var trial = new EncodeQualityTrial(
            quantiser,
            [.. made.Select((each, index) => EncodeQualitySearch.Delta(each.Luma, baselines[index].Luma))],
            (double)made.Sum(each => each.Bytes) / baselines.Sum(each => each.Bytes),
            made.Average(each => each.Took.TotalSeconds) * (60 / FfmpegQualityInvocation.SampleLength.TotalSeconds));

        logger.LogDebug(
            "A trial at {Quantiser} stands {Deltas} from the baseline at {Ratio:0.00} of its size.",
            quantiser,
            string.Join(" / ", trial.Deltas.Select(delta => delta.ToString("0.00", CultureInfo.InvariantCulture))),
            trial.SizeRatio);

        return trial;
    }

    private async Task<Made> MadeAsync(
        Bench bench,
        string sample,
        EncodeProfile profile,
        EncodeEncoder encoder,
        string made,
        string doing,
        CancellationToken cancellationToken)
    {
        QualityProgrammeSaid encoded = await RanAsync(
            FfmpegQualityInvocation.Trial(sample, profile, encoder, machine, bench.Cores, made),
            doing,
            cancellationToken);
        long bytes = room.Weigh(made);

        if (bytes is 0)
        {
            throw new EncodeQualityRunException(EncodeQualityReason.NothingMade, $"{doing} made nothing");
        }

        double luma = await LumaAsync(bench, made, sample, profile, doing, cancellationToken);

        room.Discard(made);

        return new Made(luma, bytes, encoded.Took);
    }

    private async Task<double> LumaAsync(
        Bench bench,
        string made,
        string sample,
        EncodeProfile profile,
        string doing,
        CancellationToken cancellationToken)
    {
        List<double> byLead = [];

        foreach (int lead in EncodeQualityAlignment.Leads)
        {
            byLead.Add(await ComparedAsync(bench, made, sample, profile, lead, FfmpegQualityInvocation.FramesAnAlignmentLooksAt, doing, cancellationToken));
        }

        return await ComparedAsync(bench, made, sample, profile, EncodeQualityAlignment.Best(byLead), null, doing, cancellationToken);
    }

    private async Task<double> ComparedAsync(
        Bench bench,
        string made,
        string sample,
        EncodeProfile profile,
        int lead,
        int? frames,
        string doing,
        CancellationToken cancellationToken)
    {
        QualityProgrammeSaid compared = await RanAsync(
            FfmpegQualityInvocation.Compared(made, sample, profile, lead, bench.Cores, frames),
            $"comparing after {doing}",
            cancellationToken);

        return FfmpegQualityReading.Luma(compared.Complained)
            ?? throw new EncodeQualityRunException(EncodeQualityReason.NoReading, $"comparing after {doing} gave no reading of the picture");
    }

    private async Task<QualityProgrammeSaid> RanAsync(IReadOnlyList<string> arguments, string doing, CancellationToken cancellationToken)
    {
        QualityProgrammeSaid said = await programme.RunAsync(arguments, cancellationToken);

        if (said.Succeeded)
        {
            return said;
        }

        string exit = said.ExitCode is { } code ? code.ToString(CultureInfo.InvariantCulture) : "none";

        throw new EncodeQualityRunException(
            EncodeQualityReason.ProgrammeFailed,
            $"{doing} failed (exit {exit}): {ProgrammeNote.Of(said.Complained, LongestComplaint)}");
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private sealed record Bench(EncodeQualityCase Measured, string Room, int Cores, Func<CancellationToken, Task<bool>> GivesWay);

    private sealed record Baseline(string Sample, double Luma, long Bytes);

    private sealed record Made(double Luma, long Bytes, TimeSpan Took);
}
