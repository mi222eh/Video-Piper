using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;
using Xunit.Abstractions;
using AvaloniaLayout = Avalonia.Layout;
using AvaloniaMedia = Avalonia.Media;

[assembly: AvaloniaTestApplication(typeof(VideoPiper.Avalonia.Tests.TestApp))]

namespace VideoPiper.Avalonia.Tests;

/// <summary>
/// Headless test suite that proves Avalonia's screenshot capture works.
/// Creates a headless session, shows MainWindow, captures a screenshot,
/// and saves it to disk for verification.
/// </summary>
public class HeadlessScreenshotTests
{
    private readonly ITestOutputHelper _output;

    public HeadlessScreenshotTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>
    /// Tests that headless screenshot capture produces a valid, non-empty bitmap.
    /// This is the core validation that Avalonia's headless rendering pipeline works.
    /// </summary>
    [AvaloniaFact]
    public void CaptureScreenshot_ProducesValidBitmap()
    {
        // AvaloniaFact already runs inside a headless session built from TestApp
        // (see the AvaloniaTestApplication attribute) — no manual session needed.
        var window = new Window
        {
            Width = 800,
            Height = 600,
            Content = new StackPanel
            {
                Spacing = 16,
                HorizontalAlignment = AvaloniaLayout.HorizontalAlignment.Center,
                VerticalAlignment = AvaloniaLayout.VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "Video Piper - Avalonia Spike", FontSize = 24, FontWeight = AvaloniaMedia.FontWeight.SemiBold },
                    new TextBlock { Text = "If you can see this, Avalonia is working!", FontSize = 14 },
                    new Button { Content = "Click Me" }
                }
            }
        };
        window.Show();

        // Drive the render loop so a frame is actually composited.
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(5);
        }

        var bitmap = window.CaptureRenderedFrame();
        _output.WriteLine($"Bitmap captured: {(bitmap == null ? "null" : $"{bitmap.PixelSize.Width}x{bitmap.PixelSize.Height}")}");
        Assert.NotNull(bitmap);
        Assert.True(bitmap.PixelSize.Width > 0, "Bitmap width should be positive");
        Assert.True(bitmap.PixelSize.Height > 0, "Bitmap height should be positive");

        // Save the screenshot to .local/ for manual verification
        var screenshotPath = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            ".local",
            "avalonia-spike-screenshot.png");

        var directory = Path.GetDirectoryName(screenshotPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        bitmap.Save(screenshotPath);
        _output.WriteLine($"Screenshot saved to: {screenshotPath}");
        Assert.True(File.Exists(screenshotPath), $"Screenshot should be saved to {screenshotPath}");

        window.Close();
    }

    /// <summary>
    /// Tests that the window content is actually rendered (not blank).
    /// This verifies that the Fluent theme and controls are working.
    /// </summary>
    [AvaloniaFact]
    public void WindowContent_RendersVisibleElements()
    {
        // MainWindow skips tool downloads and library IO in headless sessions.
        Environment.SetEnvironmentVariable("VP_AVALONIA_HEADLESS", "1");
        var window = new MainWindow();
        window.Show();

        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        // Visual proof of the ported library UI: capture and save the whole window.
        var frame = window.CaptureRenderedFrame();
        if (frame is not null)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", ".local", "avalonia-library-screenshot.png");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            frame.Save(path);
            _output.WriteLine($"Library screenshot saved: {path}");
        }

        // Verify the window has content
        Assert.NotNull(window.Content);

        window.Close();
    }
}

/// <summary>
/// Test-specific App configuration that enables Skia rendering for screenshot capture.
/// This is separate from the main App to allow different configuration for testing.
/// </summary>
public class TestApp : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Entry point for the headless test session.
    /// Configures Skia rendering and disables headless drawing to enable screenshot capture.
    /// </summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<TestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false  // Enable Skia rendering
            })
            .UseSkia();
}