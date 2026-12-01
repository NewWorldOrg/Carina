using Carina.Api.Common;
using Carina.Domain.Base;
using Carina.Domain.DataBroadcast;

namespace Carina.Api.Services;

public sealed class DataBroadcastSettingsService(
    IDataBroadcastSettingsRepository rows,
    IAtomicWrite writes,
    IHybridcastLaunches launches,
    TimeProvider clock)
{
    private const string PostalCodeExpected =
        "postalCode: expected the postal code as seven digits, or an empty string or null for none.";

    private const string PrefectureExpected =
        "prefecture: expected the prefecture as its place in the prefecture designation of ARIB STD-B10, from 0 to 49, or null for none.";

    public const string SwitchesExpected =
        "the body: expected one or more of opensAutomatically, allowsCommunication, handsTheReceiverId, allowsHybridcast and playsSounds, each true or false.";

    public async Task<ServiceResult<DataBroadcastSettingsStanding>> ReadAsync(CancellationToken cancellationToken)
        => ServiceResult<DataBroadcastSettingsStanding>.Success(await StandingAsync(cancellationToken));

    public async Task<ServiceResult<DataBroadcastSettingsStanding>> ChangeAsync(
        string? postalCode,
        int? prefecture,
        CancellationToken cancellationToken)
    {
        if (!DataBroadcastSettingsStanding.TakesPostalCode(postalCode))
        {
            return ServiceResult<DataBroadcastSettingsStanding>.Failure(PostalCodeExpected);
        }

        if (!DataBroadcastSettingsStanding.TakesPrefecture(prefecture))
        {
            return ServiceResult<DataBroadcastSettingsStanding>.Failure(PrefectureExpected);
        }

        DataBroadcastSettingsStanding changed = await writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);

                DataBroadcastSettingsStanding standing = await StandingAsync(token);

                if (standing.Set(postalCode, prefecture, clock.GetUtcNow().UtcDateTime) is not { } set)
                {
                    return standing;
                }

                await rows.SaveAsync(set, token);

                return DataBroadcastSettingsStanding.Over(set);
            },
            cancellationToken);

        return ServiceResult<DataBroadcastSettingsStanding>.Success(changed);
    }

    public async Task<ServiceResult<DataBroadcastSettingsStanding>> SwitchAsync(
        DataBroadcastSwitchesAsked asked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asked);

        if (asked.NamesNone)
        {
            return ServiceResult<DataBroadcastSettingsStanding>.Failure(SwitchesExpected);
        }

        DataBroadcastSettingsStanding switched = await writes.AllOrNothingAsync(
            async token =>
            {
                await rows.TakeTurnAsync(token);

                DataBroadcastSettingsStanding standing = await StandingAsync(token);

                if (standing.Switch(asked, clock.GetUtcNow().UtcDateTime) is not { } set)
                {
                    return standing;
                }

                await rows.SaveAsync(set, token);

                return DataBroadcastSettingsStanding.Over(set);
            },
            cancellationToken);

        if (switched.Switches.Line.RefusesApplications is not null)
        {
            launches.ForgetAll();
        }

        return ServiceResult<DataBroadcastSettingsStanding>.Success(switched);
    }

    private async Task<DataBroadcastSettingsStanding> StandingAsync(CancellationToken cancellationToken)
        => DataBroadcastSettingsStanding.Over(await rows.ReadAsync(cancellationToken));
}
