using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SentenceStudio.Contracts;
using SentenceStudio.Contracts.Media;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Media;

/// <summary>
/// Describe a Scene photos in media storage (docs/sync-contract.md, "Scene photos"):
/// <c>PUT</c> stores a device's photo and makes its <c>SceneImage</c> row, which reaches the
/// learner's other devices by pull; <c>GET</c> returns it; <c>DELETE</c> removes the row and the
/// photo. The owner is the bearer's profile; another learner's row is never read, written or
/// revealed.
/// </summary>
public static class ScenePhotoEndpoints
{
    public const string Route = "/api/media/scene-images/{id}";

    /// <summary>What an upload came to: an HTTP status, the row's URL when stored, and why not otherwise.</summary>
    internal sealed record UploadResult(int Status, string? Url = null, string? Reason = null);

    public static IEndpointRouteBuilder MapScenePhotos(this IEndpointRouteBuilder app)
    {
        app.MapPut(Route, async (string id, HttpRequest request, ClaimsPrincipal user, ApplicationDbContext db,
                [FromServices] IScenePhotoStore? photos, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                if (Owner(user) is not { } owner)
                    return Results.Unauthorized();
                if (photos is null)
                    return Unavailable();
                if (request.ContentLength > ScenePhotos.MaxBytes)
                    return Results.Problem("The photo is larger than 8 MB.", statusCode: StatusCodes.Status413PayloadTooLarge);
                var body = await ReadLimitedAsync(request.Body, cancellationToken);
                var result = await UploadAsync(db, photos, owner, id, body, loggers.CreateLogger("ScenePhotos"),
                    cancellationToken);
                return result.Status == StatusCodes.Status200OK
                    ? Results.Ok(new ScenePhotoUploaded(id, result.Url!))
                    : Results.Problem(result.Reason, statusCode: result.Status);
            })
            .RequireAuthorization()
            // The body is read here with its own limit; the form and antiforgery are not used.
            .DisableAntiforgery();

        app.MapGet(Route, async (string id, ClaimsPrincipal user, ApplicationDbContext db,
                [FromServices] IScenePhotoStore? photos, CancellationToken cancellationToken) =>
            {
                if (Owner(user) is not { } owner)
                    return Results.Unauthorized();
                if (photos is null)
                    return Unavailable();
                if (await ReadAsync(db, photos, owner, id, cancellationToken) is not { } photo)
                    return Results.NotFound();
                return Results.File(photo.Content, photo.ContentType);
            })
            .RequireAuthorization();

        app.MapDelete(Route, async (string id, ClaimsPrincipal user, ApplicationDbContext db,
                [FromServices] IScenePhotoStore? photos, ILoggerFactory loggers, CancellationToken cancellationToken) =>
            {
                if (Owner(user) is not { } owner)
                    return Results.Unauthorized();
                return await DeleteAsync(db, photos, owner, id, loggers.CreateLogger("ScenePhotos"), cancellationToken)
                    ? Results.NoContent()
                    : Results.NotFound();
            })
            .RequireAuthorization();

        var description = app.ServiceProvider.GetService<ScenePhotoStorageDescription>();
        app.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("ScenePhotos")
            .LogInformation("Scene photo storage {Description}", description?.Text ?? "disabled Reason=NotRegistered");
        return app;
    }

    private static string? Owner(ClaimsPrincipal user) =>
        user.FindFirstValue(AuthClaimTypes.UserProfileId) is { Length: > 0 } owner ? owner : null;

    private static IResult Unavailable() =>
        Results.Problem("Photo storage is not available.", statusCode: StatusCodes.Status503ServiceUnavailable);

