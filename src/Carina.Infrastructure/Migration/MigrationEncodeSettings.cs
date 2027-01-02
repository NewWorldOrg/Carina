using System.Diagnostics.CodeAnalysis;

using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Machines;
using Carina.Domain.Streaming;
using Carina.Infrastructure.Configuration;
using Carina.Infrastructure.Encodings;
using Carina.Infrastructure.Machines;
using Carina.Infrastructure.Recordings;

using Microsoft.Extensions.Logging.Abstractions;

namespace Carina.Infrastructure.Migration;

public sealed class MigrationEncodeSettings
{
    public const string HeldVariable = $"{EncodingOptions.Section}__{nameof(EncodingOptions.OutputRoots)}";

    public const string PreferVariable = $"{EncodingOptions.Section}__{nameof(EncodingOptions.Prefer)}";

    public const string LivePreferVariable = $"{TranscodingOptions.Section}__{nameof(TranscodingOptions.Prefer)}";

    public const string RenderNodeVariable = $"{MachineOptions.Section}__{nameof(MachineOptions.RenderNode)}";

    private MigrationEncodeSettings(EncodeSettings encodes, MachineSettings machine)
    {
        Encodes = encodes;
        Machine = machine;
    }

    public EncodeSettings Encodes { get; }

    public MachineSettings Machine { get; }

    public static bool TryRead(
        Func<string, string?> environment,
        [NotNullWhen(true)] out MigrationEncodeSettings? read,
        out string problem)
    {
        ArgumentNullException.ThrowIfNull(environment);

        try
        {
            EncodeSettings encodes = new EncodingOptions
            {
                OutputRoots = environment(HeldVariable),
                Prefer = environment(PreferVariable),
            }.Read();
            LiveTranscodeSettings lives = new TranscodingOptions { Prefer = environment(LivePreferVariable) }.ReadLive();
            MachineSettings machine = new MachineOptions { RenderNode = environment(RenderNodeVariable) }.Read();

            read = new MigrationEncodeSettings(
                encodes,
                machine with { Card = CardKinds.Agreed(EncodeEncoders.CardOf(encodes.Prefer), LiveEncoders.CardOf(lives.Prefer)) });
            problem = string.Empty;

            return true;
        }
        catch (ArgumentException unusable)
        {
            read = null;
            problem = $"{HeldVariable}, {PreferVariable}, {LivePreferVariable} and {RenderNodeVariable} do not say what this "
                + $"installation encodes with and into: {unusable.Message}";

            return false;
        }
    }

    public EncodeSetGroundReader Ground(TimeProvider clock)
        => new(
            new MachineCapabilityReader(Machine, clock, NullLogger<MachineCapabilityReader>.Instance),
            Machine,
            new EncodePlaces(new OutputRootMounts(new IntegritySettings()), Encodes));
}
