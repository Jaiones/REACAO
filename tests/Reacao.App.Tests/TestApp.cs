using Avalonia;
using Avalonia.Headless;
using Reacao.App.Tests;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]
[assembly: AssemblyFixture(typeof(WarmUi))]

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

/// <summary>
/// Monta o aplicativo uma vez antes de qualquer teste. O Avalonia solta o Dispatcher a cada teste de tela e o toma de novo na
/// montagem; a primeira, ainda fria, leva centenas de ms, e nesse meio um teste comum em outra thread que crie um objeto da
/// tela ficava com o Dispatcher ("a different thread owns it", CI de 26/12).
/// shortcut: a janela de alguns ms das montagens seguintes continua; isolamento por assembly se voltar a falhar.
/// </summary>
public sealed class WarmUi : IAsyncLifetime
{
    public async ValueTask InitializeAsync() =>
        await HeadlessUnitTestSession.GetOrStartForAssembly(typeof(WarmUi).Assembly).Dispatch(() => { }, CancellationToken.None);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
