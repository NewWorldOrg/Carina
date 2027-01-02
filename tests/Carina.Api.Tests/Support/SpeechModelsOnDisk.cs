using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.Extensions.DependencyInjection;

namespace Carina.Api.Tests.Support;

public sealed class SpeechModelsOnDisk : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("carina-speech-models-");

    public WordsHearingSettings Settings => WordsHearingSettings.Default with { Models = root.FullName };

    public string[] Names => [.. root.EnumerateFiles().Select(file => file.Name).Order(StringComparer.Ordinal)];

    public void Hold(IServiceProvider services, params SpeechModel[] models)
    {
        SpeechModelFolder folder = services.GetRequiredService<SpeechModelFolder>();

        foreach (SpeechModelFile file in models.SelectMany(model => model.Files))
        {
            File.WriteAllBytes(folder.PartOf(file), MadeUpSpeechModels.Content(file.Name));
            folder.Put(file);
        }
    }

    public void PutInByHand(SpeechModel model, DateTime at)
    {
        foreach (SpeechModelFile file in model.Files)
        {
            File.WriteAllBytes(Settings.PathOf(file), MadeUpSpeechModels.Content(file.Name));
            File.SetLastWriteTimeUtc(Settings.PathOf(file), at);
        }
    }

    public void Lose(SpeechModel model)
    {
        foreach (SpeechModelFile file in model.Files)
        {
            File.Delete(Settings.PathOf(file));
        }
    }

    public void Lock() => Allow(UnixFileMode.UserRead | UnixFileMode.UserExecute);

    public void Dispose()
    {
        Allow(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        root.Delete(recursive: true);
    }

    private void Allow(UnixFileMode mode)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(root.FullName, mode);
        }
    }
}
