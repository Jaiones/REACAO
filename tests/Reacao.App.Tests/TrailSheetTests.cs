using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Trilha em folha (pedido do João, 20/12, referência de leitura: CYPE 3D): ao escolher a barra, a lista das verificações
// com ✓/✗ e, na que governa, critério, resultado, combinação, "onde:" com os valores e os passos. Viga biapoiada de 6 m,
// W 460 x 52,0 em A572 Gr. 50, 20 kN/m (M = qL²/8 = 90 kN·m; Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class TrailSheetTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Beam()
    {
        var profile = ProfileCatalogs.Gerdau.TryFind("W 460 x 52,0", out var p) ? p : throw new InvalidOperationException();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), profile.ToCoreSection(), SteelGrades.A572Grade50.ToCoreMaterial())
        {
            Design = new MemberDesign { Role = MemberRole.Beam, LateralBuckling = new() { Top = new() { UnbracedLength = 1.5 }, Bottom = new() { UnbracedLength = 1.5 } } },
        });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public async Task Choosing_a_member_lists_its_checks_and_opens_the_governing_one()
    {
        _s.Vm.Session.OpenJson(Beam());
        _s.Vm.RunAnalysisNow();
        Assert.True(_s.Vm.Registry.Run("design.steel"));
        await _s.Vm.LastOperation;
        var vm = _s.Vm.MemberChecks!;
        Assert.False(vm.HasSheet);

        vm.Selected = vm.Rows.Single();
        var r = vm.Selected.Result;
        Assert.Equal(r.Checks.Count, vm.CheckItems.Count);
        Assert.All(vm.CheckItems, i => Assert.Equal(i.Ok ? "✓" : "✗", i.Mark));
        Assert.Equal("Todas as verificações atendem.", vm.ChecksSummary);
        Assert.Contains(vm.SheetHeader, h => h.Label == "Seção" && h.Value.Contains("W 460"));
        Assert.Contains(vm.SheetHeader, h => h.Label == "Comprimento" && h.Value == "6 m");
        Assert.Contains(vm.SheetHeader, h => h.Label == "Norma" && h.Value.StartsWith("ABNT NBR 8800", StringComparison.Ordinal));
        Assert.Contains(vm.SheetHeader, h => h.Label == "L_b,sup" && h.Value == "1,5 m"); // ficha da Normas (CheckSheet)

        // Abre na que governa: título com o item da norma, resultado, combinação e o "onde:" com os símbolos da trilha.
        var governing = r.Governing!;
        Assert.Same(governing, vm.SelectedCheck!.Check);
        Assert.Contains(governing.Reference.ToString(), vm.CheckTitle);
        Assert.StartsWith("η = ", vm.CheckResult);
        Assert.EndsWith("atende", vm.CheckResult);
        Assert.Contains("ELU", vm.CheckContext);
        Assert.NotEmpty(vm.Where);
        Assert.EndsWith(",Sd", vm.Where[0].Symbol); // esforço da seção que governa primeiro
        Assert.Equal(vm.Where.Count, vm.Where.Select(w => w.Symbol).Distinct().Count());

        // Trocar a verificação troca a folha.
        var other = vm.CheckItems.First(i => i.Check != governing);
        vm.SelectedCheck = other;
        Assert.Contains(other.Check.Title, vm.CheckTitle);
    }

    [Fact]
    public void Numbers_get_decimals_by_size()
    {
        var c = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        Assert.Equal("1.234,6", Reacao.App.ViewModels.Panes.MemberChecksViewModel.Number(1234.56, c));
        Assert.Equal("312,981", Reacao.App.ViewModels.Panes.MemberChecksViewModel.Number(312.98123, c));
        Assert.Equal("0,0731", Reacao.App.ViewModels.Panes.MemberChecksViewModel.Number(0.0731, c));
        Assert.Equal("—", Reacao.App.ViewModels.Panes.MemberChecksViewModel.Number(double.NaN, c));
    }
}