    /// <summary>The body, or null when it is larger than <see cref="ScenePhotos.MaxBytes"/>.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(Stream body, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > ScenePhotos.MaxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Stores the photo for the row <paramref name="id"/> and makes the learner's row. Sending the
    /// same photo again (an answer lost on the way back) finds the row and stores nothing more.
    /// </summary>
    internal static async Task<UploadResult> UploadAsync(ApplicationDbContext db, IScenePhotoStore photos,
        string owner, string id, byte[]? body, ILogger logger, CancellationToken cancellationToken)
    {
        if (!ScenePhotos.TryParseId(id, out var rowId))
            return new UploadResult(StatusCodes.Status400BadRequest,
                Reason: "A photo's ID is its row's GUID, lowercase with dashes.");
        if (body is null)
            return new UploadResult(StatusCodes.Status413PayloadTooLarge, Reason: "The photo is larger than 8 MB.");
        if (body.Length == 0 || ScenePhotos.DetectExtension(body) is not { } extension)
            return new UploadResult(StatusCodes.Status415UnsupportedMediaType,
                Reason: "Only PNG, JPEG, GIF and WebP photos are kept.");

        if (await StoredAsync(db, id, cancellationToken) is { } stored)
            return Existing(stored, owner);
        // Uploaded before, its answer lost, and removed on another device since: it stays removed.
        if (await RemovedAsync(db, owner, id, cancellationToken))
            return new UploadResult(StatusCodes.Status410Gone, Reason: "This photo was removed.");

        var url = ScenePhotos.Url(rowId, extension);
        await photos.WriteAsync(owner, ScenePhotos.FileName(rowId, extension), body,
            ScenePhotos.ContentType(extension)!, cancellationToken);
        db.SceneImages.Add(new SceneImage { Id = id, Url = url, UserProfileId = owner });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two uploads of the same row at once: the first one's row stands.
            db.ChangeTracker.Clear();
            if (await StoredAsync(db, id, cancellationToken) is { } raced)
                return Existing(raced, owner);
            throw;
        }
        logger.LogInformation("Scene photos: stored a {Extension} photo of {Bytes} bytes.", extension, body.Length);
        return new UploadResult(StatusCodes.Status200OK, url);
    }

    private static UploadResult Existing((string? Owner, string? Url) stored, string owner) =>
        stored.Owner == owner && ScenePhotos.IsStored(stored.Url)
            ? new UploadResult(StatusCodes.Status200OK, stored.Url)
            // Another learner's row, an unowned one, or a link image under this ID: nothing is
            // stored and nothing about the row is said.
            : new UploadResult(StatusCodes.Status409Conflict, Reason: "This ID is taken.");

    private static async Task<(string? Owner, string? Url)?> StoredAsync(ApplicationDbContext db, string id,
        CancellationToken cancellationToken)
    {
        var row = await db.SceneImages.AsNoTracking().Where(image => image.Id == id)
            .Select(image => new { image.UserProfileId, image.Url })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : (row.UserProfileId, row.Url);
    }

    /// <summary>True when the learner's row <paramref name="id"/> was removed (the deletion log).</summary>
    private static async Task<bool> RemovedAsync(ApplicationDbContext db, string owner, string id,
        CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var select = new NpgsqlCommand(
                """
                SELECT 1 FROM "SyncDeletion"
                WHERE "TableName" = 'SceneImage' AND "RowId" = @id AND "OwnerId" = @owner
                LIMIT 1
                """, connection);
            select.Parameters.AddWithValue("id", id);
            select.Parameters.AddWithValue("owner", owner);
            return await select.ExecuteScalarAsync(cancellationToken) is not null;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    /// <summary>The learner's stored photo of row <paramref name="id"/>, or null.</summary>
    internal static async Task<(byte[] Content, string ContentType)?> ReadAsync(ApplicationDbContext db,
        IScenePhotoStore photos, string owner, string id, CancellationToken cancellationToken)
    {
        if (await StoredAsync(db, id, cancellationToken) is not { } stored || stored.Owner != owner
            || ScenePhotos.FileNameOf(stored.Url) is not { } fileName)
            return null;
        return await photos.ReadAsync(owner, fileName, cancellationToken);
    }

    /// <summary>
    /// Removes the learner's row <paramref name="id"/> and its photo; true when the learner holds no
    /// such row any more (removed now or before), false for another learner's row.
    /// </summary>
    internal static async Task<bool> DeleteAsync(ApplicationDbContext db, IScenePhotoStore? photos,
        string owner, string id, ILogger logger, CancellationToken cancellationToken)
    {
        var removed = await db.SceneImages.Where(image => image.Id == id && image.UserProfileId == owner)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed == 0 && await db.SceneImages.AnyAsync(image => image.Id == id, cancellationToken))
            return false;
        await RemovePhotoAsync(photos, owner, id, logger, cancellationToken);
        return true;
    }

    /// <summary>
    /// Removes the stored photo of a removed row. The row is already gone, so a failure here is
    /// logged and leaves only an unreachable blob; it never fails the removal.
    /// </summary>
    internal static async Task RemovePhotoAsync(IScenePhotoStore? photos, string owner, string id, ILogger logger,
        CancellationToken cancellationToken)
    {
        // Another spelling of an ID names another row, never this photo's file.
        if (photos is null || !ScenePhotos.TryParseId(id, out var rowId))
            return;
        try
        {
            await photos.DeleteAsync(owner, rowId, cancellationToken);
        }
        catch (Exception ex) when (ex is Azure.RequestFailedException or HttpRequestException or TimeoutException)
        {
            logger.LogWarning("Scene photos: a removed row's photo could not be removed ({Failure}).", ex.GetType().Name);
        }
    }
}
