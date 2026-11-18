using Tropascape.Data;
using Tropascape.Data.Database;

namespace Tropascape.Services;

/// <summary>
/// The services the WinForms app needs. Built once at startup.
/// </summary>
public sealed class AppServices
{
    public required AuthService Auth { get; init; }

    public required PermissionService Permissions { get; init; }

    public required SessionService Session { get; init; }

    public required DashboardService Dashboard { get; init; }

    public required InventoryService Inventory { get; init; }

    public required RequisitionService Requisition { get; init; }

    public required PurchasingService Purchasing { get; init; }

    public required DeliveryService Delivery { get; init; }

    public required NotificationService Notifications { get; init; }

    public required ScheduledJobService ScheduledJobs { get; init; }

    public required SettingsService Settings { get; init; }
}

/// <summary>
/// Creates TropascapeDb on startup, then builds the services. WinForms calls only this class, never Data.
/// </summary>
public static class DatabaseService
{
    public static async Task<AppServices> InitializeAsync(CancellationToken cancellationToken = default)
    {
        string connectionString = await DatabaseBootstrapper.InitializeAsync(cancellationToken);

        AccountRepository account = new(connectionString);
        AuthRepository authRepository = new(connectionString);
        DashboardRepository dashboardRepository = new(connectionString);
        InventoryRepository inventoryRepository = new(connectionString);
        RequisitionRepository requisitionRepository = new(connectionString);
        PurchasingRepository purchasingRepository = new(connectionString);
        DeliveryRepository deliveryRepository = new(connectionString);
        NotificationRepository notificationRepository = new(connectionString);
        ScheduledJobRepository scheduledJobRepository = new(connectionString);
        SettingsRepository settingsRepository = new(connectionString);

        SessionService session = new();
        PermissionService permissions = new(account, session);

        return new AppServices
        {
            Auth = new AuthService(authRepository, account, session),
            Permissions = permissions,
            Session = session,
            Dashboard = new DashboardService(dashboardRepository, session),
            Inventory = new InventoryService(inventoryRepository, permissions),
            Requisition = new RequisitionService(requisitionRepository, permissions),
            Purchasing = new PurchasingService(purchasingRepository, permissions),
            Delivery = new DeliveryService(deliveryRepository, permissions),
            Notifications = new NotificationService(notificationRepository, permissions),
            ScheduledJobs = new ScheduledJobService(scheduledJobRepository, new SmtpEmailSender()),
            Settings = new SettingsService(settingsRepository, permissions),
        };
    }
}
