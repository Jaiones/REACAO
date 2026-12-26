using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Forças localizadas (NBR 8800:2024, 5.7) da carga concentrada no vão com os esforços do motor: a força na mesa é o
/// salto do cortante na carga, que na viga biapoiada é a própria carga de cálculo (Martha, Análise de Estruturas, 2. ed.,
/// 2017, cap. 3: o cortante cai de P na seção da carga).
/// </summary>
public sealed class LocalForcesInSpanTests
{
    [Fact]
    public void Carga_concentrada_no_vao_chega_a_alma_com_o_valor_de_calculo()
    {
        const double p = 100, a = 2.5;
        var m = new StructuralModel();
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 6, 0, 0);
        var w = ProfileCatalogs.FindAll("W 460 x 52,0").First(x => x.Designation == "W 460 x 52,0");
        var beam = m.AddMember(new Member(1, n1, n2, w.ToCoreSection(), SteelGrades.MR250.ToCoreMaterial()) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(Support.Pinned(n1));
        m.AddSupport(new Support(n2, [false, true, true, true, false, false]));
        var q = m.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        q.Add(new MemberPointLoad(beam, LoadDirection.GlobalZ, -p, a));
        m.AddCombination("ELU", (q, 1.5));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var r = new SteelMemberDesigner().Check(m, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single();
        var crippling = r.Checks.Single(c => c.Id == "nbr8800.local.enrugamento" && Math.Abs(c.X - a) < 1e-6);
        Assert.Contains($"F_Sd = {1.5 * p:0.##} kN", crippling.Trail.Comment, StringComparison.Ordinal);
        Assert.DoesNotContain(r.Notes, n => n.Id == "FORCAS_LOCALIZADAS_NAO_VERIFICADAS");
    }
}
