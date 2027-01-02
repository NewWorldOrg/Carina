using Carina.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

using static Carina.Infrastructure.Tests.Fixtures.Persistence.CarinaModel;

namespace Carina.Infrastructure.Tests.Unit.Infra.Persistence;

[Trait("Category", "Unit")]
public sealed class RecordingConfigurationTests
{
    private const string Ledger = "recording";

    private static readonly IReadOnlyList<string> WhatItMustNotPointAt =
    [
        "broadcast_service",
        "candidate_channel",
        "programme",
    ];

    private static IEntityType TableOf(CarinaDbContext context, string table)
        => context.Model.GetEntityTypes().Single(entityType => entityType.GetTableName() == table);

    [Fact(DisplayName = "the ledger declares no foreign key at all")]
    public void TheLedgerDeclaresNoForeignKeyAtAll()
    {
        using CarinaDbContext context = Context();

        Assert.Empty(TableOf(context, Ledger)
            .GetForeignKeys()
            .Select(key => $"{Ledger} -> {key.PrincipalEntityType.GetTableName()}")
            .Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "rebuilding the guide or dropping a channel definition drags no recording away")]
    public void RebuildingTheGuideOrDroppingAChannelDefinitionDragsNoRecordingAway()
    {
        using CarinaDbContext context = Context();

        Assert.Equal(
            ["recording_move -> recording"],
            context.Model
                .GetEntityTypes()
                .SelectMany(entityType => entityType.GetForeignKeys())
                .Where(key => key.DeclaringEntityType.GetTableName() == Ledger
                    || key.PrincipalEntityType.GetTableName() == Ledger)
                .Select(key => $"{key.DeclaringEntityType.GetTableName()} -> {key.PrincipalEntityType.GetTableName()}")
                .Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "the one key that points at the ledger is the move of a recording, which goes when its recording goes")]
    public void TheOneKeyThatPointsAtTheLedgerIsTheMoveOfARecording()
    {
        using CarinaDbContext context = Context();

        IForeignKey key = Assert.Single(TableOf(context, "recording_move").GetForeignKeys());

        Assert.Equal(
            (Ledger, DeleteBehavior.Cascade, "recording_id"),
            (key.PrincipalEntityType.GetTableName(), key.DeleteBehavior, Assert.Single(key.Properties).GetColumnName()));
    }

    [Fact(DisplayName = "the three tables it must not point at are in the model, for the rule to have weighed them")]
    public void TheThreeTablesItMustNotPointAtAreInTheModel()
    {
        using CarinaDbContext context = Context();

        IReadOnlyList<string> tables = [.. context.Model
            .GetEntityTypes()
            .Select(entityType => entityType.GetTableName() ?? string.Empty)];

        Assert.Contains(Ledger, tables, StringComparer.Ordinal);

        foreach (string table in WhatItMustNotPointAt)
        {
            Assert.Contains(table, tables, StringComparer.Ordinal);
        }
    }

    [Fact(DisplayName = "what the ledger keeps of the guide is a copy it took, not a key it holds")]
    public void WhatTheLedgerKeepsOfTheGuideIsACopyItTook()
    {
        using CarinaDbContext context = Context();

        IReadOnlyList<string> columns = [.. TableOf(context, Ledger)
            .GetProperties()
            .Select(property => property.GetColumnName())];

        Assert.Contains("network_id", columns, StringComparer.Ordinal);
        Assert.Contains("service_id", columns, StringComparer.Ordinal);
        Assert.Contains("event_id", columns, StringComparer.Ordinal);
        Assert.Contains("programme_start_at", columns, StringComparer.Ordinal);
        Assert.Contains("snapshot_name", columns, StringComparer.Ordinal);
    }
}
