using Carina.Domain.Encodings;
using Carina.Domain.Machines;
using Carina.Domain.Recordings;
using Carina.Infrastructure.Persistence;
using Carina.Infrastructure.Persistence.Repositories;
using Carina.TestSupport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Carina.Infrastructure.Tests.DbIntegration.Domain.Encodings;

[Collection(RepositoryDatabaseCollection.Name)]
[Trait("Category", "DbIntegration")]
public sealed class EncodeSetDomainServiceTests(RepositoryDatabase database) : IAsyncLifetime
{
    private static readonly DateTime At = new(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

    private static readonly CancellationToken Cancel = CancellationToken.None;

    private static readonly EncodeSetGround Ground = new(
        MachineCapabilities.Of(
            CardStanding.Usable,
            [Faculty.EncodeH264OnTheProcessor, Faculty.EncodeH264OnTheCard, Faculty.EncodeH265OnTheCard],
            string.Empty),
        CardKind.Vaapi,
        [new OutputRoot("encodes"), new OutputRoot("spare")]);

    private static readonly EncodeSetGround OnTheCard = Ground with { Prefer = EncodeEncoder.Vaapi };

    private static readonly EncodeSetDraft NothingAsked = new(null, null, null, null, null);

    private readonly ServiceProvider container = database.Infrastructure();

    public Task InitializeAsync() => ClearAsync();

    public async Task DisposeAsync() => await container.DisposeAsync();

    [Fact(DisplayName = "settling the set keeps it in the row and writes the one profile and the one destination that say the same")]
    public async Task SettlingTheSetWritesTheRowAndTheRowsThatSayTheSame()
    {
        EncodeSetSettling settled = await SettleAsync(NothingAsked with { Codec = EncodeCodec.H265, Encoder = EncodeEncoderChoice.Vaapi, OutputRoot = "spare" });

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EncodeAutoRun? row = await reading.ServiceProvider.GetRequiredService<IEncodeAutoRunRepository>().ReadAsync(Cancel);
        EncodeProfile profile = Assert.Single(await Profiles(reading).ListAsync(Cancel));
        EncodeDestination destination = Assert.Single(await Destinations(reading).ListAsync(Cancel));
        Assert.Empty(settled.Refusals);
        Assert.Equal(
            new EncodeSetChosen(EncodeCodec.H265, EncodeEncoderChoice.Vaapi, EncodeResolution.AsSource, Deinterlace.EveryField, new OutputRoot("spare")),
            Assert.IsType<EncodeAutoRun>(row).Chosen);
        Assert.Equal(EncodeCodec.H265, profile.Codec);
        Assert.Equal((new OutputRoot("spare"), profile.Id), (destination.OutputRoot, destination.DefaultProfileId));
    }

    [Fact(DisplayName = "BR-ED2-015: changing the set retires the rows that stood and leaves one profile and one destination offered")]
    public async Task ChangingTheSetRetiresTheRowsThatStood()
    {
        await SettleAsync(NothingAsked);
        await SettleAsync(NothingAsked with { Resolution = EncodeResolution.Hd });
        await SettleAsync(NothingAsked with { OutputRoot = "spare" });

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<EncodeProfile> profiles = await Profiles(reading).ListAsync(Cancel);
        IReadOnlyList<EncodeDestination> destinations = await Destinations(reading).ListAsync(Cancel);
        EncodeProfile offered = Assert.Single(profiles, profile => !profile.IsRetired);
        EncodeDestination standing = Assert.Single(destinations, destination => !destination.IsRetired);
        Assert.Equal(2, profiles.Count);
        Assert.Equal(3, destinations.Count);
        Assert.Equal(EncodeResolution.Hd, offered.Resolution);
        Assert.Equal((new OutputRoot("spare"), offered.Id), (standing.OutputRoot, standing.DefaultProfileId));
    }

    [Fact(DisplayName = "a save that fails while its destination is written leaves the row, the profiles and the destinations as they stood")]
    public async Task ASaveThatFailsPartWayLeavesEverythingAsItStood()
    {
        await SettleAsync(NothingAsked);

        await using ServiceProvider broken = database.Infrastructure(replace =>
        {
            replace.AddScoped<EncodeDestinationRepository>();
            replace.AddScoped<IEncodeDestinationRepository>(provider
                => new DestinationsThatCannotBeWritten(provider.GetRequiredService<EncodeDestinationRepository>()));
        });

        await using (AsyncServiceScope failing = broken.CreateAsyncScope())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Sets(failing).SettleAsync(
                new EncodeSetAsked(false, 5, NothingAsked with { Resolution = EncodeResolution.Hd, OutputRoot = "spare" }),
                Ground,
                At.AddHours(1),
                Cancel));
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EncodeAutoRun row = Assert.IsType<EncodeAutoRun>(
            await reading.ServiceProvider.GetRequiredService<IEncodeAutoRunRepository>().ReadAsync(Cancel));
        EncodeProfile profile = Assert.Single(await Profiles(reading).ListAsync(Cancel));
        EncodeDestination destination = Assert.Single(await Destinations(reading).ListAsync(Cancel));
        Assert.Equal((true, 2, At), (row.Automatically, row.MostCores, row.UpdatedAt));
        Assert.Equal((EncodeResolution.AsSource, new OutputRoot("encodes")), (row.Resolution, row.OutputRoot));
        Assert.False(profile.IsRetired);
        Assert.Equal(EncodeResolution.AsSource, profile.Resolution);
        Assert.False(destination.IsRetired);
    }

