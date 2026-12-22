using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.App.Tests;

// Fundações na lista "Status dos elementos" da tela do concreto (a conta é do FoundationDesigner, conferida em Codes):
// pilar de 3 m puxado para cima por 50 kN sobre sapata de 1,6 × 1,6 × 0,5 m. Peso W = 25·1,6·1,6·0,5 = 32 kN (NBR 6120,
// Tabela 1); 0,9·W = 28,8 kN < Nd = 50 kN, então o arrancamento não atende e a linha da fundação aparece no status.
public sealed class FoundationStatusTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Footing_pulled_up_by_its_column_shows_in_the_status_list()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        var bottom = m.AddNode(1, 0, 0, 0);
        var top = m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, bottom, top, new RectangleSection(0.30, 0.30).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(bottom, [true, true, true, true, true, true]));
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 1.6, 1.6, 0.5, 0.05, 25_000) { SoilPressure = 300 }];
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(top, Fz: 50));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();

        Assert.True(_s.Vm.Registry.Run("design.concrete"));
        await _s.Vm.LastOperation;
        var row = Assert.Single(_s.Vm.ConcreteChecks!.StatusRows, r => r.Member == "F1" && r.Code == "ARRANCAMENTO");
        Assert.Null(row.Row);
        _s.Vm.ConcreteChecks.SelectedStatus = row; // linha de fundação não muda a barra escolhida
    }
}
