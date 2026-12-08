using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence;

public static class StoredBytes
{
    public static int Of(string text)
        => throw new NotSupportedException(
            "Counting the bytes of a stored text is the store's own work and stands here only to be translated into a query.");

    internal static void Declare(ModelBuilder modelBuilder)
        => modelBuilder
            .HasDbFunction(() => Of(default!))
            .HasName("octet_length")
            .HasSchema("pg_catalog");
}
