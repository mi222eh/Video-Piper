using System;
using Microsoft.Extensions.Logging;
using Uno.Resizetizer;
#if WINDOWS
using Velopack;
#endif

namespace VideoPiper.Simple;

public partial class App : Application
{
    /// <summary>
    /// Initializes the singleton application object. This is the first line of authored code
    /// executed, and as such is the logical equivalent of main() or WinMain().
    /// </summary>
    public App()
    {
        this.InitializeComponent();
    }

    protected Window? MainWindow { get; private set; }
    public static Window? MainWindowInstance { get; private set; }

    /// <summary>
    /// The application's service host (built from Uno's Hosting feature). View models and
    /// services are registered as singletons in <see cref="OnLaunched"/> and resolved from
    /// <c>Host.Services</c>. Set once before navigation to <c>MainPage</c>.
    /// </summary>
    public static IHost Host { get; private set; } = null!;

    /// <summary>
    /// Posts an action to the UI thread. Falls back to executing inline when there is
    /// no live window (e.g. during startup before OnLaunched, or in unit tests).
    /// </summary>
    public static void PostToUiThread(Action action)
        => Shared.SharedThemeHelper.PostToUiThread(MainWindowInstance, action);

    /// <summary>Applies the window theme. Subscribed to
    /// <see cref="Services.PreferencesService.ThemeChanged"/> so every persisted
    /// toggle (settings toggle, MainViewModel) repaints without a restart (#102).</summary>
    public static void SetTheme(bool isDark)
        => Shared.SharedThemeHelper.ApplyTheme(MainWindowInstance, isDark);

    private static void OnThemeChanged(string? theme) => SetTheme(theme != "light");

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if WINDOWS
        // Velopack bootstrap: handles installer hooks (first-run, update, uninstall)
        // and must run before any UI is created. No-op when not Velopack-installed.
        VelopackApp.Build().Run();
#endif

        // Initialize the ambient logging factory (no-op in release builds).
        InitializeLogging();
        InitializeUnoMcp();

        // First-chance exception logging: capture unhandled exceptions and unobserved
        // task exceptions so they are visible in the same log pipeline instead of dying silently.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            var ex = e.ExceptionObject is Exception exObj ? exObj : new Exception(e.ExceptionObject?.ToString());
            Log.For(typeof(App)).LogError(ex, "Unhandled exception");
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.For(typeof(App)).LogError(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        // This app checks its OWN Velopack feed (channel win-simple), not the advanced
        // app's. The shared AppUpdateService defaults to the advanced identity; override
        // both before any check runs (spec §8.5).
        Services.AppUpdateService.AppId = "VideoPiperSimple";
        Services.AppUpdateService.FeedUrl = "https://github.com/mi222eh/Video-Piper/releases/download/win-simple/";

        // Load WinUI Resources (kept in code because App.xaml must stay empty for the XamlCompiler)
        Resources.Build(r => r.Merged(
            new Microsoft.UI.Xaml.Controls.XamlControlsResources()));

        // Studio Black theme dictionaries (Vp* token overrides): shared with the advanced
        // app via VideoPiper.Shared/Ui/SharedThemeHelper.cs — one source for both apps.
        Shared.SharedThemeHelper.ConfigureThemeDictionaries(Application.Current.Resources);

        var builder = this.CreateBuilder(args)
            .Configure(host => host
                .ConfigureServices((context, services) =>
                {
                    // Services (interface -> implementation, singleton).
                    services.AddSingleton<Services.IToolUpdateService, Services.ToolUpdateService>();
                    services.AddSingleton<Services.IAppUpdateService, Services.AppUpdateService>();
                    services.AddSingleton<Services.ISystemService, Services.SystemService>();
                    services.AddSingleton<Services.IDownloadService, Services.DownloadService>();

                    // View models (resolved from App.Host.Services by MainPage).
                    services.AddSingleton<ViewModels.MainViewModel>();
                    // The settings VM is shared with the advanced app (VideoPiper.Core);
                    // this app hides the library card — one-off downloads have no library.
                    services.AddSingleton<ViewModels.SettingsViewModel>(sp => new ViewModels.SettingsViewModel(
                        sp.GetRequiredService<Services.IAppUpdateService>(),
                        sp.GetRequiredService<Services.IToolUpdateService>(),
                        showLibrarySettings: false));
                }));
        MainWindow = builder.Window;
        MainWindow.Title = "Video Piper Enkel";
        MainWindowInstance = MainWindow;
        Host = builder.Build();

        // SettingsViewModel lives in VideoPiper.Core (no App reference), so its
        // UI-thread marshal goes through the pluggable hook wired here. The theme
        // state is single-sourced in PreferencesService (#102): the service raises
        // ThemeChanged and this app applies the window theme below.
        ViewModels.SettingsViewModel.PostToUi = PostToUiThread;
#if WINDOWS
        // The shared folder picker needs a window handle to parent its dialog to.
        Services.FolderPickerService.GetMainWindow = () => MainWindowInstance;
#endif
// Debug-only UseStudio() helper is intentionally omitted; the shared
        // Vp* tokens provide the app's theme styling in Debug and Release.

        // MainViewModel (this app) marshals observable updates through the same hook.
        ViewModels.MainViewModel.PostToUi = PostToUiThread;

        // Do not repeat app initialization when the Window already has content,
        // just ensure that the window is active
        if (MainWindow.Content is not Frame rootFrame)
        {
            // Create a Frame to act as the navigation context and navigate to the first page
            rootFrame = new Frame();

            // Place the frame in the current Window
            MainWindow.Content = rootFrame;

            rootFrame.NavigationFailed += OnNavigationFailed;
        }

        if (rootFrame.Content == null)
        {
            // When the navigation stack isn't restored navigate to the first page,
            // configuring the new page by passing required information as a navigation
            // parameter.
            rootFrame.Navigate(typeof(MainPage), args.Arguments);
        }

        // Single source for the theme state (#102): every SetTheme call (any surface)
        // repaints through this subscription; the startup call applies the persisted
        // theme once.
        Services.PreferencesService.ThemeChanged += OnThemeChanged;
        SetTheme(Services.PreferencesService.GetTheme() != "light");

        // Remember + restore the window size (shared helper; per-app keys). The simple
        // downloader defaults to the 820x560 compact footprint from the 3.4.5 redesign.
        Shared.SharedThemeHelper.ConfigureWindowSize(MainWindow, isSimple: true, defaultW: 820, defaultH: 560);

        MainWindow.SetWindowIcon();
        // Ensure the current window is active
        MainWindow.Activate();
    }