    [Fact(DisplayName = "hands settling the same set at once on a machine that holds no rows write its profile and its destination once")]
    public async Task HandsSettlingTheSameSetAtOnceWriteItsRowsOnce()
    {
        const int Hands = 8;
        using var gate = new Barrier(Hands);

        await Task.WhenAll(Enumerable.Range(0, Hands).Select(_ => Task.Run(async () =>
        {
            await using AsyncServiceScope writing = container.CreateAsyncScope();
            await writing.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.OpenConnectionAsync(Cancel);
            gate.SignalAndWait(Cancel);

            await Sets(writing).SettleAsync(new EncodeSetAsked(true, 2, NothingAsked with { Resolution = EncodeResolution.Hd }), Ground, At, Cancel);
        })));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        Assert.Single(await Profiles(reading).ListAsync(Cancel));
        Assert.Single(await Destinations(reading).ListAsync(Cancel));
    }

    [Fact(DisplayName = "hands settling different sets at once leave the row and the one profile and destination offered saying the same thing")]
    public async Task HandsSettlingDifferentSetsAtOnceLeaveTheRowAndTheRowsAgreeing()
    {
        EncodeResolution[] asked = [EncodeResolution.AsSource, EncodeResolution.FullHd, EncodeResolution.Hd];
        const int Hands = 9;
        using var gate = new Barrier(Hands);

        await Task.WhenAll(Enumerable.Range(0, Hands).Select(hand => Task.Run(async () =>
        {
            await using AsyncServiceScope writing = container.CreateAsyncScope();
            await writing.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.OpenConnectionAsync(Cancel);
            gate.SignalAndWait(Cancel);

            await Sets(writing).SettleAsync(
                new EncodeSetAsked(true, 2, NothingAsked with { Resolution = asked[hand % asked.Length], OutputRoot = hand % 2 is 0 ? "encodes" : "spare" }),
                Ground,
                At.AddMinutes(hand),
                Cancel);
        })));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EncodeAutoRun row = Assert.IsType<EncodeAutoRun>(
            await reading.ServiceProvider.GetRequiredService<IEncodeAutoRunRepository>().ReadAsync(Cancel));
        EncodeProfile offered = Assert.Single(await Profiles(reading).ListAsync(Cancel), profile => !profile.IsRetired);
        EncodeDestination standing = Assert.Single(await Destinations(reading).ListAsync(Cancel), destination => !destination.IsRetired);
        Assert.Equal(row.Resolution, offered.Resolution);
        Assert.Equal(row.OutputRoot, standing.OutputRoot);
        Assert.Equal(offered.Id, standing.DefaultProfileId);
    }

