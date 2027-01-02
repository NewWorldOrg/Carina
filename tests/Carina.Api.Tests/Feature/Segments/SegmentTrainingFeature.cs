using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Carina.Api.Tests.Support;
using Carina.Domain.Base;
using Carina.Domain.Recordings;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;
using Carina.TestSupport;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Carina.Api.Tests.Feature.Segments;

internal sealed class SegmentTrainingFeature : IAsyncDisposable
{
    public static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestingWebApplicationFactory factory = new();

    public SegmentTrainingFeature()
    {
        Built = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.AddSingleton<TimeProvider>(new MovingClock(Now));
            services.AddSingleton<IRecordingDetectionRepository>(new HeldRecordingDetections());
            services.AddSingleton<ISegmentModelVersionRepository>(Versions);
            services.AddSingleton<ISegmentSettingsRepository>(Settings);
            services.AddSingleton<ISegmentLearningRoundRepository>(Rounds);
            services.AddSingleton<ILearningMaterialChanges>(new HeldLearningMaterialChanges());
            services.AddSingleton<IHearingCounter>(new HeldHearingCounter());
            services.AddSingleton<IAtomicWrite, UnguardedWrites>();
            services.AddSingleton<IOccupancyReader>(new Unoccupied());
            services.AddSingleton<IDetectionWorklist>(Worklist);
            services.AddSingleton<ISegmentTrainer>(Trainer);
        }));

        Client = Built.WithTestScheme().CreateClient();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthenticationHandler.SchemeName, "anything");
    }

    public WebApplicationFactory<global::Program> Built { get; }

    public HttpClient Client { get; }

    public HeldSegmentModelVersions Versions { get; } = new();

    public HeldSegmentSettings Settings { get; } = new();

    public HeldSegmentLearningRounds Rounds { get; } = new();

    public AskedWorklist Worklist { get; } = new();

    public CannedTrainer Trainer { get; } = new();

    public async Task<SegmentTrainingLook> RoundAsync()
        => await Built.Services.GetRequiredService<SegmentTrainingJob>().LookAsync(CancellationToken.None);

    public async Task<(HttpStatusCode Status, JsonElement Data)> StatusAsync()
    {
        using HttpResponseMessage response = await Client.GetAsync(new Uri(SegmentStatusFeature.Path, UriKind.Relative));
        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(body);

        return (response.StatusCode, document.RootElement.GetProperty("data").Clone());
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
    }

    internal sealed class Unoccupied : IOccupancyReader
    {
        public Task<Occupancy> ReadAsync(DateTime now, CancellationToken cancellationToken)
            => Task.FromResult(new Occupancy(false, false, null));
    }

    internal sealed class AskedWorklist : IDetectionWorklist
    {
        public List<int> Asked { get; } = [];

        public Task<LearningExtraction?> NextAsync(int versionInUse, IReadOnlyCollection<RecordingId> passedOver, CancellationToken cancellationToken)
        {
            Asked.Add(versionInUse);

            return Task.FromResult<LearningExtraction?>(null);
        }

        public Task<IReadOnlyList<LearningExtraction>> RecordsAsync(IReadOnlyCollection<RecordingId> recordings, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<LearningExtraction>>([]);

        public Task<IReadOnlyList<LearningDataPart>> PartsAsync(RecordingId recording, IReadOnlyCollection<LearningDataKind> kinds, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<LearningDataPart>>([]);
    }

    internal sealed class CannedTrainer : ISegmentTrainer
    {
        public IReadOnlyList<ThemeQuestion> Questions { get; set; } = [];

        public Task<LearningResult> TrainAsync(AdoptedModel? inUse, Func<CancellationToken, Task<bool>> mayGoOn, CancellationToken cancellationToken)
            => Task.FromResult(LearningResult.Of(Questions, SeriesLinks.None, inUse));
    }
}
