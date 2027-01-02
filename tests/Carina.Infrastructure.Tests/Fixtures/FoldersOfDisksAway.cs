using Carina.Infrastructure.Tests.Fixtures.Integrity;

namespace Carina.Infrastructure.Tests.Fixtures;

public enum FolderOfADiskAway
{
    Missing,
    Empty,
    HoldingAnotherDisksFiles,
}

internal static class FoldersOfDisksAway
{
    public static string Of(TempTree disks, string name, FolderOfADiskAway folder)
    {
        TempTree left = folder switch
        {
            FolderOfADiskAway.Empty => disks.HoldingDirectory(name),
            FolderOfADiskAway.HoldingAnotherDisksFiles => disks.Holding($"{name}/another-disks.ts", 16),
            _ => disks,
        };

        return left.Under(name);
    }
}
