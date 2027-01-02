using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Viga pré-moldada com capa em duas etapas (NBR 9062:2017, 6.3), contra a viga do exemplo 5.3 de Elliott (Precast Concrete
/// Structures, 2002, p. 128-131: vão de 6 m, peça de 30 × 40 cm, 20 cm de capa com mesa de 1 m, 20,88 kN/m na montagem e 36 kN/m
/// depois) e contra a conta à mão da viga contínua.
/// </summary>
public sealed class PrecastStageTests
{
    private const double L = 6, B = 0.30, H = 0.60, Hp = 0.40, Edge = 0.066; // d1 = 33,4 cm do exemplo

    // Carga uniforme por caso e momentos nas pontas do vão, como fração de q·ℓ²; seções a cada 25 cm.
    private sealed class Uniform(StructuralModel model, double start, double end) : IDesignForces
    {
        public Dictionary<string, double> Loads { get; } = new() { ["PP"] = 20.88, ["Q"] = 36 };

        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true), new("QP", false), new("FREQ", false)];

        private SectionForces At(double q, double x) => new(x, 0, 0, q * (L / 2 - x) + (end - start) * q * L, 0, q * x * (L - x) / 2 + q * L * L * (start + (end - start) * x / L), 0);

        private double Load(string combination) => model.Combinations.Single(c => c.Name == combination).Terms.Sum(t => t.Factor * Loads[t.Case.Name]);

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId != 1
            ? [new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)] : [.. Enumerable.Range(0, 25).Select(i => At(Load(combination), L * i / 24))];

        public SectionForces? CaseForcesAt(int memberId, string loadCase, double x) => At(Loads[loadCase], x);

        public double? Deflection(int memberId, string combination) => 0.002;
    }

    private static (StructuralModel Model, Uniform Forces) Beam(double start, double end, bool freeEnd, params (string Key, string Value)[] options)
    {
        var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.PrecastConcrete, new MemberDesign { Role = MemberRole.Beam })
        {
            Options = new[] { (Key: ConcreteCriteriaKeys.Cover, Value: "0.051") }.Concat(options).ToDictionary(o => o.Key, o => o.Value),
        });
        Assert.True(ConcreteSections.TryParse("T 30x60 mesa 100x20", out var tee));
        Node[] nodes = [m.AddNode(1, 0, 0, 3), m.AddNode(2, L, 0, 3)];
        m.AddMember(new Member(1, nodes[0], nodes[1], tee!.ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam }, Criterion = new CriterionLink("Viga") });
        foreach (var n in freeEnd ? nodes[..1] : nodes)
            m.AddMember(new Member(100 + n.Id, m.AddNode(100 + n.Id, n.X, 0, 0), n, new RectangleSection(0.3, 0.3).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var (pp, q) = (m.AddLoadCase(new LoadCase("PP", true)), m.AddLoadCase(new LoadCase("Q", false)));
        void Combine(string name, CombinationKind kind, double g, double v) => m.AddCombination(new LoadCombination(name, [(pp, g), (q, v)]) { Kind = kind });
        Combine("ELU", CombinationKind.UltimateNormal, 1.4, 1.4);
        Combine("QP", CombinationKind.ServiceQuasiPermanent, 1, 0.3);
        Combine("FREQ", CombinationKind.ServiceFrequent, 1, 0.4);
        return (m, new Uniform(m, start, end));
    }

    private static (string, string) Height => (ConcreteCriteriaKeys.PrecastHeight, "0.4");

    private static MemberCheckResult Check((StructuralModel Model, Uniform Forces) b) => new ConcreteMemberDesigner().Check(b.Model, b.Forces).Single(r => r.MemberId == 1);

    private static double Value(MemberCheckResult r, string id, string symbol) => r.Checks.Single(c => c.Id == id).Trail.Symbols.Single(s => s.Name == symbol).Value;

    [Fact]
    public void Stage_one_of_Elliott_5_3_asks_his_steel_and_the_bars_cover_it()
    {
        // Ele usa 1,4 no peso e nenhuma sobrecarga; 20,88·1,4/1,3 dá o mesmo momento de cálculo, 131,5 kN·m.
        var beam = Beam(0, 0, false, Height, (ConcreteCriteriaKeys.ConstructionLoad, "0"));
        beam.Forces.Loads["PP"] = 20.88 * 1.4 / 1.3;
        var r = Check(beam);
        Assert.Equal(131.5, Value(r, "MONTAGEM", "M1d"), 0.1);
        Assert.Equal(87.7, Value(r, "MONTAGEM", "V1d"), 0.1);
        Assert.Equal(10.30, Value(r, "MONTAGEM", "As"), 0.35);
        Assert.DoesNotContain(r.Notes, n => n.Id == "MONTAGEM_SEM_SOBRECARGA");
        Assert.Contains(Check(Beam(0, 0, false, Height)).Notes, n => n.Id == "MONTAGEM_SEM_SOBRECARGA");
        // Obra de 9 kN/m (1,5 kN/m² em 6 m): mais 1,2·9·6²/8.
        var loaded = Check(Beam(0, 0, false, Height, (ConcreteCriteriaKeys.ConstructionLoad, "9")));
        Assert.Equal(1.3 * 20.88 * 36 / 8 + 1.2 * 9 * 36 / 8, Value(loaded, "MONTAGEM", "M1d"), 6);

        // Carga leve depois da capa: a montagem governa as barras de baixo, e sem ela elas seriam menores.
        double Bottom(params (string, string)[] options)
        {
            var b = Beam(0, 0, false, options);
            b.Forces.Loads["Q"] = 0.5;
            return ConcreteMemberDesigner.DetailBeam(b.Model, 1, b.Forces)!.Bottom.Area * 1e4;
        }

        var need = RectangularBeamFlexure.Design(B, Hp, Hp - Edge, Edge, 1.3 * 20.88 * 36 / 8 + 1.2 * 30 * 36 / 8, new ConcreteDesignParameters(30)).As * 1e4;
        Assert.True(Bottom(Height, (ConcreteCriteriaKeys.ConstructionLoad, "30")) >= need, "barras de baixo cobrem a montagem");
        Assert.True(Bottom(Height, (ConcreteCriteriaKeys.PrecastShored, "true")) < need);
        Assert.Equal(Bottom(), Bottom(Height, (ConcreteCriteriaKeys.PrecastShored, "true")), 9);
    }

    [Fact]
    public void Erection_deflection_is_the_self_weight_on_the_precast_part_alone()
    {
        var r = Check(Beam(0, 0, false, Height));
        var extra = Value(r, "FLECHA", "δ1") * 1000;
        // Elliott: 12,4 mm na peça sozinha (com fct de 1 MPa) com 24,1 cm²; menos o que o mesmo peso daria na seção completa.
        Assert.InRange(extra, 6, 12.4);
        var (ei, whole) = (1.0, Value(r, "FLECHA", "(EI)eq,0"));
        var ecs = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial().ElasticModulus;
        ei = BeamDeflection.Stiffness(B, Hp, Hp - Edge, Value(r, "FLECHA", "As") / 1e4, 20.88 * 36 / 8, new ConcreteDesignParameters(30), ecs).EI;
        Assert.Equal(5 * 20.88 * Math.Pow(L, 4) / 384 * (1 / ei - 1 / whole) * 1000, extra, 0.05);
        Assert.DoesNotContain(Check(Beam(0, 0, false, Height, (ConcreteCriteriaKeys.PrecastShored, "true"))).Checks.Single(c => c.Id == "FLECHA").Trail.Symbols, s => s.Name == "δ1" && double.IsFinite(s.Value));
    }

    [Fact]
    public void Interface_takes_the_force_over_the_distance_from_zero_to_maximum_moment()
    {
        var r = Check(Beam(0, 0, false, Height));
        var concrete = new ConcreteDesignParameters(30);
        // Simplesmente apoiada: Fmd = As·fyd do momento total em ℓ/2 = 3 m; a compressão cabe na capa de 1,0 × 0,2 m.
        var force = TeeBeamFlexure.Design(1.0, 0.2, B, H, H - Edge, Edge, 1.4 * 56.88 * 36 / 8, concrete).AsRequired * 500e3 / 1.15;
        Assert.Equal(force, Value(r, "INTERFACE_CAPA", "Fmd"), 6);
        Assert.Equal(3, Value(r, "INTERFACE_CAPA", "av"), 6);
        Assert.Equal(force / (3 * B), Value(r, "INTERFACE_CAPA", "τSd"), 6);
        // Metade do contato (lajes prontas apoiadas na viga): o dobro da tensão, e os estribos adotados cobrem a costura.
        var narrow = Beam(0, 0, false, Height, (ConcreteCriteriaKeys.InterfaceWidth, "0.15"));
        var half = Check(narrow);
        Assert.Equal(2 * force / (3 * B), Value(half, "INTERFACE_CAPA", "τSd"), 6);
        Assert.True(Value(half, "INTERFACE_CAPA", "As/s") > Value(half, "CORTANTE", "Asw/s"));
        Assert.True(ConcreteMemberDesigner.DetailBeam(narrow.Model, 1, narrow.Forces)!.Stirrups.AreaPerLength * 1e4 >= Value(half, "INTERFACE_CAPA", "As/s"));
    }

    [Fact]
    public void Unshored_self_weight_gets_no_continuity_and_the_support_bars_govern_the_interface()
    {
        // Engastada nas duas pontas: −q·ℓ²/12 nos apoios.
        const double fix = -1.0 / 12;
        var shored = Beam(fix, fix, false, Height, (ConcreteCriteriaKeys.PrecastShored, "true"));
        var free = Beam(fix, fix, false, Height);
        shored.Forces.Loads["Q"] = free.Forces.Loads["Q"] = 60; // com 36 governaria o aço da montagem
        double Sag((StructuralModel Model, Uniform Forces) b) => ConcreteMemberDesigner.DetailBeam(b.Model, 1, b.Forces)!.Envelope.Max(p => p.MPositive);
        double Hog((StructuralModel Model, Uniform Forces) b) => -ConcreteMemberDesigner.DetailBeam(b.Model, 1, b.Forces)!.Envelope.Min(p => p.MNegative);
        Assert.Equal(1.4 * 80.88 * 36 / 24, Sag(shored), 6);
        Assert.Equal(1.4 * (20.88 * 36 / 8 + 60.0 * 36 / 24), Sag(free), 6);
        Assert.Equal(Hog(shored), Hog(free), 6);
        // Momento nulo a 0,2113·ℓ do apoio: av curto, e a força das barras de cima governa.
        Assert.Equal(0.2113 * L, Value(Check(shored), "INTERFACE_CAPA", "av"), 0.02);
        // No serviço o aço da montagem trabalha com a altura da peça: mais tensão que na viga escorada.
        Assert.True(Value(Check(free), "FISSURACAO", "Mfreq") > Value(Check(shored), "FISSURACAO", "Mfreq"));
    }

    [Fact]
    public void Loose_piece_follows_the_geometric_limits_of_6_1_6()
    {
        // Peça de 30 × 40 em 6 m: 6/0,3 = 20 e 6·0,4/0,3² = 27, longe dos limites; a laje e a capa não contam.
        Assert.DoesNotContain(Check(Beam(0, 0, false, Height)).Notes, n => n.Id == "PECA_SOLTA_ESTABILIDADE");

        // Seção 12 × 60 em 8 m, pré-moldada sem capa: 8/0,12 = 66,7 e 8·0,6/0,12² = 333. Moldada no local, a conta não se aplica.
        IEnumerable<CriteriaIssue> Thin(MaterialKind kind)
        {
            var c30 = Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial() with { Kind = kind };
            var m = new StructuralModel();
            var (a, e) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, 8, 0, 3));
            m.AddMember(new Member(1, a, e, new RectangleSection(0.12, 0.6).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
            m.AddSupport(Support.Pinned(a));
            m.AddSupport(Support.Pinned(e));
            var pp = m.AddLoadCase(new LoadCase("PP", true));
            foreach (var (name, kindOf) in new[] { ("ELU", CombinationKind.UltimateNormal), ("QP", CombinationKind.ServiceQuasiPermanent), ("FREQ", CombinationKind.ServiceFrequent) })
                m.AddCombination(new LoadCombination(name, [(pp, 1.0)]) { Kind = kindOf });
            return new ConcreteMemberDesigner().Check(m, new Uniform(m, 0, 0)).Single().Notes;
        }

        var note = Assert.Single(Thin(MaterialKind.PrecastConcrete), n => n.Id == "PECA_SOLTA_ESTABILIDADE");
        Assert.Contains("L/bf = 67", note.Message);
        Assert.Contains("L·h/bf² = 333", note.Message);
        Assert.DoesNotContain(Thin(MaterialKind.CastInPlaceConcrete), n => n.Id == "PECA_SOLTA_ESTABILIDADE");
    }

    [Fact]
    public void Table_10_of_NBR_9062_and_its_inverse()
    {
        var concrete = new ConcreteDesignParameters(25);
        var fctd = 0.21 * Math.Pow(25, 2.0 / 3) / 1.4 * 1000; // 1,28 MPa
        Assert.Equal(0.3 * fctd, PrecastInterface.Resistance(0.002, concrete), 6);
        Assert.Equal(0.9 * 500e3 / 1.15 * 0.005 + 0.6 * fctd, PrecastInterface.Resistance(0.005, concrete), 6);
        Assert.Equal(0.45 * 500e3 / 1.15 * 0.0035 + 0.45 * fctd, PrecastInterface.Resistance(0.0035, concrete), 6);
        Assert.Equal(0, PrecastInterface.Ratio(0.29 * fctd, concrete));
        foreach (var ratio in new[] { 0.0021, 0.0035, 0.005, 0.008 })
            Assert.Equal(ratio, PrecastInterface.Ratio(PrecastInterface.Resistance(ratio, concrete), concrete), 8);
        Assert.Equal(25e3 / 1.4 / 4, PrecastInterface.Limit(concrete), 6);
    }

    [Fact]
    public void Wrong_height_and_cantilever_are_not_approved()
    {
        Assert.Contains(Check(Beam(0, 0, false, (ConcreteCriteriaKeys.PrecastHeight, "0.6"))).Notes, n => n is { Id: "VIGA_COM_CAPA", Kind: CriteriaIssueKind.Error });
        Assert.Contains(Check(Beam(-0.5, 0, true, Height)).Notes, n => n is { Id: "VIGA_COM_CAPA", Kind: CriteriaIssueKind.Error });
        Assert.DoesNotContain(Check(Beam(-0.5, 0, true, Height, (ConcreteCriteriaKeys.PrecastShored, "true"))).Notes, n => n.Id == "VIGA_COM_CAPA");
        // Peça baixa demais para a montagem.
        Assert.Contains(Check(Beam(0, 0, false, (ConcreteCriteriaKeys.PrecastHeight, "0.16"))).Notes, n => n is { Id: "VIGA_COM_CAPA", Kind: CriteriaIssueKind.Error });
        Assert.DoesNotContain(Check(Beam(0, 0, false)).Checks, c => c.Id is "MONTAGEM" or "INTERFACE_CAPA");
    }
}
