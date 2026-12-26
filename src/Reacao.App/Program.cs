using Avalonia;
using Reacao.App.Services;

namespace Reacao.App;

internal static class Program
{
    /// <summary>Instância única no Windows e no Linux; nula no macOS, onde o sistema já reaproveita a janela.</summary>
    internal static SingleInstance? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Instance = new SingleInstance(SingleInstance.DefaultName);
            // Programa já aberto: o arquivo vai para a janela dele e este processo termina.
            if (!Instance.IsFirst && Instance.Send(args.FirstOrDefault()))
                return;
        }

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            Instance?.Dispose();
        }
    }

    /// <summary>Usado também pelo designer do Avalonia.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
