namespace Carina.Domain.Segments;

public sealed record CatalogEntryAsRead(
    int KindsVersion,
    DateTime UpdatedAt,
    int ReestimationFailures,
    DateTime? ReestimationFailedAt,
    int? ReestimationFailedVersion);
