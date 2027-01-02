using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Configurations;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Segments;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class SegmentSettingsRepositoryTests(RepositoryDatabase database) : IAsyncLifetime
{
    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await container.DisposeAsync();

    private static readonly DateTime Noon = new(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    [Fact(DisplayName = "a database where nobody has changed the threshold holds no row at all")]
    public async Task ADatabaseNobodyHasChangedHoldsNoRow()
    {
        await ClearAsync();

        await using AsyncServiceScope scope = container.CreateAsyncScope();

        Assert.Null(await Settings(scope).ReadAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CV-002: a threshold is read back as it was written, one never changed included, and setting it again keeps one row")]
    public async Task AThresholdIsReadBackAndSettingItAgainKeepsOneRow()
    {
        await ClearAsync();

        await SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.70, null));
        SegmentSettings? unchanged = await ReadAsync();
        await SaveAsync(SegmentSettingsStanding.Over(unchanged).Set(0.65, Noon)!);
        await SaveAsync(SegmentSettingsStanding.Over(await ReadAsync()).Set(0.8, Noon.AddHours(3))!);

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext reading = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        SegmentSettings? held = await Settings(scope).ReadAsync(Cancel);

        Assert.Equal((0.70, (DateTime?)null), (unchanged!.SkipThreshold, unchanged.SkipThresholdChangedAt));
        Assert.Equal((SegmentSettings.TheOnlyRow, 0.8, (DateTime?)Noon.AddHours(3)), (held!.Id, held.SkipThreshold, held.SkipThresholdChangedAt));
        Assert.Equal(1, await reading.Set<SegmentSettings>().CountAsync(Cancel));
    }

    [Fact(DisplayName = "BR-CD-039: the speech model chosen is read back as it was written, is null while nobody has chosen, and stays when the threshold moves")]
    public async Task TheSpeechModelChosenIsReadBack()
    {
        await ClearAsync();

        await SaveAsync(SegmentSettingsStanding.Unset.Set(0.65, Noon)!);
        SegmentSettings? nobody = await ReadAsync();
        await SaveAsync(SegmentSettingsStanding.Over(nobody).Choose(new SpeechModelId("second"), MadeUpSpeechModels.Both())!);
        SegmentSettings? chosen = await ReadAsync();
        await SaveAsync(SegmentSettingsStanding.Over(chosen).Set(0.8, Noon.AddHours(3))!);
        SegmentSettings? moved = await ReadAsync();

        Assert.Null(nobody!.SpeechModel);
        Assert.Equal((new SpeechModelId("second"), 0.65, (DateTime?)Noon), (chosen!.SpeechModel, chosen.SkipThreshold, chosen.SkipThresholdChangedAt));
        Assert.Equal((new SpeechModelId("second"), 0.8, (DateTime?)Noon.AddHours(3)), (moved!.SpeechModel, moved.SkipThreshold, moved.SkipThresholdChangedAt));
    }

    [Theory(DisplayName = "BR-CD-039: a row naming a speech model this version does not know is read, and the standard model stands for it")]
    [InlineData("a model of a later version")]
    [InlineData("")]
    public async Task ARowNamingAnUnknownSpeechModelIsRead(string written)
    {
        await ClearAsync();
        await RunAsync($"INSERT INTO {SegmentSettingsConfiguration.TableName} (id, skip_threshold, speech_model) VALUES (1, 0.80, '{written}')");

        SegmentSettingsStanding held = SegmentSettingsStanding.Over(await ReadAsync());

        Assert.Equal((0.8, written), (held.SkipThreshold, held.SpeechModel!.Value));
        Assert.Same(MadeUpSpeechModels.First, new SpeechModels([MadeUpSpeechModels.First, MadeUpSpeechModels.Second]).Chosen(held.SpeechModel));
    }

    [Fact(DisplayName = "BR-CV-002: a change of the settings holds its turn until its transaction ends, so a change made at the same time reads it")]
    public async Task AChangeHoldsItsTurnSoTheNextReadsIt()
    {
        await ClearAsync();
        await using AsyncServiceScope firstScope = container.CreateAsyncScope();
        await using AsyncServiceScope secondScope = container.CreateAsyncScope();
        CarinaDbContext first = firstScope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        CarinaDbContext second = secondScope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await using IDbContextTransaction holding = await first.Database.BeginTransactionAsync(Cancel);
        ISegmentSettingsRepository earlier = Settings(firstScope);
        await earlier.TakeTurnAsync(Cancel);
        SegmentSettingsStanding before = SegmentSettingsStanding.Over(await earlier.ReadAsync(Cancel));
        double? seenByTheLater = null;

        Task moving = Task.Run(
            async () =>
            {
                await using IDbContextTransaction waiting = await second.Database.BeginTransactionAsync(Cancel);
                ISegmentSettingsRepository later = Settings(secondScope);
                await later.TakeTurnAsync(Cancel);
                SegmentSettingsStanding seen = SegmentSettingsStanding.Over(await later.ReadAsync(Cancel));
                seenByTheLater = seen.SkipThreshold;
                await later.SaveAsync(seen.Set(0.8, Noon.AddMinutes(1))!, Cancel);
                await waiting.CommitAsync(Cancel);
            },
            Cancel);

        Assert.NotSame(moving, await Task.WhenAny(moving, Task.Delay(TimeSpan.FromMilliseconds(300), Cancel)));

        await earlier.SaveAsync(before.Set(0.65, Noon)!, Cancel);
        await holding.CommitAsync(Cancel);
        await moving.WaitAsync(TimeSpan.FromSeconds(10), Cancel);

        SegmentSettings? held = await ReadAsync();
        Assert.Equal(0.65, seenByTheLater);
        Assert.Equal((0.8, (DateTime?)Noon.AddMinutes(1)), (held!.SkipThreshold, held.SkipThresholdChangedAt));
    }

    [Fact(DisplayName = "the table itself refuses a second row")]
    public async Task TheTableItselfRefusesASecondRow()
    {
        await ClearAsync();
        await SaveAsync(SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.65, Noon));

        PostgresException refusal = await Assert.ThrowsAsync<PostgresException>(
            () => RunAsync($"INSERT INTO {SegmentSettingsConfiguration.TableName} (id, skip_threshold) VALUES (2, 0.70)"));

        Assert.Equal(SegmentSettingsConfiguration.SingleRowCheck, refusal.ConstraintName);
    }

    [Fact(DisplayName = "hands setting the threshold at once on a table that holds no row all get through, and one of them stands")]
    public async Task HandsSettingAtOnceAllGetThroughAndOneOfThemStands()
    {
        await ClearAsync();

        const int Hands = 8;
        using var gate = new Barrier(Hands);
        SegmentSettings[] setting =
        [
            .. Enumerable.Range(0, Hands).Select(hand => SegmentSettings.Rehydrate(SegmentSettings.TheOnlyRow, 0.50 + (0.05 * hand), Noon.AddMinutes(hand))),
        ];

        await Task.WhenAll(setting.Select(settings => Task.Run(async () =>
        {
            await using AsyncServiceScope scope = container.CreateAsyncScope();
            CarinaDbContext writing = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
            await writing.Database.OpenConnectionAsync(Cancel);
            gate.SignalAndWait(Cancel);

            await Settings(scope).SaveAsync(settings, Cancel);
        })));

        await using AsyncServiceScope scope = container.CreateAsyncScope();
        CarinaDbContext reading = scope.ServiceProvider.GetRequiredService<CarinaDbContext>();
        SegmentSettings? held = await Settings(scope).ReadAsync(Cancel);

        Assert.NotNull(held);
        Assert.Equal(1, await reading.Set<SegmentSettings>().CountAsync(Cancel));
        Assert.Contains(
            (Math.Round(held.SkipThreshold, 2), held.SkipThresholdChangedAt),
            setting.Select(settings => (Math.Round(settings.SkipThreshold, 2), settings.SkipThresholdChangedAt)));
    }

    private async Task SaveAsync(SegmentSettings settings)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await Settings(scope).SaveAsync(settings, Cancel);
    }

    private async Task<SegmentSettings?> ReadAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();

        return await Settings(scope).ReadAsync(Cancel);
    }

    private async Task RunAsync(string sql)
    {
        await using CarinaDbContext running = database.Open();
        await running.Database.ExecuteSqlRawAsync(sql, Cancel);
    }

    private async Task ClearAsync()
    {
        await using CarinaDbContext clearing = database.Open();
        await clearing.Set<SegmentSettings>().ExecuteDeleteAsync(Cancel);
    }

    private static ISegmentSettingsRepository Settings(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ISegmentSettingsRepository>();
}
