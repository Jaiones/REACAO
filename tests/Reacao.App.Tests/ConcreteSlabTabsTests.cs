using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Xunit;

namespace Reacao.App.Tests;

// Abas Lajes e Punção da tela "Concreto NBR 6118" no exemplo completo (laje maciça de 12 cm em C30 apoiada nas vigas do
// mezanino). As contas são de SlabChecks (conferidas em Reacao.Editor.Tests.SlabChecksTests); aqui só se confere que a
// tela mostra a laje e, na aba própria, a parede.
public sealed class ConcreteSlabTabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [AvaloniaFact]
    public async Task Concrete_screen_lists_the_mezzanine_slab()
    {
        await _s.Vm.OpenExampleAsync(Reacao.App.ViewModels.MainWindowViewModel.FullExample);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;

        var row = Assert.Single(_s.Vm.ConcreteChecks!.SlabRows);
        Assert.Equal("Laje do mezanino", row.Slab);
        Assert.Equal("12", row.Thickness);
        Assert.Equal("atende", row.Status);
        Assert.NotEmpty(row.AsBottom);
        // A laje apoia nas vigas: nenhum pilar sem viga no nó, então não há punção.
        Assert.Empty(_s.Vm.ConcreteChecks.PunchingRows);
        Assert.False(_s.Vm.ConcreteChecks.HasRibbed); // o exemplo não tem nervurada

        var wall = Assert.Single(_s.Vm.ConcreteChecks.WallRows);
        Assert.Equal("atende", wall.Status);
        Assert.StartsWith("vertical ", wall.Bars);
        var w = new Window { Width = 1300, Height = 500, Content = new Reacao.App.Views.Panes.MemberChecksView { DataContext = _s.Vm.ConcreteChecks } };
        w.Show();
        var tab = w.GetVisualDescendants().OfType<TabItem>().Single(t => Equals(t.Header, "Paredes"));
        Assert.True(tab.IsVisible);
        tab.IsSelected = true;
        w.UpdateLayout();
        if (Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS") is { Length: > 0 } shots && w.CaptureRenderedFrame() is { } frame)
            frame.Save(Path.Combine(shots, "paredes.png"), new PngBitmapEncoderOptions());
        w.Close();
    }
}
