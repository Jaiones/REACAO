using Reacao.App.ViewModels.Panes;
using Reacao.Codes.Stability;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// 4.4d: γz, α e B2 na tela e a imperfeição geométrica no cálculo. Pórtico plano de dois andares (3 m cada, vão de 6 m),
// pilares engastados, cargas nodais nos pavimentos. Os pavimentos (estática) são conferidos no Reacao.Editor.Tests; aqui
// se confere que a tela leva o resultado até o GlobalStability e que a imperfeição entra no cálculo.
public sealed class GlobalStabilityTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Frame(double gravity = 1)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 3);
        m.AddNode(4, 6, 0, 3);
        m.AddNode(5, 0, 0, 6);
        m.AddNode(6, 6, 0, 6);
        var id = 1;
        foreach (var (a, b) in new[] { (1, 3), (2, 4), (3, 5), (4, 6), (3, 4), (5, 6) })
            m.AddMember(new Member(id++, m.GetNode(a), m.GetNode(b), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var lc = new LoadCase("F");
        foreach (var (n, fx, fz) in new[] { (3, 10.0, -100.0), (4, 0, -100), (5, 5, -50), (6, 0, -50) })
            lc.Add(new NodalLoad(m.GetNode(n), Fx: fx, Fz: gravity * fz));
        m.AddLoadCase(lc);
        m.AddCombination("ELU", (lc, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Command_shows_gammaZ_alpha_and_B2_of_the_ultimate_combination()
    {
        _s.Vm.Session.OpenJson(Frame());
        Assert.False(_s.Vm.Registry.Get("analysis.gammaZ").IsEnabled);
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("analysis.gammaZ"));
        await _s.Vm.LastOperation;

        var vm = _s.Vm.GlobalStability!;
        var row = Assert.Single(vm.Rows); // só X tem força horizontal
        var set = _s.Vm.ResultsView.Set;
        var input = StoreyBuilder.Build(set.Model!, set.States.Single(s => s.Name == "ELU").State!, 0)!;
        Assert.Equal(Math.Round(GlobalStability.GammaZ(input.Storeys).GammaZ, 3), row.GammaZ);
        Assert.Equal(Math.Round(GlobalStability.Sway(input.Drifts).B2.Max(), 3), row.B2);
        Assert.NotNull(row.Alpha);
        Assert.Equal("", row.Note);

        vm.Selected = row;
        Assert.Contains("γz", vm.Trail);
        Assert.Contains("B2", vm.Trail);
    }

    /// <summary>
    /// Carga vertical enorme com a mesma força horizontal: (Δh/h)·(ΣN/ΣH) passa de 1 e o B2 é recusado (instável em 1ª
    /// ordem). A verificação linear não pode tirar dessa combinação um "pequena deslocabilidade": a deslocabilidade dos
    /// esforços vem infinita e grande, e a tela mostra a recusa.
    /// </summary>
    [Fact]
    public async Task Refused_B2_is_large_displaceability_not_fixed_nodes()
    {
        _s.Vm.Session.OpenJson(Frame(gravity: 5000));
        _s.Vm.RunAnalysisNow();
        var set = _s.Vm.ResultsView.Set;
        var input = StoreyBuilder.Build(set.Model!, set.States.Single(s => s.Name == "ELU").State!, 0)!;
        Assert.Throws<ArgumentException>(() => GlobalStability.Sway(input.Drifts));

        var sway = new ResultDesignForces(set).Displaceability;
        Assert.NotNull(sway);
        Assert.True(double.IsPositiveInfinity(sway.Value.B2));
        Assert.Equal(SwayClass.Large, sway.Value.Class);

        await _s.Vm.OpenGlobalStabilityAsync();
        Assert.Contains("B2", Assert.Single(_s.Vm.GlobalStability!.Rows).Note);
    }

    [Fact]
    public async Task Imperfection_moves_the_nodes_of_the_next_run()
    {
        _s.Vm.Session.OpenJson(Frame());
        _s.Vm.RunAnalysisNow();
        await _s.Vm.OpenGlobalStabilityAsync();
        var before = _s.Vm.GlobalStability!.Rows[0].GammaZ;

        _s.Vm.GlobalStability.Imperfection = 1; // h/333 em +X
        Assert.Equal(1, _s.Vm.Imperfection);
        _s.Vm.RunAnalysisNow();
        var set = _s.Vm.ResultsView.Set;
        Assert.Equal(new SwayImperfection(1, 0), set.Sway);
        Assert.Equal(new SwayImperfection(1, 0), _s.Vm.Session.Document.Analysis.Imperfection); // gravada no projeto
        Assert.Equal(6 / GeometricImperfectionRatio, set.Model!.GetNode(5).X, 9);

        await _s.Vm.OpenGlobalStabilityAsync();
        Assert.NotEqual(before, _s.Vm.GlobalStability.Rows[0].GammaZ); // o desaprumo soma deslocamento lateral
        Assert.Contains("imperfeição", _s.Vm.GlobalStability.Message);

        _s.Vm.Session.History.Undo();
        Assert.Equal(0, _s.Vm.Imperfection);
        Assert.Null(_s.Vm.Session.Document.Analysis.Imperfection);
    }

    private const double GeometricImperfectionRatio = Reacao.Core.Preprocessing.GeometricImperfection.SteelSwayRatio;
}
