using Tropascape.Data;
using Tropascape.Domain.Models;

namespace Tropascape.Services;

/// <summary>
/// Dashboard figures for the signed-in user.
/// The Dashboard is always visible to signed-in accounts (menu rule), and the shared-history rules let every
/// active account read activity, stock movements, requisitions, deliveries, and purchase order headers.
/// Prices are not part of any dashboard result.
/// </summary>
public sealed class DashboardService
{
    private readonly DashboardRepository _repository;
    private readonly SessionService _session;

    public DashboardService(DashboardRepository repository, SessionService session)
    {
        _repository = repository;
        _session = session;
    }

    public async Task<DashboardSnapshot> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!_session.IsSignedIn)
        {
            throw new ServiceException("Sign in to open the dashboard.");
        }

        DateOnly today = PhilippineClock.Today();

        return await ServiceGuard.RunAsync(async () =>
        {
            Task<DashboardKpis> kpis = _repository.GetKpisAsync(today, cancellationToken);
            Task<IReadOnlyList<LowStockAlert>> alerts = _repository.GetLowStockAlertsAsync(today, cancellationToken);
            Task<IReadOnlyList<RecentRequisition>> requisitions = _repository.GetRecentRequisitionsAsync(cancellationToken);
            Task<IReadOnlyList<DeliveryOverviewRow>> deliveries = _repository.GetDeliveryOverviewAsync(cancellationToken);
            Task<IReadOnlyList<ActivityRow>> activities = _repository.GetRecentActivitiesAsync(cancellationToken);

            await Task.WhenAll(kpis, alerts, requisitions, deliveries, activities);

            return new DashboardSnapshot(
                await kpis,
                await alerts,
                await requisitions,
                await deliveries,
                await activities);
        });
    }

    /// <summary>Everything the Weekly Summary PDF lists, read in one pass.</summary>
    public async Task<WeeklySummaryData> LoadWeeklySummaryAsync(CancellationToken cancellationToken = default)
    {
        if (!_session.IsSignedIn)
        {
            throw new ServiceException("Sign in to open the dashboard.");
        }

        DateOnly today = PhilippineClock.Today();
        return await ServiceGuard.RunAsync(() => _repository.GetWeeklySummaryAsync(today, cancellationToken));
    }

    /// <summary>"Prepared by" for the Weekly Summary: the signed-in display name, or the email when no name is on file.</summary>
    public string PreparedBy => _session.Current is { } session
        ? (string.IsNullOrWhiteSpace(session.DisplayName) ? session.Email : session.DisplayName)
        : string.Empty;
}
