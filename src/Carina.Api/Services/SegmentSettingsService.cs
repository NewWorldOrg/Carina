using System.Diagnostics.CodeAnalysis;

using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.Segments;
using Carina.Infrastructure.Segments;

namespace Carina.Api.Services;

public sealed record SegmentSettingsInForce(SegmentSettingsStanding Standing, SpeechModel SpeechModel);

public enum SegmentSettingsRefusal
{
    NotUnderstood = 1,

    SpeechModelNotReady = 2,
}

public sealed class SegmentSettingsService(
    ISegmentSettingsRepository rows,
    SpeechModelDomainService decisions,
    SpeechModels models,
    IAtomicWrite writes,
    SpeechModelBoard board,
    TimeProvider clock,
    ILogger<SegmentSettingsService> logger)
{
    private const string SomethingExpected = "Nothing to change was sent: expected skipThreshold, speechModel or both.";

    private const string SkipThresholdExpected =
        "skipThreshold: expected how likely a stretch is before a button offers to skip it, from 0.50 to 0.99.";

    private const string SpeechModelExpected =
        "speechModel: expected the id of a speech model that GET /api/segments/status lists.";

    public async Task<ServiceResult<SegmentSettingsInForce>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<SegmentSettingsInForce>.Success(InForce(await StandingAsync(cancellationToken)));

    public async Task<ServiceResult<SegmentSettingsInForce, SegmentSettingsRefusal>> ChangeAsync(double? skipThreshold, string? speechModel, CancellationToken cancellationToken)
    {
        if (!IsUnderstood(skipThreshold, speechModel, out string? refusal))
        {
            return ServiceResult<SegmentSettingsInForce, SegmentSettingsRefusal>.Failure(refusal, SegmentSettingsRefusal.NotUnderstood);
        }

        double? threshold = skipThreshold is { } asked ? SegmentSettingsStanding.SkipThresholdOf(asked) : null;
        SpeechModelId? model = speechModel is null ? null : new SpeechModelId(speechModel);

        if (await writes.AllOrNothingAsync(token => WriteAsync(threshold, model, token), cancellationToken) is not { } change)
        {
            return ServiceResult<SegmentSettingsInForce, SegmentSettingsRefusal>.Failure(
                $"{speechModel} cannot be chosen before it is downloaded and checked.",
                SegmentSettingsRefusal.SpeechModelNotReady);
        }

        Follow(change);
        Tell(change);

        return ServiceResult<SegmentSettingsInForce, SegmentSettingsRefusal>.Success(InForce(change.After));
    }

    private bool IsUnderstood(double? skipThreshold, string? speechModel, [NotNullWhen(false)] out string? refusal)
    {
        refusal = (skipThreshold, speechModel) switch
        {
            (null, null) => SomethingExpected,
            ({ } threshold, _) when SegmentSettingsStanding.SkipThresholdOf(threshold) is null => SkipThresholdExpected,
            (_, { } id) when models.Find(new SpeechModelId(id)) is null => SpeechModelExpected,
            _ => null,
        };

        return refusal is null;
    }

    private async Task<Change?> WriteAsync(double? threshold, SpeechModelId? model, CancellationToken cancellationToken)
    {
        await rows.TakeTurnAsync(cancellationToken);

        if (model is not null && await decisions.WhyNotChosenAsync(models.Chosen(model), models, cancellationToken) is not null)
        {
            return null;
        }

        SegmentSettingsStanding before = await StandingAsync(cancellationToken);
        SegmentSettings? set = threshold is { } asked ? before.Set(asked, clock.GetUtcNow().UtcDateTime) : null;
        SegmentSettingsStanding between = set is null ? before : SegmentSettingsStanding.Over(set);
        SegmentSettings? chosen = model is null ? null : between.Choose(model, models);

        if ((chosen ?? set) is not { } moved)
        {
            return new Change(before, before);
        }

        await rows.SaveAsync(moved, cancellationToken);

        return new Change(before, SegmentSettingsStanding.Over(moved));
    }

    private void Follow(Change change)
    {
        SpeechModel chosen = models.Chosen(change.After.SpeechModel);

        if (chosen != models.Chosen(change.Before.SpeechModel))
        {
            board.Choose(chosen);
            board.LookAgain();
        }
    }

    private void Tell(Change change)
    {
        if (change.After.SkipThreshold != change.Before.SkipThreshold)
        {
            logger.LogInformation(
                "How likely a stretch is before a button offers to skip it was set to {Threshold} by request.",
                change.After.SkipThreshold);
        }

        if (change.After.SpeechModel is { } chosen && !chosen.Equals(change.Before.SpeechModel))
        {
            logger.LogInformation("The model that hears the words around adverts was set to {Model} by request.", chosen.Value);
        }
    }

    private SegmentSettingsInForce InForce(SegmentSettingsStanding standing) => new(standing, models.Chosen(standing.SpeechModel));

    private async Task<SegmentSettingsStanding> StandingAsync(CancellationToken cancellationToken)
        => SegmentSettingsStanding.Over(await rows.ReadAsync(cancellationToken));

    private sealed record Change(SegmentSettingsStanding Before, SegmentSettingsStanding After);
}
