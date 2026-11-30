using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Delivery reads and actions. Every method checks the database permission first.
///
/// Permissions (from the web migrations):
///   Screen access:            receive_delivery, inspect_delivery, finalize_delivery, resolve_discrepancy, correct_delivery, approve_correction, review_invoice
///   Start receiving, record lines, receipt photos: receive_delivery (every active role, migration 070)
///   Record a discrepancy:     inspect_delivery
///   Resolve a discrepancy:    resolve_discrepancy (the recorder may resolve it too; flagged in the activity log)
///   Finalize:                 finalize_delivery
///   Request a correction:     correct_delivery
///   Decide a correction:      approve_correction (an approver may decide their own; flagged in the activity log)
///
/// Receipt photos are compressed to a 1280 px wide JPEG and stored as bytes in dbo.delivery_receipt_photos.photo_bytes.
/// No photo file is written to disk.
/// </summary>
public sealed class DeliveryService
{
    public static readonly IReadOnlyList<string> AccessCodes =
    [
        PermissionCodes.ReceiveDelivery,
        PermissionCodes.InspectDelivery,
        PermissionCodes.FinalizeDelivery,
        PermissionCodes.ResolveDiscrepancy,
        PermissionCodes.CorrectDelivery,
        PermissionCodes.ApproveCorrection,
        PermissionCodes.ReviewInvoice,
    ];

    private const string AccessDenied = "You do not have permission to open Delivery.";
    private const int ReasonLimit = 500;
    private const int PhotoMaxWidth = 1280;
    private const long PhotoQuality = 70L;

    private static readonly string[] DiscrepancyTypes = ["shortage", "damage", "substitution", "other"];
    private static readonly string[] ResolutionTypes = ["credited_by_supplier", "redelivery_needed", "accepted_as_is", "written_off"];

    private readonly DeliveryRepository _repository;
    private readonly PermissionService _permissions;

