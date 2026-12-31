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
/// Vão da viga de concreto entre apoios de verdade: o pilar que só nasce nela a carrega, e não encerra o vão; a flecha, os
/// momentos e o limite são do vão inteiro, com as barras unidas em peça ou não (NBR 6118:2023, 17.3.2.1, 22.4 e Tabela 13.3).
/// </summary>
public sealed class BeamSpanTests
{
    // Viga 20 × 50 biapoiada em pilares, dividida em x = a, com um pilar que nasce ali (120 kN) ou, sem ele, uma viga que chega.
    private static (StructuralModel Model, ResultDesignForces Forces, IReadOnlyList<MemberCheckResult> Checks) Run(double a, double l, bool piece = false, string at = "column", double height = 0.50)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, height).ToCoreSection();
        var column = new RectangleSection(0.20, 0.30).ToCoreSection();
        MemberDesign Beam() => new() { Role = MemberRole.Beam };
        MemberDesign Column() => new() { Role = MemberRole.Column };
        var (n1, n2, n3) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, a, 0, 3), m.AddNode(3, l, 0, 3));
        var (f1, f3) = (m.AddNode(4, 0, 0, 0), m.AddNode(5, l, 0, 0));
        m.AddSupport(new Support(f1, [true, true, true, true, true, true]));
        m.AddSupport(new Support(f3, [true, true, true, true, true, true]));
        m.AddMember(new Member(1, n1, n2, beam, c30) { Design = Beam() });
        m.AddMember(new Member(2, n3, n2, beam, c30) { Design = Beam() }); // ao contrário, como o usuário pode lançar
        m.AddMember(new Member(3, f1, n1, column, c30) { Design = Column() });
        m.AddMember(new Member(4, f3, n3, column, c30) { Design = Column() });
        var g = new LoadCase("G");
        if (at == "column")
        {
            var top = m.AddNode(6, a, 0, 6);
            m.AddSupport(new Support(top, [true, true, false, false, false, false]));
            m.AddMember(new Member(5, n2, top, column, c30) { Design = Column() });
            g.Add(new NodalLoad(top, Fz: -120));
        }
        else
        {
            // Viga em y: apoiada nela (carregada, com a outra ponta apoiada) ou passando por baixo dela, curta e rígida, que a segura.
            var p = m.AddNode(6, a, 1, 3);
            m.AddSupport(new Support(p, [true, true, true, false, false, false]));
            var cross = m.AddMember(new Member(5, n2, p, beam, c30) { Design = Beam() });
            if (at == "support")
            {
                var q = m.AddNode(7, a, -1, 3);
                m.AddSupport(new Support(q, [true, true, true, false, false, false]));
                m.AddMember(new Member(6, q, n2, beam, c30) { Design = Beam() });
            }
            else
                g.Add(new MemberUniformLoad(cross, LoadDirection.GlobalZ, -100));
        }

        foreach (var id in new[] { 1, 2 })
            g.Add(new MemberUniformLoad(m.GetMember(id), LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        if (piece)
            m.SetPiece(new MemberPiece("V1", [1, 2]));
        var doc = ModelBridge.FromModel(m);
        var model = ModelBridge.ToModel(doc);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        return (model, forces, new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static double Value(MemberCheck c, string symbol) => c.Trail.Symbols.Single(s => s.Name == symbol).Value;

    [Fact]
    public void Column_starting_on_the_beam_does_not_make_a_deep_beam()
    {
        // 1,30 + 1,50 = 2,80 m e h = 0,50 m: ℓ/h = 5,6. Pelo trecho, 1,30/0,50 = 2,6 < 3 saía viga-parede contínua, não verificada.
        var (_, _, checks) = Run(1.30, 2.80);
        foreach (var r in checks.Where(r => r.MemberId is 1 or 2))
        {
            Assert.DoesNotContain(r.Notes, n => n.Id.StartsWith("VIGA_PAREDE", StringComparison.Ordinal));
            Assert.Contains(r.Checks, c => c.Id == "FLEXAO");
        }

        // Com 0,90 m entre os pilares (ℓ/h = 1,8) é viga-parede mesmo.
        Assert.Contains(Run(0.40, 0.90).Checks.Single(r => r.MemberId == 1).Checks, c => c.Id == "VIGA_PAREDE");
    }

    [Theory]
    [InlineData(false, "column")]
    [InlineData(true, "column")]
    [InlineData(false, "beam")]
    public void Deflection_uses_the_span_between_supports(bool piece, string at)
    {
        var (_, forces, checks) = Run(2.0, 6.0, piece, at);
        // A flecha do vão inteiro contra a corda dos pilares, com o deslocamento do nó do meio por baixo.
        var (u1, u2, u3) = (forces.NodeDisplacement(1, "QP")!.Value.Z, forces.NodeDisplacement(2, "QP")!.Value.Z, forces.NodeDisplacement(3, "QP")!.Value.Z);
        var atNode = Math.Abs(u2 - (u1 + (u3 - u1) * 2 / 6));
        foreach (var id in new[] { 1, 2 })
        {
            Assert.InRange(forces.Deflection(id, "QP")!.Value, atNode, 1.6 * atNode);
            var c = checks.Single(r => r.MemberId == id).Checks.Single(c => c.Id == "FLECHA");
            Assert.Equal(6.0 / 250, Value(c, "δlim"), 9);
            Assert.Equal(6.0, Value(c, "ℓ"), 9);
            // Momentos do vão inteiro: o maior positivo das duas barras e os das pontas nos pilares.
            var all = new[] { 1, 2 }.SelectMany(k => forces.Stations(k, "QP")).ToList();
            Assert.Equal(all.Max(f => f.My), Value(c, "M0"), 6);
            Assert.Equal(new[] { forces.Stations(1, "QP")[0].My, forces.Stations(2, "QP")[0].My }.Order(), new[] { Value(c, "M1"), Value(c, "M2") }.Order());
        }

        var both = checks.Where(r => r.MemberId is 1 or 2).Select(r => r.Checks.Single(c => c.Id == "FLECHA").Utilization).ToList();
        Assert.Equal(both[0], both[1], 6);
        Assert.Equal(6.0, forces.DeflectionSpan(1)!.Sum(p => p.Length), 9);
    }

    [Fact]
    public void Beam_that_holds_from_below_still_ends_the_span()
    {
        // A transversal curta, apoiada a 1 m de cada lado, empurra a viga para cima: dois vãos, de 2 e de 4 m.
        var forces = Run(2.0, 6.0, at: "support").Forces;
        Assert.Equal(2.0, forces.DeflectionSpan(1)!.Sum(p => p.Length), 9);
        Assert.Equal(4.0, forces.DeflectionSpan(2)!.Sum(p => p.Length), 9);
        // Unida em peça à mão, vale a decisão do usuário (ADR 00197).
        Assert.Equal(6.0, Run(2.0, 6.0, piece: true, at: "support").Forces.DeflectionSpan(1)!.Sum(p => p.Length), 9);
    }

    [Fact]
    public void Piece_over_a_column_is_checked_span_by_span()
    {
        // Viga de 12 m lançada inteira sobre três apoios: o limite é o do vão de 6 m, 24 mm, não o da peça.
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var beam = new RectangleSection(0.20, 0.50).ToCoreSection();
        var n = Enumerable.Range(0, 5).Select(i => m.AddNode(i + 1, 3 * i, 0, 3)).ToList();
        foreach (var i in new[] { 0, 2, 4 })
            m.AddSupport(new Support(n[i], [i == 0, true, true, true, false, false]));
        var g = new LoadCase("G");
        for (var i = 0; i < 4; i++)
            g.Add(new MemberUniformLoad(m.AddMember(new Member(i + 1, n[i], n[i + 1], beam, c30) { Design = new MemberDesign { Role = MemberRole.Beam } }), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        m.SetPiece(new MemberPiece("V1", [1, 2, 3, 4]));
        var forces = new ResultDesignForces(AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken));
        Assert.All(new[] { 1, 2, 3, 4 }, id => Assert.Equal(6.0, forces.DeflectionSpan(id)!.Sum(p => p.Length), 9));
        Assert.Equal([1, 2], forces.DeflectionSpan(1)!.Select(p => p.Member).Order());
    }

    // Vão de 6 m com balanço de 2 m, 20 × 50, apoios simples e P na ponta. Resistência dos materiais (Gere, cap. 9): a ponta desce
    // P·L³/(3EI) pela flexão do balanço e (P·L)·a/(3EI)·L pelo giro do apoio, que é flexão do vão de 6 m. Cada parte leva a
    // rigidez fissurada e a fluência da viga que se deforma (NBR 6118:2023, 17.3.2.1).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cantilever_separates_the_support_rotation_from_its_own_bending(bool lifted)
    {
        const double A = 6, L = 2, P = 35;
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var section = new RectangleSection(0.20, 0.50).ToCoreSection();
        var (n1, n2, n3) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, A, 0, 3), m.AddNode(3, A + L, 0, 3));
        m.AddSupport(new Support(n1, [true, true, true, true, false, false]));
        m.AddSupport(new Support(n2, [false, true, true, true, false, false]));
        m.AddMember(new Member(1, n1, n2, section, c30) { Design = new() { Role = MemberRole.Beam } });
        m.AddMember(new Member(2, n3, n2, section, c30) { Design = new() { Role = MemberRole.Beam } });
        var g = new LoadCase("G");
        g.Add(new NodalLoad(n3, Fz: -P));
        if (lifted)
            g.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20)); // o vão carregado gira o apoio ao contrário
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var model = ModelBridge.ToModel(doc);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        var checks = new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken);
        var (span, tip) = (checks.Single(r => r.MemberId == 1).Checks.Single(c => c.Id == "FLECHA"), checks.Single(r => r.MemberId == 2).Checks.Single(c => c.Id == "FLECHA"));
        if (lifted)
        {
            Assert.DoesNotContain(tip.Trail.Symbols, s => s.Name == "δg" && !double.IsNaN(s.Value));
            return;
        }

        var ei = c30.ElasticModulus * 0.20 * Math.Pow(0.50, 3) / 12;
        var (flexure, turn) = (P * L * L * L / (3 * ei), P * L * A / (3 * ei) * L);
        Assert.Equal(flexure + turn, Value(tip, "δel"), 6);
        Assert.Equal(turn, Value(tip, "δg"), 6);
        var (kv, k) = (ei / Value(span, "(EI)eq"), ei / Value(tip, "(EI)eq"));
        Assert.True(k > 1.2 * kv && kv > 1, $"{k} {kv}");
        Assert.Equal(kv, Value(tip, "kv"), 9);
        var own = Reacao.Codes.Concrete.Beams.BeamDeflection.CreepFactor(1, Value(tip, "ρ'") / 100);
        Assert.Equal(flexure * k * (1 + own) + turn * kv * (1 + Value(span, "αf")), Value(tip, "δ"), 5);
    }
}
