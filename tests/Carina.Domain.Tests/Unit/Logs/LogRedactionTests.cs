using Carina.Domain.Logs;

namespace Carina.Domain.Tests.Unit.Logs;

[Trait("Category", "Unit")]
public sealed class LogRedactionTests
{
    [Fact(DisplayName = "S-4: IPv4 addresses are replaced, each value with its own mark and the same value with the same mark")]
    public void Ipv4AddressesAreReplaced()
    {
        LogRedaction redaction = Redaction();

        Assert.Equal(
            "Signed in from <ip-1>, then <ip-2>, then <ip-1>:8080 again.",
            redaction.Redact("Signed in from 192.0.2.10, then 192.0.2.11, then 192.0.2.10:8080 again."));
        Assert.Equal("The card lender at <ip-2>.", redaction.Redact("The card lender at 192.0.2.11."));
    }

    [Fact(DisplayName = "S-4: IPv6 addresses are replaced, and an IPv4 address carried as ::ffff: takes the mark of the IPv4 address")]
    public void Ipv6AddressesAreReplaced()
    {
        LogRedaction redaction = Redaction();

        Assert.Equal(
            "From <ip-1>, <ip-2>, [<ip-2>]:443 and <ip-1>.",
            redaction.Redact("From 192.0.2.20, 2001:db8::7, [2001:db8::7]:443 and ::ffff:192.0.2.20."));
        Assert.Equal("Zoned <ip-3>.", redaction.Redact("Zoned fe80::1%eth0."));
    }

    [Fact(DisplayName = "S-4: loopback addresses and the loopback name are kept")]
    public void LoopbackAddressesAreKept()
    {
        const string Said = "Listening on 127.0.0.1, ::1 and ::ffff:127.0.0.1 at http://localhost:8080.";

        Assert.Equal(Said, Redaction().Redact(Said));
    }

    [Fact(DisplayName = "S-4: times, versions, hardware addresses and ids are not taken for addresses")]
    public void TimesVersionsAndIdsAreNotTakenForAddresses()
    {
        const string Said = "At 12:34:56.789 version 2.5.0 read a8:5e:45:00:00:01 for recording 0123456789abcdef0123456789abcdef in Foo::Bar.";

        Assert.Equal(Said, Redaction().Redact(Said));
    }

    [Fact(DisplayName = "S-4: the version in an assembly's name is not taken for an address, as when an assembly cannot be loaded")]
    public void TheVersionInAnAssemblysNameIsNotTakenForAnAddress()
    {
        const string Said = "System.IO.FileNotFoundException: Could not load file or assembly 'Made.Up, Version=10.0.0.0, Culture=neutral, PublicKeyToken=null'."
            + " The system cannot find the file specified.";

        Assert.Equal(Said, Redaction().Redact(Said));
    }

    [Fact(DisplayName = "S-4: an address said beside the word version is still replaced, unless it stands as an assembly's version")]
    public void AnAddressBesideTheWordVersionIsStillReplaced()
    {
        LogRedaction redaction = Redaction();

        Assert.Equal(
            "client version: <ip-1>, Version=<ip-2> from <ip-3>, version <ip-4>, VERSION=<ip-5>, Culture=neutral.",
            redaction.Redact("client version: 192.0.2.5, Version=192.0.2.6 from 192.0.2.7, version 192.0.2.8, VERSION=192.0.2.9, Culture=neutral."));
    }

    [Fact(DisplayName = "S-4: the host of a URL is replaced, and an address in a URL takes an address mark")]
    public void TheHostOfAUrlIsReplaced()
    {
        LogRedaction redaction = Redaction();

        Assert.Equal(
            "Sent to https://<host-1>:8443/x, https://<host-2>/x, http://<ip-1>:40772/x and https://<host-1>/y.",
            redaction.Redact("Sent to https://media.example.net:8443/x, https://Hooks.Example.Org/x, http://192.0.2.30:40772/x and https://media.example.net/y."));
    }

    [Fact(DisplayName = "S-4: the host names the configuration names are replaced wherever they stand, whatever their case")]
    public void TheConfiguredHostNamesAreReplaced()
    {
        LogRedaction redaction = new([], ["db.example.test", "tv.example.test", "localhost", "192.0.2.40", "/run/postgresql"], []);

        Assert.Equal(
            "Could not reach <host-1>:5432; <host-2> answered; <host-1> is <host-1>; db.example.testing and mydb.example.test stay.",
            redaction.Redact("Could not reach db.example.test:5432; tv.example.test answered; DB.EXAMPLE.TEST is db.example.test; db.example.testing and mydb.example.test stay."));
    }

