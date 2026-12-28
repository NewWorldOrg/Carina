namespace Carina.Domain.Programmes;

public interface IGuideNames
{
    Task<IReadOnlyList<string>> StartingWithinAsync(DateTime from, DateTime to, CancellationToken cancellationToken);
}
