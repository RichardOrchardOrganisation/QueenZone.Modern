using Microsoft.EntityFrameworkCore;

namespace QueenZone.Data;

public static class NewsCandidateTitleBackfill
{
    // Run in a dedicated worker scope. Source titles are immutable after discovery.
    public static async Task<int> RunAsync(QueenZoneDbContext context, CancellationToken ct = default)
    {
        var updated = 0;
        while (true)
        {
            var batch = await context.NewsCandidates.Where(x => x.TitleHash == null)
                .OrderBy(x => x.Id).Take(128).ToListAsync(ct);
            if (batch.Count == 0) return updated;

            foreach (var candidate in batch)
                candidate.TitleHash = NewsCandidateDedupe.ComputeContentHash(candidate.SourceTitle, null);

            await context.SaveChangesAsync(ct);
            updated += batch.Count;
            foreach (var candidate in batch)
                context.Entry(candidate).State = EntityState.Detached;
        }
    }
}
