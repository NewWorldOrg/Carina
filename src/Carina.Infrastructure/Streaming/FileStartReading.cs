using Carina.Infrastructure.Machines;

namespace Carina.Infrastructure.Streaming;

public sealed record FileStartReading(TimeSpan? Start, TimeSpan PassedOver, ProgrammeSaid Said);
