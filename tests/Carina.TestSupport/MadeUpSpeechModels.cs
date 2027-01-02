using System.Security.Cryptography;
using System.Text;

using Carina.Domain.Segments;

namespace Carina.TestSupport;

public static class MadeUpSpeechModels
{
    public static readonly Uri Nowhere = new("https://models.example/");

    public static readonly SpeechModel First = Of("first");

    public static readonly SpeechModel Second = Of("second");

    public static SpeechModel Of(string id, bool runsHere = true, Uri? from = null, params string[] parts)
        => new(
            new SpeechModelId(id),
            $"{id}+1",
            [.. (parts.Length is 0 ? ["model"] : parts).Select(part => File(id, part, from ?? Nowhere))],
            runsHere);

    public static SpeechModelInUse InUse(string name, bool isChosen = true)
        => new(new SpeechModel(new SpeechModelId(name), name, [File(name, "model", Nowhere)], true), isChosen);

    public static byte[] Content(string name) => Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat($"{name} ", 512)));

    public static SpeechModels Both(Uri? from = null) => new([Of("first", from: from), Of("second", from: from)]);

    private static SpeechModelFile File(string id, string part, Uri from)
    {
        string name = $"{id}-{part}.bin";
        byte[] content = Content(name);

        return new SpeechModelFile(name, new Uri(from, name), Convert.ToHexStringLower(SHA256.HashData(content)), content.Length);
    }
}