    /// <summary>
    /// Invoked when Navigation to a certain page fails
    /// </summary>
    /// <param name="sender">The Frame which failed navigation</param>
    /// <param name="e">Details about the navigation failure</param>
    void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
    {
        throw new InvalidOperationException($"Failed to load {e.SourcePageType.FullName}: {e.Exception}");
    }

    /// <summary>
    /// Configures global Uno Platform logging
    /// </summary>
    public static void InitializeLogging()
    {
#if DEBUG
        // Logging is disabled by default for release builds, as it incurs a significant
        // initialization cost from Microsoft.Extensions.Logging setup. If startup performance
        // is a concern for your application, keep this disabled. If you're running on the web or
        // desktop targets, you can use URL or command line parameters to enable it.
        //
        // For more performance documentation: https://platform.uno/docs/articles/Uno-UI-Performance.html

        var factory = LoggerFactory.Create(builder =>
        {
#if __WASM__
            builder.AddProvider(new global::Uno.Extensions.Logging.WebAssembly.WebAssemblyConsoleLoggerProvider());
#elif __IOS__
            builder.AddProvider(new global::Uno.Extensions.Logging.OSLogLoggerProvider());

            // Log to the Visual Studio Debug console
            builder.AddConsole();
#else
            builder.AddConsole();
#endif

            // Exclude logs below this level
            builder.SetMinimumLevel(LogLevel.Information);

            // Default filters for Uno Platform namespaces
            builder.AddFilter("Uno", LogLevel.Warning);
            builder.AddFilter("Windows", LogLevel.Warning);
            builder.AddFilter("Microsoft", LogLevel.Warning);
        });

        global::Uno.Extensions.LogExtensionPoint.AmbientLoggerFactory = factory;
        Log.Initialize(factory);

#if HAS_UNO
        global::Uno.UI.Adapter.Microsoft.Extensions.Logging.LoggingAdapter.Initialize();
#endif
#endif
    }

    /// <summary>
    /// Starts Uno's RemoteControl client in Debug builds. The WinAppSDK generator does not
    /// emit the usual RemoteControl initializer, so the app initializes it explicitly. The
    /// Uno.UI.App.Mcp.Client module registers its MCP handler through this client; the
    /// DevServer host supplies the MCP endpoint and tools.
    /// </summary>
    private static void InitializeUnoMcp()
    {
#if DEBUG
        try
        {
            // RemoteControlClient reads UNO_DEV_SERVER_HOST and UNO_DEV_SERVER_PORT from
            // the environment. Keep this out of Release builds and published installs.
            global::Uno.UI.RemoteControl.RemoteControlClient.Initialize(typeof(App));
        }
        catch (Exception ex)
        {
            // MCP is a development aid only; never prevent the application from starting.
            Log.For(typeof(App)).LogWarning(ex, "Uno MCP RemoteControl initialization failed.");
        }
#endif
    }
}