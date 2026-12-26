using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Laje lisa protendida de 8 × 8 m em quatro pilares, com cabos a cada 1 m: as faixas de pilar vão de 0 a 2 m e de 6 a 8 m
/// (ℓ/4, Figura 14.9 da NBR 6118:2023) e há cabos nas divisas de 2 e 6 m. O modelo é simétrico, então as duas faixas de
/// borda têm de sair iguais (antes o cabo da divisa ia inteiro para a faixa seguinte: 2 cabos numa borda e 3 na outra).
/// </summary>
public sealed class PrestressStripSymmetryTests
{
    [Fact]
    public void Faixas_de_borda_simetricas_tem_os_mesmos_cabos_e_a_mesma_armadura()
    {
        const double L = 8, Ap = 3e-4;
        var c35 = new Material("C35", 29e6, 25, 12e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var m = new StructuralModel();
        var id = 1;
        foreach (var x in new[] { 0.0, L })
        foreach (var y in new[] { 0.0, L })
        {
            var (foot, head) = (m.AddNode(id++, x, y, -3), m.AddNode(id++, x, y, 0));
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(id, foot, head, new Section("Ret 50x50", 0.25, 5.21e-3, 5.21e-3, 8.8e-3), c35) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        double Sag(double s) => -0.065 * 4 * (s / L) * (1 - s / L);
        double[] steps = [.. Enumerable.Range(0, 9).Select(i => (double)i)];
        m.SetPlate(new Plate(7, [new(0, 0, 0), new(L, 0, 0), new(L, L, 0), new(0, L, 0)], 0.20, c35, 1)
        {
            Tendons = [.. steps.Select(y => new SlabTendon($"X{y}", [.. steps.Select(x => new Vector3(x, y, 0))], [.. steps.Select(Sag)], 400, "P") { Area = Ap })],
        });
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        g.Add(new PlatePressure(7, -4));
        var p = m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (p, 1.2)]) { Kind = CombinationKind.UltimateNormal });
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);

        var rows = SlabChecks.PrestressedUltimate(m, set).Where(r => r.Direction == 'x').ToList();
        var first = Assert.Single(rows, r => r.Strip == "pilar" && r.From == 0 && !r.Top);
        var last = Assert.Single(rows, r => r.Strip == "pilar" && r.To == L && !r.Top);
        var middle = Assert.Single(rows, r => r.Strip == "central" && !r.Top);
        Assert.Equal(2.5 * Ap, first.Ap, 9);
        Assert.Equal(first.Ap, last.Ap, 9);
        Assert.Equal(9 * Ap, first.Ap + middle.Ap + last.Ap, 9);
        Assert.Equal(first.Md, last.Md, 6);
        Assert.Equal(first.Result.As, last.Result.As, 9);
        Assert.Equal("L7", first.Name); // laje sem nome aparece com o número, como nas outras tabelas
    }
}
