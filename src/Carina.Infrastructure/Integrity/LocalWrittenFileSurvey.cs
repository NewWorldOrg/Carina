using System.Collections.Concurrent;

using Carina.Domain.Captions;
using Carina.Domain.Encodings;
using Carina.Domain.Integrity;
using Carina.Domain.Recordings;
using Carina.Domain.Thumbnails;
using Carina.Infrastructure.DataBroadcast;
using Carina.Infrastructure.Recordings;
using Carina.Infrastructure.Thumbnails;

using Microsoft.Extensions.Logging;

namespace Carina.Infrastructure.Integrity;

public sealed class LocalWrittenFileSurvey : IWrittenFileSurvey
{
    public static readonly OutputRoot ThumbnailPlace = new("thumbnails");

    public static readonly OutputRoot CaptionPlace = new("captions");

    private readonly IOutputRootMounts recordings;

    private readonly EncodeSettings encodes;

    private readonly string? drawnInto;

    private readonly string? keptIn;

    private readonly ConcurrentDictionary<(Walkable Place, Walkable Other), bool> toldLeftUnwalked = new();

    private readonly BoundedDiskReads reads;

    private readonly ILogger<LocalWrittenFileSurvey> logger;

    public LocalWrittenFileSurvey(
        IOutputRootMounts recordings,
        EncodeSettings encodes,
        ThumbnailSettings thumbnails,
        CaptionSettings captions,
        BoundedDiskReads reads,
        ILogger<LocalWrittenFileSurvey> logger)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(encodes);
        ArgumentNullException.ThrowIfNull(thumbnails);
        ArgumentNullException.ThrowIfNull(captions);
        ArgumentNullException.ThrowIfNull(reads);
        ArgumentNullException.ThrowIfNull(logger);

        this.recordings = recordings;
        this.encodes = encodes;
        this.reads = reads;
        this.logger = logger;
        drawnInto = thumbnails.WrittenTo;
        keptIn = captions.WrittenTo;

