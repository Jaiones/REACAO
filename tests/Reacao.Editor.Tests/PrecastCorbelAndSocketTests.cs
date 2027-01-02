using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Pórtico pré-moldado de um vão: a viga apoiada em consolo leva a reação a pℓ/2 e o momento de excentricidade ao pilar, o consolo é verificado
/// com essa reação (NBR 9062:2017, 7.3) e o pilar ancora no cálice (7.7.2.4).
/// </summary>
public sealed class PrecastCorbelAndSocketTests
{
    private const double Span = 8, Load = 20;

    private static ModelDocument Portal(bool socket = false)
    {
        var m = new StructuralModel();
        var c40 = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial(precast: true);
        var (beam, column) = (new RectangleSection(0.30, 0.60).ToCoreSection(), new RectangleSection(0.40, 0.40).ToCoreSection());
        m.SetDesignCriterion(new DesignCriterion("Viga", MaterialKind.PrecastConcrete, new MemberDesign { Role = MemberRole.Beam })
        {
            Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.CorbelHeight] = "0.40", [ConcreteCriteriaKeys.CorbelDistance] = "0.12" },
        });
        var (f1, f2, n1, n2) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, Span, 0, 0), m.AddNode(3, 0, 0, 4), m.AddNode(4, Span, 0, 4));
        m.AddSupport(new Support(f1, [true, true, true, true, true, true]));
        m.AddSupport(new Support(f2, [true, true, true, true, true, true]));
        m.AddMember(new Member(1, f1, n1, column, c40) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(2, f2, n2, column, c40) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(3, n1, n2, beam, c40) { Criterion = new CriterionLink("Viga") });
        var g = new LoadCase("G");
        g.Add(new MemberUniformLoad(m.GetMember(3), LoadDirection.GlobalZ, -Load));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("QP", [(g, 1.0)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        if (socket)
            m.Foundations = [new(1, FoundationKind.Footing, [new(1, 0.4, 0.4)], 2, 2, 0.4, 0.05, 30_000) { SoilPressure = 300, Socket = new(0.8, 0.2, 0.05, SocketInterface.Rough) }];
        return ModelBridge.FromModel(m);
    }

    private static (StructuralModel Model, ResultSet Set) Solve(ModelDocument d)
    {
        var set = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults);
        return (set.Model!, set);
    }

    [Fact]
    public void Beam_seated_on_corbels_loads_them_and_bends_the_columns()
    {
        var d = ReleaseEdits.OnCorbels([3]).Apply(Portal());
        var beam = d.Members[3];
        // Da linha de centro ao apoio: 20 cm de meio pilar mais 12 cm do critério.
        Assert.Equal((0.32, -0.32), (beam.OffsetAtStart.X, beam.OffsetAtEnd.X));
        Assert.Equal((0, 0), (beam.ConnectionAtStart.My, beam.ConnectionAtEnd.My));
        var (model, set) = Solve(d);
        var forces = new ResultDesignForces(set);
        var check = new ConcreteMemberDesigner().Check(model, forces, cancellationToken: TestContext.Current.CancellationToken).Single(r => r.MemberId == 3);
        var corbel = check.Checks.Single(c => c.Id == "CONSOLO");
        var fd = 1.4 * Load * (Span - 0.64) / 2;
        Assert.Equal(fd, corbel.Trail.Symbols.Single(s => s.Name == "Fd").Value, 0.5);
        // O pórtico empurra a viga no eixo: entra como Hd quando passa do mínimo do apoio.
        var n = Math.Abs(forces.ForcesAt(3, "ELU", 0)!.N);
        var cover = ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var direct = Corbel.Design(fd, n, 0.12, 0.30, 0.40, corbel.Trail.Symbols.Single(s => s.Name == "d").Value, 0.10, new ConcreteDesignParameters(40), support: (CorbelSupport)2);
        Assert.Equal(direct.TieSteel * 1e4, corbel.Trail.Symbols.Single(s => s.Name == "As,tir").Value, 0.05);
        // O pilar recebe Fd a 32 cm do eixo.
        Assert.Equal(fd * 0.32, Math.Abs(forces.ForcesAt(1, "ELU", 4)! is var top ? Math.Max(Math.Abs(top.My), Math.Abs(top.Mz)) : 0), 0.5);
        Assert.Contains(check.Notes, x => x.Id == "CONSOLO_BARRAS");
    }

    [Fact]
    public void Corbel_without_a_hinge_on_a_column_is_not_checked()
    {
        var (model, set) = Solve(Portal());
        var check = new ConcreteMemberDesigner().Check(model, new ResultDesignForces(set), cancellationToken: TestContext.Current.CancellationToken).Single(r => r.MemberId == 3);
        Assert.DoesNotContain(check.Checks, c => c.Id == "CONSOLO");
        Assert.Contains(check.Notes, n => n.Id == "CONSOLO_NAO_VERIFICADO" && n.Kind == CriteriaIssueKind.Error);
    }

    [Fact]
    public void Column_in_a_socket_has_no_starter_bars_and_anchors_in_half_the_embedment()
    {
        var (model, set) = Solve(Portal(socket: true));
        var forces = new ResultDesignForces(set);
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        Assert.DoesNotContain(detail.Checks, c => c.Id == "ANCORAGEM_FUNDACAO");
        Assert.Equal(0.40, detail.Checks.Single(c => c.Id == "ANCORAGEM_CALICE").Provided, 9);
        Assert.DoesNotContain(ConcreteMemberDesigner.FoundationRebars(model, 1, forces)!.Bars, b => b.Mark is "F1.E" or "F1.P" or "F1.T");
        Assert.Equal(0, ConcreteMemberDesigner.StarterHeight(model, model.Foundations[0], forces));
        // Sapata 2 × 2 × 0,4 mais colarinho e enchimento, (0,9² − 0,4²)·0,8.
        Assert.Equal(1.6 + 0.52, ConcreteMemberDesigner.FoundationVolume(model, model.Foundations[0]), 9);
        Assert.Contains(FoundationChecks.Run(model, set).Single().Result.Checks, c => c.Id == "CALICE_BARRAS");
    }

    [Fact]
    public void Corbel_and_collar_bars_enter_the_schedules()
    {
        var (model, set) = Solve(ReleaseEdits.OnCorbels([3]).Apply(Portal(socket: true)));
        var forces = new ResultDesignForces(set);
        IReadOnlyList<BarMark> Column(int id) => ConcreteMemberDesigner.ScheduleOf(ConcreteMemberDesigner.ColumnRebars(model, id, forces)!);
        // Mandril de 5φ no gancho de 90°, perna de 8φ.
        static double Leg(double phi) => 2.5 * phi + phi / 2 + 8 * phi;

        // Consolo: a + ℓp/2 + a2, com a2 = 3 cm + 3,5φ, mais o pilar de 40 cm e menos os dois cobrimentos.
        var c1 = Assert.Single(Column(1), b => b.Mark == "C1");
        Assert.Equal((0.016, 1), (c1.Diameter, c1.Quantity));
        var run = 0.12 + 0.05 + 0.03 + 3.5 * 0.016 + 0.40 - 2 * 0.03;
        Assert.Equal(2 * (run + Leg(0.016)) + 0.30 - 2 * (0.03 + 0.0063) - 0.016, c1.Length, 0.001);
        var c2 = Column(1).Single(b => b.Mark == "C2");
        Assert.Equal(2 * (run + 0.30 - 0.06 - 2 * 0.0063) + 2 * 0.05, c2.Length, 0.001);
        Assert.Equal(2 * (0.30 + 0.40 - 4 * 0.03 - 2 * 0.0063) + 2 * 0.05, Column(1).Single(b => b.Mark == "C3").Length, 0.001);

        // O pilar 1 desce 80 cm no cálice, menos o cobrimento; o 2, sem cálice, começa no nó.
        Assert.Equal(0.80 - 0.03, Column(1).Where(b => b.Mark == "N1").Min(b => b.Length) - Column(2).Where(b => b.Mark == "N1").Min(b => b.Length), 0.002);
        Assert.True(Column(1).Single(b => b.Mark == "N2").Quantity > Column(2).Single(b => b.Mark == "N2").Quantity);

        // Colarinho de 90 × 90 por fora, cobrimento de 5 cm e vão de 50 × 50.
        var collar = ConcreteMemberDesigner.FoundationRebars(model, 1, forces)!.Listed.ToDictionary(b => b.Mark);
        Assert.Equal(6, collar.Count);
        Assert.Equal((0.008, 5), (collar["F1.C1"].Diameter, collar["F1.C1"].Quantity));
        Assert.Equal(4 * (0.90 - 2 * 0.05 - 0.008) + 2 * 0.05, collar["F1.C1"].Length, 0.001);
        Assert.Equal(4 * (0.50 + 2 * 0.04 + 0.008) + Laps.Tension(0.008, new ConcreteDesignParameters(30), 100, 1, 1), collar["F1.C2"].Length, 0.001);
        Assert.Equal((0.010, 16), (collar["F1.C5"].Diameter, collar["F1.C5"].Quantity));
        Assert.Equal(0.80 + 0.40 - 2 * 0.05 - 0.008 - 0.02 + Leg(0.010), collar["F1.C5"].Length, 0.001);

        var q = ConcreteMemberDesigner.Quantities(model, forces, TestContext.Current.CancellationToken);
        Assert.Contains(q.Foundations.Single().Marks, b => b.Mark == "F1.C6");
        // Volume do pilar 1: 4 m entre nós, 0,8 m no cálice e o consolo.
        var (v1, v2) = (q.Members.Single(m => m.MemberId == 1).Volume, q.Members.Single(m => m.MemberId == 2).Volume);
        Assert.Equal(0.16 * 0.80, v1 - v2, 1e-9);
        Assert.InRange(v2 - 0.16 * 4, 0.30 * 0.20 * 0.256, 0.30 * 0.40 * 0.256);
    }
}
