using System.Globalization;

using Carina.Domain.Base;
using Carina.Domain.Machines;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Machines;

public sealed class MachineCapabilityReader(
    MachineSettings settings,
    TimeProvider clock,
    ILogger<MachineCapabilityReader> logger) : IMachineCapabilityReader
{
    private const int LongestComplaint = 200;

    private readonly Lock asking = new();

    private string told = string.Empty;

    private Task<Learned>? asked;

    public async Task<MachineCapabilities> ReadAsync(CancellationToken cancellationToken)
    {
        Task<Learned> answering;

        lock (asking)
        {
            if (asked is null || IsSpent(asked))
            {
                asked = LearnAsync();
            }

            answering = asked;
        }

        Learned learned = await answering.WaitAsync(cancellationToken);

        Tell(learned);

        return learned.Capabilities;
    }

    private bool IsSpent(Task<Learned> answer)
        => answer.IsFaulted
            || (answer.IsCompletedSuccessfully && answer.Result.KeptUntil is { } until && clock.GetUtcNow() >= until);

    private async Task<Learned> LearnAsync()
    {
        ProgrammeSaid encoders = await SayingAsync(FacultyInvocation.Encoders());
        ProgrammeSaid decoders = await SayingAsync(FacultyInvocation.Decoders());
        CardAnswer card = await AskTheCardAsync();
        bool cardEncodesH264 = CardStandings.IsUsable(card.Standing);
        ProgrammeSaid? h265 = await OnTheCardAsync(cardEncodesH264, FfmpegFaculties.H265On(settings.Card));
        ProgrammeSaid? av1 = await OnTheCardAsync(cardEncodesH264, FfmpegFaculties.Av1On(settings.Card));

        MachineCapabilities capabilities = MachineCapabilities.Of(
            card.Standing,
            FfmpegFaculties.Of(
                FfmpegFaculties.Listed(encoders.Said),
                FfmpegFaculties.Listed(decoders.Said),
                settings.Card,
                cardEncodesH264,
                Encoded(h265),
                Encoded(av1)),
            Together(card.Note, encoders.Ran ? string.Empty : encoders.Complained));

        bool ranOutOfTime = card.Standing is CardStanding.ProbeTimedOut
            || new[] { encoders, decoders, h265, av1 }.Any(said => said?.Fault is ProgrammeFault.TimedOut);

        return new Learned(
            capabilities,
            ranOutOfTime ? clock.GetUtcNow() + settings.AskAgainAfterATimeOut : null,
            ranOutOfTime,
            capabilities.Faculties.Count is 0 ? "nothing" : string.Join(", ", capabilities.Faculties),
            Together(Together(capabilities.Note, Refused("H.265", h265)), Refused("AV1", av1)));
    }

    private void Tell(Learned learned)
    {
        string standing = $"{learned.Capabilities.Card}\n{learned.Faculties}\n{learned.RanOutOfTime}\n{learned.Note}";

        if (string.Equals(Interlocked.Exchange(ref told, standing), standing, StringComparison.Ordinal))
        {
            return;
        }

        bool asExpected = !learned.RanOutOfTime && learned.Capabilities.Card is CardStanding.Usable or CardStanding.NodeMissing;

        logger.Log(
            asExpected ? LogLevel.Information : LogLevel.Warning,
            "The {Card} card stands at {Standing}; this machine can {Faculties}{AskedAgain}. {Note}",
            settings.Card,
            learned.Capabilities.Card,
            learned.Faculties,
            learned.RanOutOfTime ? ", and what timed out is asked again later" : string.Empty,
            learned.Note);
    }

    private static string Refused(string codec, ProgrammeSaid? said)
        => said is null || Encoded(said)
            ? string.Empty
            : $"{codec} on the card: {said.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? said.Fault?.ToString()}, {ProgrammeNote.EndingFromAWord(said.Complained, LongestComplaint)}";

    private async Task<ProgrammeSaid?> OnTheCardAsync(bool cardEncodesH264, string encoder)
        => cardEncodesH264 ? await SayingAsync(Probing(encoder)) : null;

    private static bool Encoded(ProgrammeSaid? said) => said is { Ran: true, ExitCode: 0 };

    private IReadOnlyList<string> Probing(string encoder)
        => CardKinds.Named(settings.Card) is CardKind.Nvenc
            ? NvencProbeInvocation.Arguments(encoder)
            : VaapiProbeInvocation.Arguments(settings.RenderNode, encoder);

    private async Task<CardAnswer> AskTheCardAsync()
    {
        if (CardKinds.Named(settings.Card) is CardKind.Vaapi && OutOfReach() is { } absent)
        {
            return absent;
        }

        ProgrammeSaid probe = await SayingAsync(Probing(FfmpegFaculties.H264On(settings.Card)));

        return probe.Fault switch
        {
            ProgrammeFault.ProgrammeMissing => new CardAnswer(CardStanding.ProbeProgrammeMissing, probe.Complained),
            ProgrammeFault.TimedOut => new CardAnswer(CardStanding.ProbeTimedOut, probe.Complained),
            _ => probe.ExitCode is 0
                ? new CardAnswer(CardStanding.Usable, string.Empty)
                : new CardAnswer(CardStanding.DriverUnusable, probe.Complained),
        };
    }

    private CardAnswer? OutOfReach()
    {
        try
        {
            using FileStream node = File.Open(settings.RenderNode, FileMode.Open, FileAccess.ReadWrite);

            return null;
        }
        catch (Exception absent) when (absent is FileNotFoundException or DirectoryNotFoundException)
        {
            return new CardAnswer(CardStanding.NodeMissing, "no render node was handed to this container");
        }
        catch (UnauthorizedAccessException)
        {
            return new CardAnswer(
                CardStanding.NodeUnreadable,
                "the render node is there and this process is not in the group that may open it");
        }
        catch (IOException failure)
        {
            return new CardAnswer(CardStanding.NodeUnreadable, failure.Message);
        }
    }

    private Task<ProgrammeSaid> SayingAsync(IReadOnlyList<string> arguments)
        => AnotherProgramme.SayAsync(
            settings.Programme,
            arguments,
            settings.LongestProbe,
            clock,
            CancellationToken.None);

    private static string Together(string card, string listing)
        => (card.Length, listing.Length) switch
        {
            (0, 0) => string.Empty,
            (0, _) => listing,
            (_, 0) => card,
            _ => $"{card}; {listing}",
        };

    private readonly record struct CardAnswer(CardStanding Standing, string Note);

    private sealed record Learned(
        MachineCapabilities Capabilities,
        DateTimeOffset? KeptUntil,
        bool RanOutOfTime,
        string Faculties,
        string Note);
}
