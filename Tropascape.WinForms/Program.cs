using Tropascape.Services;
using Tropascape.WinForms.Forms;
using Tropascape.WinForms.Views;

namespace Tropascape.WinForms;

internal static class Program
{
    /// <summary>
    /// Starts the app. Creates TropascapeDb if needed, starts the background jobs, then shows the sign-in form and the main window.
    /// Log Out returns to the sign-in form. Closing the main window ends the app and stops the background jobs.
    /// </summary>
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // Any unhandled exception shows a clear message instead of closing the app without explanation.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowUnexpectedError(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowUnexpectedError(e.ExceptionObject as Exception);

        AppServices services;

        try
        {
            services = DatabaseService.InitializeAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            FeedbackDialog.Show(null, "Tropascape", "Could not start the database. " + ex.Message, isError: true);
            return;
        }

        using CancellationTokenSource jobs = new();
        Task jobTask = services.ScheduledJobs.RunAsync(jobs.Token);

        try
        {
            RunScreens(services);
        }
        finally
        {
            // Stop the background jobs, then give any in-flight database write a few seconds to finish.
            jobs.Cancel();
            try
            {
                jobTask.Wait(TimeSpan.FromSeconds(5));
            }
            catch (AggregateException)
            {
                // The jobs already logged their own errors; closing must not fail here.
            }
        }
    }

    private static void ShowUnexpectedError(Exception? error)
    {
        string detail = error?.Message ?? "Unknown error.";
        FeedbackDialog.Show(
            null,
            "Tropascape",
            "Tropascape hit an unexpected error. Save your work, then try the action again. Details: " + detail,
            isError: true);
    }

    private static void RunScreens(AppServices services)
    {
        while (true)
        {
            Dictionary<string, bool>? loadedPermissions;

            using (LoginForm login = new(services.Auth, services.Permissions))
            {
                if (login.ShowDialog() != DialogResult.OK || login.LoadedPermissions is null)
                {
                    return;
                }

                loadedPermissions = login.LoadedPermissions;
            }

            using MainForm main = new(
                services.Auth,
                loadedPermissions,
                services.Session,
                services.Dashboard,
                services.Inventory,
                services.Requisition,
                services.Purchasing,
                services.Delivery,
                services.Notifications,
                services.Settings);

            if (main.ShowDialog() != DialogResult.Retry)
            {
                return;
            }
        }
    }
}
