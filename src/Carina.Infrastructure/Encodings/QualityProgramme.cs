using System.Diagnostics;

using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Encodings;

public sealed record QualityProgrammeSaid(int? ExitCode, string Complained, TimeSpan Took)
{
    public bool Succeeded => ExitCode is 0;
}

public interface IQualityProgramme
{
    Task<QualityProgrammeSaid> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);

    Task<string> VersionAsync(CancellationToken cancellationToken);
}

public sealed class FfmpegQualityProgramme(MachineSettings machine, TimeProvider clock) : IQualityProgramme
{
    public static readonly TimeSpan LongestRun = TimeSpan.FromMinutes(15);

    private string? version;

    public async Task<QualityProgrammeSaid> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        long began = clock.GetTimestamp();
        ProgrammeStart start = AnotherProgramme.Start(machine.Programme, arguments, ProgrammePriority.Yielding);

        if (start.Process is null)
        {
            return new QualityProgrammeSaid(null, start.Complained, clock.GetElapsedTime(began));
        }

        using Process running = start.Process;

        Task<string> said = running.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> complaint = running.StandardError.ReadToEndAsync(CancellationToken.None);

        using CancellationTokenSource deadline = new(LongestRun, clock);
        using CancellationTokenRegistration stopWhenLate = deadline.Token.UnsafeRegister(_ => AnotherProgramme.GiveUpOn(running), null);
        using CancellationTokenRegistration stopWhenCancelled = cancellationToken.UnsafeRegister(_ => AnotherProgramme.GiveUpOn(running), null);

        await running.WaitForExitAsync(CancellationToken.None);
        await said;

        string complained = await complaint;

        cancellationToken.ThrowIfCancellationRequested();

        return deadline.IsCancellationRequested
            ? new QualityProgrammeSaid(null, $"it was still running after {LongestRun}", clock.GetElapsedTime(began))
            : new QualityProgrammeSaid(running.ExitCode, complained, clock.GetElapsedTime(began));
    }

    public async Task<string> VersionAsync(CancellationToken cancellationToken)
    {
        if (version is { } known)
        {
            return known;
        }

        ProgrammeSaid answered = await AnotherProgramme.SayAsync(
            machine.Programme,
            FfmpegQualityInvocation.Version(),
            machine.LongestProbe,
            clock,
            cancellationToken);

        string read = answered.ExitCode is 0 ? FfmpegQualityReading.Version(answered.Said) : EncodeQualityCase.VersionUnread;

        if (string.Equals(read, EncodeQualityCase.VersionUnread, StringComparison.Ordinal))
        {
            return read;
        }

        version ??= read;

        return version;
    }
}
