using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence;

public static class StoredText
{
    public static string Translate(string text, string from, string to)
        => throw new NotSupportedException(
            "Translating the characters of a stored text is the store's own work and stands here only to be translated into a query.");

    internal static void Declare(ModelBuilder modelBuilder)
        => modelBuilder
            .HasDbFunction(() => Translate(default!, default!, default!))
            .HasName("translate")
            .HasSchema("pg_catalog");
}
