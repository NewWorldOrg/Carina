using Carina.Domain.Base;
using Carina.Domain.Channels;
using Carina.Domain.Programmes;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Segments;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Infra.Segments;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class LearningRecordsTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private readonly ServiceProvider container = database.Infrastructure();

    private readonly RecordingId recording = RecordingId.New();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using (CarinaDbContext context = database.Open())
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM segment_learning_data WHERE recording_id = {recording.Value}");
            await context.Database.ExecuteSqlInterpolatedAsync($"DELETE FROM segment_extraction WHERE recording_id = {recording.Value}");
        }

        await container.DisposeAsync();
    }

    [Fact(DisplayName = "a change that meets a row another writer moved after it was read is made again on the row as it stands")]
    public async Task AChangeThatMeetsAMovedRowIsMadeAgain()
    {
        LearningRecords records = container.GetRequiredService<LearningRecords>();
        LearningDataGap gap = new(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(30));
        int attempts = 0;

        await records.AddAsync(LearningExtraction.Following(recording, Copy(), ExtractionVersion.Current, Noon), Cancel);

        ExtractionChange change = await records.ChangeAsync(
            recording,
            record =>
            {
                if (++attempts is 1)
                {
                    MovedElsewhere(recording, gap);
                }

                record.Reached(TimeSpan.FromSeconds(600), Noon.AddMinutes(10));

                return true;
            },
            Cancel);

        LearningExtraction? kept = await records.FindAsync(recording, Cancel);

        Assert.Equal(ExtractionChange.Written, change);
        Assert.Equal(2, attempts);
        Assert.NotNull(kept);
        Assert.Equal(TimeSpan.FromSeconds(600), kept.ReadThrough);
        Assert.Equal([gap], kept.Gaps);
    }

    [Fact(DisplayName = "a follow's chunks, its sound, its gaps and how far it read are kept, and it ends done")]
    public async Task AFollowsChunksAndProgressAreKeptAndItEndsDone()
    {
        LearningRecords records = container.GetRequiredService<LearningRecords>();
        ExtractionSound sound = new(0, TimeSpan.FromMilliseconds(-33));
        LearningDataGap[] gaps =
        [
            new(TimeSpan.FromSeconds(12.03), TimeSpan.FromSeconds(30)),
            new(TimeSpan.FromSeconds(301), TimeSpan.FromSeconds(302.5)),
        ];

        await records.AddAsync(LearningExtraction.Following(recording, Copy(), ExtractionVersion.Current, Noon), Cancel);
        await records.KeepAsync(recording, [Chunk(0), Chunk(1)], ExtractionVersion.Current, Noon.AddMinutes(20), Cancel);
        await records.ChangeAsync(
            recording,
            record =>
            {
                record.Opened(sound, Noon.AddMinutes(20));
                record.Missed(gaps[0], Noon.AddMinutes(20));
                record.Missed(gaps[1], Noon.AddMinutes(20));
                record.Reached(TimeSpan.FromSeconds(1200), Noon.AddMinutes(20));

                return true;
            },
            Cancel);
        await records.ChangeAsync(
            recording,
            record =>
            {
                record.Reached(TimeSpan.FromSeconds(1234.5), Noon.AddMinutes(21));
                record.Finish(Noon.AddMinutes(21));

                return true;
            },
            Cancel);

        LearningExtraction? kept = await records.FindAsync(recording, Cancel);
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        int rows = await scope.ServiceProvider.GetRequiredService<ILearningDataRepository>().CountAsync(recording, Cancel);

        Assert.NotNull(kept);
        Assert.Equal(
            (LearningExtractionState.Done, TimeSpan.FromSeconds(1234.5), sound),
            (kept.State, kept.ReadThrough, kept.Sound));
        Assert.Equal(gaps, kept.Gaps);
        Assert.Equal(2 * LearningDataChunk.Kinds.Count, rows);
    }

    [Fact(DisplayName = "BR-CD-038: parts that break off halfway leave everything as it was kept before")]
    public async Task PartsThatBreakOffHalfwayLeaveWhatWasKept()
    {
        LearningRecords records = container.GetRequiredService<LearningRecords>();
        await records.KeepPartsAsync(recording, [Lines(0, CaptionLineKind.Words), Lines(1, CaptionLineKind.Words)], ExtractionVersion.Current, Noon, Cancel);
        (CaptionLineKind Kind, DateTime At)[] before = await KeptAsync(0, 1);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => records.KeepPartsAsync(
            recording,
            [Lines(0, CaptionLineKind.SongMark), null!],
            ExtractionVersion.Current,
            Noon.AddMinutes(5),
            Cancel));

        Assert.Equal([CaptionLineKind.Words, CaptionLineKind.Words], before.Select(line => line.Kind));
        Assert.Equal(before, await KeptAsync(0, 1));
    }

    [Fact(DisplayName = "BR-CD-038: of two that keep the parts of one recording at once each keeps all of them or none, and what is left is never a mixture")]
    public async Task TwoThatKeepAtOnceLeaveNoMixture()
    {
        LearningRecords records = container.GetRequiredService<LearningRecords>();
        int[] chunks = [.. Enumerable.Range(0, 12)];

        await Task.WhenAll(Enumerable.Range(0, 8).Select(writer => records.KeepPartsAsync(
            recording,
            [.. chunks.Select(chunk => Lines(chunk, writer % 2 is 0 ? CaptionLineKind.Words : CaptionLineKind.SongMark))],
            ExtractionVersion.Current,
            Noon.AddMinutes(writer),
            Cancel)));

        (CaptionLineKind Kind, DateTime At)[] kept = await KeptAsync(chunks);
        Assert.Equal(chunks.Length, kept.Length);
        Assert.Single(kept.Distinct());
    }

    private static LearningDataPart Lines(int chunk, CaptionLineKind kind)
        => LearningDataPart.OfCaptionLines(chunk, [new CaptionLineStart(LearningData.ChunkStarts(chunk), kind)]);

    private async Task<(CaptionLineKind Kind, DateTime At)[]> KeptAsync(params int[] chunks)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        ILearningDataRepository data = scope.ServiceProvider.GetRequiredService<ILearningDataRepository>();
        List<(CaptionLineKind Kind, DateTime At)> kept = [];

        foreach (int chunk in chunks)
        {
            LearningDataBlock? block = await data.FindAsync(recording, LearningDataKind.CaptionLines, chunk, Cancel);

            Assert.NotNull(block);
            Assert.True(block.TryRead(out LearningDataPart? part));
            kept.Add((part.CaptionLines[0].Kind, block.WrittenAt));
        }

        return [.. kept];
    }

    private void MovedElsewhere(RecordingId recording, LearningDataGap gap)
    {
        using IServiceScope scope = container.CreateScope();
        ILearningExtractionRepository elsewhere = scope.ServiceProvider.GetRequiredService<ILearningExtractionRepository>();
        LearningExtraction moved = elsewhere.FindAsync(recording, Cancel).GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("The record that was just written is not there.");

        moved.Missed(gap, Noon.AddMinutes(5));
        elsewhere.SaveAsync(moved, Cancel).GetAwaiter().GetResult();
    }

    private static ProgrammeCopy Copy()
        => new(
            new NetworkId(40_002),
            new ServiceId(60_002),
            Noon.AddMinutes(-5),
            Noon.AddMinutes(25),
            Noon.AddMinutes(-6),
            "架空の番組",
            [new ProgrammeGenre(7, 0)],
            [],
            null,
            AudioMode.Stereo,
            null);

    private static LearningDataChunk Chunk(int index)
        => LearningDataChunk.Of(
            index,
            FrameClock.Of(30000, 1001, LearningData.ChunkStarts(index)),
            [1u, 2u, 3u],
            [40, 41, 42],
            [],
            [new FrameLight(90, 3)],
            []);
}
