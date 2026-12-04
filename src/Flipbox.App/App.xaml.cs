using System.Windows;
using System.Windows.Threading;
using Flipbox.App.Services;
using Flipbox.App.ViewModels;

namespace Flipbox.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        var vm = new MainViewModel(new SettingsStore(SettingsStore.DefaultPath),
            runOnUi: ui => Dispatcher.BeginInvoke(ui));
        var window = new MainWindow(vm);
        MainWindow = window;
        window.Show();

        // "Open with Flipbox" / a song path on the command line.
        if (e.Args.Length > 0 && MainViewModel.IsSupportedFile(e.Args[0]))
            await vm.LoadAsync(e.Args[0]);
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"Something went wrong:\n\n{e.Exception.Message}", "Flipbox",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
