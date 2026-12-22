using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Padronização das armaduras por grupo (projeto executável): peças iguais recebem a maior armadura do grupo, que
/// cobre a de cada uma (mais aço, mesma bitola ou maior; estribo com Asw/s maior); peça sozinha não muda.
/// </summary>
public class StandardizeTests
{
    // Esforços por barra: vigas com q·x(6 − x)/2 de momento (q = 20 e 40 kN/m), pilares comprimidos.
    private sealed class Forces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId switch
        {
            1 or 2 or 7 => [.. Enumerable.Range(0, 13).Select(i => 0.5 * i).Select(x =>
            {
                var (q, l) = (memberId == 2 ? 40.0 : 20.0, memberId == 7 ? 3.0 : 6.0);
                x = Math.Min(x, l);
                return new SectionForces(x, 0, 0, q * (l / 2 - x), 0, q * x * (l - x) / 2, 0);
            }).DistinctBy(s => s.X)],
            _ => [new SectionForces(0, -400 * (memberId % 2 + 1), 0, 0, 0, 10, 10), new SectionForces(3, -400 * (memberId % 2 + 1), 0, 0, 0, 10, 10)],
        };
    }

    private static StructuralModel Model()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, 0.50).ToCoreSection();
        var column = new RectangleSection(0.30, 0.30).ToCoreSection();
        for (var i = 1; i <= 12; i++)
            m.AddNode(i, (i - 1) % 2 * 20, (i - 1) / 2 % 2 * 20, (i - 1) / 4 * 3.0);
        m.AddNode(20, 0, 50, 0); m.AddNode(21, 6, 50, 0); m.AddNode(22, 0, 60, 0); m.AddNode(23, 6, 60, 0);
        m.AddNode(24, 0, 70, 0); m.AddNode(25, 3, 70, 0);
        Member Add(int id, int a, int b, Section s, MemberRole role) => m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), s, c30) { Design = new MemberDesign { Role = role } });
        Add(1, 20, 21, beam, MemberRole.Beam);
        Add(2, 22, 23, beam, MemberRole.Beam);
        Add(7, 24, 25, beam, MemberRole.Beam);
        // Dois pilares no lance 0–3 m (3 e 4) e dois no 3–6 m (5 e 6).
        Add(3, 1, 5, column, MemberRole.Column);
        Add(4, 2, 6, column, MemberRole.Column);
        Add(5, 5, 9, column, MemberRole.Column);
        Add(6, 6, 10, column, MemberRole.Column);
        m.Foundations = [
            new Foundation(1, FoundationKind.Footing, [new(1, 0.3, 0.3)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, Bars = [new("a", 0.010, 10), new("b", 0.010, 10)] },
            new Foundation(2, FoundationKind.Footing, [new(2, 0.3, 0.3)], 2, 2, 0.6, 0.05, 30_000) { SoilPressure = 300, Bars = [new("a", 0.0125, 10), new("b", 0.010, 8)] },
            new Foundation(3, FoundationKind.Footing, [new(3, 0.3, 0.3)], 1.5, 1.5, 0.5, 0.05, 30_000) { SoilPressure = 300, Bars = [new("a", 0.010, 8), new("b", 0.010, 8)] },
        ];
        return m;
    }

    [Fact]
    public void EqualPiecesGetTheLargestReinforcementOfTheGroup()
    {
        var model = Model();
        var forces = new Forces();
        // Pela folga padrão (25 %), a viga 2, com o dobro da carga, não arrasta a 1; com folga larga, as duas ficam juntas.
        Assert.DoesNotContain(ConcreteMemberDesigner.Standardize(model, forces).Groups, g => g.Kind == "Vigas");
        var s = ConcreteMemberDesigner.Standardize(model, forces, spread: 10);

        Assert.Contains(s.Groups, g => g.Kind == "Vigas" && g.Ids.SequenceEqual([1, 2]));
        Assert.Contains(s.Groups, g => g.Kind == "Pilares" && g.Ids.SequenceEqual([3, 4]));
        Assert.Contains(s.Groups, g => g.Kind == "Pilares" && g.Ids.SequenceEqual([5, 6]));
        Assert.Contains(s.Groups, g => g.Kind == "Fundações" && g.Ids.SequenceEqual([1, 2]));
        Assert.DoesNotContain(s.Groups, g => g.Ids.Contains(7) && g.Kind == "Vigas");
        Assert.DoesNotContain(s.Members, r => r.Member == 7); // sozinha e sem gravada: continua automática

        // As vigas ficam com a armadura da mais carregada (a 2, com o dobro da carga).
        var heavy = ConcreteMemberDesigner.DetailBeam(model, 2, forces)!;
        var b1 = s.Members.Single(r => r.Member == 1);
        Assert.Equal(b1 with { Member = 2 }, s.Members.Single(r => r.Member == 2));
        Assert.Equal(new BarSet(heavy.Bottom.Count, heavy.Bottom.Diameter), b1.Bottom);

        // Aplicada, a viga leve passa com a armadura do grupo.
        model.Reinforcements = s.Members;
        model.Foundations = s.Foundations;
        Assert.True(ConcreteMemberDesigner.DetailBeam(model, 1, forces)!.Result.Ok);
        Assert.Equal(s.Members.Single(r => r.Member == 3) with { Member = 4 }, s.Members.Single(r => r.Member == 4));

        // Sapatas 1 e 2 iguais: φ 12,5 em "a" (a maior) e 10 φ 10 em "b"; a 3, de outro tamanho, não muda.
        Assert.Equal([new("a", 0.0125, 10), new("b", 0.010, 10)], model.Foundations[0].Bars!);
        Assert.Equal(model.Foundations[0].Bars, model.Foundations[1].Bars);
        Assert.Equal([new("a", 0.010, 8), new("b", 0.010, 8)], model.Foundations[2].Bars!);
    }
}
