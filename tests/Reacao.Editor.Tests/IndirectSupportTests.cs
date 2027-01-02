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
/// Situações de obra que as contas simples não cobrem: viga apoiada em viga (armadura de suspensão, ABNT NBR 6118:2023,
/// 18.3.6, com As,susp = Rd·(h1/h2)/fyd de Leonhardt e Mönnig, Construções de Concreto, v. 3, Interciência, 1978, e
/// Celestino e Horowitz, Rev. IBRACON Estrut. Mater., v. 16, n. 1, 2023, eq. 3) e pilar que nasce em viga (ancoragem
/// das barras do pilar na viga, 9.4.2.4). Antes, o programa se calava nos dois casos.
/// </summary>
public sealed class IndirectSupportTests
{
    [Fact]
    public void Beam_on_beam_gets_hanger_steel_and_column_on_beam_gets_its_anchorage()
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var bm = new RectangleSection(0.20, 0.50).ToCoreSection();
        var sec = new RectangleSection(0.15, 0.40).ToCoreSection();
        var col = new RectangleSection(0.20, 0.30).ToCoreSection();
        MemberDesign B() => new() { Role = MemberRole.Beam };
        // V1 0..6 em x (apoios nas pontas, pilar curto), V2 apoiada no meio de V1 (x=3), vão 4 em y, outra ponta apoiada.
        var a = m.AddNode(1, 0, 0, 3); var mid = m.AddNode(2, 3, 0, 3); var b = m.AddNode(3, 6, 0, 3); var c = m.AddNode(4, 3, 4, 3);
        m.AddSupport(new Support(a, [true, true, true, true, false, false])); m.AddSupport(new Support(b, [false, true, true, false, false, false])); m.AddSupport(new Support(c, [true, true, true, false, false, false]));
        m.AddMember(new Member(1, a, mid, bm, c30) { Design = B() }); m.AddMember(new Member(2, mid, b, bm, c30) { Design = B() });
        var v2 = new Member(3, c, mid, sec, c30) { Design = B() }; m.AddMember(v2);
        // pilar que nasce na viga V3 (x 10..16), pilar em x=13 de z=3 a 6, topo travado
        var d0 = m.AddNode(11, 10, 0, 3); var dm = m.AddNode(12, 13, 0, 3); var d1 = m.AddNode(13, 16, 0, 3); var top = m.AddNode(14, 13, 0, 6);
        m.AddSupport(new Support(d0, [true, true, true, true, false, false])); m.AddSupport(new Support(d1, [false, true, true, false, false, false])); m.AddSupport(new Support(top, [true, true, false, false, false, false]));
        m.AddMember(new Member(11, d0, dm, new RectangleSection(0.25, 0.60).ToCoreSection(), c30) { Design = B() }); m.AddMember(new Member(12, dm, d1, new RectangleSection(0.25, 0.60).ToCoreSection(), c30) { Design = B() });
        m.AddMember(new Member(13, dm, top, col, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var q = new LoadCase("G");
        q.Add(new MemberUniformLoad(v2, LoadDirection.GlobalZ, -20)); q.Add(new NodalLoad(top, Fz: -300));
        m.AddLoadCase(q);
        m.AddCombination(new LoadCombination("ELU", [(q, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("SERV", [(q, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken);
        var model = ModelBridge.ToModel(doc);
        var checks = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken);
        // V2 (15 × 40) se apoia no meio de V1 (20 × 50): h1 ≤ h2, As,susp = Rd·(0,40/0,50)/fyd, nas duas barras de V1 que
        // chegam ao nó. Sem estribos gravados, os do detalhamento já levam a suspensão.
        var rd = Math.Abs(new ResultDesignForces(set).ForcesAt(3, "ELU", v2.Length)!.Vz);
        var auto = Hangers(checks);
        Assert.Equal([1, 2], auto.Select(x => x.Member));
        Assert.All(auto, x =>
        {
            Assert.Contains("barra 3", x.Check.Title);
            Assert.Equal(rd * 0.8 / (500_000 / 1.15) * 1e4, Value(x.Check, "As,susp"), 6);
            Assert.InRange(x.Check.Utilization, 0, 1);
        });

        // Estribos gravados em V1, φ8 c/10 com 2 ramos (10,05 cm²/m): a sobra sobre os da cortante e da torção numa faixa de
        // 0,15 + 0,40 = 0,55 m, limitada aos 0,50 m da altura de V1, leva a suspensão.
        model.Reinforcements = [new MemberReinforcement(1) { Stirrups = new StirrupSet(0.008, 0.10) }];
        var withStirrups = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single(r => r.MemberId == 1);
        var susp = Assert.Single(withStirrups.Checks, c => c.Id == "ARMADURA_SUSPENSAO");
        var need = (Value(withStirrups.Checks.Single(c => c.Id == "CORTANTE"), "Asw,calc/s") + 2 * Value(withStirrups.Checks.Single(c => c.Id == "TORCAO"), "A90/s")) / 1e4;
        Assert.Equal(rd * 0.8 / (500_000 / 1.15) / ((2 * Math.PI * 0.008 * 0.008 / 4 / 0.10 - need) * 0.50), susp.Utilization, 6);
        Assert.True(susp.Utilization < 1);

        // Pilar sobre a viga de 60 cm (C30, cobrimento de 3 cm): ℓb = φ/4·fyd/fbd = 33,4φ; 57 cm de altura útil
        // ancoram φ16 (53 cm), não φ20 (67 cm).
        var onBeam = Assert.Single(checks.Single(r => r.MemberId == 13).Notes, n => n.Id == "PILAR_SOBRE_VIGA");
        Assert.Contains("viga 11", onBeam.Message);
        Assert.Contains("até φ16", onBeam.Message);
        Assert.DoesNotContain(checks.Where(r => r.MemberId != 13).SelectMany(r => r.Notes), n => n.Id == "PILAR_SOBRE_VIGA");
        // A viga só segue em X: em Y nada trava o pé. Com uma laje nele, o aviso some.
        static IEnumerable<string> Loose(StructuralModel on, ResultSet set) => new ConcreteMemberDesigner().Check(on, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken)
            .SelectMany(r => r.Notes.Where(n => n.Id == "PE_SEM_TRAVAMENTO").Select(n => $"{r.MemberId}"));
        Assert.Equal(["13"], Loose(model, set));
        var covered = ModelBridge.ToModel(doc);
        covered.SetPlate(new Plate(1, [new(12, -1, 3), new(14, -1, 3), new(14, 1, 3), new(12, 1, 3)], 0.10, c30, 0.5));
        Assert.Empty(Loose(covered, set));
    }

    [Theory]
    [InlineData(0, 0.8)] // Faces de cima no mesmo nível: 40/50.
    [InlineData(-0.05, 0.9)] // Rebaixada 5 cm: o fundo dela está a 45 cm do topo da que apoia.
    [InlineData(-0.10, 1.0)] // Fundos alinhados: a reação inteira entra pela parte de baixo e sobe toda.
    [InlineData(0.10, 0.8)] // Mais alta que a de apoio: fica o caso nivelado, a favor da segurança.
    public void Lowered_beam_hangs_more_of_its_reaction(double lowered, double share)
    {
        // As,susp = Rd·(h1/h2)/fyd (Leonhardt e Mönnig, v. 3, 1978; Celestino e Horowitz, 2023, eq. 3) supõe os topos nivelados; h1/h2 é a parte da
        // altura de quem apoia que fica acima do fundo da apoiada.
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var (a, mid, b, c) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, 3, 0, 3), m.AddNode(3, 6, 0, 3), m.AddNode(4, 3, 4, 3));
        m.AddSupport(new Support(a, [true, true, true, true, false, false])); m.AddSupport(new Support(b, [false, true, true, false, false, false])); m.AddSupport(new Support(c, [true, true, true, false, false, false]));
        Member Beam(int id, Node from, Node to, double width, double h, double dz)
        {
            var x = new Member(id, from, to, new RectangleSection(width, h).ToCoreSection(), c30)
            { Design = new() { Role = MemberRole.Beam }, Placement = new() { Point = InsertionPoint.TopCenter, GlobalOffsetAtStart = new(0, 0, dz), GlobalOffsetAtEnd = new(0, 0, dz) } };
            m.AddMember(x);
            return x;
        }

        Beam(1, a, mid, 0.20, 0.50, 0); Beam(2, mid, b, 0.20, 0.50, 0);
        var v = Beam(3, c, mid, 0.15, 0.40, lowered);
        var g = new LoadCase("G"); g.Add(new MemberUniformLoad(v, LoadDirection.GlobalZ, -20)); m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        var doc = ModelBridge.FromModel(m);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        var hung = Hangers(new ConcreteMemberDesigner().Check(ModelBridge.ToModel(doc), forces, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1, 2], hung.Select(x => x.Member));
        Assert.All(hung, x => Assert.Equal(share * Value(x.Check, "Rd") / (500_000 / 1.15) * 1e4, Value(x.Check, "As,susp"), 6));
    }

    private static List<(int Member, MemberCheck Check)> Hangers(IEnumerable<MemberCheckResult> checks) =>
        [.. checks.SelectMany(r => r.Checks.Where(c => c.Id == "ARMADURA_SUSPENSAO").Select(c => (r.MemberId, c))).OrderBy(x => x.MemberId)];

    private static double Value(MemberCheck check, string symbol) => check.Trail.Symbols.Single(x => x.Name == symbol).Value;

    // Sacada: duas vigas de 1,5 m engastadas em y = 0 e a viga de borda, com 10 kN/m, passando 0,5 m além das pontas delas.
    private static (StructuralModel Model, ResultDesignForces Forces) Balcony(bool propped)
    {
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var sec = new RectangleSection(0.20, 0.50).ToCoreSection();
        var root1 = m.AddNode(1, 0, 0, 3); var root2 = m.AddNode(2, 4, 0, 3); var tip1 = m.AddNode(3, 0, 1.5, 3); var tip2 = m.AddNode(4, 4, 1.5, 3);
        var out1 = m.AddNode(5, -0.5, 1.5, 3); var out2 = m.AddNode(6, 4.5, 1.5, 3);
        m.AddSupport(new Support(root1, [true, true, true, true, true, true])); m.AddSupport(new Support(root2, [true, true, true, true, true, true]));
        if (propped) m.AddSupport(new Support(tip1, [false, false, true, false, false, false]));
        Member Add(int id, Node a, Node b) { var x = new Member(id, a, b, sec, c30) { Design = new() { Role = MemberRole.Beam } }; m.AddMember(x); return x; }
        Add(1, root1, tip1); Add(2, root2, tip2);
        var g = new LoadCase("G");
        foreach (var edge in new[] { Add(3, out1, tip1), Add(4, tip1, tip2), Add(5, tip2, out2) }) g.Add(new MemberUniformLoad(edge, LoadDirection.GlobalZ, -10));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var doc = ModelBridge.FromModel(m);
        return (ModelBridge.ToModel(doc), new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void Cantilever_that_carries_an_edge_beam_is_still_a_cantilever()
    {
        // Metade da carga da borda em cada ponta: P = 10·5/2 = 25 kN; δ = P·L³/(3·EI) (Gere e Goodno, Mecânica dos Materiais,
        // 7. ed., 2010, tabela G-1, caso 4). Por simetria a borda não torce, e ela não muda P. O limite é o do dobro de L.
        var (model, forces) = Balcony(propped: false);
        var b = model.GetMember(1);
        var expected = 25 * Math.Pow(1.5, 3) / (3 * b.Material.ElasticModulus * 0.2 * Math.Pow(0.5, 3) / 12);
        Assert.InRange(forces.Deflection(1, "QP")!.Value, expected, 1.05 * expected); // até 5 % da distorção por cortante
        Assert.Equal(2, forces.DeflectionSpanFactor(1));
        Assert.Equal(1, forces.DeflectionSpanFactor(4)); // a borda é que se apoia nas pontas
        // Com uma escora na ponta, ela deixa de ser balanço.
        Assert.Equal(1, Balcony(propped: true).Forces.DeflectionSpanFactor(1));
    }

    [Theory]
    [InlineData(0.50, 0.50, 86.3, 3.96)]
    [InlineData(0.50, 0.60, 86.8, 2.77)]
    public void Hanger_steel_per_metre_matches_the_published_cases(double h1, double h2, double vd, double published)
    {
        // Pereira, Araújo e Nóbrega, Rev. de Engenharia Civil IMED, v. 7, n. 1, 2020, tabelas 1 a 3 (p. 199 e 200), casos 1 e 4, coluna
        // Leonhardt: vigas de 15 cm, Vd de 8,63 e 8,68 tf, faixa de h2/2 de cada lado do eixo da apoiada. A taxa cresce com Rd.
        var m = new StructuralModel();
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        foreach (var (id, x, y) in new[] { (1, 0.0, 0.0), (2, 2, 0), (3, 4, 0), (4, 2, 4) }) m.AddNode(id, x, y, 3);
        foreach (var id in new[] { 1, 3, 4 }) m.AddSupport(new Support(m.GetNode(id), [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        foreach (var (id, a, b, h) in new[] { (1, 1, 2, h2), (2, 2, 3, h2), (3, 2, 4, h1) })
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), new RectangleSection(0.15, h).ToCoreSection(), c30) { Design = new() { Role = MemberRole.Beam } });
        g.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        var doc = ModelBridge.FromModel(m);
        var forces = new ResultDesignForces(AnalysisRunner.Run(doc, 1, TestContext.Current.CancellationToken));
        var hangers = Hangers(new ConcreteMemberDesigner().Check(ModelBridge.ToModel(doc), forces, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1, 2], hangers.Select(x => x.Member));
        Assert.All(hangers, x => Assert.Equal(published, Value(x.Check, "As,susp") / Value(x.Check, "Rd") * vd / Value(x.Check, "faixa"), published * 0.01));
    }

    [Fact]
    public void Hanger_steel_goes_to_the_beam_that_supports_even_when_the_other_one_passes()
    {
        // A borda passa pela ponta do balanço, mas é ela que se apoia: Rd = 1,4·25 = 35 kN, h1 = h2, As,susp = 35/43,48 = 0,805 cm².
        var (model, forces) = Balcony(propped: false);
        var checks = new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken);
        var hangers = Hangers(checks);
        Assert.Equal([1, 2], hangers.Select(x => x.Member));
        Assert.All(hangers, x =>
        {
            Assert.Equal(35, Value(x.Check, "Rd"), 1);
            Assert.Equal(0.805, Value(x.Check, "As,susp"), 0.001);
            Assert.InRange(x.Check.Utilization, 0, 1);
        });
    }
}
