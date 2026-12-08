using System.ComponentModel;
using System.Diagnostics;

using Carina.Domain.Machines;

namespace Carina.Infrastructure.Machines;

public sealed class StrayProgrammes(TimeSpan drift, TimeSpan patience, Func<int, bool> isGone) : IStrayProgrammes
{
    public static readonly TimeSpan Drift = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Glance = TimeSpan.FromMilliseconds(50);

    public StrayProgrammes()
        : this(Drift, Patience)
    {
    }

    public StrayProgrammes(TimeSpan drift, TimeSpan patience)
        : this(drift, patience, IsGone)
    {
    }

    public StrayStop Stop(RunningProgramme written)
    {
        ArgumentNullException.ThrowIfNull(written);

        Process found;

        try
        {
            found = Process.GetProcessById(written.ProcessId);
        }
        catch (ArgumentException)
        {
            return StrayStop.Of(StrayFate.AlreadyGone);
        }

        using (found)
        {
            DateTime began;

            try
            {
                if (found.HasExited || isGone(written.ProcessId))
                {
                    return StrayStop.Of(StrayFate.AlreadyGone);
                }

                began = found.StartTime.ToUniversalTime();
            }
            catch (Exception gone) when (gone is InvalidOperationException or Win32Exception)
            {
                return StrayStop.Of(StrayFate.AlreadyGone);
            }

            if (!written.IsTheSameAs(began, drift))
            {
                return StrayStop.Of(StrayFate.AnotherProgrammeHasThatId);
            }

            try
            {
                found.Kill(entireProcessTree: true);
            }
            catch (Exception refused) when (refused is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                return isGone(written.ProcessId) ? StrayStop.Of(StrayFate.AlreadyGone) : StrayStop.Refused(refused);
            }

            return WaitedOut(written.ProcessId) ? StrayStop.Of(StrayFate.Stopped) : StrayStop.Outlasted(patience);
        }
    }

    private bool WaitedOut(int processId)
    {
        Stopwatch waited = Stopwatch.StartNew();

        while (!isGone(processId))
        {
            if (waited.Elapsed >= patience)
            {
                return false;
            }

            Thread.Sleep(Glance);
        }

        return true;
    }

    internal static bool IsGone(int processId)
    {
        string record;

        try
        {
            record = File.ReadAllText($"/proc/{processId}/stat");
        }
        catch (Exception absent) when (absent is IOException or UnauthorizedAccessException)
        {
            return !Directory.Exists($"/proc/{processId}");
        }

        int afterName = record.LastIndexOf(')');

        if (afterName < 0 || afterName + 2 >= record.Length)
        {
            return false;
        }

        return record[afterName + 2] is 'Z' or 'X';
    }
}
