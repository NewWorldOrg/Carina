namespace Carina.Domain.Recordings;

public static class CompletionEvaluator
{
    public static RecordingVerdict Judge(
        RecordingEvidence evidence,
        ExpectedBitrate bitrate,
        CompletionTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(bitrate);
        ArgumentNullException.ThrowIfNull(tolerance);

        List<RecordingFault> faults = [];
        double coverage = CoverageOf(evidence);

        if (evidence.FileSizeBytes is null)
        {
            faults.Add(RecordingFault.SizeUnobserved);
        }
        else if (evidence.FileSizeBytes is 0)
        {
            faults.Add(RecordingFault.NothingLanded);
        }

        if (evidence.AbortedAt is null)
        {
            faults.Add(RecordingFault.StoppedUnasked);
        }

        if (coverage < tolerance.CompleteCoverage)
        {
            faults.Add(RecordingFault.ShortOfTheWindow);
        }

        WeighTheFile(evidence, bitrate, tolerance, faults);

        faults.AddRange(RecordingFaults.OfWhatWasLeftScrambled(evidence.LeftScrambled));

        return RecordingVerdict.Of(
            Decide(faults, coverage, tolerance, evidence.CutShortByHand),
            coverage,
            faults,
            evidence.CutShortByHand);
    }

    private static double CoverageOf(RecordingEvidence evidence)
        => evidence.Promised > TimeSpan.Zero
            ? (double)evidence.Written.Ticks / evidence.Promised.Ticks
            : 1.0;

    private static void WeighTheFile(
        RecordingEvidence evidence,
        ExpectedBitrate bitrate,
        CompletionTolerance tolerance,
        List<RecordingFault> faults)
    {
        if (evidence.FileSizeBytes is not { } bytes)
        {
            return;
        }

        TimeSpan written = evidence.Written;
        Int128 weighed = (Int128)bytes * 100;

        if (bytes > 0 && weighed < (bitrate.LeastBytesOver(written) * (100 - tolerance.SizeSlackPercent)))
        {
            faults.Add(RecordingFault.LighterThanTheStream);
        }

        if (weighed > (bitrate.MostBytesOver(written) * (100 + tolerance.SizeSlackPercent)))
        {
            faults.Add(RecordingFault.HeavierThanTheStream);
        }
    }

    private static RecordingOutcome Decide(
        IReadOnlyList<RecordingFault> faults,
        double coverage,
        CompletionTolerance tolerance,
        bool cutShortByHand)
    {
        if (faults.Contains(RecordingFault.NothingLanded)
            || faults.Contains(RecordingFault.SizeUnobserved)
            || coverage < tolerance.TruncatedCoverage)
        {
            return RecordingOutcome.Failed;
        }

        if (faults.Contains(RecordingFault.StoppedUnasked))
        {
            return RecordingOutcome.Truncated;
        }

        if (cutShortByHand)
        {
            return RecordingOutcome.Truncated;
        }

        if (faults.Contains(RecordingFault.ShortOfTheWindow))
        {
            return RecordingOutcome.Truncated;
        }

        if (faults.Contains(RecordingFault.LighterThanTheStream))
        {
            return RecordingOutcome.Truncated;
        }

        return RecordingOutcome.Complete;
    }
}
