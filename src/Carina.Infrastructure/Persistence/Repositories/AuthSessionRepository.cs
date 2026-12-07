using Carina.Domain.Auth;

using Microsoft.EntityFrameworkCore;

namespace Carina.Infrastructure.Persistence.Repositories;

public sealed class AuthSessionRepository(CarinaDbContext context) : IAuthSessionRepository
{
    public async Task<AuthSession?> FindAsync(SessionHandle handle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);

        return await context.Set<AuthSession>()
            .FirstOrDefaultAsync(session => session.Handle == handle, cancellationToken);
    }

    public async Task<IReadOnlyList<AuthSession>> ListAsync(Subject subject, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(subject);

        return await context.Set<AuthSession>()
            .Where(session => session.Subject == subject)
            .OrderByDescending(session => session.LastUsedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AuthSession>> ListAllAsync(CancellationToken cancellationToken)
        => await context.Set<AuthSession>()
            .OrderByDescending(session => session.LastUsedAt)
            .ToListAsync(cancellationToken);

    public async Task SaveAsync(AuthSession session, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        Hold(session);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            context.Entry(session).State = EntityState.Detached;

            throw;
        }
    }

    public async Task SaveAllAsync(IReadOnlyList<AuthSession> sessions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        foreach (AuthSession session in sessions)
        {
            Hold(session);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(SessionHandle handle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);

        AuthSession? held = await FindAsync(handle, cancellationToken);

        if (held is null)
        {
            return;
        }

        context.Set<AuthSession>().Remove(held);

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> ForgetAsync(IReadOnlyList<AuthSession> sessions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        if (sessions.Count == 0)
        {
            return 0;
        }

        context.Set<AuthSession>().RemoveRange(sessions);

        return await context.SaveChangesAsync(cancellationToken);
    }

    private void Hold(AuthSession session)
    {
        if (context.Entry(session).State is EntityState.Detached)
        {
            context.Set<AuthSession>().Add(session);
        }
    }
}
