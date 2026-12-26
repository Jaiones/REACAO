using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Proposta de estrutura sobre a arquitetura com o pré-dimensionamento da frente Concreto. Valores à mão pelas fórmulas
/// de Pelizaro e Cunha, Horizonte Científico (UFU), 2017 (Tabela 10, Tabela 15, Eq. 2 e 3) e de Pinheiro, Muzardo e
/// Santos (2003), citados por Araújo (TCC UFC, 2018, Eq. 4 e 6), as fontes de Reacao.Codes.Concrete.PreDesign.
/// </summary>
public sealed class IfcStructurePreDesignTests
{
    // dois panos de 7 × 7 m (x de 0 a 14, y de 0 a 7), três pavimentos de 3 m; paredes de 19 cm na borda e 15 cm no meio
    private static IfcStructureLayout Layout()
    {
        double[] xs = [0, 7, 14], ys = [0, 7], zs = [0, 3, 6, 9];
        var columns = (from k in Enumerable.Range(0, 3) from x in xs from y in ys select new IfcProposedColumn($"P{k}", x, y, zs[k], zs[k + 1])).ToList();
        var beams = new List<IfcProposedBeam>();
        var slabs = new List<IfcProposedSlab>();
        foreach (var z in zs.Skip(1))
        {
            beams.AddRange([new("p", 0, 0, 7, 0, z, 0.19), new("p", 7, 0, 14, 0, z, 0.19), new("p", 0, 7, 7, 7, z, 0.19), new("p", 7, 7, 14, 7, z, 0.19),
                new("p", 0, 0, 0, 7, z, 0.19), new("p", 14, 0, 14, 7, z, 0.19), new("p", 7, 0, 7, 7, z, 0.15)]);
            slabs.Add(new("p", [(0, 0), (7, 0), (7, 7), (0, 7)], z, 7, 7));
            slabs.Add(new("p", [(7, 0), (14, 0), (14, 7), (7, 7)], z, 7, 7));
        }

        return new IfcStructureLayout(columns, beams, slabs, []);
    }

    [Fact]
    public void Concreto_pre_dimensiona_cada_peca_pelo_vao_e_pela_carga()
    {
        var ops = IfcStructureProposal.Operations(new ModelDocument(), Layout(), IfcStructureChoice.Concrete);
        var members = ops.OfType<AddMemberOp>().ToList();
        string At(double x, double y, double z1, double z2) =>
            members.Single(m => m.Xi == x && m.Yi == y && m.Zi == z1 && m.Zf == z2 && m.Xf == x && m.Yf == y).Secao!;

        // pilar de borda no térreo, 2 pavimentos acima: Ai = 2·49/4 = 24,5 m²; Nd = 1,4·24,5·(12·2,7 + 1,5) = 1 162,8 kN;
        // σid = 0,85·25/1,4 + 0,02·(420 − 0,85·25/1,4) = 23,28 MPa; Ac = 2,2·Nd/σid = 0,1099 m² → 35 × 35
        Assert.Equal("Ret 35x35", At(7, 0, 0, 3));
        // o mesmo pilar no último pavimento: Ac = 2,2·1,4·24,5·(12·0,7 + 1,5)/23 275 = 0,032 < 360 cm² → mínimo 20 × 20
        Assert.Equal("Ret 20x20", At(7, 0, 6, 9));
        // viga central de 7 m: h = 11,5 %·7 = 0,805 → 85 cm, na largura da parede de 15 cm
        Assert.Contains(members, m => m.Funcao == "viga" && m.Xi == 7 && m.Xf == 7 && m.Secao == "Ret 15x85");
        // viga de borda de 7 m: h = 10,5 %·7 = 0,735 → 75 cm, parede de 19 cm
        Assert.Contains(members, m => m.Funcao == "viga" && m.Yi == 0 && m.Yf == 0 && m.Secao == "Ret 19x75");
        // laje 7 × 7 apoiada: ℓ* = mín(7; 0,7·7) = 4,9; d = 2,5 %·4,9 = 0,1225; h = d + 3 cm → 16 cm
        Assert.All(ops.OfType<PlateOp>(), p => Assert.Equal(0.16, p.Espessura, 6));
    }

    [Fact]
    public void Aco_e_secoes_digitadas_ficam_fixas()
    {
        var ops = IfcStructureProposal.Operations(new ModelDocument(), Layout(), IfcStructureChoice.Steel);
        Assert.All(ops.OfType<AddMemberOp>().Where(m => m.Funcao == "pilar"), m => Assert.Equal(IfcStructureChoice.Steel.Column, m.Secao));
        Assert.All(ops.OfType<PlateOp>(), p => Assert.Equal(IfcStructureChoice.Steel.SlabThickness, p.Espessura, 6));
    }
}