    [Fact(DisplayName = "a measured quality is written with the profile that encodes at it, and the profile that stood is retired with its value untouched")]
    public async Task AMeasuredQualityIsWrittenWithTheProfileThatEncodesAtIt()
    {
        await using AsyncServiceScope queueing = container.CreateAsyncScope();
        EncodeSetAgreement before = Assert.IsType<EncodeSetAgreement>(await Sets(queueing).AgreeAsync(OnTheCard, At, Cancel));

        await using (AsyncServiceScope measuring = container.CreateAsyncScope())
        {
            await Sets(measuring).MeasuredAsync(
                EncodeQualityMeasurement.Measured(Measured(), At.AddHours(1), SearchedEncodeQuality.Held(23)),
                OnTheCard,
                At.AddHours(1),
                Cancel);
        }

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<EncodeProfile> profiles = await Profiles(reading).ListAsync(Cancel);
        EncodeProfile offered = Assert.Single(profiles, profile => !profile.IsRetired);
        EncodeProfile retired = Assert.Single(profiles, profile => profile.IsRetired);
        EncodeSetAgreement after = Assert.IsType<EncodeSetAgreement>(await Sets(reading).AgreeAsync(OnTheCard, At.AddHours(2), Cancel));

        Assert.Equal(before.Rows.Profile.Id, retired.Id);
        Assert.Equal(EncodeProfileDefaults.Quantiser, retired.VaapiRateControl.Quantiser);
        Assert.Equal(23, offered.VaapiRateControl.Quantiser);
        Assert.Equal(offered.Id, after.Rows.Profile.Id);
        Assert.Null(after.NewProfile);
        Assert.Equal(
            23,
            Assert.Single(await reading.ServiceProvider.GetRequiredService<IEncodeQualityMeasurementRepository>().ListNewestFirstAsync(Measured(), Cancel)).Quantiser);
    }

    [Fact(DisplayName = "a measurement that failed is written down and touches no profile")]
    public async Task AMeasurementThatFailedTouchesNoProfile()
    {
        await using AsyncServiceScope measuring = container.CreateAsyncScope();

        await Sets(measuring).MeasuredAsync(EncodeQualityMeasurement.Failed(Measured(), At, EncodeQualityReason.ProgrammeFailed), OnTheCard, At, Cancel);

        Assert.Empty(await Profiles(measuring).ListAsync(Cancel));
        Assert.Single(await measuring.ServiceProvider.GetRequiredService<IEncodeQualityMeasurementRepository>().ListNewestFirstAsync(Measured(), Cancel));
    }

    [Fact(DisplayName = "a result of settings that are no longer the ones in use is written down and changes no profile")]
    public async Task AResultOfSettingsNoLongerInUseChangesNoProfile()
    {
        await using (AsyncServiceScope settling = container.CreateAsyncScope())
        {
            await Sets(settling).SettleAsync(new EncodeSetAsked(true, 2, NothingAsked with { Resolution = EncodeResolution.Hd }), OnTheCard, At, Cancel);
        }


        await using AsyncServiceScope measuring = container.CreateAsyncScope();
        await Sets(measuring).MeasuredAsync(
            EncodeQualityMeasurement.Measured(Measured(), At.AddHours(1), SearchedEncodeQuality.Held(23)),
            OnTheCard,
            At.AddHours(1),
            Cancel);

        EncodeProfile offered = Assert.Single(await Profiles(measuring).ListAsync(Cancel));
        Assert.Equal(EncodeProfileDefaults.Quantiser, offered.VaapiRateControl.Quantiser);
    }

