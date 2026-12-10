using System.Windows;
using System.Windows.Threading;
using PdfShow.Models;
using PdfShow.Views;

namespace PdfShow;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The show must go on: log everything, never crash on a UI exception.
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Unhandled (domain)", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Unobserved task", a.Exception); a.SetObserved(); };

        Log.Info($"PDFSHOW {Services.UpdateChecker.CurrentVersion} starting");
        var settings = AppSettings.Load();
        var win = new PresenterWindow(settings, e.Args);
        MainWindow = win;
        win.Show();
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled (UI)", e.Exception);
        e.Handled = true;
    }
}
