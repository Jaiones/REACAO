using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

// Verificação do concreto separada da do aço: duas vigas biapoiadas de 6 m com 20 kN/m na ELU (M = qL²/8, V = qL/2;
// Martha, Análise de Estruturas, 2. ed., 2017, cap. 3), uma W 460 x 52,0 em A572 Gr. 50 e outra 20 × 50 em C30.
// A conta da NBR 6118 é testada no Reacao.Codes; aqui se confere que cada tela mostra só as barras do seu material.
public sealed class ConcreteChecksTests : IDisposable
{
    private const double L = 6, Q = 20;

    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beams()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, L, 0, 0);
        m.AddNode(3, 0, 5, 0);
        m.AddNode(4, L, 5, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), new RectangleSection(0.20, 0.50).ToCoreSection(),
            Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        foreach (var (a, b) in new[] { (1, 2), (3, 4) })
        {
            m.AddSupport(new Support(m.GetNode(a), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(b), [false, true, true, true, false, false]));
        }

        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -Q));
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -Q));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Each_screen_shows_only_its_material()
    {
        _s.Vm.Session.OpenJson(Beams());
        Assert.False(_s.Vm.Registry.Get("design.concrete").IsEnabled);
        _s.Vm.RunAnalysisNow();

        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        Assert.Equal(1, Assert.Single(_s.Vm.MemberChecks!.Rows).Member);

        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConcreteChecks!;
        var row = Assert.Single(vm.Rows);
        Assert.Equal(2, row.Member);
        var forces = new ResultDesignForces(_s.Vm.ResultsView.Set);
        var direct = Assert.Single(new ConcreteMemberDesigner().Check(_s.Vm.ResultsView.Set.Model!, forces, [2],
            cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(CheckStatus.Ok, direct.Status); // verificada de fato (C30 e retângulo lidos do arquivo)
        Assert.Equal(Math.Round(direct.Utilization, 3), row.Utilization);
        Assert.Equal(MemberChecksViewModel.ColorOf(direct), _s.Vm.Display.MemberColorOverride![2]);

        vm.Selected = row;
        Assert.Contains(direct.Governing!.Title, vm.Trail);
        Assert.Equal([2], _s.Vm.Interaction.Selection.Members);
    }
}
