using Carina.Domain.Encodings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Configurations;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class EncodeQualityMeasurementRepositoryTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime Noon = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly EncodeQualityCase OnTheCard = new(
        "6.1",
        EncodeEncoder.Nvenc,
        EncodeCodec.H265,
        EncodeResolution.AsSource,
        Deinterlace.EveryField);

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => ClearAsync();

    public async Task DisposeAsync()
    {
        await ClearAsync();
        await container.DisposeAsync();
    }

    [Fact(DisplayName = "a measurement is read back as it was written, whichever way it ended")]
    public async Task AMeasurementIsReadBackAsItWasWritten()
    {
        EncodeQualityMeasurement measured = EncodeQualityMeasurement.Measured(OnTheCard, Noon, SearchedEncodeQuality.Held(24));
        EncodeQualityMeasurement failed = EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddHours(1), EncodeQualityReason.ProgrammeFailed);
        EncodeQualityMeasurement sampleless = EncodeQualityMeasurement.NoSample(OnTheCard, Noon.AddHours(2));
        EncodeQualityMeasurement asked = EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddHours(3));

        await AddAsync(measured, failed, sampleless, asked);
        IReadOnlyList<EncodeQualityMeasurement> read = await ListAsync(OnTheCard);

        Assert.Equal([asked.Id, sampleless.Id, failed.Id, measured.Id], read.Select(each => each.Id));
        Assert.Equal(
            [EncodeQualityOutcome.Asked, EncodeQualityOutcome.NoSample, EncodeQualityOutcome.Failed, EncodeQualityOutcome.Measured],
            read.Select(each => each.Outcome));
        Assert.Equal(EncodeQualityReason.ProgrammeFailed, read[2].Reason);
        Assert.Equal([null, null, null], [read[0].Reason, read[1].Reason, read[3].Reason]);
        Assert.Equal(
            (measured.MeasuredAt, measured.Quantiser, measured.FirstDelta, measured.SecondDelta, measured.SizeRatio, measured.SecondsPerMinute),
            (read[3].MeasuredAt, read[3].Quantiser, read[3].FirstDelta, read[3].SecondDelta, read[3].SizeRatio, read[3].SecondsPerMinute));
        Assert.Equal(24, read[3].Quantiser);
        Assert.Equal(DateTimeKind.Utc, read[3].MeasuredAt.Kind);
        Assert.All(read, each => Assert.Equal(OnTheCard, each.Case));
    }

    [Fact(DisplayName = "a measurement that stayed below the baseline, and each reason a failure has, are read back in the word they were written with")]
    public async Task EveryReasonIsReadBackInItsWord()
    {
        EncodeQualityMeasurement below = EncodeQualityMeasurement.Measured(OnTheCard, Noon, SearchedEncodeQuality.Below());
        EncodeQualityMeasurement[] failures =
        [
            .. EncodeQualityReasons.OfAFailure.Select((reason, index) => EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddMinutes(index + 1), reason)),
        ];

        await AddAsync([below, .. failures]);
        IReadOnlyList<EncodeQualityMeasurement> read = await ListAsync(OnTheCard);

        Assert.Equal(
            [.. EncodeQualityReasons.OfAFailure.Reverse(), EncodeQualityReason.BelowTheBaseline],
            read.Select(each => each.Reason));
    }

    [Fact(DisplayName = "the last value measured for a shape is answered whatever version of the programme or revision of the arguments measured it, and never one of another shape or one that chose nothing")]
    public async Task TheLastValueMeasuredForAShapeIsAnsweredWhateverMeasuredIt()
    {
        EncodeQualityCase older = new("5.1", OnTheCard.Encoder, OnTheCard.Codec, OnTheCard.Resolution, OnTheCard.Deinterlace);
        EncodeQualityCase revised = OnTheCard with { Revision = 2 };
        EncodeQualityCase anotherShape = new(OnTheCard.FfmpegVersion, OnTheCard.Encoder, EncodeCodec.H264, OnTheCard.Resolution, OnTheCard.Deinterlace);

        EncodeQualityMeasurement? before = await LastOfTheShapeAsync(OnTheCard);
        await AddAsync(
            EncodeQualityMeasurement.Measured(older, Noon, SearchedEncodeQuality.Held(22)),
            EncodeQualityMeasurement.Measured(revised, Noon.AddHours(1), SearchedEncodeQuality.Held(27)),
            EncodeQualityMeasurement.Measured(anotherShape, Noon.AddHours(2), SearchedEncodeQuality.Held(30)),
            EncodeQualityMeasurement.Failed(OnTheCard, Noon.AddHours(3), EncodeQualityReason.NoReading),
            EncodeQualityMeasurement.Asked(OnTheCard, Noon.AddHours(4)));

        Assert.Null(before);
        Assert.Equal(27, (await LastOfTheShapeAsync(OnTheCard))?.Quantiser);
        Assert.Equal(30, (await LastOfTheShapeAsync(anotherShape))?.Quantiser);
        Assert.DoesNotContain(await ListAsync(OnTheCard), each => each.Outcome is EncodeQualityOutcome.Measured);
        Assert.Equal(revised, Assert.Single(await ListAsync(revised)).Case);
    }

    [Fact(DisplayName = "only the measurements of the case asked for are answered: another version, encoder, codec, size or undoing of fields is another case")]
    public async Task OnlyTheMeasurementsOfTheCaseAskedForAreAnswered()
    {
        EncodeQualityCase[] others =
        [
            new("7.0", OnTheCard.Encoder, OnTheCard.Codec, OnTheCard.Resolution, OnTheCard.Deinterlace),
            new(OnTheCard.FfmpegVersion, EncodeEncoder.Vaapi, OnTheCard.Codec, OnTheCard.Resolution, OnTheCard.Deinterlace),
            new(OnTheCard.FfmpegVersion, OnTheCard.Encoder, EncodeCodec.H264, OnTheCard.Resolution, OnTheCard.Deinterlace),
            new(OnTheCard.FfmpegVersion, OnTheCard.Encoder, OnTheCard.Codec, EncodeResolution.Hd, OnTheCard.Deinterlace),
            new(OnTheCard.FfmpegVersion, OnTheCard.Encoder, OnTheCard.Codec, OnTheCard.Resolution, Deinterlace.Leave),
        ];
        EncodeQualityMeasurement ours = EncodeQualityMeasurement.Measured(OnTheCard, Noon, SearchedEncodeQuality.Held(22));

        await AddAsync([ours, .. others.Select((other, index) => EncodeQualityMeasurement.Measured(other, Noon.AddMinutes(index + 1), SearchedEncodeQuality.Held(30)))]);

        Assert.Equal([ours.Id], (await ListAsync(OnTheCard)).Select(each => each.Id));
        Assert.All(others, other => Assert.Single(ListAsync(other).GetAwaiter().GetResult()));
    }

    [Theory(DisplayName = "the table itself refuses a row that says what no measurement can say")]
    [InlineData("codec = 'AV1'", EncodeQualityMeasurementConfiguration.VocabularyCheck)]
    [InlineData("resolution = 'Cinema'", EncodeQualityMeasurementConfiguration.VocabularyCheck)]
    [InlineData("deinterlace = 'Guess'", EncodeQualityMeasurementConfiguration.VocabularyCheck)]
    [InlineData("encoder = 'QuickSync'", EncodeQualityMeasurementConfiguration.VocabularyCheck)]
    [InlineData("ffmpeg_version = ''", EncodeQualityMeasurementConfiguration.VersionCheck)]
    [InlineData("quantiser = 17", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("quantiser = 35", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("quantiser = NULL", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("second_delta = NULL", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("first_delta = NULL", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("size_ratio = 0", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("size_ratio = NULL", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("seconds_per_minute = NULL", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("seconds_per_minute = -1", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("outcome = 'Failed', reason = 'NoReading'", EncodeQualityMeasurementConfiguration.ResultCheck)]
    [InlineData("reason = 'ProgrammeFailed'", EncodeQualityMeasurementConfiguration.ReasonCheck)]
    [InlineData("reason = 'OutputRootNotHeld'", EncodeQualityMeasurementConfiguration.ReasonCheck)]
    [InlineData("reason = 'something in free words'", EncodeQualityMeasurementConfiguration.ReasonCheck)]
    [InlineData("revision = 0", EncodeQualityMeasurementConfiguration.RevisionCheck)]
    public async Task TheTableItselfRefusesARowNoMeasurementCanSay(string assignment, string refusedBy)
    {
        await AddAsync(EncodeQualityMeasurement.Measured(OnTheCard, Noon, SearchedEncodeQuality.Held(24)));

        Assert.Equal(
            refusedBy,
            (await Assert.ThrowsAsync<PostgresException>(
                () => RunAsync($"UPDATE {EncodeQualityMeasurementConfiguration.TableName} SET {assignment}"))).ConstraintName);
    }

    [Theory(DisplayName = "the table itself refuses a failure that gives no reason, or one that is not a failure's")]
    [InlineData("NULL")]
    [InlineData("' '")]
    [InlineData("'BelowTheBaseline'")]
    [InlineData("'ProgrammeVersionUnread'")]
    public async Task TheTableItselfRefusesAFailureThatGivesNoReason(string reason)
    {
        await AddAsync(EncodeQualityMeasurement.Failed(OnTheCard, Noon, EncodeQualityReason.ProgrammeFailed));

        Assert.Equal(
            EncodeQualityMeasurementConfiguration.ReasonCheck,
            (await Assert.ThrowsAsync<PostgresException>(
                () => RunAsync($"UPDATE {EncodeQualityMeasurementConfiguration.TableName} SET reason = {reason}"))).ConstraintName);
    }

    [Theory(DisplayName = "the table itself refuses a reason on a row that only asks or found no sample")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheTableItselfRefusesAReasonWhereNothingWasTried(bool asked)
    {
        await AddAsync(asked ? EncodeQualityMeasurement.Asked(OnTheCard, Noon) : EncodeQualityMeasurement.NoSample(OnTheCard, Noon));

        Assert.Equal(
            EncodeQualityMeasurementConfiguration.ReasonCheck,
            (await Assert.ThrowsAsync<PostgresException>(
                () => RunAsync($"UPDATE {EncodeQualityMeasurementConfiguration.TableName} SET reason = 'NoReading'"))).ConstraintName);
    }

    private async Task AddAsync(params EncodeQualityMeasurement[] measurements)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();
        IEncodeQualityMeasurementRepository repository = writing.ServiceProvider.GetRequiredService<IEncodeQualityMeasurementRepository>();

        foreach (EncodeQualityMeasurement measurement in measurements)
        {
            await repository.AddAsync(measurement, Cancel);
        }
    }

    private async Task<IReadOnlyList<EncodeQualityMeasurement>> ListAsync(EncodeQualityCase measured)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<IEncodeQualityMeasurementRepository>().ListNewestFirstAsync(measured, Cancel);
    }

    private async Task<EncodeQualityMeasurement?> LastOfTheShapeAsync(EncodeQualityCase shape)
    {
        await using AsyncServiceScope reading = container.CreateAsyncScope();

        return await reading.ServiceProvider.GetRequiredService<IEncodeQualityMeasurementRepository>().LastMeasuredOfTheShapeAsync(shape, Cancel);
    }

    private async Task RunAsync(string sql)
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.ExecuteSqlRawAsync(sql, Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope scope = container.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<CarinaDbContext>().Set<EncodeQualityMeasurement>().ExecuteDeleteAsync(Cancel);
    }
}