        TellWhatIsLeftUnwalked();
    }

    public IReadOnlyList<OutputRoot> Places => [.. LaidOut().Places.Select(place => place.Root)];

    public Task<RootListing> ListAsync(OutputRoot place, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(place);
        cancellationToken.ThrowIfCancellationRequested();

        if (LaidOut().Places.FirstOrDefault(candidate => candidate.Root.Equals(place)) is { } found)
        {
            return LocalRecordingFileSurvey.WalkAsync(
                found.Root,
                found.Path,
                found.Place,
                reads,
                logger,
                cancellationToken);
        }

        if (Offered().FirstOrDefault(candidate => candidate.Root.Equals(place)) is { } leftUnwalked)
        {
            return Task.FromResult(RootListing.OutOfReach(leftUnwalked.Root, leftUnwalked.Place));
        }

        throw new ArgumentException(
            $"'{place.Value}' is not one of the places this process writes into.",
            nameof(place));
    }

    public IReadOnlyList<DeclaredFile> Claimed(
        IReadOnlyList<LedgerFile> ledger,
        IReadOnlyList<DeclaredFile> declared)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(declared);

        Layout laid = LaidOut();
        List<DeclaredFile> claimed = [.. declared];

        if (drawnInto is not null)
        {
            claimed.AddRange(ledger.Select(row => new DeclaredFile(ThumbnailPlace, PictureOf(row))));
        }

        if (keptIn is not null)
        {
            claimed.AddRange(ledger.Select(row => new DeclaredFile(CaptionPlace, row.Id.Wire + CaptionSettings.Extension)));
            claimed.AddRange(ledger.Select(row => new DeclaredFile(CaptionPlace, row.Id.Wire + DataBroadcastShelf.Extension)));
        }

        List<DeclaredFile> seenElsewhere = [];

        foreach (DeclaredFile file in claimed)
        {
            foreach (Walkable owner in laid.Named.Where(place => place.Root.Equals(file.Root)))
            {
                string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(owner.Path, file.Path));

                seenElsewhere.AddRange(SeenElsewhere(laid.Walked, file, full));
            }
        }

        return [.. claimed.Concat(seenElsewhere).Distinct()];
    }

    private static IEnumerable<DeclaredFile> SeenElsewhere(IReadOnlyList<Walkable> walked, DeclaredFile file, string full)
    {
        foreach (Walkable place in walked)
        {
            if (place.Holds(full) is { } under && !(place.Root.Equals(file.Root) && under == file.Path))
            {
                yield return new DeclaredFile(place.Root, under);
            }
        }
    }

    public IReadOnlyList<DrawnPicture> Drawn(IReadOnlyList<LedgerFile> ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        return drawnInto is not null
            ?
            [
                .. ledger
                    .Where(row => row.ThumbnailDrawn)
                    .Select(row => new DrawnPicture(row.Id, ThumbnailPlace, PictureOf(row))),
            ]
            : [];
    }

    public string? WhereIs(OutputRoot place)
    {
        ArgumentNullException.ThrowIfNull(place);

        return LaidOut().Places.FirstOrDefault(candidate => candidate.Root.Equals(place))?.Path;
    }

    private void TellWhatIsLeftUnwalked() => LaidOut();

    private Layout LaidOut()
    {
        List<Walkable> taken = [.. recordings.All().Select(root => Walkable.Of(root, StoragePlace.Recordings))];
        List<Walkable> offered = Offered();
        List<Walkable> named = [.. taken, .. offered];
        List<Walkable> kept = [];

        foreach (Walkable place in offered)
        {
            if (taken.FirstOrDefault(other => other.Collides(place)) is { } other)
            {
                LeftUnwalked(place, other);

                continue;
            }

            taken.Add(place);
            kept.Add(place);
        }

        return new Layout(kept, taken, named);
    }

    private List<Walkable> Offered()
    {
        List<Walkable> offered = [.. encodes.OutputRoots.Select(root => Walkable.Of(root, StoragePlace.Encodes))];

        if (drawnInto is not null)
        {
            offered.Add(Walkable.Of(new StorageRootPath(ThumbnailPlace, drawnInto), StoragePlace.Thumbnails));
        }

        if (keptIn is not null)
        {
            offered.Add(Walkable.Of(new StorageRootPath(CaptionPlace, keptIn), StoragePlace.Captions));
        }

        return offered;
    }

    private void LeftUnwalked(Walkable place, Walkable other)
    {
        if (!toldLeftUnwalked.TryAdd((place, other), true))
        {
            return;
        }

        logger.LogWarning(
            "{Place} {Root} at {Path} is not checked against the ledger: it is {Other} {OtherRoot} at "
            + "{OtherPath} under another name, or inside it, or around it.",
            place.Place,
            place.Root.Value,
            place.Path,
            other.Place,
            other.Root.Value,
            other.Path);
    }

    private static string PictureOf(LedgerFile row) => row.Id.Wire + ThumbnailJob.Extension;

    private sealed record Layout(IReadOnlyList<Walkable> Places, IReadOnlyList<Walkable> Walked, IReadOnlyList<Walkable> Named);

    private sealed record Walkable(OutputRoot Root, string Path, StoragePlace Place)
    {
        public static Walkable Of(StorageRootPath mounted, StoragePlace place)
            => new(mounted.Root, System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(mounted.Path)), place);

        public bool Collides(Walkable other)
            => Root.Equals(other.Root)
               || string.Equals(Path, other.Path, StringComparison.Ordinal)
               || Within(Path, other.Path)
               || Within(other.Path, Path);

        public string? Holds(string full)
            => Within(Path, full)
                ? string.Join('/', System.IO.Path.GetRelativePath(Path, full).Split(System.IO.Path.DirectorySeparatorChar))
                : null;

        private static bool Within(string outer, string inner)
            => inner.StartsWith(
                outer.EndsWith('/') ? outer : outer + '/',
                StringComparison.Ordinal);
    }
}
