using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// The signed-in user's own notifications. Each user reads and marks only their own; the repository enforces that.
/// </summary>
public sealed class NotificationService
{
    private readonly NotificationRepository _repository;
    private readonly PermissionService _permissions;

    public NotificationService(NotificationRepository repository, PermissionService permissions)
    {
        _repository = repository;
        _permissions = permissions;
    }

    public async Task<NotificationFeed> GetFeedAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();
        IReadOnlyList<NotificationRow> items = await ServiceGuard.RunAsync(() => _repository.ListAsync(me, limit, cancellationToken));
        int unread = await ServiceGuard.RunAsync(() => _repository.UnreadCountAsync(me, cancellationToken));
        return new NotificationFeed(items, unread);
    }

    public async Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();
        return await ServiceGuard.RunAsync(() => _repository.UnreadCountAsync(me, cancellationToken));
    }

    public async Task MarkReadAsync(Guid notificationId, CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.MarkReadAsync(me, notificationId, cancellationToken));
    }

    public async Task MarkAllReadAsync(CancellationToken cancellationToken = default)
    {
        Guid me = CurrentUser();
        await ServiceGuard.RunAsync(() => _repository.MarkAllReadAsync(me, cancellationToken));
    }

    private Guid CurrentUser() => Guid.Parse(_permissions.CurrentUserId());
}
