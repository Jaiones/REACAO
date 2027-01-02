using Reacao.App.Localization;
using Reacao.App.Modules.Concreto;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Codes.Concrete.Walls;
using Xunit;

namespace Reacao.App.Tests;

// Abas Muros e Consolos e furos do módulo Concreto: a tela só lê os campos (cm e m) e chama RetainingWall, Corbel e
// BeamHoles (contas e fontes em RetainingWallTests, CorbelTests e BeamHoleTests). Os valores padrão dos campos são os
// exemplos do contrato da frente Concreto.
public sealed class ConcretePiecesTests
{
    private static string N(double v, string f = "0.##") => v.ToString(f, new System.Globalization.CultureInfo("pt-BR"));

    [Fact]
    public void Retaining_wall_shows_safety_factors_and_stem_steel()
    {
        var vm = new ConcreteModuleViewModel(new Localizer());
        vm.DesignWallCommand.Execute(null);
        var r = RetainingWall.Check(new(3, 0.25, 0.6, 1.4, 0.4), new(18, 30, 0.5, 200, 10), new ConcreteDesignParameters(25));
        Assert.Contains($"Tombamento FS = {N(r.Overturning)}", vm.WallResult, StringComparison.Ordinal);
        Assert.Contains($"As = {N(r.StemSteel * 1e4)} cm²/m", vm.WallResult, StringComparison.Ordinal);
        Assert.Contains($"Ponta: Md = {N(r.ToeMd)} kN·m/m, As = {N(r.ToeSteel * 1e4)} cm²/m", vm.WallResult, StringComparison.Ordinal);
        Assert.Contains($"Talão: Md = {N(Math.Abs(r.HeelMd))} kN·m/m, As = {N(r.HeelSteel * 1e4)} cm²/m", vm.WallResult, StringComparison.Ordinal);
        Assert.Contains($"fuste Vd = {N(r.StemVd)} e VRd1 = {N(r.StemVRd1)} kN/m; ponta {N(r.ToeVd)} e {N(r.ToeVRd1)}; talão {N(r.HeelVd)} e {N(r.HeelVRd1)}", vm.WallResult, StringComparison.Ordinal);
        Assert.True(r.ToeSteel > 0 && r.HeelSteel > 0);
        Assert.Contains($"Fuste: φ {N(r.StemBars!.Diameter * 1000)} c/ {N(r.StemBars.Spacing * 100)} (", vm.WallResult, StringComparison.Ordinal);
        Assert.Contains("Não verificados: nó", vm.WallResult, StringComparison.Ordinal);

        // Fator mínimo do escritório: o mesmo muro, com um pouco mais que o fator dele, deixa de atender; abaixo de 1 é recusado.
        string Overturning() => vm.WallResult.Split(". ")[1];
        var before = Overturning();
        vm.WallMinOverturning = (r.Overturning + 0.1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        vm.DesignWallCommand.Execute(null);
        Assert.NotEqual(before, Overturning());
        vm.WallMinOverturning = "0.8";
        vm.DesignWallCommand.Execute(null);
        Assert.Contains("pelo menos 1", vm.WallResult, StringComparison.Ordinal);
    }

    [Fact]
    public void Corbel_and_gerber_use_the_strut_and_tie_model_and_long_corbel_is_redirected()
    {
        var vm = new ConcreteModuleViewModel(new Localizer()) { CalcFck = "30" };
        vm.DesignCorbelCommand.Execute(null);
        var r = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, new ConcreteDesignParameters(30));
        Assert.StartsWith($"Tirante (com γn) {N(r.Tie)} kN", vm.CorbelResult, StringComparison.Ordinal);
        Assert.Contains("suspensão = 0 cm²", vm.CorbelResult, StringComparison.Ordinal);
        Assert.DoesNotContain("Hd = 0", vm.CorbelResult, StringComparison.Ordinal);
        var layout = CorbelLayout.Of(r, 0.25, 0.30, 0.50, 0.45, 0.15, 0.03)!;
        Assert.Contains($"tirante {layout.Count} φ{N(layout.Diameter * 1000)}", vm.CorbelResult, StringComparison.Ordinal);
        vm.CorbelHd = "0"; // elastômero, o padrão: 0,16·Fd com γn = 1,2
        vm.DesignCorbelCommand.Execute(null);
        Assert.Contains($"Hd usada, com γn: {N(0.16 * 360)} kN", vm.CorbelResult, StringComparison.Ordinal);
        Assert.DoesNotContain("Hd = 0", vm.CorbelResult, StringComparison.Ordinal);
        vm.CorbelSupportIndex = 0; // sem o mínimo do apoio: o resultado diz que nenhuma foi considerada
        vm.DesignCorbelCommand.Execute(null);
        Assert.Contains("Hd = 0", vm.CorbelResult, StringComparison.Ordinal);
        vm.CorbelHd = "60";

        vm.CorbelGerber = true;
        vm.DesignCorbelCommand.Execute(null);
        var g = Corbel.Gerber(300, 60, 0.25, 0.05, 0.30, 0.50, 0.45, 0.15, new ConcreteDesignParameters(30));
        Assert.Contains($"suspensão = {N(g.Suspension * 1e4)} cm²", vm.CorbelResult, StringComparison.Ordinal);

        vm.CorbelA = "60";
        vm.DesignCorbelCommand.Execute(null);
        Assert.StartsWith("a > d", vm.CorbelResult, StringComparison.Ordinal);
    }