    [Fact(DisplayName = "a result written while hands settle the settings leaves one profile and one destination offered, and the profile encodes at the measured value")]
    public async Task AResultWrittenWhileHandsSettleLeavesOneProfileOffered()
    {
        const int Hands = 8;
        using var gate = new Barrier(Hands);

        await Task.WhenAll(Enumerable.Range(0, Hands).Select(hand => Task.Run(async () =>
        {
            await using AsyncServiceScope writing = container.CreateAsyncScope();
            await writing.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.OpenConnectionAsync(Cancel);
            gate.SignalAndWait(Cancel);

            if (hand % 2 is 0)
            {
                await Sets(writing).MeasuredAsync(
                    EncodeQualityMeasurement.Measured(Measured(), At.AddMinutes(hand), SearchedEncodeQuality.Held(23)),
                    OnTheCard,
                    At.AddMinutes(hand),
                    Cancel);

                return;
            }

            await Sets(writing).SettleAsync(new EncodeSetAsked(true, hand, NothingAsked with { OutputRoot = "spare" }), OnTheCard, At.AddMinutes(hand), Cancel);
        })));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EncodeProfile offered = Assert.Single(await Profiles(reading).ListAsync(Cancel), profile => !profile.IsRetired);
        EncodeDestination standing = Assert.Single(await Destinations(reading).ListAsync(Cancel), destination => !destination.IsRetired);

        Assert.Equal(23, offered.VaapiRateControl.Quantiser);
        Assert.Equal((new OutputRoot("spare"), offered.Id), (standing.OutputRoot, standing.DefaultProfileId));
    }

    [Fact(DisplayName = "hands queueing at once on a machine that holds no rows are all handed the same profile and destination, written once")]
    public async Task HandsQueueingAtOnceAreHandedTheSameRows()
    {
        const int Hands = 8;
        using var gate = new Barrier(Hands);

        EncodeSetAgreement?[] agreed = await Task.WhenAll(Enumerable.Range(0, Hands).Select(_ => Task.Run(async () =>
        {
            await using AsyncServiceScope writing = container.CreateAsyncScope();
            await writing.ServiceProvider.GetRequiredService<CarinaDbContext>().Database.OpenConnectionAsync(Cancel);
            gate.SignalAndWait(Cancel);

            return await Sets(writing).AgreeAsync(Ground, At, Cancel);
        })));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        EncodeProfile profile = Assert.Single(await Profiles(reading).ListAsync(Cancel));
        EncodeDestination destination = Assert.Single(await Destinations(reading).ListAsync(Cancel));
        Assert.All(agreed, each => Assert.Equal((profile.Id, destination.Id), (each!.Rows.Profile.Id, each.Rows.Destination.Id)));
    }

    [Fact(DisplayName = "agreeing again in a scope that read the rows before another settled them sees the rows as they now stand and leaves the time they were retired alone")]
    public async Task AgreeingAgainAfterAnotherSettledSeesTheRowsAsTheyNowStand()
    {
        DateTime settledAt = At.AddHours(1);
        await using AsyncServiceScope queueing = container.CreateAsyncScope();
        EncodeSetAgreement first = Assert.IsType<EncodeSetAgreement>(await Sets(queueing).AgreeAsync(Ground, At, Cancel));

        await using (AsyncServiceScope settling = container.CreateAsyncScope())
        {
            await Sets(settling).SettleAsync(
                new EncodeSetAsked(true, 2, NothingAsked with { Resolution = EncodeResolution.Hd }),
                Ground,
                settledAt,
                Cancel);
        }

        EncodeSetAgreement second = Assert.IsType<EncodeSetAgreement>(
            await Sets(queueing).AgreeAsync(Ground, At.AddHours(2), Cancel));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<EncodeProfile> profiles = await Profiles(reading).ListAsync(Cancel);
        IReadOnlyList<EncodeDestination> destinations = await Destinations(reading).ListAsync(Cancel);
        Assert.False(second.Writes);
        Assert.Equal(EncodeResolution.Hd, second.Rows.Profile.Resolution);
        Assert.Equal(settledAt, profiles.Single(profile => profile.Id.Equals(first.Rows.Profile.Id)).RetiredAt);
        Assert.Equal(settledAt, destinations.Single(destination => destination.Id.Equals(first.Rows.Destination.Id)).RetiredAt);
        Assert.Single(profiles, profile => !profile.IsRetired);
        Assert.Single(destinations, destination => !destination.IsRetired);
    }

