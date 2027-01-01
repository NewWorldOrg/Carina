namespace Carina.Domain.Driver;

public static class DriverCallSaid
{
    public static string Of<T>(DriverCall<T> call)
    {
        ArgumentNullException.ThrowIfNull(call);

        if (call.Failure is { } failure)
        {
            return failure;
        }

        if (call.Problem is not { } problem)
        {
            return "The driver answered without saying anything.";
        }

        return problem.Problems.Count == 0
            ? problem.Title
            : $"{problem.Title}: {string.Join(" ", problem.Problems)}";
    }
}
