using Avalonia;
using Avalonia.Headless;
using Reacao.App.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace Reacao.App.Tests;

/// <summary>Aplicativo real em modo headless, com desenho pelo Skia (ADR 0020, decisão 6).</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
