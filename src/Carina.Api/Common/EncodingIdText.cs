using Carina.Domain.Encodings;

namespace Carina.Api.Common;

public static class EncodingIdText
{
    public const string Description = "A job is named by a UUID, and never by one that is all zeroes.";

    public static EncodeJobId? Job(Guid id) => id == Guid.Empty ? null : new EncodeJobId(id);
}
