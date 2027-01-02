using Carina.Domain.Channels;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Tests.Fixtures.Encodings;
using Carina.Infrastructure.Tests.Fixtures.Integrity;
using Carina.TestSupport;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Tests.Unit.Infra.Encodings;

[Trait("Category", "Unit")]
public sealed class EncodeQualityMeasurerTests : IDisposable
{
    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly DateTimeOffset Noon = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly OutputRoot Encodes = new("encodes");

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    private readonly TempTree shelf = new();

    private readonly EncodeQualityInHand inHand = new();

    private readonly ScriptedQualityProgramme programme = new();

    private readonly OneQualitySource samples = new(new EncodeQualitySource("/rec/a.ts", new ServiceId(1024)));

    private readonly StandingEncodeAutoRun autoRun = new(new EncodeAutoRunStanding(true, 3, true, Noon.UtcDateTime));

    public void Dispose() => shelf.Dispose();

    [Fact(DisplayName = "the value chosen is the coarsest that holds on both samples, with how each stood, the size beside the baseline's and the time a minute took")]
    public async Task TheValueChosenIsTheCoarsestThatHoldsOnBothSamples()
    {
        programme.CoarsestThatHolds = 24;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Measured, measurement.Outcome);
        Assert.Equal(24, measurement.Quantiser);
        Assert.Equal([-0.3, -0.3], measurement.Deltas);
        Assert.Equal((double)ScriptedQualityProgramme.BytesAt(24) / ScriptedQualityProgramme.BaselineBytes, measurement.SizeRatio);
        Assert.Equal(12, measurement.SecondsPerMinute);
        Assert.Equal(OnTheCard, measurement.Case);
        Assert.Equal(Noon.UtcDateTime, measurement.MeasuredAt);
        Assert.Null(measurement.Reason);
    }

    [Fact(DisplayName = "a value that holds on one sample and not on the other is passed over for a finer one")]
    public async Task AValueThatHoldsOnOneSampleOnlyIsPassedOver()
    {
        programme.CoarsestThatHolds = 24;
        programme.SecondSampleStandsLowerBy = 0.25;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(23, measurement.Quantiser);
        Assert.Equal([-0.05, -0.3], measurement.Deltas);
    }

    [Fact(DisplayName = "when no value in the range holds, the finest is chosen and the measurement says the baseline was not reached")]
    public async Task WhenNoValueHoldsTheFinestIsChosen()
    {
        programme.CoarsestThatHolds = 10;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Measured, measurement.Outcome);
        Assert.Equal(EncodeQualitySearch.Finest, measurement.Quantiser);
        Assert.Equal(EncodeQualityReason.BelowTheBaseline, measurement.Reason);
    }

    [Theory(DisplayName = "the whole of what was made is compared at the lead whose first frames agreed best, wherever that lead is")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task TheWholeIsComparedAtTheLeadThatAgreedBest(int rightLead)
    {
        programme.RightLead = rightLead;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        IReadOnlyList<string>[] whole = [.. programme.Comparisons.Where(arguments => !arguments.Contains("-frames:v"))];
        IReadOnlyList<string>[] heads = [.. programme.Comparisons.Where(arguments => arguments.Contains("-frames:v"))];

        Assert.Equal(24, measurement.Quantiser);
        Assert.NotEmpty(whole);
        Assert.All(whole, arguments => Assert.Contains($"trim=start_frame={rightLead},", ScriptedQualityProgramme.After(arguments, "-lavfi"), StringComparison.Ordinal));
        Assert.Equal(whole.Length * EncodeQualityAlignment.Leads.Count, heads.Length);
        Assert.All(heads, arguments => Assert.Equal("240", ScriptedQualityProgramme.After(arguments, "-frames:v")));
    }

    [Fact(DisplayName = "two samples are cut from the recording found, five and ten minutes in, from the picture of its own programme")]
    public async Task TwoSamplesAreCutFromTheRecordingFound()
    {
        await MeasureAsync();

        IReadOnlyList<string>[] cuts = [.. programme.Cuts];

        Assert.Equal(2, cuts.Length);
        Assert.Equal(["300", "600"], cuts.Select(arguments => ScriptedQualityProgramme.After(arguments, "-ss")));
        Assert.All(cuts, arguments => Assert.Equal("/rec/a.ts", ScriptedQualityProgramme.After(arguments, "-i")));
        Assert.All(cuts, arguments => Assert.Equal("p:1024:v:0", ScriptedQualityProgramme.After(arguments, "-map")));
    }

    [Fact(DisplayName = "each sample is encoded once as the baseline, and once at every value tried by the encoder being measured, in no more trials than a halving search needs")]
    public async Task EachSampleIsEncodedAsTheBaselineAndAtEveryValueTried()
    {
        await MeasureAsync();

        IReadOnlyList<string>[] baselines = [.. programme.Encodes.Where(arguments => arguments.Contains("libx264"))];
        IReadOnlyList<string>[] trials = [.. programme.Encodes.Where(arguments => arguments.Contains("hevc_nvenc"))];
        string[] tried = [.. trials.Select(arguments => ScriptedQualityProgramme.After(arguments, "-qp")).Distinct()];

        Assert.Equal(2, baselines.Length);
        Assert.All(baselines, arguments => Assert.Equal("20", ScriptedQualityProgramme.After(arguments, "-crf")));
        Assert.Equal(tried.Length * 2, trials.Length);
        Assert.InRange(tried.Length, 1, 5);
        Assert.Equal("26", tried[0]);
    }

    [Fact(DisplayName = "every programme the measurement starts takes no more cores than a job may")]
    public async Task EveryProgrammeTakesNoMoreCoresThanAJobMay()
    {
        await MeasureAsync(new MachineSettings { Cores = 2, Card = CardKind.Nvenc });

        Assert.All(
            programme.Encodes.Concat(programme.Comparisons),
            arguments => Assert.Equal("2", ScriptedQualityProgramme.After(arguments, "-threads")));
    }

    [Fact(DisplayName = "a measurement that chose a value keeps the cores its programmes took")]
    public async Task AMeasurementKeepsTheCoresItsProgrammesTook()
    {
        programme.CoarsestThatHolds = 24;

        Assert.Equal(3, (await MeasureAsync()).Cores);
        Assert.Equal(2, (await MeasureAsync(new MachineSettings { Cores = 2, Card = CardKind.Nvenc })).Cores);
    }

    [Fact(DisplayName = "nothing a measurement wrote is left when it has chosen, and while it runs every file it wrote is declared as in hand")]
    public async Task NothingAMeasurementWroteIsLeft()
    {
        List<int> undeclared = [];
        programme.WhenRunning = _ => undeclared.Add(Directory.EnumerateFiles(shelf.Root).Count(file => !inHand.Declared.Any(declared => declared.Path == Path.GetFileName(file))));

        await MeasureAsync();

        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
        Assert.All(undeclared, count => Assert.Equal(0, count));
    }

    [Fact(DisplayName = "what an earlier measurement left behind is removed before a new one starts")]
    public async Task WhatAnEarlierMeasurementLeftIsRemovedFirst()
    {
        string left = EncodeFileName.Measuring(EncodeMeasuringPart.Trial, 1).Value;
        shelf.Holding(left, 10);
        bool stillThere = true;
        programme.WhenRunning = _ => stillThere &= File.Exists(shelf.Under(left));

        await MeasureAsync();

        Assert.False(stillThere);
    }

    [Fact(DisplayName = "a machine with no recording to cut from is measured as having no sample, and no programme is started")]
    public async Task AMachineWithNoRecordingHasNoSample()
    {
        samples.Source = null;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.NoSample, measurement.Outcome);
        Assert.Empty(programme.Ran);
    }

    [Fact(DisplayName = "a root this process has no room for fails the measurement before anything is looked for")]
    public async Task ARootWithNoRoomFailsTheMeasurement()
    {
        EncodeQualityMeasurement measurement = await MeasureAsync(root: new OutputRoot("unheld"));

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.NoWorkPlace, measurement.Reason);
        Assert.Equal(0, samples.Asked);
    }

    [Fact(DisplayName = "a programme that exits with a failure fails the measurement in a word, and leaves nothing behind")]
    public async Task AProgrammeThatFailsFailsTheMeasurement()
    {
        programme.Instead = arguments => arguments.Contains("hevc_nvenc")
            ? new QualityProgrammeSaid(187, $"Error while opening encoder for {arguments[^1]}: out of memory", TimeSpan.FromSeconds(1))
            : null;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.ProgrammeFailed, measurement.Reason);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Fact(DisplayName = "a programme that could not be started fails the measurement and says so")]
    public async Task AProgrammeThatCouldNotBeStartedFailsTheMeasurement()
    {
        programme.Instead = _ => new QualityProgrammeSaid(null, "'ffmpeg' could not be started on this machine", TimeSpan.Zero);

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.ProgrammeFailed, measurement.Reason);
    }

    [Fact(DisplayName = "a cut or an encode that exits well and makes nothing fails the measurement")]
    public async Task ACutThatMakesNothingFailsTheMeasurement()
    {
        programme.Instead = arguments => arguments.Contains("copy") ? new QualityProgrammeSaid(0, string.Empty, TimeSpan.Zero) : null;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.NothingMade, measurement.Reason);
    }

    [Fact(DisplayName = "a comparison that prints no reading fails the measurement rather than being read as a number")]
    public async Task AComparisonWithNoReadingFailsTheMeasurement()
    {
        programme.Instead = arguments => arguments.Contains("-lavfi") ? new QualityProgrammeSaid(0, "nothing of use", TimeSpan.Zero) : null;

        EncodeQualityMeasurement measurement = await MeasureAsync();

        Assert.Equal(EncodeQualityOutcome.Failed, measurement.Outcome);
        Assert.Equal(EncodeQualityReason.NoReading, measurement.Reason);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Fact(DisplayName = "a measurement stopped part way gives no result and leaves nothing behind")]
    public async Task AMeasurementStoppedPartWayLeavesNothing()
    {
        using var stopping = new CancellationTokenSource();
        programme.WhenRunning = arguments =>
        {
            if (arguments.Contains("hevc_nvenc"))
            {
                stopping.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MeasureAsync(cancel: stopping.Token));

        Assert.NotEmpty(programme.Cuts);
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Theory(DisplayName = "the machine is looked at after each baseline and after each trial, and a measurement that finds it taken gives way: no result, nothing more run, nothing left behind")]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 6)]
    public async Task AMeasurementThatFindsTheMachineTakenGivesWay(int takenAtTheLook, int encodesRunByThen)
    {
        int looks = 0;

        EncodeQualityMeasurement? measurement = await TryAsync(givesWay: _ => Task.FromResult(++looks == takenAtTheLook));

        Assert.Null(measurement);
        Assert.Equal(takenAtTheLook, looks);
        Assert.Equal(encodesRunByThen, programme.Encodes.Count());
        Assert.Empty(Directory.EnumerateFiles(shelf.Root));
    }

    [Fact(DisplayName = "a machine that stays free is looked at once for each baseline and once for each trial, and the measurement is made")]
    public async Task AMachineThatStaysFreeIsLookedAtAfterEveryStep()
    {
        int looks = 0;

        EncodeQualityMeasurement? measurement = await TryAsync(givesWay: _ =>
        {
            looks++;

            return Task.FromResult(false);
        });

        int trials = (programme.Encodes.Count() - FfmpegQualityInvocation.SampleStarts.Count) / FfmpegQualityInvocation.SampleStarts.Count;

        Assert.Equal(EncodeQualityOutcome.Measured, Assert.IsType<EncodeQualityMeasurement>(measurement).Outcome);
        Assert.Equal(FfmpegQualityInvocation.SampleStarts.Count + trials, looks);
    }

    private async Task<EncodeQualityMeasurement> MeasureAsync(
        MachineSettings? machine = null,
        OutputRoot? root = null,
        CancellationToken? cancel = null)
        => Assert.IsType<EncodeQualityMeasurement>(await TryAsync(machine, root, cancel));

    private async Task<EncodeQualityMeasurement?> TryAsync(
        MachineSettings? machine = null,
        OutputRoot? root = null,
        CancellationToken? cancel = null,
        Func<CancellationToken, Task<bool>>? givesWay = null)
    {
        var settings = new EncodeSettings { OutputRoots = [new StorageRootPath(Encodes, shelf.Root)] };
        var room = new EncodeQualityRoom(new EncodePlaces(new OutputRootMounts(new IntegritySettings()), settings), NullLogger<EncodeQualityRoom>.Instance);
        var measurer = new EncodeQualityMeasurer(
            samples,
            programme,
            room,
            autoRun,
            machine ?? new MachineSettings { Cores = 8, Card = CardKind.Nvenc },
            new HandTurnedClock(Noon),
            NullLogger<EncodeQualityMeasurer>.Instance);

        inHand.Begin(OnTheCard, root ?? Encodes);

        try
        {
            return await measurer.MeasureAsync(OnTheCard, root ?? Encodes, givesWay ?? (_ => Task.FromResult(false)), cancel ?? Cancel);
        }
        finally
        {
            inHand.End();
        }
    }
}