    [Fact]
    public void Hole_lists_the_conditions_not_met()
    {
        var vm = new ConcreteModuleViewModel(new Localizer());
        vm.CheckHoleCommand.Execute(null);
        Assert.StartsWith("Dispensa a verificação", vm.HoleResult, StringComparison.Ordinal); // 10 cm, a 1,5 m ≥ 2h = 1,2 m

        vm.HoleSize = "15";
        vm.HoleToSupport = "0,8";
        vm.CheckHoleCommand.Execute(null);
        Assert.Equal("Verifique a seção remanescente e detalhe o reforço. Condições não cumpridas: a) zona tracionada e a 2h do apoio; b) até 12 cm e h/3.",
            vm.HoleResult);

        vm.HoleToFace = "5";
        vm.HoleCover = "3";
        vm.CheckHoleCommand.Execute(null);
        Assert.StartsWith("Furo perto demais", vm.HoleResult, StringComparison.Ordinal); // mínimo 2·3 = 6 cm
    }

    [Fact]
    public void Socket_tab_runs_the_collar_checks()
    {
        var vm = new ConcreteModuleViewModel(new Localizer()) { CalcFck = "30" };
        vm.DesignSocketCommand.Execute(null);
        var r = SocketFoundation.Design(600, 90, 30, 0.40, 0.40, 0.80, 0.20, 0.05, SocketInterface.Smooth, new ConcreteDesignParameters(30));
        Assert.Contains($"com γn: {N(r.Front)} kN", vm.SocketText, StringComparison.Ordinal);
        Assert.Contains($"{N(r.VerticalSteel * 1e4)} cm² em cada canto", vm.SocketText, StringComparison.Ordinal);
        Assert.Contains("40 cm para ancorar", vm.SocketText, StringComparison.Ordinal);
        Assert.Contains("em cada canto", vm.SocketText.Split('\n').Single(l => l.StartsWith("Barras:", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("Punção da sapata", vm.SocketText, StringComparison.Ordinal);
        vm.SocketCover = "8"; // não cabem dois quadros e duas barras
        vm.DesignSocketCommand.Execute(null);
        Assert.Contains("não cabem na parede", vm.SocketText, StringComparison.Ordinal);
        vm.SocketCover = "3";
        vm.SocketInterfaceIndex = (int)SocketInterface.Keyed;
        vm.DesignSocketCommand.Execute(null);
        Assert.Contains("se emendam nos 80 cm", vm.SocketText, StringComparison.Ordinal);
    }
}