    [Fact(DisplayName = "a profile written in a scope is retired from that same scope after another scope's settling made it the odd one out")]
    public async Task ARowWrittenInAScopeIsRetiredFromThatScopeLater()
    {
        await using AsyncServiceScope queueing = container.CreateAsyncScope();
        EncodeSetAgreement first = Assert.IsType<EncodeSetAgreement>(await Sets(queueing).AgreeAsync(Ground, At, Cancel));

        await using (AsyncServiceScope choosing = container.CreateAsyncScope())
        {
            await choosing.ServiceProvider.GetRequiredService<IEncodeAutoRunRepository>().SaveAsync(
                EncodeAutoRun.Settled(true, 2, new EncodeSetChosen(null, null, EncodeResolution.Hd, null, null), At.AddHours(1)),
                Cancel);
        }

        EncodeSetAgreement second = Assert.IsType<EncodeSetAgreement>(
            await Sets(queueing).AgreeAsync(Ground, At.AddHours(2), Cancel));

        await using AsyncServiceScope reading = container.CreateAsyncScope();
        IReadOnlyList<EncodeProfile> profiles = await Profiles(reading).ListAsync(Cancel);
        Assert.Equal(EncodeResolution.Hd, second.Rows.Profile.Resolution);
        Assert.Equal(At.AddHours(2), profiles.Single(profile => profile.Id.Equals(first.Rows.Profile.Id)).RetiredAt);
        Assert.Equal(second.Rows.Profile.Id, Assert.Single(profiles, profile => !profile.IsRetired).Id);
    }

    private async Task<EncodeSetSettling> SettleAsync(EncodeSetDraft draft)
    {
        await using AsyncServiceScope writing = container.CreateAsyncScope();

        return await Sets(writing).SettleAsync(new EncodeSetAsked(true, 2, draft), Ground, At, Cancel);
    }

    private async Task ClearAsync()
    {
        await using AsyncServiceScope clearing = container.CreateAsyncScope();
        CarinaDbContext context = clearing.ServiceProvider.GetRequiredService<CarinaDbContext>();
        await context.Set<EncodeChapter>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeScratchFile>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeJob>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeDestination>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeProfile>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeAutoRun>().ExecuteDeleteAsync(Cancel);
        await context.Set<EncodeQualityMeasurement>().ExecuteDeleteAsync(Cancel);
    }

    private static EncodeQualityCase Measured()
        => Assert.IsType<EncodeQualityCase>(EncodeSets.Measured(EncodeSets.Resolved(null, new EncodeSetPointer(null, null), OnTheCard), OnTheCard));

    private static EncodeSetDomainService Sets(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<EncodeSetDomainService>();

    private static IEncodeProfileRepository Profiles(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeProfileRepository>();

    private static IEncodeDestinationRepository Destinations(AsyncServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<IEncodeDestinationRepository>();

    private sealed class DestinationsThatCannotBeWritten(IEncodeDestinationRepository inner) : IEncodeDestinationRepository
    {
        public Task<EncodeDestination?> FindAsync(EncodeDestinationId id, CancellationToken cancellationToken)
            => inner.FindAsync(id, cancellationToken);

        public Task<IReadOnlyList<EncodeDestination>> ListAsync(CancellationToken cancellationToken)
            => inner.ListAsync(cancellationToken);

        public Task AddAsync(EncodeDestination destination, CancellationToken cancellationToken)
            => throw new InvalidOperationException("the destination could not be written");

        public Task SaveAsync(EncodeDestination destination, CancellationToken cancellationToken)
            => inner.SaveAsync(destination, cancellationToken);
    }
}