    public DeliveryService(DeliveryRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    // ---------- reads ----------

    public async Task<IReadOnlyList<DeliveryRow>> GetDeliveriesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListDeliveriesAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<WaitingOrderRow>> GetWaitingOrdersAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListWaitingOrdersAsync(cancellationToken));
    }

    public async Task<DeliveryDetail?> GetDetailAsync(Guid deliveryId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.GetDetailAsync(deliveryId, cancellationToken));
    }

    public async Task<IReadOnlyList<DiscrepancyRow>> GetDiscrepanciesAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListDiscrepanciesAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<DeliveryCorrectionRow>> GetCorrectionsAsync(CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.ListCorrectionsAsync(cancellationToken));
    }

    // ---------- receiving ----------

    /// <summary>Starts receiving for one order. Returns the new delivery id and code.</summary>
    public async Task<(Guid Id, string Code)> StartReceivingAsync(Guid poId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReceiveDelivery, "You do not have permission to receive deliveries.");
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.StartReceivingAsync(me, poId, cancellationToken));
    }

    /// <summary>Records one received line. Accepted plus rejected must equal received. Accepted goods get an automatic batch number.</summary>
    public async Task RecordLineAsync(
        Guid deliveryId,
        Guid poLineId,
        decimal received,
        decimal accepted,
        decimal rejected,
        DateOnly? expiry,
        CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReceiveDelivery, "You do not have permission to receive deliveries.");

        if (received <= 0)
        {
            throw new ServiceException("Received quantity must be greater than zero.");
        }

        if (accepted < 0 || rejected < 0)
        {
            throw new ServiceException("Accepted and rejected quantities must be zero or more.");
        }

        if (accepted + rejected != received)
        {
            throw new ServiceException("Accepted plus rejected must equal received.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RecordLineAsync(me, deliveryId, poLineId, received, accepted, rejected, expiry, cancellationToken));
    }

    // ---------- receipt photos ----------

    /// <summary>
    /// Compresses a photo to a JPEG and stores its bytes in the database against the delivery.
    /// Returns the new photo id.
    /// </summary>
    public async Task<Guid> AddPhotoAsync(Guid deliveryId, string deliveryCode, string sourcePath, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReceiveDelivery, "You do not have permission to add receipt photos.");

        if (!File.Exists(sourcePath))
        {
            throw new ServiceException("Choose a photo file.");
        }

        byte[] bytes;
        try
        {
            bytes = CompressPhoto(sourcePath);
        }
        catch (Exception)
        {
            throw new ServiceException("Could not read this photo. Try another one.");
        }

        string label = $"{Sanitize(deliveryCode)}-{Guid.NewGuid():N}.jpg";
        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.AddPhotoAsync(me, deliveryId, label, bytes, cancellationToken));
    }

    /// <summary>Loads the stored JPEG of one photo, for viewing. Only the photo that is viewed is loaded.</summary>
    public async Task<ReceiptPhotoFile?> GetPhotoAsync(Guid photoId, CancellationToken cancellationToken = default)
    {
        await RequireAnyAsync(AccessDenied, AccessCodes);
        return await ServiceGuard.RunAsync(() => _repository.GetPhotoAsync(photoId, cancellationToken));
    }

    /// <summary>Removes a photo you added, while the delivery is open.</summary>
    public async Task RemovePhotoAsync(Guid photoId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ReceiveDelivery, "You do not have permission to remove receipt photos.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RemovePhotoAsync(me, photoId, cancellationToken));
    }

    /// <summary>The signed-in user's id. Used to hide actions the user may not take on their own records.</summary>
    public Guid CurrentUserId() => ParseUserId();

    // ---------- finalize ----------

    /// <summary>
    /// Finalizes a delivery. Refused with open discrepancies or without a receipt photo. Queues the finalize email
    /// and completes any Restock Form that is fully accepted.
    /// </summary>
    public async Task FinalizeAsync(Guid deliveryId, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.FinalizeDelivery, "You do not have permission to finalize deliveries.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.FinalizeAsync(me, deliveryId, cancellationToken));
    }

    // ---------- discrepancies ----------

    public async Task RecordDiscrepancyAsync(Guid deliveryLineId, string type, decimal qty, string? description, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.InspectDelivery, "You do not have permission to record discrepancies.");

        if (!DiscrepancyTypes.Contains(type))
        {
            throw new ServiceException("Choose a valid discrepancy type.");
        }

        if (qty <= 0)
        {
            throw new ServiceException("Quantity must be greater than zero.");
        }

        string? text = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (text is { Length: > ReasonLimit })
        {
            throw new ServiceException($"The description is limited to {ReasonLimit} characters.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RecordDiscrepancyAsync(me, deliveryLineId, type, qty, text, cancellationToken));
    }

    /// <summary>
    /// Resolves an open discrepancy. Returns the redelivery order code when one was created, otherwise null.
    /// Write-offs create a pending adjustment; stock changes only after approval.
    /// </summary>
    public async Task<string?> ResolveDiscrepancyAsync(Guid discrepancyId, string resolutionType, string note, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ResolveDiscrepancy, "You do not have permission to resolve discrepancies.");

        if (!ResolutionTypes.Contains(resolutionType))
        {
            throw new ServiceException("Choose a resolution type.");
        }

        string text = note?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("Enter a resolution note.");
        }

        if (text.Length > ReasonLimit)
        {
            throw new ServiceException($"The note is limited to {ReasonLimit} characters.");
        }

        Guid me = ParseUserId();
        return await ServiceGuard.RunAsync(() => _repository.ResolveDiscrepancyAsync(me, discrepancyId, text, resolutionType, PhilippineClock.Today(), cancellationToken));
    }

    // ---------- corrections ----------

    public async Task RequestCorrectionAsync(Guid deliveryId, string reason, IReadOnlyList<(Guid DeliveryLineId, decimal Qty)> lines, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.CorrectDelivery, "You do not have permission to request delivery corrections.");

        string text = reason?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            throw new ServiceException("A reason is required.");
        }

        if (text.Length > ReasonLimit)
        {
            throw new ServiceException($"The reason is limited to {ReasonLimit} characters.");
        }

        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.RequestCorrectionAsync(me, deliveryId, text, lines, cancellationToken));
    }

    /// <summary>Approves or rejects a correction. An approver may decide their own (flagged in the activity log). Approval creates pending adjustments.</summary>
    public async Task DecideCorrectionAsync(Guid correctionId, bool approve, CancellationToken cancellationToken = default)
    {
        await RequireAsync(PermissionCodes.ApproveCorrection, "You do not have permission to decide delivery corrections.");
        Guid me = ParseUserId();
        await ServiceGuard.RunAsync(() => _repository.DecideCorrectionAsync(me, correctionId, approve, cancellationToken));
    }

    // ---------- helpers ----------

    /// <summary>
    /// Compresses a photo to a JPEG at most 1280 px wide (quality 70), returned as bytes. Nothing is written to disk.
    /// </summary>
    private static byte[] CompressPhoto(string sourcePath)
    {
        using Image source = Image.FromFile(sourcePath);
        int width = Math.Min(PhotoMaxWidth, source.Width);
        int height = (int)Math.Round(source.Height * (width / (double)source.Width));

        using Bitmap bitmap = new(width, height);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(source, 0, 0, width, height);
        }

        ImageCodecInfo encoder = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
        using EncoderParameters parameters = new(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, PhotoQuality);

        using MemoryStream stream = new();
        bitmap.Save(stream, encoder, parameters);
        return stream.ToArray();
    }

    /// <summary>Keeps a file name readable and safe: letters, digits, dash, and underscore only.</summary>
    private static string Sanitize(string text) =>
        new(text.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());

    private async Task RequireAsync(string code, string denyMessage)
    {
        if (!await _permissions.HasAsync(code))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private async Task RequireAnyAsync(string denyMessage, IReadOnlyList<string> codes)
    {
        if (!await _permissions.HasAnyAsync(codes.ToArray()))
        {
            throw new ServiceException(denyMessage);
        }
    }

    private Guid ParseUserId()
    {
        return Guid.Parse(_permissions.CurrentUserId());
    }
}
