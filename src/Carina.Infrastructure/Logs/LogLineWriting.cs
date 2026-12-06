namespace Carina.Infrastructure.Logs;

internal static class LogLineWriting
{
    private static readonly AsyncLocal<bool> Underway = new();

    public static bool IsUnderway => Underway.Value;

    public static async Task RunAsync(Func<Task> write)
    {
        Underway.Value = true;

        await write();
    }
}
