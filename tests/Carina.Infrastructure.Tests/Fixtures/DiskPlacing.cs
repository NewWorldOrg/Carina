using Carina.Domain.Driver;
using Carina.Domain.DriverStatus;
using Carina.Infrastructure.Recordings;
using Carina.TestSupport;

using Puppis.Contracts;

namespace Carina.Infrastructure.Tests.Fixtures.Recordings;

internal static class DiskPlacing
{
    public static DiskPrecheckService Service(
        IDriverClient driver,
        TimeProvider clock,
        IDriverStatusReader? status = null,
        RecordingSettings? settings = null)
        => new(
            new StorageMonitor(driver, clock, StorageMonitorSettings.Default),
            status ?? new HeldDriverObservation(),
            settings ?? RecordingTickFixture.Settings);

    public static HeldDriverObservation ADriverThatChoosesDisks()
        => new() { Current = Hello(DriverCapabilities.Recording, DriverCapabilities.RecordingDisks) };

    public static HeldDriverObservation ADriverFromBeforeDisksWereChosen()
        => new() { Current = Hello(DriverCapabilities.Recording) };

    public static StorageRootDto Room(string name, long free, long total = 8_000_000_000_000L, bool writable = true)
        => new() { Name = name, FreeBytes = free, TotalBytes = total, Writable = writable };

    private static DriverObservation Hello(params string[] capabilities)
        => DriverObservation.Of(new DriverHello(DriverProtocol.Version, "made-up-instance", capabilities), []);
}
