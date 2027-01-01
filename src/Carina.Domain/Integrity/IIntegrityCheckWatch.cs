namespace Carina.Domain.Integrity;

public interface IIntegrityCheckWatch
{
    bool IsRunning { get; }
}
