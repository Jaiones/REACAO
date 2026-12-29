using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver.Tests;

namespace Reacao.Exercicios.Tests;

/// <summary>K. S. Elliott, <i>Precast Concrete Structures</i>, Butterworth-Heinemann, 2002 (BS 8110).</summary>
public sealed class ElliottTests
{
    // Exemplo 6.4: pilar de quatro lances com vigas rotuladas dos dois lados; as reações de cálculo do carregamento alternado
    // (394 e 144 kN nos pisos, 192 e 96 na cobertura) entram como carga uniforme em vigas de 6 m, com a ponta de fora travada.
    private static (StructuralModel Model, ResultDesignForces Forces) Column(double left, double right, double typed = 0)
    {
        const double span = 6;
        double[] z = [0, 4.25, 7.75, 11.25, 14.6];
        var m = new StructuralModel();
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial() with { Kind = MaterialKind.PrecastConcrete };
        var (column, beam) = (new RectangleSection(0.25, 0.25).ToCoreSection(), new RectangleSection(0.25, 0.50).ToCoreSection());
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        for (var i = 0; i < z.Length; i++) m.AddNode(i + 1, 0, 0, z[i]);
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        for (var i = 1; i < z.Length; i++)
        {
            m.AddMember(new Member(i, m.GetNode(i), m.GetNode(i + 1), column, concrete) { Design = new MemberDesign { Role = MemberRole.Column, BucklingY = new BucklingAxis { Factor = 1 }, BucklingZ = new BucklingAxis { Factor = 1 } } });
            // Uma viga começa no pilar e a outra termina nele: as duas pontas entram na conta.
            m.AddNode(10 + i, -span, 0, z[i]); m.AddNode(20 + i, span, 0, z[i]);
            m.AddSupport(Support.Pinned(m.GetNode(10 + i))); m.AddSupport(Support.Pinned(m.GetNode(20 + i)));
            var (greater, smaller) = i == 4 ? (192.0, 96.0) : (394, 144);
            foreach (var (id, a, b, reaction, arm) in new[] { (10 + i, 10 + i, i + 1, greater, left), (20 + i, i + 1, 20 + i, smaller, right) })
            {
                m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), beam, concrete)
                {
                    Design = new MemberDesign { Role = MemberRole.Beam }, ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned,
                    OffsetAtStart = new(id > 20 ? arm : 0, 0, 0), OffsetAtEnd = new(id > 20 ? 0 : -arm, 0, 0),
                });
                g.Add(new MemberUniformLoad(m.GetMember(id), LoadDirection.GlobalZ, -2 * reaction / (span - arm)));
            }
        }

        if (typed != 0) g.Add(new NodalLoad(m.GetNode(4), My: typed));
        return (m, new(LinearStaticAnalysis.Calculate(ModelBridge.FromModel(m))));
    }

    /// <summary>
    /// 6.2.3 e exemplo 6.4 (p. 164 a 170): a reação a 12,5 + 8 cm do eixo, com 1,5 cm de folga a mais de um lado e a menos do
    /// outro, dá 59,3 kN·m nos pisos e 24,0 na cobertura. Com a rótula no eixo o momento some, e o programa avisa com o
    /// apoio suposto a 10 cm da face: 0,225·(394 − 144) = 56,25 kN·m, metade em cada lance, e 0,225·(192 − 96) = 21,6 na cobertura.
    /// Embaixo o momento mínimo, 1.922·(0,015 + 0,03·0,25) = 43 kN·m, já cobre os 28,1 do lance: sem aviso.
    /// </summary>
    [Fact]
    public void Viga_rotulada_fora_do_eixo_do_pilar()
    {
        static List<CriteriaIssue> Warnings(StructuralModel m, ResultDesignForces f, int id) =>
            [.. new ConcreteMemberDesigner().Check(m, f).Single(r => r.MemberId == id).Notes.Where(n => n.Id == "VIGA_ROTULADA_NO_EIXO")];

        var (axis, onAxis) = Column(0, 0);
        Assert.Empty(Warnings(axis, onAxis, 1));
        Assert.Contains("As vigas 12, 22 chegam rotuladas ao eixo do pilar no nó 3", Warnings(axis, onAxis, 3)[0].Message, StringComparison.Ordinal);
        Assert.Contains("são 56,3 kN·m no nó (ELU), 28,1 kN·m neste lance", Warnings(axis, onAxis, 3)[0].Message, StringComparison.Ordinal);
        Assert.Contains("são 21,6 kN·m no nó (ELU), 21,6 kN·m neste lance", Warnings(axis, onAxis, 4)[1].Message, StringComparison.Ordinal);

        var (real, forces) = Column(0.22, 0.19);
        Assert.All([1, 2, 3, 4], id => Assert.Empty(Warnings(real, forces, id)));
        double Node(int below) => Math.Abs(forces.ForcesAt(below, "ELU", real.GetMember(below).Length)!.My - (below < 4 ? forces.ForcesAt(below + 1, "ELU", 0)!.My : 0));
        Assert.Equal(59.3, Node(1), 0.1);
        Assert.Equal(59.3, Node(3), 0.1);
        Assert.Equal(24.0, Node(4), 0.1);
        // Momento digitado no nó é escolha do projetista: sem aviso.
        var (typed, withMoment) = Column(0, 0, typed: 59.3);
        Assert.Single(Warnings(typed, withMoment, 3)); // só o nó 3
    }
}
