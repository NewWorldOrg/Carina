using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Carina.Infrastructure.Segments;

public sealed record ThreadLowering(int? Nice, string Reason, Exception? Cause = null)
{
    public static ThreadLowering To(int nice) => new(nice, string.Empty);

    public static ThreadLowering Refused(string reason, Exception? cause = null) => new(null, reason, cause);
}

public sealed class LowestPriorityScheduler : TaskScheduler, IDisposable
{
    public const int LowestNice = 19;

    private const int ThisProcess = 0;

    private readonly BlockingCollection<Task> queued = [];

    private readonly TaskCompletionSource<ThreadLowering> lowered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly Thread thread;

    private long ran;

    public LowestPriorityScheduler()
    {
        thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "lowest priority",
            Priority = ThreadPriority.Lowest,
        };
        thread.Start();
    }

    public Task<ThreadLowering> Lowered => lowered.Task;

    public long Ran => Interlocked.Read(ref ran);

    public override int MaximumConcurrencyLevel => 1;

    public Task<T> Run<T>(Func<T> work, CancellationToken cancellationToken)
        => Task.Factory.StartNew(work, cancellationToken, TaskCreationOptions.DenyChildAttach, this);

    public void Dispose() => queued.CompleteAdding();

    protected override void QueueTask(Task task) => queued.Add(task);

    protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued)
        => Thread.CurrentThread == thread && Execute(task);

    protected override IEnumerable<Task> GetScheduledTasks() => queued.ToArray();

    private void Run()
    {
        lowered.SetResult(LowerThisThread());

        foreach (Task task in queued.GetConsumingEnumerable())
        {
            Execute(task);
        }
    }

    private bool Execute(Task task)
    {
        Interlocked.Increment(ref ran);

        return TryExecuteTask(task);
    }

    private static ThreadLowering LowerThisThread()
    {
        if (!OperatingSystem.IsLinux())
        {
            return ThreadLowering.Refused("the nice value of one thread is set only on Linux, and this is not Linux");
        }

        try
        {
            if (SetPriority(ThisProcess, ThreadId(), LowestNice) == 0)
            {
                return ThreadLowering.To(LowestNice);
            }

            int errno = Marshal.GetLastPInvokeError();

            return ThreadLowering.Refused($"setpriority was refused with errno {errno} ({Marshal.GetPInvokeErrorMessage(errno)})");
        }
        catch (Exception failure) when (failure is DllNotFoundException or EntryPointNotFoundException)
        {
            return ThreadLowering.Refused("setpriority could not be called in libc", failure);
        }
    }

    [DllImport("libc", EntryPoint = "setpriority", SetLastError = true)]
    private static extern int SetPriority(int which, int who, int value);

    [DllImport("libc", EntryPoint = "gettid")]
    private static extern int ThreadId();
}
