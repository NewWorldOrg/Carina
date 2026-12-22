using Carina.Domain.Encodings;

namespace Carina.TestSupport;

public static class UnchosenEncodeAutoRun
{
    public static EncodeAutoRun Settled(bool automatically, int mostCores, DateTime at)
        => EncodeAutoRun.Settled(automatically, mostCores, new EncodeSetChosen(null, null, null, null, null), at);
}
