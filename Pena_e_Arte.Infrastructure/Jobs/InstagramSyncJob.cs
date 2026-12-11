using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Iterates all active Instagram connections across all tenants, refreshes
/// expiring tokens, fetches the full media list, and brings the stored posts in
/// step with it: new posts are added, known posts get their (expiring, signed)
/// image links and details refreshed, and posts no longer on Instagram are removed.
/// Scheduled nightly at 03:00 UTC; <see cref="SyncArtistAsync"/> runs the same sync
/// for one artist right after they connect. Reads InstagramConnections/InstagramPosts
/// without a tenant filter by design — see AppDbContext.
/// </summary>
public class InstagramSyncJob(
    IAppDbContext db,
    IInstagramService instagram,
    ITokenEncryptor encryptor,
    ILogger<InstagramSyncJob> logger)
{
    public async Task ExecuteAsync(CancellationToken ct = default)
    {
        // Skip connections belonging to suspended studios — a suspended tenant shouldn't
        // keep burning Instagram API quota on a nightly sync nobody can see the result of
        // (the public read path already hides these posts via GetPublicArtistInstagramPostsQuery).
        List<InstagramConnection> connections = await db.InstagramConnections
            .Where(c => c.IsActive && db.Studios.Any(s => s.Id == c.StudioId && s.IsActive))
            .ToListAsync(ct);

        logger.LogInformation(
            "InstagramSyncJob starting. Active connections: {Count}", connections.Count);

        int failed = 0;
        foreach (InstagramConnection conn in connections)
        {
            try
            {
                await SyncConnectionAsync(conn, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Instagram sync failed for artist {ArtistId}", conn.ArtistId);
                failed++;
            }
        }

        logger.LogInformation(
            "InstagramSyncJob complete: {Count} connection(s), {Failed} failed", connections.Count, failed);
    }

    /// <summary>
    /// The import enqueued right after an artist connects (RUN9 IG-NOW), so their posts show
    /// within a minute instead of after the nightly run. Same sync as the nightly job.
    /// </summary>
    public async Task SyncArtistAsync(Guid artistId, CancellationToken ct = default)
    {
        InstagramConnection? conn = await db.InstagramConnections
            .Where(c => c.ArtistId == artistId && c.IsActive
                && db.Studios.Any(s => s.Id == c.StudioId && s.IsActive))
            .FirstOrDefaultAsync(ct);

        if (conn is null)
        {
            logger.LogInformation(
                "Instagram import skipped for artist {ArtistId}: no active connection", artistId);
            return;
        }

        try
        {
            await SyncConnectionAsync(conn, ct);
        }
        catch (Exception ex)
        {
            // Same handling as one connection in the nightly run: log and stop. The nightly
            // job picks the connection up again at 03:00 UTC.
            logger.LogError(ex, "Instagram sync failed for artist {ArtistId}", conn.ArtistId);
        }
    }

    private async Task SyncConnectionAsync(InstagramConnection conn, CancellationToken ct)
    {
        string token = encryptor.Decrypt(conn.EncryptedToken);

        if (conn.TokenExpiresAt <= DateTime.UtcNow.AddDays(7))
        {
            try
            {
                (string newToken, DateTime newExpiry) = await instagram.RefreshTokenAsync(token, ct);

                conn.EncryptedToken = encryptor.Encrypt(newToken);
                conn.TokenExpiresAt = newExpiry;
                conn.UpdatedAt = DateTime.UtcNow;
                token = newToken;

                logger.LogInformation(
                    "Refreshed Instagram token for artist {ArtistId}. New expiry: {Expiry}",
                    conn.ArtistId, newExpiry);
            }
            catch (HttpRequestException ex) when ((int?)ex.StatusCode == 400)
            {
                conn.IsActive = false;
                conn.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);

                logger.LogWarning(
                    "Instagram token revoked for artist {ArtistId}. Deactivating.", conn.ArtistId);
                return;
            }
        }

        // GetMediaAsync pages through EVERY page and throws on a failed one, so reaching the
        // lines below means this is Instagram's complete list: safe to remove what's missing.
        List<InstagramMediaItem> items = await instagram.GetMediaAsync(token, ct);

        Dictionary<string, InstagramPost> existing = (await db.InstagramPosts
            .Where(p => p.ArtistId == conn.ArtistId)
            .ToListAsync(ct))
            .GroupBy(p => p.InstagramMediaId)
            .ToDictionary(g => g.Key, g => g.First());

        HashSet<string> fetchedIds = [];
        int added = 0;
        int refreshed = 0;
        foreach (InstagramMediaItem item in items)
        {
            if (!fetchedIds.Add(item.Id)) continue;

            if (existing.TryGetValue(item.Id, out InstagramPost? post))
            {
                // Instagram's media_url is a signed CDN link that expires after about 4 days;
                // re-reading the list is how it stays valid. IsVisible (the artist's own
                // hide choice) is deliberately left alone.
                post.MediaUrl = item.MediaUrl ?? "";
                post.ThumbnailUrl = item.ThumbnailUrl;
                post.Caption = item.Caption;
                post.MediaType = item.MediaType;
                post.PostedAt = item.Timestamp;
                refreshed++;
                continue;
            }

            db.InstagramPosts.Add(new InstagramPost
            {
                StudioId = conn.StudioId,
                ArtistId = conn.ArtistId,
                InstagramMediaId = item.Id,
                MediaUrl = item.MediaUrl ?? "",
                ThumbnailUrl = item.ThumbnailUrl,
                Caption = item.Caption,
                MediaType = item.MediaType,
                PostedAt = item.Timestamp,
                IsVisible = true,
            });
            added++;
        }

        // Deleted or archived on Instagram: Meta's Platform Terms expect it gone here too.
        List<InstagramPost> gone = existing.Values.Where(p => !fetchedIds.Contains(p.InstagramMediaId)).ToList();
        db.InstagramPosts.RemoveRange(gone);

        conn.LastSyncedAt = DateTime.UtcNow;
        conn.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Synced Instagram for artist {ArtistId}. Added {Added}, refreshed {Refreshed}, removed {Removed}",
            conn.ArtistId, added, refreshed, gone.Count);
    }
}
