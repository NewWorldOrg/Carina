using Carina.Domain.Logs;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogStoragePlacesTests
{
    [Fact(DisplayName = "S-4: the storage places are the places given, each once, and places left unset are not among them")]
    public void TheStoragePlacesAreThePlacesGivenEachOnce()
    {
        LogStoragePlaces places = LogStoragePlaces.Of(["/srv/made-up/recordings", null, "/srv/made-up/encodes", " ", "/srv/made-up/recordings"]);

        Assert.Equal(["/srv/made-up/recordings", "/srv/made-up/encodes"], places.Paths);
    }
}
