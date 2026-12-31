using System.Runtime.Versioning;

using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Machines;
using Carina.Domain.Programmes;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

namespace Carina.Infrastructure.Tests.Unit.Infra.Segments;

[SupportedOSPlatform("linux")]
[Trait("Category", "Unit")]
public sealed class WhisperWordsListenerTests : IDisposable
{
    private const string LastArgument = "for last; do :; done";

    private const string Cuts = $"{LastArgument}\nprintf 'sound' > \"$last\"";

    private const string Hears = $$"""
        {{LastArgument}}
        printf '{"transcription":[{"text":" 次回の"},{"text":"架空の物語"}]}' > "$last.json"
        """;

    private static readonly WordsToHear Asked = new("/srv/a recording.m2ts", new ServiceId(1040), TimeSpan.FromSeconds(99.7), TimeSpan.FromSeconds(130.3), false);

    private static readonly SpeechModel Model = MadeUpSpeechModels.First;

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly StandIns stands = new();

    public void Dispose() => stands.Dispose();

    [Fact(DisplayName = "BR-CD-032: the sound of the programme is cut at the place, sampled as the model hears it, and heard in Japanese without falling back")]
    public void TheCommandsAreTheOnesTried()
    {
        Assert.Equal(
            [
                "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-threads", "1", "-fflags", "discardcorrupt",
                "-copyts", "-ss", "99.7", "-t", "30.6", "-i", "/srv/a recording.m2ts", "-map", "0:p:1040:a:0",
                "-af", "asetpts=PTS-STARTPTS,aresample=16000:async=1:first_pts=0", "-ac", "1", "-c:a", "pcm_s16le", "-f", "wav", "/room/sound.wav",
            ],
            FfmpegWordsInvocation.Arguments(Asked, "/room/sound.wav"));
        Assert.Contains("pan=mono|c0=c0,asetpts=PTS-STARTPTS,aresample=16000:async=1:first_pts=0", FfmpegWordsInvocation.Arguments(Asked with { CarriesTwoSounds = true }, "/room/sound.wav"));
        Assert.Equal(
            ["-m", "/srv/a-model.bin", "-f", "/room/sound.wav", "-l", "ja", "-t", "3", "-bs", "5", "-bo", "5", "-np", "-oj", "-of", "/room/heard"],
            WhisperInvocation.Arguments("/srv/a-model.bin", "/room/sound.wav", "/room/heard", 3, Asked.Until - Asked.From));
    }

    [Theory(DisplayName = "BR-CD-032: the model looks at 24 seconds instead of 30 when the sound is 21 seconds or shorter")]
    [InlineData(15.6, true)]
    [InlineData(21, true)]
    [InlineData(21.001, false)]
    [InlineData(30.6, false)]
    public void AShortSoundIsHeardThroughAShorterWindow(double seconds, bool shorter)
    {
        IReadOnlyList<string> arguments = WhisperInvocation.Arguments("/srv/a-model.bin", "/room/sound.wav", "/room/heard", 3, TimeSpan.FromSeconds(seconds));
        string[] window = [.. arguments.SkipWhile(argument => argument is not "-ac").Take(2)];

        Assert.Equal(shorter ? ["-ac", "1200"] : [], window);
        Assert.Equal(["-of", "/room/heard"], arguments.TakeLast(2));
    }

    [Theory(DisplayName = "BR-CD-032: 0.3 seconds are added on either side, never reaching before the recording, and only the first of two sounds is heard")]
    [InlineData(100, 99.7, AudioMode.DualMono, true)]
    [InlineData(0.2, 0, AudioMode.Stereo, false)]
    public void ALittleIsAddedOnEitherSide(double starts, double from, AudioMode audio, bool two)
    {
        DateTime began = new(2026, 11, 1, 3, 0, 0, DateTimeKind.Utc);
        ProgrammeCopy copy = new(new NetworkId(1), new ServiceId(1040), began, null, began, "架空の物語", [], [], null, audio, null);

        Assert.Equal(
            new WordsToHear("/srv/a", copy.ServiceId, TimeSpan.FromSeconds(from), TimeSpan.FromSeconds(130.3), two),
            WordsToHear.Of("/srv/a", copy, new PlaceToHear(TimeSpan.FromSeconds(starts), TimeSpan.FromSeconds(130), PlaceToHearReason.InAdverts)));
    }

    [Fact(DisplayName = "BR-CD-032: what the program heard is told whole, at the lowest priority, and nothing is left behind")]
    public async Task WhatWasHeardIsToldWhole()
    {
        string nice = stands.Named("nice");
        string sizes = stands.Named("sizes");
        WhisperWordsListener listener = Listener(Cuts, $"nice > {nice}\nwc -c < \"$4\" > {sizes}\ndirname \"$4\" > {stands.Named("room")}\n{Hears}");

        WordsListened heard = await listener.ListenAsync(Model, Asked, Cancel);

        Assert.Equal((" 次回の架空の物語", null), (heard.Text, heard.Fault));
        Assert.Equal(("19", "5"), (File.ReadAllText(nice).Trim(), File.ReadAllText(sizes).Trim()));
        Assert.False(Directory.Exists(File.ReadAllText(stands.Named("room")).Trim()));
    }

