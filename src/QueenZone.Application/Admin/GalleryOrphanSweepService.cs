using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;

namespace QueenZone.Application;

public sealed record GalleryOrphanSweepResult(
    int BlobsScanned,
    int OrphansFound,
    int OrphansDeleted,
    int DeleteFailures);

/// <summary>
/// Compares each category's gallery container against the blobs <c>PIC_FILES_T</c> URLs point at and removes (or, in
/// dry-run mode, reports) blobs with no referencing row that are older than the configured
/// grace period. Complements the compensating delete in
/// photo submission promotion (#590) by catching orphans left behind by the
/// residual crash window between a successful upload and that compensating delete (#651).
/// </summary>
public sealed class GalleryOrphanSweepService(
    IAdminPhotoRepository adminPhotoRepository,
    IGalleryPhotoBlobService galleryPhotoBlobService,
    TimeProvider timeProvider,
    IOptions<GalleryOrphanSweepOptions> options,
    ILogger<GalleryOrphanSweepService> logger)
{
    private const int CategorySweepMaxDegreeOfParallelism = 4;

    public async Task<GalleryOrphanSweepResult> SweepAsync(CancellationToken cancellationToken = default)
    {
        var sweepOptions = options.Value;
        var cutoff = timeProvider.GetUtcNow() - TimeSpan.FromMinutes(sweepOptions.GracePeriodMinutes);
        var categories = await adminPhotoRepository.GetCategoriesAsync(cancellationToken);

        var scanned = 0;
        var found = 0;
        var deleted = 0;
        var failures = 0;

        // One read for every category: a photo moved to another category keeps its blob in the
        // old container, so references are grouped by the container the stored URL points at.
        var referencedByContainer = await LoadReferencedBlobsAsync(cancellationToken);

        await Parallel.ForEachAsync(
            categories,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = CategorySweepMaxDegreeOfParallelism,
                CancellationToken = cancellationToken,
            },
            async (category, categoryCancellationToken) =>
            {
                var container = PhotoLegacyPath.BlobContainerName(category.Name);
                var referencedNames = referencedByContainer.GetValueOrDefault(container);

                // Stream the listing page by page instead of holding a whole container (#1677).
                await foreach (var blob in galleryPhotoBlobService.ListBlobsAsync(container, categoryCancellationToken))
                {
                    Interlocked.Increment(ref scanned);

                    if (referencedNames?.Contains(blob.BlobName) == true || blob.LastModified > cutoff)
                    {
                        continue;
                    }

                    Interlocked.Increment(ref found);
                    if (sweepOptions.DryRun)
                    {
                        logger.LogInformation(
                            "Orphan gallery blob detected (dry run): {Container}/{BlobName}, last modified {LastModified}",
                            container,
                            blob.BlobName,
                            blob.LastModified);
                        continue;
                    }

                    try
                    {
                        await galleryPhotoBlobService.DeleteAsync(
                            container,
                            blob.BlobName,
                            categoryCancellationToken);
                        Interlocked.Increment(ref deleted);
                        logger.LogInformation(
                            "Deleted orphan gallery blob {Container}/{BlobName}", container, blob.BlobName);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Interlocked.Increment(ref failures);
                        logger.LogWarning(
                            ex,
                            "Failed to delete orphan gallery blob {Container}/{BlobName}",
                            container,
                            blob.BlobName);
                    }
                }
            });

        return new GalleryOrphanSweepResult(scanned, found, deleted, failures);
    }

    private async Task<Dictionary<string, HashSet<string>>> LoadReferencedBlobsAsync(
        CancellationToken cancellationToken)
    {
        var referenced = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var storedUrl in await adminPhotoRepository.GetReferencedBlobUrlsAsync(cancellationToken))
        {
            if (!PhotoImageUrl.TryGetServedBlob(storedUrl, out var container, out var blobName))
            {
                continue;
            }

            if (!referenced.TryGetValue(container, out var names))
            {
                names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                referenced[container] = names;
            }

            names.Add(blobName);
        }

        return referenced;
    }
}
