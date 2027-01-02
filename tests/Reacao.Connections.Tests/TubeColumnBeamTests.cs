using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Viga I em pilar tubular: chapa de cisalhamento soldada na parede do tubo.</summary>
public class TubeColumnBeamTests
{
    private const string Square = "Tubo 150 x 150 x 6,35", Round = "Tubo Ø 219,10 x 8,00", Flat = "Tubo 200 x 100 x 6,35", Thin = "Tubo 150 x 150 x 3,00";

    private sealed class Forces(double v, double n, double m = 0) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU1", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId < 10 ? [new(0, -100, 0, 0, 0, 0, 0), new(3, -100, 0, 0, 0, 0, 0)] : [new(0, n, 0, v, 0, m, 0), new(6, n, 0, -v, 0, 0, 0)];
    }

    /// <summary>Pilar 1 (e 2, acima do nó 2) e uma viga, da barra 11 em diante, em cada direção em planta (graus).</summary>
    private static StructuralModel Model(string column, bool continuous, string beam, EndConnection end, params double[] angles)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        Section P(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();
        var node = model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), node, P(column), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        if (continuous)
            model.AddMember(new Member(2, node, model.AddNode(3, 0, 0, 6), P(column), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        foreach (var (a, i) in angles.Select((a, i) => (a * Math.PI / 180, i)))
            model.AddMember(new Member(11 + i, node, model.AddNode(11 + i, 6 * Math.Cos(a), 6 * Math.Sin(a), 3), P(beam), steel)
                { ConnectionAtStart = end, Design = new MemberDesign { Role = MemberRole.Beam } });
        return model;
    }

    [Theory]
    [InlineData(Square, true)]
    [InlineData(Square, false)]
    [InlineData(Round, true)]
    [InlineData(Round, false)]
    public void Cada_viga_articulada_ganha_a_chapa_na_face_do_tubo(string column, bool continuous)
    {
        var model = Model(column, continuous, "W 310 x 32,7", EndConnection.Pinned, 0, 90, 180);
        var forces = new Forces(60, 0);
        var p = ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken);
        var plates = p.Connections.OfType<ShearPlateConnection>().Where(c => c.Node == 2).ToList();
        Assert.Equal(3, plates.Count);
        model.Connections = [.. p.Connections];
        Assert.All(ConnectionChecks.Run(model, forces).Where(r => r.Connection.Node == 2), r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        Assert.Empty(ConnectionInterference.Find(model));

        // A chapa nasce na face do tubo, e no topo o tubo sobe até cobri-la.
        var half = column == Square ? 0.075 : 0.10955;
        var g = ConnectionTemplates.ToGeneric(model, plates.Single(c => c.SupportedMember == 11));
        Assert.Equal(half, ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).Min(q => q.X), 1e-6);
        var top = ConnectionGeometry.Members(model, g).Single(m => m.Part == -1).Faces.SelectMany(f => f).Max(q => q.Z);
        Assert.True(top >= ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).Max(q => q.Z) - 1e-9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void No_tubo_retangular_a_face_e_a_do_lado_em_que_a_viga_chega(double angle)
    {
        var model = Model(Flat, true, "W 250 x 25,3", EndConnection.Pinned, angle);
        var c = Assert.Single(ConnectionGenerator.Generate(model).Connections, x => x.Node == 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        // O contorno desenhado do tubo dá a meia medida na direção da viga.
        double Along(Vector3 v) => angle == 0 ? v.X : v.Y;
        var tube = ConnectionGeometry.Members(model, g).Single(m => m.Part == -1).Faces.SelectMany(f => f).Max(Along);
        Assert.Contains(tube, new[] { 0.05, 0.10 }, new Near());
        Assert.Equal(tube, ConnectionGeometry.Plates(model, g).Single().Faces.SelectMany(f => f).Min(Along), 1e-6);
    }

    private sealed class Near : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-6;
        public int GetHashCode(double x) => 0;
    }

    [Fact]
    public void Parede_do_tubo_ao_corte_a_puncao_e_a_normal_pela_conta_a_mao()
    {
        // SCI P358 (2014), Check 10: corte local V/2 ≤ 0,6·f_y·h_p·t/γ_a1 e punção t_p ≤ t·f_u/(f_yp·γ_a2). Parede à normal:
        // EN 1993-1-8:2005, tabela 7.12, com k_m = 1 (pilar a 100 kN: 1,3·(1 − n) > 1).
        var model = Model(Square, true, "W 310 x 32,7", EndConnection.Pinned, 0);
        var c = ConnectionDefaults.ShearPlate(model, 1, 2, 1, 11);
        model.Connections = [c];
        var trail = ConnectionChecks.Run(model, new Forces(100, 40)).Single().Trail!;
        var (t, tp, h) = (0.00635, c.Plate.Thickness, c.Plate.Height);
        var wall = trail.All().Single(s => s.Title == "Cisalhamento local da parede do tubo");
        Assert.Equal(50 / (0.6 * 345e3 * h * t / 1.10), wall.Verdict!.Utilization, 1e-3);
        var punching = trail.All().Single(s => s.Title == "Punção da parede do tubo pela chapa");
        Assert.Equal(tp / (t * 450e3 / (250e3 * 1.35)), punching.Verdict!.Utilization, 1e-3);
        var pull = trail.All().Single(s => s.Id == "ligacao.contraventamento.parede-banzo");
        var x = 1 - tp / 0.150;
        var rd = 345e3 * t * t / x * (2 * h / 0.150 + 4 * Math.Sqrt(x)) / 1.10;
        Assert.Equal(40 / rd, pull.Verdict!.Utilization, 1e-3);
    }

    [Fact]
    public void Parede_esbelta_reprova_e_o_resto_sai_com_o_motivo()
    {
        // b/t = 50 > 35 (EN 1993-1-8, tabela 7.12): a chapa não pode ir na parede sem reforço.
        var thin = Model(Thin, true, "W 310 x 32,7", EndConnection.Pinned, 0);
        Assert.Contains(ConnectionChoices.Propose(thin, new Forces(60, 0), cancel: TestContext.Current.CancellationToken).Unresolved, u => u.Node == 2);

        // Mesa de 305 mm num tubo de 150 mm: a viga rígida não tem onde soldar.
        var rigid = Model(Square, true, "W 310 x 97,0", EndConnection.Rigid, 0);
        Assert.Contains(ConnectionChoices.Propose(rigid, new Forces(60, 0), cancel: TestContext.Current.CancellationToken).Unresolved,
            u => u.Node == 2 && u.Reason.Contains("contínua no cálculo") && u.Reason.Contains("pilar tubular"));

        var skew = Model(Square, true, "W 310 x 32,7", EndConnection.Pinned, 30);
        var reasons = new List<string>();
        Assert.DoesNotContain(ConnectionGenerator.Generate(skew, ConnectionKind.ShearPlate, false, null, s => reasons.Add(s.Reason)).Connections, x => x.Node == 2);
        Assert.Contains(reasons, r => r.Contains("fora do esquadro"));
        Assert.Single(ConnectionGenerator.Generate(Model(Round, true, "W 310 x 32,7", EndConnection.Pinned, 30)).Connections, x => x.Node == 2);
    }

    [Theory]
    [InlineData(Square, true)]
    [InlineData(Square, false)]
    [InlineData(Round, true)]
    [InlineData(Round, false)]
    public void Viga_rigida_vai_soldada_na_parede_do_tubo(string column, bool continuous)
    {
        var model = Model(column, continuous, "W 200 x 19,3", EndConnection.Rigid, 0, 90, 180);
        var forces = new Forces(25, 0, -7);
        var p = ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken);
        var welded = p.Connections.OfType<GenericConnection>().Where(c => c.Node == 2).ToList();
        Assert.Equal(3, welded.Count);
        Assert.All(welded, c => Assert.Equal(nameof(ClassicTemplates.WeldedBeam), c.Template));
        model.Connections = [.. p.Connections];
        Assert.All(ConnectionChecks.Run(model, forces).Where(r => r.Connection.Node == 2), r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.Equal(3, ConnectionGenerator.GeneratePreferred(model.WithConnections([]), new ConnectionPreference(), forces).Connections.Count(c => c.Node == 2));

        // No topo, o tubo sobe até cobrir a mesa de cima da viga (203 mm de altura).
        var top = ConnectionGeometry.Members(model, welded[0]).Single(m => m.Part == -1).Faces.SelectMany(f => f).Max(q => q.Z);
        Assert.True(top >= 0.1015, $"{top}");
    }

    [Theory]
    [InlineData(Round, true)]
    [InlineData(Round, false)]
    [InlineData(Square, true)]
    [InlineData(Square, false)]
    public void Parede_sob_a_viga_rigida_pela_conta_a_mao(string column, bool continuous)
    {
        // EN 1993-1-8:2005, tabela 7.4 (I em tubo circular, nó T) e tabelas 7.11, 7.13 e 7.14 (tubo retangular), com W 200 x 19,3
        // (d = 203, b_f = 102, t_f = 6,5 mm), N = 50 kN e M = 8 kN·m. Pilar com 100 kN: k_p da tabela 7.2 e k_n da 7.10. No topo
        // aberto, metade (Packer, Steel Tube Institute, 2017, com o comentário da AISC 360-16).
        var model = Model(column, continuous, "W 200 x 19,3", EndConnection.Rigid, 0);
        var g = ClassicTemplates.WeldedBeam(model, 1, 2, 1, 11);
        model.Connections = [g];
        var trail = ConnectionChecks.Run(model, new Forces(40, 50, -8)).Single().Trail!;
        double t, k, n, m;
        var (h, b, tf, fy) = (0.203, 0.102, 0.0065, 345e3);
        var np = 100 / (column == Round ? Math.PI * (0.2191 - 0.008) * 0.008 : Area(model)) / fy;
        if (column == Round)
        {
            t = 0.008;
            k = 1 - 0.3 * np * (1 + np);
            var flange = k * fy * t * t * (4 + 20 * Math.Pow(b / 0.2191, 2)) / 1.10;
            (n, m) = (flange * (1 + 0.25 * h / 0.2191), h * flange);
        }
        else
        {
            t = 0.00635;
            var (beta, eta) = (b / 0.150, h / 0.150);
            k = Math.Min(1, 1.3 - 0.4 * np / beta);
            // A face governa por mesa; no contorno inteiro, a charneira das tabelas 7.11 e 7.14.
            var plate = 4 * fy * t * t / Math.Sqrt(1 - beta) / 1.10;
            n = k * Math.Min(2 * plate, fy * t * t * (2 * eta + 4 * Math.Sqrt(1 - beta)) / (1 - beta) / 1.10);
            m = k * Math.Min((h - tf) * plate, fy * t * t * h * (1 / (2 * eta) + 2 / Math.Sqrt(1 - beta) + eta / (1 - beta)) / 1.10);
        }

        var half = continuous ? 1 : 0.5;
        var wall = trail.All().Single(s => s.Id == "ligacao.viga-no-tubo.parede");
        Assert.Equal((50 / n + 8 / m) / half, wall.Verdict!.Utilization, 2e-3);
        var shear = trail.All().Single(s => s.Id == "ligacao.viga-no-tubo.corte-local");
        Assert.Equal(20 / (0.6 * fy * (h - 2 * tf) * t / 1.10), shear.Verdict!.Utilization, 1e-3);
        // Painel: só esta viga no nó, então M/(h − t_f) inteiro corta o tubo.
        var panel = trail.All().Single(s => s.Id == "ligacao.viga-no-tubo.painel");
        Assert.Equal(8 / (h - tf), panel.Symbols[0].Value, 1e-3);
    }

    private static double Area(StructuralModel model) => BracingDesign.Section(model.Members.First(m => m.Id == 1))!.Area;

    [Fact]
    public void Vigas_opostas_em_equilibrio_nao_cortam_o_painel_e_o_no_vira_x()
    {
        var model = Model(Round, true, "W 200 x 19,3", EndConnection.Rigid, 0, 180);
        model.Connections = [ClassicTemplates.WeldedBeam(model, 1, 2, 1, 11), ClassicTemplates.WeldedBeam(model, 2, 2, 1, 12)];
        var trail = ConnectionChecks.Run(model, new Forces(40, 0, -8)).First().Trail!;
        Assert.Equal(0, trail.All().Single(s => s.Id == "ligacao.viga-no-tubo.painel").Symbols[0].Value, 1e-6);
        // Tabela 7.4, nó em X: 5/(1 − 0,81·β) no lugar de 4 + 20·β² quando dá menos.
        var beta = 0.102 / 0.2191;
        var tube = BracingDesign.Section(model.Members.First(m => m.Id == 1))!;
        var wall = TubeMomentDesign.Wall(tube, 0.2191, 0.2191, 0.203, 0.102, 0.0065, model.Members.First(m => m.Id == 1).Material, opposite: true);
        Assert.Equal(345e3 * 0.008 * 0.008 * Math.Min(5 / (1 - 0.81 * beta), 4 + 20 * beta * beta) * 0.203 / 1.10, wall.Mip, 1e-2);
    }

    [Theory]
    [InlineData(Square, Square)] // mesma seção do pilar
    [InlineData(Square, Flat)]
    [InlineData(Round, "Tubo Ø 168,30 x 6,35")]
    [InlineData("W 250 x 73,0", Square)]
    public void Viga_de_tubo_articulada_vai_em_cartela_em_pe_no_pilar(string column, string beam)
    {
        // Duas vigas em linha e uma a 90°, com o pilar terminando no nó: nenhuma passa pelo nó como banzo.
        var model = Model(column, false, beam, EndConnection.Pinned, 0, 90, 180);
        var forces = new Forces(30, 0);
        var p = ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken);
        var gussets = p.Connections.OfType<GenericConnection>().Where(c => c.Node == 2).ToList();
        Assert.Equal(3, gussets.Count);
        Assert.All(gussets, g => Assert.Equal((1, "Gusset"), (g.SupportingMember, g.Template)));
        model.Connections = [.. p.Connections];
        var checks = ConnectionChecks.Run(model, forces).Where(r => r.Connection.Node == 2).ToList();
        Assert.All(checks, r => Assert.True(r.Trail!.Verdict!.Ok, r.Problem));
        Assert.Empty(ConnectionInterference.Find(model));
        // 30 kN na viga: a conta leva os 45 kN da NBR 8800:2024, 6.1.5.2, também na cortante.
        Assert.All(checks, r => Assert.Contains(r.Trail!.All(), s => s.Id.StartsWith(MinimumForce.StepId)));
        // A cartela fica em pé: a normal dela é horizontal.
        Assert.All(gussets, g => Assert.Equal(0, BracingTemplates.GussetNormal(model, 2, model.Members.First(m => m.Id == g.SupportedMember), model.Members.First(m => m.Id == 1)).Z, 1e-9));
    }

    [Theory]
    [InlineData(Square, "parede do tubo")]
    [InlineData("W 250 x 73,0", "alma do apoio")]
    public void Parede_do_pilar_sob_a_cartela_da_viga_de_tubo_pela_conta_a_mao(string column, string what)
    {
        // SCI P358 (2014), Check 10, com V = 60 kN na viga de tubo a 90° (na alma do pilar I) e a cartela gerada.
        var model = Model(column, true, Square, EndConnection.Pinned, 90);
        var forces = new Forces(60, 0);
        var g = Assert.Single(ConnectionChoices.Propose(model, forces, cancel: TestContext.Current.CancellationToken).Connections.OfType<GenericConnection>(), c => c.Node == 2);
        model.Connections = [g];
        var trail = ConnectionChecks.Run(model, forces).Single().Trail!;
        var (t, fu) = (column == Square ? 0.00635 : 0.0086, 450e3);
        var h = g.Operations.OfType<WeldOperation>().Single(w => w.Target == 1 && w.TargetIsMember).Weld.Length;
        var tp = g.Operations.OfType<PlateOperation>().First(o => o.Name == "Cartela").Thickness;
        Assert.Equal(30 / (0.6 * 345e3 * h * t / 1.10), trail.All().Single(s => s.Title == $"Cisalhamento local da {what}").Verdict!.Utilization, 1e-3);
        Assert.Equal(tp / (t * fu / (250e3 * 1.35)), trail.All().Single(s => s.Title == $"Punção da {what} pela chapa").Verdict!.Utilization, 1e-3);
    }

    [Fact]
    public void Base_engastada_de_tubo_usa_filete_de_ate_16_mm()
    {
        // Com 12 mm a solda chegava a 1,0x do momento do pé do pilar e a base ficava sem tipo.
        var s = BracingDesign.Section(Model(Round, true, Square, EndConnection.Pinned, 0).Members.First())!;
        var f = new BaseForces("ELU1", 150, 0, 40, [new("ELU1", -150, 85, 0)]);
        var l = TubeBaseDesign.Size(s, f);
        Assert.InRange(l.WeldLeg, 0.0121, 0.0161);
        Assert.True(TubeBaseDesign.Check(s, l, f).Verdict!.Ok);
    }
}