    [Fact(DisplayName = "BR-CD-032: a cut without any sound in it is heard as no words, without asking the program that would refuse it")]
    public async Task ACutWithoutSoundHoldsNoWords()
    {
        string cut = stands.Named("cut.wav");
        await File.WriteAllBytesAsync(cut, Wave([]));

        Assert.Equal(WordsListened.Heard(string.Empty), await Listener($"{LastArgument}\ncp {cut} \"$last\"", "echo 'no sound' >&2; exit 11").ListenAsync(Model, Asked, Cancel));

        await File.WriteAllBytesAsync(cut, Wave([1, 0]));

        Assert.Equal(" 次回の架空の物語", (await Listener($"{LastArgument}\ncp {cut} \"$last\"", Hears).ListenAsync(Model, Asked, Cancel)).Text);
    }

    [Fact(DisplayName = "BR-CD-032: only a sound file that ends where its samples would begin is without sound")]
    public void OnlyAFileWithoutSamplesIsWithoutSound()
    {
        Assert.True(WaveSound.IsEmpty(Wave([])));
        Assert.False(WaveSound.IsEmpty(Wave([1, 0])));
        Assert.False(WaveSound.IsEmpty(Wave([])[..^8]));
        Assert.False(WaveSound.IsEmpty("sound"u8));
        Assert.False(WaveSound.IsEmpty([]));
    }

    [Theory(DisplayName = "a program that fails, writes nothing, or writes what cannot be read is told as what failed")]
    [InlineData("echo 'no such stream' >&2; exit 3", "exit 0", "ffmpeg", "no such stream")]
    [InlineData("exit 0", "exit 0", "ffmpeg", "wrote nothing")]
    [InlineData(Cuts, "echo 'no model' >&2; exit 4", "whisper", "no model")]
    [InlineData(Cuts, "exit 0", "whisper", "wrote nothing")]
    [InlineData(Cuts, LastArgument + "\nprintf '{\"heard\":[' > \"$last.json\"", "whisper", "could not be read")]
    [InlineData(Cuts, LastArgument + "\nprintf '{\"heard\":[]}' > \"$last.json\"", "whisper", "could not be read")]
    public async Task WhatFailsIsTold(string cutting, string hearing, string programme, string complaint)
    {
        WordsListened heard = await Listener(cutting, hearing).ListenAsync(Model, Asked, Cancel);

        Assert.Null(heard.Text);
        Assert.StartsWith(programme, heard.Fault, StringComparison.Ordinal);
        Assert.Contains(complaint, heard.Fault, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BR-CD-032: a hearing given up kills the program and leaves nothing behind")]
    public async Task AHearingGivenUpKillsTheProgram()
    {
        string pids = stands.Named("pids");
        string room = stands.Named("room");
        using CancellationTokenSource stopping = new();
        Task<WordsListened> hearing = Listener(Cuts, $"dirname \"$4\" > {room}\necho $$ >> {pids}\nexec sleep 600").ListenAsync(Model, Asked, stopping.Token);
        await StandIns.WroteDown(pids, 1);

        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => hearing);
        Assert.True(await stands.NothingIsLeftOf(StandIns.Pids(pids)));
        Assert.False(Directory.Exists(File.ReadAllText(room).Trim()));
    }

    [Fact(DisplayName = "a letter cut in half between two parts of what was heard does not keep the rest from being read")]
    public void ALetterCutInHalfIsPassedOver()
        => Assert.Equal("海\ufffd辺", WhisperWordsListener.TextIn([.. "{\"transcription\":[{\"text\":\"海"u8, 0xE5, .. "\"},{\"text\":\"辺\"}]}"u8]));

    [Fact(DisplayName = "BR-CD-032: the program is wanted, and its model is told to it by its file in the folder of the models")]
    public async Task TheProgramIsWantedAndToldItsModel()
    {
        WordsHearingSettings settings = new() { Programme = stands.Script($"echo \"$2\" > {stands.Named("model")}\n{Hears}"), Models = "/srv/models" };
        WhisperWordsListener listener = Listener(settings, stands.Script(Cuts));

        Assert.True(listener.IsReady);
        Assert.False(Listener(settings with { Programme = stands.Named("absent") }).IsReady);

        await listener.ListenAsync(Model, Asked, Cancel);

        Assert.Equal("/srv/models/first-model.bin", File.ReadAllText(stands.Named("model")).Trim());
    }

    private static byte[] Wave(byte[] samples)
        =>
        [
            .. "RIFF"u8, .. BitConverter.GetBytes(70 + samples.Length), .. "WAVE"u8,
            .. "fmt "u8, .. BitConverter.GetBytes(16), .. new byte[16],
            .. "LIST"u8, .. BitConverter.GetBytes(25), .. new byte[26],
            .. "data"u8, .. BitConverter.GetBytes(samples.Length), .. samples,
        ];

    private WhisperWordsListener Listener(string cutting, string hearing)
        => Listener(new WordsHearingSettings { Programme = stands.Script(hearing) }, stands.Script(cutting));

    private static WhisperWordsListener Listener(WordsHearingSettings settings, string cutting = "ffmpeg")
        => new(new MachineSettings { Programme = cutting }, settings, TimeProvider.System);
}
