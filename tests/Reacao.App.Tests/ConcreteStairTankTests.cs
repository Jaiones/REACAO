using Reacao.Catalogs;
using Reacao.App.Localization;
using Reacao.App.Modules.Concreto;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Tanks;
using Xunit;

namespace Reacao.App.Tests;

// Aba Escada e reservatório do módulo Concreto: a tela só lê os campos e chama Stair.Design e WaterTankWall (contas
// conferidas em StairAndTankTests, Carvalho e Pinheiro vol. 2 e solução fechada da parede). Aqui confere que os campos
// chegam em m e kN e que o resultado mostra os números do núcleo.
public sealed class ConcreteStairTankTests
{
    private static string N(double v, string f = "0.##") => v.ToString(f, new System.Globalization.CultureInfo("pt-BR"));

    [Fact]
    public void Stair_with_landing_uses_the_core_design()
    {
        var vm = new ConcreteModuleViewModel(new Localizer());
        vm.DesignStairCommand.Execute(null);
        var expected = Stair.Design([StairSegment.Landing(1.2), new StairSegment(2.5, 0.17, 0.28)], 0.12, 1, 3, new ConcreteDesignParameters(25));
        Assert.Contains($"As principal = {N(expected.Main.As * 1e4)} cm²/m", vm.StairResult, StringComparison.Ordinal);
        Assert.Contains($"Md = {N(expected.Md)} kN·m/m", vm.StairResult, StringComparison.Ordinal);
        // Serviço pelo núcleo (Stair.Service, contas em StairAndTankTests) com o Ecs do C25 e φ 10.
        var service = Stair.Service([StairSegment.Landing(1.2), new StairSegment(2.5, 0.17, 0.28)], 0.12, 1, 3, new ConcreteDesignParameters(25),
            Reacao.Catalogs.Materials.Concrete.FromFck(25).ToCoreMaterial().ElasticModulus, expected.Main.As, 0.010);
        Assert.Contains($"flecha {N(service.Deflection * 1000, "0.#")} mm (limite {N(service.DeflectionLimit * 1000, "0.#")} mm)", vm.StairResult, StringComparison.Ordinal);
        Assert.Contains($"fissura {N(service.CrackWidth * 1000, "0.###")} mm", vm.StairResult, StringComparison.Ordinal);

        vm.StairRiser = "0";
        vm.DesignStairCommand.Execute(null);
        Assert.StartsWith("Digite números positivos", vm.StairResult, StringComparison.Ordinal);
    }

    [Fact]
    public void Tank_wall_shows_wet_and_dry_face_with_the_typed_crack_limit()
    {
        var vm = new ConcreteModuleViewModel(new Localizer()) { TankPropped = true, TankCrack = "0,2" };
        vm.DesignTankWallCommand.Execute(null);
        var c = new ConcreteDesignParameters(25);
        var f = WaterTankWall.Forces(2, TankWallSupport.Propped);
        var wet = WaterTankWall.Steel(f.BaseMoment, 0.15, 0.12, 0.010, c, 0.2e-3);
        var dry = WaterTankWall.Steel(f.SpanMoment, 0.15, 0.12, 0.010, c, 0.2e-3);
        Assert.Contains($"As = {N(wet.As * 1e4)} cm²/m", vm.TankResult, StringComparison.Ordinal);
        var (vd, vrd1) = WaterTankWall.Shear(f.BaseShear, 0.12, wet.As, c);
        Assert.Contains($"Cortante no fundo (19.4.1): Vd = {N(vd)} e VRd1 = {N(vrd1)} kN/m: cortante sem estribos atende.", vm.TankResult, StringComparison.Ordinal);
        Assert.Contains($"No vão (face seca): M = {N(f.SpanMoment)} kN·m/m, As = {N(dry.As * 1e4)} cm²/m", vm.TankResult, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whole_tank_shows_the_steel_of_each_piece()
    {
        var vm = new ConcreteModuleViewModel(new Localizer()) { TankPropped = true };
        await vm.DesignTankBoxCommand.ExecuteAsync(null);
        var r = Reacao.Editor.Results.WaterTankBox.Design(3, 4, 2, true, 0.15, 0.15, 0.03, 0.010, 25, 4.75);
        Assert.Contains($"Fora: ao longo de a As {N(r.Floor.OuterX.As * 1e4)} cm²/m", vm.TankBoxResult, StringComparison.Ordinal);
        Assert.Contains($"A tampa leva mais {N(r.LidForce)} kN/m", vm.TankBoxResult, StringComparison.Ordinal);
        vm.TankA = "0";
        await vm.DesignTankBoxCommand.ExecuteAsync(null);
        Assert.StartsWith("Digite números positivos", vm.TankBoxResult, StringComparison.Ordinal);
    }
}
