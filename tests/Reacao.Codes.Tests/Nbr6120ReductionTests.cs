using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Codes.Tests;

/// <summary>
/// Redução de cargas variáveis aplicada aos pilares (NBR 6120:2019, 6.12 e Tabela 19). Prédio de 6 pisos de 3 m com
/// cobertura não redutível no topo (z = 18) e cinco pisos residenciais abaixo; cada piso leva 100 kN ao pilar. Pela
/// Tabela 19, de cima para baixo: cobertura 1,0 (não conta), pisos residenciais 1,0; 1,0; 1,0; 0,8; 0,6. Na fundação:
/// 100 + 100 + 100 + 100 + 80 + 60 = 540 kN, em vez de 600.
/// </summary>
public class Nbr6120ReductionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // modelo calculado com desaprumo h/333: o pilar deixa de ser exatamente vertical
    public void ColumnAxialIsReducedFloorByFloor(bool sway)
    {
        var steel = new Material("aço", 200e6, 0, 77e6);
        var s = new Section("P", 1e-2, 1e-4, 1e-4, 1e-6);
        var m = new StructuralModel();
        for (var k = 0; k <= 6; k++)
        {
            m.AddNode(k + 1, 0, 0, 3 * k);
            m.AddNode(k + 11, 5, 0, 3 * k);
        }

        for (var k = 0; k < 6; k++)
        {
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 2), s, steel));
            m.AddMember(new Member(k + 11, m.GetNode(k + 11), m.GetNode(k + 12), s, steel));
            m.AddMember(new Member(k + 21, m.GetNode(k + 2), m.GetNode(k + 12), s, steel)); // viga, não entra
        }

        var stacks = Nbr6120Reduction.ColumnStacks(sway ? GeometricImperfection.Sway(m, 1, 0) : m);
        Assert.Equal(2, stacks.Count);
        Assert.Equal([(0.0, 0.0), (5.0, 0.0)], stacks.Select(x => (x.X, x.Y))); // posição do pé
        var stack = stacks[0];
        Assert.Equal(new[] { 18.0, 15, 12, 9, 6, 3 }, stack.FloorElevationsTopDown);

        FloorUse Use(double z) => z >= 18 ? FloorUse.NotReducible("cobertura") : new FloorUse("residencial", true);
        double Axial(Member member) => -100 * (6 - member.Start.Z / 3); // compressão negativa: −100 no topo, −600 embaixo
        var r = Nbr6120Reduction.Reduce(Nbr6120.Edition2019.Rules, stack, Use, Axial);
        Assert.Equal(new[] { 1.0, 1, 1, 1, 0.8, 0.6 }, r.Select(x => x.Multiplier));
        Assert.Equal(new[] { -100.0, -200, -300, -400, -480, -540 }, r.Select(x => Math.Round(x.Reduced, 9)));
        Assert.Equal(-600, r[^1].Axial, 9);
    }
}
