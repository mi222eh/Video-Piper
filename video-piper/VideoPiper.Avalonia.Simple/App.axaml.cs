using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using VideoPiper.Avalonia.Simple.ViewModels;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Avalonia.Simple;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;
    public static MainWindow? MainWindowInstance { get; private set; }

    public static void PostToUiThread(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection();

            // Register services (interface -> implementation, singleton)
            services.AddSingleton<IToolUpdateService, ToolUpdateService>();
            services.AddSingleton<IAppUpdateService, AppUpdateService>();
            services.AddSingleton<ISystemService, SystemService>();
            services.AddSingleton<IDownloadService, DownloadService>();

            // View models
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<SettingsViewModel>(sp => new SettingsViewModel(
                sp.GetRequiredService<IAppUpdateService>(),
                sp.GetRequiredService<IToolUpdateService>(),
                showLibrarySettings: false));

            Services = services.BuildServiceProvider();

            // Wire up the UI-thread marshal hooks
            MainViewModel.PostToUi = PostToUiThread;
            SettingsViewModel.PostToUi = PostToUiThread;

            MainWindowInstance = new MainWindow();
            desktop.MainWindow = MainWindowInstance;

            // Apply persisted theme
            PreferencesService.ThemeChanged += _ => ApplyTheme();
            ApplyTheme();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void ApplyTheme()
    {
        var isDark = PreferencesService.GetTheme() != "light";
        RequestedThemeVariant = isDark ? ThemeVariant.Dark : ThemeVariant.Light;
    }
}