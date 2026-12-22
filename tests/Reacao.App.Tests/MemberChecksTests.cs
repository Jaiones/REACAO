using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// 4.1b: aba de verificações por barra. Viga biapoiada de 6 m, W 460 x 52,0 em A572 Gr. 50, com 20 kN/m na combinação
// ELU: M = qL²/8 = 90 kN·m no meio e V = qL/2 = 60 kN nas pontas (solução fechada, Martha, Análise de Estruturas,
// 2. ed., 2017, cap. 3). A conta da norma é testada no Reacao.Codes; aqui se confere que a tela leva os esforços certos
// do cálculo até a fachada e mostra o que ela devolve.
public sealed class MemberChecksTests : IDisposable
{
    private const double L = 6, Q = 20;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Beam()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Checks_take_the_computed_forces_color_the_member_and_show_the_trail()
    {
        _s.Vm.Session.OpenJson(Beam());
        Assert.False(_s.Vm.Registry.Get("design.steel").IsEnabled);
        _s.Vm.RunAnalysisNow();

        var forces = new ResultDesignForces(_s.Vm.ResultsView.Set);
        Assert.True(Assert.Single(forces.Combinations).Ultimate);
        var mid = forces.Stations(1, "ELU").Single(f => Math.Abs(f.X - L / 2) < 1e-9);
        Assert.Equal(Q * L * L / 8, mid.My, 6);
        Assert.Equal(Q * L / 2, Math.Abs(forces.Stations(1, "ELU")[0].Vz), 6);

        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.MemberChecks!;
        var row = Assert.Single(vm.Rows);
        var direct = Assert.Single(new SteelMemberDesigner().Check(_s.Vm.ResultsView.Set.Model!, forces, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(Math.Round(direct.Utilization, 3), row.Utilization);
        Assert.Equal(CheckStatus.Ok, direct.Status); // verificada de fato (perfil de catálogo lido do arquivo)
        Assert.Equal("ELU", row.Combination);
        Assert.Equal(MemberChecksViewModel.ColorOf(direct), _s.Vm.Display.MemberColorOverride![1]);

        vm.Selected = row;
        Assert.Contains(direct.Governing!.Title, vm.Trail);
        Assert.Equal([1], _s.Vm.Interaction.Selection.Members);

        vm.ClearColorsCommand.Execute(null);
        Assert.Null(_s.Vm.Display.MemberColorOverride);
    }
}
