using System.Globalization;
using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Tabela de vigas e pilares do memorial. Viga biapoiada de 6 m, 20 × 50 cm, C30, q = 20 kN/m de cálculo: M = qℓ²/8 = 90 kN·m e V = qℓ/2 = 60 kN
/// (Gere e Goodno, Mecânica dos Materiais, 7ª ed., Tabela G-2, caso 1). Com d entre 45 e 46 cm e o bloco retangular de 17.2.2 da
/// NBR 6118:2023, As = Md/(fyd·z) fica entre 4,8 e 4,9 cm². Pilar 20 × 30 de 3 m engastado no pé, com 500 kN no topo e ℓe = 3 m digitado (travado no topo fora do modelo).
/// </summary>
public sealed class MemberSteelMemorialTests
{
    [Fact]
    public void Every_beam_and_column_is_listed_with_moment_required_and_adopted_steel()
    {
        var m = new StructuralModel();
        var c30 = CoreAdapters.ToCoreMaterial(Reacao.Catalogs.Materials.Concrete.FromFck(30));
        Section Rectangle(double b, double h) => CoreAdapters.ToCoreSection(new Reacao.Catalogs.Sections.RectangleSection(b, h));
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 9, 0);
        m.AddNode(4, 0, 9, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), Rectangle(0.20, 0.50), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), Rectangle(0.20, 0.30), c30) { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = new BucklingAxis { Length = 3 }, BucklingZ = new BucklingAxis { Length = 3 } } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, false, false, false]));
        m.AddSupport(new Support(m.GetNode(3), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        q.Add(new NodalLoad(m.GetNode(4), Fz: -500));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        var checks = new ConcreteMemberDesigner().Check(m, forces, null, TestContext.Current.CancellationToken);

        var tables = ProjectMemorial.MemberSteel(m, forces, checks)!.Tables;
        static double Number(string s) => double.Parse(s, CultureInfo.GetCultureInfo("pt-BR"));
        var beam = Assert.Single(tables[0].Rows);
        Assert.Equal(tables[0].Header.Count, beam.Count);
        Assert.Equal(["1", "20 × 50", "90"], beam.Take(3));
        Assert.InRange(Number(beam[3]), 4.75, 4.95);
        Assert.True(Number(beam[4]) >= Number(beam[3]));
        Assert.Equal("60", beam[10]);
        var column = Assert.Single(tables[1].Rows);
        Assert.Equal(tables[1].Header.Count, column.Count);
        Assert.Equal(["2", "0 a 3", "20 × 30", "500"], column.Take(4));
        Assert.True(Number(column[6]) >= Number(column[5]) && Number(column[5]) > 0);
        Assert.Equal("atende", column[^1]);

        // Barra editada que não cobre o momento: a linha sai reprovada; e, sem verificação, a peça não sai como "atende".
        m.Reinforcements = [new MemberReinforcement(1) { Bottom = new BarSet(2, 0.010) }];
        checks = ConcreteMemberDesigner.WithDetailing(new ConcreteMemberDesigner().Check(m, forces, null, TestContext.Current.CancellationToken), m, forces, []);
        var edited = ProjectMemorial.MemberSteel(m, forces, checks)!.Tables[0];
        Assert.Equal("NÃO ATENDE", edited.Rows[0][^1]);
        Assert.Contains(0, edited.Failing);
        Assert.Equal("não verificada", ProjectMemorial.MemberSteel(m, forces, [])!.Tables[0].Rows[0][^1]);
    }
}
