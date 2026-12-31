using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Tela do concreto em abas Vigas, Pilares e Status dos elementos (fluxo de referência: Eberick). A conta da NBR 6118 é
// testada no Reacao.Codes; aqui se confere que cada número da trilha chega à coluna certa.
// Viga biapoiada 20 × 50 de 6 m com 20 kN/m na ELU: Md = qL²/8 = 90 kN·m e Vd = qL/2 = 60 kN (Martha, Análise de
// Estruturas, 2. ed., 2017, cap. 3). Pilar engastado 25 × 25 de 3 m com 100 kN no topo: Nd = 100 kN e, com ℓe = L,
// λ = √12·3/0,25 = 41,6 nas duas direções.
public sealed class ConcreteTabsTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 5, 0);
        m.AddNode(4, 0, 5, 3);
        m.AddNode(5, 0, 8, 0);
        m.AddNode(6, 6, 8, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), new RectangleSection(0.25, 0.25).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(3, m.GetNode(5), m.GetNode(6), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam, ExcludeFromDesign = true } });
        foreach (var (a, b) in new[] { (1, 2), (5, 6) })
        {
            m.AddSupport(new Support(m.GetNode(a), [true, true, true, true, false, false]));
            m.AddSupport(new Support(m.GetNode(b), [false, true, true, true, false, false]));
        }

        m.AddSupport(new Support(m.GetNode(3), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        q.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -20));
        q.Add(new NodalLoad(m.GetNode(4), Fz: -100));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Beams_columns_and_status_tabs_take_the_numbers_of_the_trail()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.ConcreteChecks!;
        Assert.True(vm.IsConcrete);

        Assert.Equal([1, 3], vm.BeamRows.Select(r => r.Member).Order());
        var beam = vm.BeamRows.Single(r => r.Member == 1);
        Assert.Equal("90", beam.Md);
        Assert.Equal("60", beam.Vd);
        Assert.NotEqual("", beam.As);
        Assert.NotEqual("", beam.AswS);
        Assert.Equal("", beam.Tsd); // sem torção, sem a verificação

        // Armadura adotada: barras que cobrem a As da trilha na largura da viga; com a bitola escolhida, só ela.
        var need = double.Parse(beam.As.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) * 1e-4;
        var auto = Reacao.Codes.Concrete.Detailing.BarChoice.ForArea(need, 0.20,
            Reacao.Codes.Concrete.ConcreteCriteria.For(_s.Vm.ResultsView.Set.Model!, _s.Vm.ResultsView.Set.Model!.GetMember(1))
                .NominalCover(Reacao.Codes.Concrete.ConcreteKind.Reinforced, Reacao.Codes.Concrete.CoverElement.BeamOrColumn));
        Assert.StartsWith(auto.ToString().Replace('.', ','), beam.Adopted);
        Assert.Equal("Bitola automática", vm.BeamBar!.Label);
        vm.BeamBar = vm.BarDiameters.Single(d => d.Value == 0.010);
        Assert.Contains(" φ 10 (", vm.BeamRows.Single(r => r.Member == 1).Adopted);

        var column = Assert.Single(vm.ColumnRows);
        Assert.StartsWith("4 φ ", column.Adopted);
        Assert.Equal(2, column.Member);
        Assert.Equal("83 / 83", column.Lambda); // topo livre: ℓe = 2 · 3 m (NBR 6118:2023, 15.6), i = 0,25/√12
        Assert.Equal("100", column.Nd);
        Assert.NotEqual("", column.As);

        // A barra fora do dimensionamento aparece no status; escolher a linha seleciona a barra e mostra a trilha.
        var status = Assert.Single(vm.StatusRows, s => s.Code == "FORA_DO_DIMENSIONAMENTO");
        Assert.Equal("3", status.Member);
        Assert.Equal("nota", status.Kind);
        vm.SelectedStatus = status;
        Assert.Equal([3], _s.Vm.Interaction.Selection.Members);

        vm.SelectedColumn = column;
        Assert.Equal([2], _s.Vm.Interaction.Selection.Members);
        Assert.Contains("Flexo-compressão", vm.Trail);
    }

    [Fact]
    public async Task Steel_screen_keeps_the_single_list()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        Assert.False(_s.Vm.MemberChecks!.IsConcrete);
        Assert.Empty(_s.Vm.MemberChecks.BeamRows);
    }
}
