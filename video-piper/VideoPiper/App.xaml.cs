using System;
using Microsoft.Extensions.Logging;
using Uno.Resizetizer;
#if WINDOWS
using Velopack;
#endif

namespace VideoPiper;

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
    /// <c>Host.Services</>. Set once before navigation to <c>MainPage</c>.
    /// </summary>
    public static IHost Host { get; private set; } = null!;

    /// <summary>
    /// Posts an action to the UI thread. Falls back to executing inline when there is
    /// no live window (e.g. during startup before OnLaunched, or in unit tests).
    /// Wired to <c>LibraryItem.PostToUi</c> so model change notifications always fire on the UI thread.
    /// </summary>
    public static void PostToUiThread(Action action)
        => Shared.SharedThemeHelper.PostToUiThread(MainWindowInstance, action);

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
#if WINDOWS
        // Velopack bootstrap: handles installer hooks (first-run, update, uninstall)
        // and must run before any UI is created. No-op when not Velopack-installed.
        VelopackApp.Build().Run();
#endif

        // Initialize the ambient logging factory (no-op in release builds).
        InitializeLogging();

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
        // Load WinUI Resources (kept in code because App.xaml must stay empty for the XamlCompiler)
        Resources.Build(r => r.Merged(
            new Microsoft.UI.Xaml.Controls.XamlControlsResources()));

        // Studio Black theme dictionaries (Vp* token overrides): shared with the simple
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
                    services.AddSingleton<Services.ILibraryDownloadService, Services.LibraryDownloadService>();
                    services.AddSingleton<Services.ISearchService, Services.SearchService>();
                    services.AddSingleton<Services.IStreamService, Services.StreamService>();
                    services.AddSingleton<Services.ICdBurnService, Services.CdBurnService>();

                    // View models (resolved from App.Host.Services by MainPage).
                    // MainViewModel lives in the separate simple app (VideoPiper.Simple).
                    services.AddSingleton<ViewModels.LibraryViewModel>();
                    // The burn VM takes the library as its track source; forward the
                    // existing singleton so it sees the same instance.
                    services.AddSingleton<ViewModels.IBurnTrackSource>(sp => sp.GetRequiredService<ViewModels.LibraryViewModel>());
                    services.AddSingleton<ViewModels.SettingsViewModel>();
                    services.AddSingleton<ViewModels.CdBurnViewModel>();
                }));
        MainWindow = builder.Window;
        MainWindow.Title = "Video Piper";
        MainWindowInstance = MainWindow;
        Host = builder.Build();

        // Row-menu commands for the library row template (App.xaml LibraryItemTemplate):
        // that template's XAML is parsed at InitializeComponent — before any VM exists — so
        // its MenuFlyout items bind through DynamicResource. Register the command objects
        // here so they resolve when a row is instantiated.
        var libraryVmForRows = Host.Services.GetRequiredService<ViewModels.LibraryViewModel>();
        Resources["VpRowPlayCommand"] = libraryVmForRows.PlayItemCommand;
        Resources["VpRowDownloadAudioCommand"] = libraryVmForRows.DownloadItemAudioCommand;
        Resources["VpRowDownloadVideoCommand"] = libraryVmForRows.DownloadItemVideoCommand;
        Resources["VpRowOpenFolderCommand"] = libraryVmForRows.OpenFolderItemCommand;
        Resources["VpRowDeleteCommand"] = libraryVmForRows.DeleteItemCommand;

        // The LibraryItem model is compiled standalone by the test project (no App
        // reference), so it cannot reach the dispatcher directly. Wire its
        // change-notification marshal to the UI thread here: worker threads mutate
        // bound models, and a PropertyChanged raised off the UI thread throws
        // COMException in the WinRT binding layer.
        Models.LibraryItem.PostToUi = PostToUiThread;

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
            // configuring the new page by passing relevant information as a navigation
            // parameter
            rootFrame.Navigate(typeof(MainPage), args.Arguments);
        }

        // Single source for the theme state (#102): every SetTheme call (any surface —
        // title-strip glyph, settings toggle, Ctrl+T) repaints through this
        // subscription; the startup call applies the persisted theme once.
        Services.PreferencesService.ThemeChanged += OnThemeChanged;
        SetTheme(Services.PreferencesService.GetTheme() != "light");

        // Remember + restore the window size (shared helper; per-app keys, spec §6).
        Shared.SharedThemeHelper.ConfigureWindowSize(MainWindow, isSimple: false, defaultW: 1060, defaultH: 740);

        MainWindow.SetWindowIcon();
        // Ensure the current window is active
        MainWindow.Activate();
    }

    /// <summary>Applies the window theme. Subscribed to <see cref="Services.PreferencesService.ThemeChanged"/>
    /// so every persisted toggle (title-strip glyph, settings toggle, Ctrl+T) repaints
    /// without a restart (#102).</summary>
    public static void SetTheme(bool isDark)
        => Shared.SharedThemeHelper.ApplyTheme(MainWindowInstance, isDark);

    private static void OnThemeChanged(string? theme) => SetTheme(theme != "light");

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

            // Generic Xaml events
            // builder.AddFilter("Microsoft.UI.Xaml", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.VisualStateGroup", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.StateTriggerBase", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.UIElement", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.FrameworkElement", LogLevel.Trace );

            // Layouter specific messages
            // builder.AddFilter("Microsoft.UI.Xaml.Controls", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.Controls.Layouter", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.Controls.Panel", LogLevel.Debug );

            // builder.AddFilter("Windows.Storage", LogLevel.Debug );

            // Binding related messages
            // builder.AddFilter("Microsoft.UI.Xaml.Data", LogLevel.Debug );
            // builder.AddFilter("Microsoft.UI.Xaml.Data", LogLevel.Debug );

            // Binder memory references tracking
            // builder.AddFilter("Uno.UI.DataBinding.BinderReferenceHolder", LogLevel.Debug );

            // DevServer and HotReload related
            // builder.AddFilter("Uno.UI.RemoteControl", LogLevel.Information);

            // Debug JS interop
            // builder.AddFilter("Uno.Foundation.WebAssemblyRuntime", LogLevel.Debug );
        });

        global::Uno.Extensions.LogExtensionPoint.AmbientLoggerFactory = factory;
        Log.Initialize(factory);

#if HAS_UNO
        global::Uno.UI.Adapter.Microsoft.Extensions.Logging.LoggingAdapter.Initialize();
#endif
#endif
    }
}
