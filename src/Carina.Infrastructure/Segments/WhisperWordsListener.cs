using System.Text;
using System.Text.Json;

using Carina.Domain.Base;
using Carina.Domain.Machines;
using Carina.Domain.Segments;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Segments;

public sealed class WhisperWordsListener(MachineSettings machine, WordsHearingSettings settings, TimeProvider clock) : IWordsListener
{
    public const string RoomPrefix = "carina-words-";

    private const string Sound = "sound.wav";

    private const string Written = "heard";

    public bool IsReady => AnotherProgramme.IsOnThisMachine(settings.Programme);

    public async Task<WordsListened> ListenAsync(SpeechModel model, WordsToHear asked, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(asked);

        string room = Directory.CreateTempSubdirectory(RoomPrefix).FullName;

        try
        {
            return await ListenInAsync(room, settings.PathOf(model.Files[0]), asked, cancellationToken);
        }
        finally
        {
            Directory.Delete(room, recursive: true);
        }
    }

    public static string? TextIn(byte[] written)
    {
        ArgumentNullException.ThrowIfNull(written);

        try
        {
            Answer? answer = JsonSerializer.Deserialize<Answer>(Encoding.UTF8.GetString(written), JsonSerializerOptions.Web);

            return answer?.Transcription is { } parts ? string.Concat(parts.Select(part => part.Text)) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<WordsListened> ListenInAsync(string room, string model, WordsToHear asked, CancellationToken cancellationToken)
    {
        string sound = Path.Combine(room, Sound);
        string written = Path.Combine(room, Written);
        ProgrammeSaid cut = await SayAsync(machine.Programme, FfmpegWordsInvocation.Arguments(asked, sound), settings.LongestCut, cancellationToken);

        if (Fault("ffmpeg", cut, sound) is { } uncut)
        {
            return WordsListened.Failed(uncut);
        }

        if (WaveSound.IsEmpty(await File.ReadAllBytesAsync(sound, cancellationToken)))
        {
            return WordsListened.Heard(string.Empty);
        }

        string answer = written + WhisperInvocation.Extension;
        ProgrammeSaid heard = await SayAsync(
            settings.Programme,
            WhisperInvocation.Arguments(model, sound, written, settings.Threads, asked.Until - asked.From),
            settings.LongestHearing,
            cancellationToken);

        if (Fault("whisper", heard, answer) is { } unheard)
        {
            return WordsListened.Failed(unheard);
        }

        return TextIn(await File.ReadAllBytesAsync(answer, cancellationToken)) is { } text
            ? WordsListened.Heard(text)
            : WordsListened.Failed("whisper wrote what could not be read as what it heard");
    }

    private Task<ProgrammeSaid> SayAsync(string programme, IReadOnlyList<string> arguments, TimeSpan longest, CancellationToken cancellationToken)
        => AnotherProgramme.SayAsync(programme, arguments, ProgrammePriority.Yielding, longest, clock, cancellationToken);

    private static string? Fault(string programme, ProgrammeSaid said, string written)
        => said switch
        {
            { Fault: not null } => $"{programme} did not run to its end: {said.Complained}",
            { ExitCode: not 0 } => $"{programme} exited {ProgrammeExit.Of(said.ExitCode)}: {said.Complained}",
            _ => File.Exists(written) ? null : $"{programme} wrote nothing: {said.Complained}",
        };

    private sealed record Answer(IReadOnlyList<Part>? Transcription);

    private sealed record Part(string? Text);
}
