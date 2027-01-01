using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using VideoPiper.Avalonia.ViewModels;
using VideoPiper.Services;

namespace VideoPiper.Avalonia;

public partial class App : Application
{
    /// <summary>Service provider for the app (mirrors the WinUI app's Uno host).
    /// Built lazily so headless test apps (which never run the builder) can resolve VMs.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    public static IServiceProvider EnsureServices()
    {
        if (Services is null)
        {
            Services = BuildServices();
        }
        return Services;
    }

    private static IServiceProvider BuildServices() => new ServiceCollection()
        .AddSingleton<IToolUpdateService, ToolUpdateService>()
        .AddSingleton<ISystemService, SystemService>()
        .AddSingleton<IDownloadService, DownloadService>()
        .AddSingleton<ILibraryDownloadService, LibraryDownloadService>()
        .AddSingleton<ISearchService, SearchService>()
        .AddSingleton<IStreamService, StreamService>()
        .AddSingleton<LibraryViewModel>()
        .AddSingleton<ShellViewModel>()
        .AddSingleton<PlayerViewModel>()
        .BuildServiceProvider();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Services = EnsureServices();

        ApplyTheme();
        PreferencesService.ThemeChanged += _ => ApplyTheme();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Applies the persisted theme: Fluent variant + the Vp* token dictionary
    /// (Themes/Dark.axaml or Themes/Light.axaml) merged into the application
    /// resources, so code-built views can look brushes up by key like the WinUI app.
    /// </summary>
    private void ApplyTheme()
    {
        var light = PreferencesService.GetTheme() == "light";
        var dict = LoadTokens(light);
        if (dict is not null)
        {
            Resources.MergedDictionaries.Clear();
            Resources.MergedDictionaries.Add(dict);
        }
    }

    /// <summary>Loads Themes/Dark.axaml or Themes/Light.axaml at runtime; the loader's
    /// (baseUri, uri) argument order is not stable across versions, so try both.</summary>
    private static ResourceDictionary? LoadTokens(bool light)
    {
        var target = new Uri(light
            ? "avares://VideoPiper.Avalonia/Themes/Light.axaml"
            : "avares://VideoPiper.Avalonia/Themes/Dark.axaml");
        var avares = new Uri("avares://VideoPiper.Avalonia/");
        return AvaloniaXamlLoader.Load(target, avares) as ResourceDictionary
            ?? AvaloniaXamlLoader.Load(avares, target) as ResourceDictionary;
    }
}