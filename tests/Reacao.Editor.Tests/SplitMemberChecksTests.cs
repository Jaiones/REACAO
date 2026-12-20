using Reacao.Catalogs;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// A verificação da NBR 8800 de uma barra que o cálculo dividiu em trechos é feita na barra inteira do documento: uma
/// linha só, com a seção que governa no meio do vão de 6 m (M máximo de uma viga biapoiada com carga uniforme,
/// Gere e Goodno, Mecânica dos Materiais, 7ª ed., seção 4.3), e não um trecho de 1,5 m como barra própria.
/// </summary>
public class SplitMemberChecksTests
{
    [Fact]
    public void Divided_member_is_checked_whole()
    {
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, 6, 0);
        var beam = m.AddMember(new Member(1, a, b, SampleModels.W, Reacao.Catalogs.Materials.SteelGrades.A572Grade50.ToCoreMaterial()));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.RollerZ(b));
        var load = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(load);
        m.AddCombination(new LoadCombination("ELU", [(load, 1.4)]));
        m.Analysis = m.Analysis with { MemberDivisions = 4 };

        var report = AssistantReports.Checks(ModelBridge.FromModel(m), "teste");

        var row = Assert.Single(report.Barras);
        Assert.Equal(1, row.No);
        var flexure = Assert.Single(row.Verificacoes ?? AssistantReports.Checks(ModelBridge.FromModel(m), "teste", 1).Barras[0].Verificacoes!,
            c => c.Titulo.StartsWith("Flexão em x", StringComparison.Ordinal));
        Assert.Equal(3.0, flexure.X, 6);
    }
}