    [Fact(DisplayName = "S-4: a configured host name of one label is replaced wherever it stands, and in another case everywhere but as a unit right after a number")]
    public void AConfiguredHostNameOfOneLabelIsReplacedExceptAsAUnit()
    {
        LogRedaction redaction = new([], ["db", "tv.example.test"], []);

        Assert.Equal(
            "C/N 17.1 dB and 3\t<host-1>; the <host-1> answered; Host=<host-1>; reached <host-1>:5432; user@<host-1> failed; https://<host-1>/x; <host-2> answered; dbx and db-old stay.",
            redaction.Redact("C/N 17.1 dB and 3\tdb; the DB answered; Host=db; reached Db:5432; user@db failed; https://db/x; tv.example.test answered; dbx and db-old stay."));
    }

    [Fact(DisplayName = "S-4: the address of a Unix socket written as a URL is kept, since unix there names no host")]
    public void TheAddressOfAUnixSocketIsKept()
    {
        const string Said = "Now listening on: http://unix:/run/carina/driver.sock";

        Assert.Equal(Said, Redaction().Redact(Said));
    }

    [Fact(DisplayName = "S-4: paths in the storage places the configuration names and under /home/ are replaced and keep their extension")]
    public void StoragePathsAreReplacedAndKeepTheirExtension()
    {
        LogRedaction redaction = new([], [], ["/srv/made-up-recordings", "/media/made-up/encodes/"]);

        Assert.Equal(
            "Wrote <path-1>.ts, then <path-2>.ts, then <path-1>.ts again, into <path-3>.",
            redaction.Redact("Wrote /srv/made-up-recordings/one.ts, then /srv/made-up-recordings/two.ts, then /srv/made-up-recordings/one.ts again, into /srv/made-up-recordings."));
        Assert.Equal(
            "Encoded <path-4>.mp4 and copied <path-5>.m2ts.",
            redaction.Redact("Encoded /media/made-up/encodes/a/b.mp4 and copied /home/someone/clip.m2ts."));
    }

    [Fact(DisplayName = "S-4: a storage place whose name holds a space is replaced whole, with the file in it")]
    public void AStoragePlaceWithASpaceIsReplacedWhole()
    {
        LogRedaction redaction = new([], [], ["/srv/made up/recordings"]);

        Assert.Equal(
            "Wrote <path-1>.ts into <path-2>; '<path-1>.ts' was full.",
            redaction.Redact("Wrote /srv/made up/recordings/0123.ts into /srv/made up/recordings; '/srv/made up/recordings/0123.ts' was full."));
    }

    [Fact(DisplayName = "S-4: API routes, devices, the sources of a stack trace and paths outside the storage places are kept")]
    public void RoutesDevicesSourcesAndOtherPathsAreKept()
    {
        const string Said = "GET /api/logs/export?redact=true opened /dev/dri/renderD128 and ran /usr/bin/ffmpeg on /srv/made-up-recordingsx/one.ts and /homeless/one.ts"
            + " at Made.Up.Run() in /src/Made/Up.cs:line 42 and in /home/builder/Made/Up.cs:line 7";

        Assert.Equal(Said, new LogRedaction([], [], ["/srv/made-up-recordings"]).Redact(Said));
    }

    [Fact(DisplayName = "S-4: a single level, a relative path and a media type are kept")]
    public void ASingleLevelARelativePathAndAMediaTypeAreKept()
    {
        const string Said = "Asked /health for made/up/file.ts as text/plain or N/A.";

        Assert.Equal(Said, Redaction().Redact(Said));
    }

    [Fact(DisplayName = "S-4: programme titles are replaced as written, the longer title first, each with its own mark")]
    public void ProgrammeTitlesAreReplaced()
    {
        LogRedaction redaction = new(["Made-up Show", "Made-up Show Special", "Made-up Show", " "], [], []);

        Assert.Equal(
            "Recorded <title-1> and <title-2>; <title-1> again.",
            redaction.Redact("Recorded Made-up Show Special and Made-up Show; Made-up Show Special again."));
    }

    [Fact(DisplayName = "S-4: a title in a path is hidden with the path, and the marks of a kind are numbered across the whole file")]
    public void ATitleInAPathIsHiddenWithThePath()
    {
        LogRedaction redaction = new(["Made-up Show"], [], ["/srv/made"]);

        Assert.Equal("Wrote <path-1>/<title-1>.ts.", redaction.Redact("Wrote /srv/made/Made-up Show.ts."));
        Assert.Equal("<title-1> from <ip-1>.", redaction.Redact("Made-up Show from 2001:db8::9."));
    }

    private static LogRedaction Redaction() => new([], [], []);
}
