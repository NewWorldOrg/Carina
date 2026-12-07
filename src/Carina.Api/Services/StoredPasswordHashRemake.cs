using Carina.Domain.Auth;

using Microsoft.EntityFrameworkCore;

namespace Carina.Api.Services;

public sealed class StoredPasswordHashRemake(
    ILocalAccountRepository accounts,
    IPasswordHasher hasher,
    PasswordHashPolicy policy,
    ILogger<StoredPasswordHashRemake> logger)
{
    public async Task RemakeIfWeakerThanThePolicyAsync(
        LocalAccount account,
        string password,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);

        if (!policy.NeedsRehash(account.PasswordHash))
        {
            return;
        }

        try
        {
            account.ReplaceTheHashOfTheSamePassword(hasher.Hash(password, policy));

            await accounts.SaveAsync(account, cancellationToken);
        }
        catch (DbUpdateException refusal)
        {
            logger.LogWarning(
                refusal,
                "The stored password hash could not be remade to the current policy; it is tried again at the next sign-in.");
        }
    }
}
