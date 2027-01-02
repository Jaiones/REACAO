using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Flecha das vigas pela grelha fissurada (opção <see cref="ConcreteCriteriaKeys.CrackedGrid"/>): a combinação quase permanente
/// é recalculada com a rigidez de Branson de cada viga (NBR 6118:2023, 17.3.2.1.1) até convergir.
/// </summary>
public sealed class CrackedGridTests
{
    // Viga 20 × 50 de C30 em vãos de 6 m, apoiada nas pontas (e no meio, se contínua), com q por vão.
    private static IReadOnlyList<MemberCheckResult> Run(bool grid, params double[] loads)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, 0.50).ToCoreSection();
        var design = new MemberDesign { Role = MemberRole.Beam };
        m.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.CastInPlaceConcrete, design)
        {
            Options = grid ? new Dictionary<string, string> { [ConcreteCriteriaKeys.CrackedGrid] = "true" } : new Dictionary<string, string>(),
        });
        var nodes = Enumerable.Range(0, loads.Length + 1).Select(i => m.AddNode(i + 1, 6.0 * i, 0, 3)).ToList();
        m.AddSupport(new Support(nodes[0], [true, true, true, true, false, false]));
        foreach (var n in nodes.Skip(1))
            m.AddSupport(new Support(n, [false, true, true, false, false, false]));
        var g = new LoadCase("G");
        for (var i = 0; i < loads.Length; i++)
        {
            var member = m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, c30) { Design = design, Criterion = new CriterionLink("Viga") });
            g.Add(new MemberUniformLoad(member, LoadDirection.GlobalZ, -loads[i]));
        }

        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var model = ModelBridge.ToModel(doc);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        return new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static MemberCheck Deflection(IReadOnlyList<MemberCheckResult> r, int id) => r.Single(x => x.MemberId == id).Checks.Single(c => c.Id == "FLECHA");

    private static double Value(MemberCheck c, string symbol) => c.Trail.Symbols.Single(s => s.Name == symbol).Value;

    /// <summary>
    /// Biapoiada (isostática, sem o que redistribuir): uma volta basta (a segunda não muda nada) e a flecha imediata é a da viga com (EI)eq,
    /// 5·q·ℓ⁴/(384·(EI)eq) (Timoshenko e Gere, Mechanics of Materials, 4ª ed., apêndice G, caso 1), a mesma da correção viga a viga.
    /// </summary>
    [Fact]
    public void Simply_supported_beam_gives_the_Branson_deflection()
    {
        const double q = 20, l = 6;
        var on = Deflection(Run(true, q), 1);
        var off = Deflection(Run(false, q), 1);
        Assert.Equal(5 * q * Math.Pow(l, 4) / (384 * Value(on, "(EI)eq")), Value(on, "δfiss"), 0.005 * Value(on, "δfiss"));
        Assert.Equal(Value(off, "δ"), Value(on, "δ"), 0.005 * Value(off, "δ"));
        Assert.Contains("1 volta(s), convergiu", on.Trail.Symbols.Single(s => s.Name == "δfiss").Meaning);
        Assert.True(double.IsNaN(Value(off, "δfiss")));
    }

    /// <summary>
    /// Contínua de dois vãos de 6 m, um muito carregado e outro quase vazio: o carregado fissura mais e fica menos rígido que o
    /// outro, que passa a segurar mais o apoio central. Pela equação dos três momentos com EI₁ e EI₂ (Timoshenko e Gere,
    /// Mechanics of Materials, 4ª ed., 10.6), M_B = (q₁/EI₁ + q₂/EI₂)·ℓ³/(8·ℓ·(1/EI₁ + 1/EI₂)), e a flecha no meio do vão 1 é
    /// 5·q₁·ℓ⁴/(384·EI₁) − M_B·ℓ²/(16·EI₁). A correção viga a viga, com EI igual nos dois vãos na análise, dava mais flecha no
    /// vão carregado e menos no outro.
    /// </summary>
    [Fact]
    public void Continuous_beam_redistributes_to_the_stiffer_span()
    {
        const double q1 = 30, q2 = 2, l = 6;
        var on = Run(true, q1, q2);
        var off = Run(false, q1, q2);
        var (a, b) = (Deflection(on, 1), Deflection(on, 2));
        Assert.Contains("convergiu", a.Trail.Symbols.Single(s => s.Name == "δfiss").Meaning);
        var (ei1, ei2) = (Value(a, "(EI)eq"), Value(b, "(EI)eq"));
        Assert.True(ei2 > ei1);
        var mb = (q1 / ei1 + q2 / ei2) * l * l / (8 * (1 / ei1 + 1 / ei2));
        var middle = 5 * q1 * Math.Pow(l, 4) / (384 * ei1) - mb * l * l / (16 * ei1);
        // A flecha medida é a maior do vão, um pouco fora do meio: até 2 % acima.
        Assert.InRange(Value(a, "δfiss") / middle, 0.99, 1.03);
        Assert.True(Value(a, "δ") < Value(Deflection(off, 1), "δ"));
        Assert.True(Value(b, "δ") > Value(Deflection(off, 2), "δ"));
    }

    /// <summary>
    /// Viga de 6 m apoiada no meio de outra de 6 m (apoio indireto, sem pilar): com a grelha desligada e a flecha perto do
    /// limite, a nota FLECHA_APOIO_EM_VIGA pede a grelha; com ela ligada, a nota some. A viga de apoio, com as pontas em
    /// apoios, não leva a nota.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Beam_hanging_on_another_beam_near_the_limit_asks_for_the_grid(bool grid)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, 0.50).ToCoreSection();
        var design = new MemberDesign { Role = MemberRole.Beam };
        m.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.CastInPlaceConcrete, design)
        {
            Options = grid ? new Dictionary<string, string> { [ConcreteCriteriaKeys.CrackedGrid] = "true" } : new Dictionary<string, string>(),
        });
        var (a, c, b, d) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, 3, 0, 3), m.AddNode(3, 6, 0, 3), m.AddNode(4, 3, 6, 3));
        m.AddSupport(new Support(a, [true, true, true, true, false, false]));
        m.AddSupport(new Support(b, [false, true, true, false, false, false]));
        m.AddSupport(new Support(d, [true, false, true, false, false, false]));
        var g = new LoadCase("G");
        Member Add(int id, Node from, Node to) => m.AddMember(new Member(id, from, to, beam, c30) { Design = design, Criterion = new CriterionLink("Viga") });
        var (g1, g2, hung) = (Add(1, a, c), Add(3, c, b), Add(2, c, d));
        g.Add(new MemberUniformLoad(hung, LoadDirection.GlobalZ, -Load));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        var r = new ConcreteMemberDesigner().Check(ModelBridge.ToModel(doc), forces, cancellationToken: TestContext.Current.CancellationToken);
        var hanging = r.Single(x => x.MemberId == 2);
        Assert.InRange(Deflection(r, 2).Utilization, 0.57, 1);
        Assert.Equal(!grid, hanging.Notes.Any(n => n.Id == "FLECHA_APOIO_EM_VIGA" && n.Message.Contains("nó 2")));
        Assert.DoesNotContain(r.Single(x => x.MemberId == 1).Notes, n => n.Id == "FLECHA_APOIO_EM_VIGA");
    }

    private const double Load = 16;
}
