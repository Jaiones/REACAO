using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Terça formada a frio na chapa de apoio (lista do Revit, grupo 7; ADR 0165).</summary>
public class PurlinDesignTests
{
    private static readonly PurlinSection Ue = new(0.150, 0.002, 0.018);

    /// <summary>
    /// Conta fechada. Dois parafusos A307 de 12 mm, N = 6 e V_alma = 8 kN: corte por parafuso √(6² + 8²)/2 = 5 kN.
    /// Chapa de 6,3 mm, d = 12 mm → e = 25 mm e largura b = 2·(0,010 + 2·0,025) = 0,12 m; V_lat = 1 kN a b_w/2 = 0,075 m:
    /// M = 0,075 kN·m e M_Rd = 0,12·0,0063²/4·250 MPa/1,10 = 0,2706 kN·m (NBR 8800:2024, 5.4.2.2). Corte do parafuso
    /// pela NBR 14762:2010, 10.3.7: 0,4·π·0,012²/4·415 MPa/1,35 = 13,91 kN.
    /// </summary>
    [Fact]
    public void Verifica_parafusos_chapa_e_solda_em_conta_fechada()
    {
        var l = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005);
        Assert.Equal(0.12, l.Width, 9);
        var trail = PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 1);
        var bolt = trail.All().Single(s => s.Title == "Parafuso ao corte (NBR 14762)");
        Assert.Equal(13.91, bolt.Value, 2);
        Assert.Equal(5 / bolt.Value, bolt.Verdict!.Utilization, 6);
        var plate = trail.All().Single(s => s.Title == "Chapa de apoio à flexão fora do plano");
        Assert.Equal(0.2706, plate.Value, 4);
        Assert.Equal(0.075 / 0.2706, plate.Verdict!.Utilization, 3);
        Assert.True(trail.Verdict!.Ok);

        // Lateral grande: a chapa não passa, e a escada sobe a espessura até passar.
        Assert.False(PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 5).Verdict!.Ok);
        var sized = PurlinDesign.Size(Ue, "ASTM A36", 6, 8, 5);
        Assert.True(sized.Cleat > l.Cleat);
        Assert.True(PurlinDesign.Check(Ue, sized, "ASTM A36", 6, 8, 5).Verdict!.Ok);
    }

    /// <summary>
    /// Terça escora do contraventamento, tração de 20 kN, Ue com A = 5,4 cm² e t = 2 mm em MR250 (f_u = 400 MPa). NBR
    /// 14762:2010, 9.6.2, dois parafusos de 12 mm na altura: A_n = 0,9·(5,4 − 2·1,28·0,2) cm² (d_f = 12,8 mm, Tabela 15) = 4,399 cm². Uma
    /// coluna: chapa equivalente, g = 5,4/0,2 − 4 = 23 cm, C_t = 2,5·1,2/23 = 0,1304 e N_Rd = 13,91 kN, não atende. Duas colunas
    /// a 60 mm, só a alma ligada: C_t = 1 − 1,2·18/60 = 0,64 e N_Rd = 68,25 kN. Com V = 8 kN no centro dos quatro parafusos, a
    /// 65 mm do eixo do apoio, o método elástico dá I_p = 4·(20² + 30²) = 5200 mm² e, no do canto,
    /// √[(20/4 + 520·20/5200)² + (8/4 + 520·30/5200)²] = √(7² + 5²) = 8,602 kN.
    /// </summary>
    [Fact]
    public void Terca_tracionada_leva_duas_colunas_de_parafusos()
    {
        var ue = Ue with { Area = 5.4e-4 };
        var one = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005);
        var step = PurlinDesign.Check(ue, one, "ASTM A36", 20, 8, 0, tension: 20).All().Single(x => x.Title == "Terça tracionada na linha dos furos");
        Assert.Equal(13.91, step.Value, 2);
        Assert.False(step.Verdict!.Ok);

        var two = one with { Columns = 2, Gauge = 0.060 };
        Assert.Equal(0.24, two.Width, 9);
        var trail = PurlinDesign.Check(ue, two, "ASTM A36", 20, 8, 0, tension: 20);
        Assert.Equal(68.25, trail.All().Single(x => x.Title == "Terça tracionada na linha dos furos").Value, 2);
        Assert.Equal(8.602, trail.All().Single(x => x.Title == "Força no parafuso mais solicitado (método elástico)").Value, 3);
        Assert.Equal(2, PurlinDesign.Size(ue, "ASTM A36", 20, 8, 0, tension: 20).Columns);
        // Comprimida, a mesma força fica com uma coluna.
        Assert.Equal(1, PurlinDesign.Size(ue, "ASTM A36", 20, 8, 0).Columns);
    }

    /// <summary>
    /// Cantoneira parafusada na mesa ("Single purlin angle" do Revit), conta fechada. Chapa de 6,3 mm, aba deitada de 75 mm,
    /// dois parafusos A307 de 12 mm: g = (0,075 − 0,0063)/2 = 0,03435 m, m = g − 0,8·t = 0,02931 m, n = mín(g; 1,25·m) =
    /// 0,03435 m. V_lat = 1 kN a b_w/2 = 0,075 m e V_alma = 8 kN: F = 0,075/0,03435 + 8 = 10,183 kN. F_t,Rd do parafuso pela
    /// NBR 8800:2024, 6.3.3.1: 0,75·π·0,012²/4·415 MPa/1,35 = 26,08 kN (ΣF_t,Rd = 52,15). T equivalente da cantoneira de
    /// mesa, EN 1993-1-8:2005, 6.2.6.6 e Tabela 6.2: ℓ_eff = 0,5·0,12 = 0,06 m, M_pl = 0,25·0,06·0,0063²·250 MPa/1,10 =
    /// 0,13531 kN·m; modo 1 = 4·M_pl/m = 18,47 kN, modo 2 = (2·M_pl + n·ΣF_t,Rd)/(m + n) = 32,39 kN, modo 3 = 52,15 kN.
    /// </summary>
    [Fact]
    public void Cantoneira_parafusada_na_mesa_em_conta_fechada()
    {
        var l = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0, PurlinSeat.Angle, 0.075);
        var trail = PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 1);
        var f = trail.All().Single(s => s.Id.EndsWith(".aba.tracao", StringComparison.Ordinal));
        Assert.Equal(10.183, f.Value, 3);
        var stub = trail.All().Single(s => s.Title == "Aba da cantoneira à flexão (T equivalente)");
        Assert.Equal(18.47, stub.Value, 2);
        Assert.Equal(32.39, stub.Symbols!.Single(x => x.Name == "F_2").Value, 2);
        Assert.Equal(52.15, stub.Symbols!.Single(x => x.Name == "F_3").Value, 2);
        Assert.Equal(10.183 / 18.47, stub.Verdict!.Utilization, 3);
        Assert.DoesNotContain(trail.All(), s => s.Title.Contains("Solda da chapa", StringComparison.Ordinal));
        Assert.True(trail.Verdict!.Ok);

        // Lateral grande: a escada da cantoneira engrossa a chapa (ou troca o parafuso) até passar.
        Assert.False(PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 5).Verdict!.Ok);
        var sized = PurlinDesign.Size(Ue, "ASTM A36", 6, 8, 5, seat: PurlinSeat.Angle);
        Assert.Equal(PurlinSeat.Angle, sized.Seat);
        Assert.True(PurlinDesign.Check(Ue, sized, "ASTM A36", 6, 8, 5).Verdict!.Ok);
    }

    /// <summary>
    /// Tê soldado na mesa ("Single purlin tee" do Revit), em conta fechada: chapa de 6,3 mm, mesa do tê de 100 mm (Leg 50),
    /// b = 2·(0,010 + 2·0,025) = 0,120 m; V_lat = 1 kN a h = 0,075 m dá M = 0,075 kN·m. Borda: M/B + V/2 = 0,75 + 4 = 4,75 kN;
    /// com N/2 = 3 kN, a resultante por borda é √(3² + 4,75²) = 5,618 kN. Mesa do tê: M_Sd = 0,75 × (0,050 − 0,00315)
    /// = 0,03514 kN·m; M_Rd = 0,120 × 0,0063²/4 × 250 000/1,10 = 0,2706 kN·m (MR250 da chapa).
    /// </summary>
    [Fact]
    public void Te_soldado_na_mesa_em_conta_fechada()
    {
        var l = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005, PurlinSeat.Tee, 0.050);
        var trail = PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 1);
        var weld = trail.All().Single(s => s.Title == "Solda da mesa do tê na mesa da tesoura, por borda");
        Assert.Equal(Math.Sqrt(9 + 4.75 * 4.75), weld.Verdict!.Utilization * weld.Value, 3);
        var flange = trail.All().Single(s => s.Title == "Mesa do tê à flexão, junto à alma");
        Assert.Equal(0.75 * (0.050 - 0.00315), flange.Symbols!.Single(x => x.Name == "M_Sd").Value, 5);
        Assert.Equal(0.120 * 0.0063 * 0.0063 / 4 * PurlinTeeFy / 1.10, flange.Value, 4);
        Assert.DoesNotContain(trail.All(), s => s.Title == "Solda da chapa de apoio na mesa, por cordão");
        Assert.True(trail.Verdict!.Ok);
        Assert.Equal(PurlinSeat.Tee, PurlinDesign.Size(Ue, "ASTM A36", 6, 8, 1, seat: PurlinSeat.Tee).Seat);
    }

    private static double PurlinTeeFy => Reacao.Connections.Model.ConnectionMaterials.Steel(PurlinDesign.Steel).Fy;

    /// <summary>
    /// Duas terças em linha na cantoneira ou na chapa dobrada parafusada na mesa: a leitura devolve o apoio, a verificação
    /// pelo modelo passa, os parafusos da mesa caem na aba deitada e o Revit recebe "Double purlin splice ... connection".
    /// </summary>
    [Theory]
    [InlineData(PurlinSeat.Angle, "Double purlin splice angle connection")]
    [InlineData(PurlinSeat.Folded, "Double purlin splice folded plate connection")]
    [InlineData(PurlinSeat.Tee, "Double purlin splice tee connection")]
    public void Cantoneira_ou_chapa_dobrada_na_mesa_le_verifica_e_vai_ao_revit(PurlinSeat seat, string revit)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, rafter, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), rafter, steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, purlin, steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), purlin, steel) { Design = role });

        var f = PurlinDesign.Governing(new Shear(4, 6, 0.5), model.GetMember(3), 2);
        var l = PurlinDesign.Size(PurlinDesign.Section(model.GetMember(3))!, steel, f.N, f.VWeb, f.VLat, seat: seat);
        var c = PurlinTemplates.Cleat(model, 1, 2, 1, new[] { 3, 4 }, l);
        var reads = PurlinTemplates.Read(model, c);
        Assert.Equal(2, reads.Count);
        var tee = seat == PurlinSeat.Tee;
        Assert.All(reads, r => Assert.Equal(tee ? l : l with { WeldLeg = 0 }, r.Layout));
        // O tê vai soldado pela mesa (a captura do Revit não mostra parafusos na mesa da tesoura).
        Assert.Equal(tee ? 1 : 0, c.Operations.OfType<WeldOperation>().Count());
        Assert.Equal(revit, RevitConnections.Map(model, c).RevitType);
        Assert.Equal(3, RevitConnections.BarsOf(revit));
        var wide = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005) { Columns = 2, Gauge = 0.080 };
        var wideCleat = PurlinTemplates.Cleat(model, 1, 2, 1, new[] { 3, 4 }, wide);
        Assert.All(PurlinTemplates.Read(model, wideCleat), r => Assert.Equal(wide, r.Layout));
        Assert.Equal(0.080, new ConnectionNetSections(model.WithConnections([wideCleat])).At(3, atStart: false)!.ConnectionLength!.Value, 9);

        // Furos da terça para a tração (NBR 14762, 9.6.2): os parafusos da alma numa seção só, g = passo das linhas.
        var net = new ConnectionNetSections(model.WithConnections([c])).At(3, atStart: false)!;
        Assert.Equal(l.Bolts, net.Chains.Single().HoleThicknesses.Count);
        Assert.Null(net.ConnectionLength);
        Assert.Equal(l.Diameter, net.BoltDiameter);
        Assert.Equal(l.Bolts > 1 ? l.Pitch : null, net.Gauge);

        // A aba deitada encosta na mesa (VS 450: d/2 = 0,225 m acima do eixo) e os parafusos da mesa caem nela.
        var plates = ConnectionGeometry.Plates(model, c).ToList();
        var lying = plates.Single(x => x.Part == 2).Faces.SelectMany(f => f).ToList();
        Assert.Equal(4 + 0.225, lying.Min(x => x.Z), 3);
        Assert.Equal(4 + 0.225 + l.Cleat, lying.Max(x => x.Z), 3);
        var standing = plates.Single(x => x.Part == 1).Faces.SelectMany(f => f).ToList();
        Assert.Equal(lying.Max(x => x.Z), standing.Min(x => x.Z), 3);
        var seatBolts = c.Operations.OfType<BoltOperation>().SingleOrDefault(b => b.Parts.Contains(-1));
        Assert.Equal(tee, seatBolts is null);
        foreach (var bolt in ConnectionGeometry.Bolts(model, c).Where(b => b.Part == seatBolts?.Id))
        {
            var v = bolt.Faces.SelectMany(f => f).ToList();
            var center = new Vector3(v.Average(x => x.X), v.Average(x => x.Y), v.Average(x => x.Z));
            Assert.InRange(center.X, lying.Min(x => x.X) - 0.005, lying.Max(x => x.X) + 0.005);
            Assert.InRange(center.Y, lying.Min(x => x.Y) - 0.005, lying.Max(x => x.Y) + 0.005);
        }

        model.Connections = new[] { c };
        var trail = Assert.Single(ConnectionChecks.Run(model, new Shear(4, 6, 0.5))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Contains(trail.All(), s => s.Title == (tee ? "Mesa do tê à flexão, junto à alma" : "Parafuso da mesa à tração"));
        if (tee)
        {
            // A mesa do tê fica centrada na alma: metade de cada lado, Leg = 2·0,05 = 0,10 m de largura.
            Assert.Equal(2 * l.Leg, lying.Max(x => x.X) - lying.Min(x => x.X), 3);
        }
    }

    /// <summary>Duas terças em linha num nó da tesoura dividem a chapa; a verificação pelo modelo passa e gerar de novo não repete.</summary>
    [Fact]
    public void Gera_chapa_de_apoio_para_duas_terças_em_linha()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, rafter, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), rafter, steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, purlin, steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), purlin, steel) { Design = role });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(4, 6, 0.5));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal((1, 3), (c.SupportingMember, c.SupportedMember));
        Assert.Equal(nameof(PurlinTemplates.Cleat), c.Template);
        Assert.Equal(new[] { 4 }, c.OtherMembers);
        Assert.Equal(2, PurlinTemplates.Read(model, c).Count);
        Assert.Single(ConnectionGeometry.Plates(model, c));
        Assert.Equal(2, c.Operations.OfType<BoltOperation>().Count());
        // Os parafusos passam pela chapa: o centro de cada um cai no retângulo dela (folga de 1 cm na espessura).
        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        foreach (var bolt in ConnectionGeometry.Bolts(model, c))
        {
            var v = bolt.Faces.SelectMany(f => f).ToList();
            var center = new Vector3(v.Average(x => x.X), v.Average(x => x.Y), v.Average(x => x.Z));
            Assert.InRange(center.X, plate.Min(x => x.X) - 0.01, plate.Max(x => x.X) + 0.01);
            Assert.InRange(center.Y, plate.Min(x => x.Y) - 0.01, plate.Max(x => x.Y) + 0.01);
            Assert.InRange(center.Z, plate.Min(x => x.Z) - 0.01, plate.Max(x => x.Z) + 0.01);
        }

        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Shear(4, 6, 0.5))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Equal(new[] { "Terça 3", "Terça 4" }, trail.Steps.Select(s => s.Title));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    /// <summary>
    /// Parede do banzo de tubo sob a chapa de apoio (chapa transversal, EN 1993-1-8:2005, tabela 7.5). Ø 114,3 × 3,35, f_y = 250 MPa,
    /// sem compressão (k_p = 1), chapa mais larga que o tubo (β = 1): N_Rd = 250·3,35²·24/1,1 = 61,21 kN. Duas terças com V_alma = 6
    /// e V_lat = 0,5 kN cada, N igual dos dois lados (M_op = 0): N = 12 kN e M_ip = 2·0,5·h sobre t₁·N_Rd.
    /// </summary>
    [Fact]
    public void Parede_do_banzo_de_tubo_sob_a_chapa_da_terca_em_conta_fechada()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var all = ProfileCatalogs.All.SelectMany(c => c.Profiles).ToList();
        var tube = all.First(x => x.Shape == ProfileShape.CircularTube && Math.Abs(x.Dimensions["d"] - 114.3) < 0.01 && Math.Abs(x.Dimensions["t"] - 3.35) < 0.01).ToCoreSection();
        var ue = all.First(x => x.Shape == ProfileShape.ColdFormedLippedChannel && x.Dimensions.GetValueOrDefault("bw") >= 150 && x.Dimensions["t"] <= 3).ToCoreSection();
        StructuralModel Model()
        {
            var model = new StructuralModel();
            var mid = model.AddNode(2, 3, 0, 4);
            model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, tube, steel));
            model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), tube, steel));
            var role = new MemberDesign { Role = MemberRole.Purlin };
            model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, ue, steel) { Design = role });
            model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), ue, steel) { Design = role });
            return model;
        }

        var model = Model();
        var forces = new PurlinsOnly(4, 0.5, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal(nameof(PurlinTemplates.Cleat), c.Template);
        var read = PurlinTemplates.Read(model, c)[0];
        Assert.True(read.Layout.Width > 0.1143);
        var trail = Assert.Single(ConnectionChecks.Run(model.WithConnections([c]), forces)).Trail!;
        var wall = Assert.Single(trail.All(), s => s.Id == "ligacao.terca.parede-banzo");
        var nRd = 250e3 * 0.00335 * 0.00335 * 24 / 1.1;
        Assert.Equal(61.21, nRd, 2);
        Assert.Equal(12 / nRd + 2 * 0.5 * PurlinLayout.BoltHeight(read.Section) / (read.Layout.Cleat * nRd), wall.Value, 6);
        Assert.True(trail.Verdict!.Ok);

        // Lateral maior: a chapa engrossa até a parede passar, porque M_ip,Rd cresce com a espessura dela.
        var tilted = new PurlinsOnly(0, 3, 2);
        var thick = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), tilted).Connections));
        Assert.True(PurlinTemplates.Read(model, thick)[0].Layout.Cleat > read.Layout.Cleat);
        Assert.True(Assert.Single(ConnectionChecks.Run(model.WithConnections([thick]), tilted)).Trail!.Verdict!.Ok);

        // Apoio de 70 kN nas duas somadas: a parede não leva, e a ligação reprova.
        Assert.False(Assert.Single(ConnectionChecks.Run(model.WithConnections([c]), new PurlinsOnly(4, 0.5, 35))).Trail!.All().Single(s => s.Id == wall.Id).Verdict!.Ok);
    }

    /// <summary>
    /// Chapa transversal no tubo 150 × 150 × 4,75 mm, f_y = 250 MPa (Packer, Transverse plate-to-square/rectangular HSS connections, STI, 2015):
    /// larga (β = 1), governam as paredes laterais (EN 1993-1-8, tabela 7.11), abaixo dos 53,6 kN da largura efetiva; de 75 mm
    /// (β = 0,5), 0,95·10·250e3·0,00475²·0,5 = 26,8 kN pela largura efetiva, com a charneira da face a 29,0 kN.
    /// </summary>
    [Fact]
    public void Chapa_transversal_no_tubo_retangular_em_conta_fechada()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Assert.Equal(26.793, PurlinDesign.BoxWall(0.150, 0.150, 0.00475, 0.075, 0.0063, steel), 2);
        // λ = 3,46·(150/4,75 − 2)/(π·√(E/f_y)) = 1,152, curva c; 2·t₁ + 10·t₀ = 60,1 mm.
        var lambda = 3.46 * (150 / 4.75 - 2) / (Math.PI * Math.Sqrt(200e6 / 250e3));
        var phi = 0.5 * (1 + 0.49 * (lambda - 0.2) + lambda * lambda);
        var chi = 1 / (phi + Math.Sqrt(phi * phi - lambda * lambda));
        Assert.Equal(chi * 250e3 * 0.00475 * 0.0601 / 1.1, PurlinDesign.BoxWall(0.150, 0.150, 0.00475, 0.150, 0.0063, steel), 2);
    }

    /// <summary>Banzo de tubo quadrado sob a chapa da terça: antes, a parede não era verificada nele.</summary>
    [Fact]
    public void Parede_do_banzo_retangular_entra_na_verificacao_da_terca()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var all = ProfileCatalogs.All.SelectMany(c => c.Profiles).ToList();
        var tube = ProfileCatalogs.FindAll("Tubo 100 x 100 x 4,75").First().ToCoreSection();
        var ue = all.First(x => x.Shape == ProfileShape.ColdFormedLippedChannel && x.Dimensions.GetValueOrDefault("bw") >= 150 && x.Dimensions["t"] <= 3).ToCoreSection();
        var model = new StructuralModel();
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, tube, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), tube, steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, ue, steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), ue, steel) { Design = role });
        var forces = new PurlinsOnly(4, 0.3, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        var trail = Assert.Single(ConnectionChecks.Run(model.WithConnections([c]), forces)).Trail!;
        var wall = Assert.Single(trail.All(), s => s.Id == "ligacao.terca.parede-banzo");
        var layout = PurlinTemplates.Read(model, c)[0];
        var nRd = PurlinDesign.BoxWall(0.100, 0.100, 0.00475, 0.100, layout.Layout.Cleat, steel);
        Assert.Equal(12 / nRd + 2 * 0.3 * PurlinLayout.BoltHeight(layout.Section) / (layout.Layout.Cleat / 2 * nRd), wall.Value, 6);
        Assert.True(trail.Verdict!.Ok);
        Assert.False(Assert.Single(ConnectionChecks.Run(model.WithConnections([c]), new PurlinsOnly(4, 0.3, 35))).Trail!.All().Single(s => s.Id == wall.Id).Verdict!.Ok);
    }

    private sealed class PurlinsOnly(double n, double vy, double vz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId < 3
            ? new[] { new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, n, vy, vz, 0, 0, 0), new SectionForces(1, n, -vy, -vz, 0, 0, 0) };
    }

    /// <summary>
    /// Emenda por chapa na alma, conta fechada do grupo elástico: 2 × 2 parafusos de 12 mm, passo 40 mm, e = 25 mm.
    /// I_p = 4·0,02² + 2·(0,02² + 0,02²) = 0,0032 m²; braço 0,010 + 0,025 + 0,020 = 0,055 m; N = 4, V = 3, M = 1:
    /// M_t = 1 + 3·0,055 = 1,165 kN·m e F = √[(1 + 1,165·0,02/0,0032)² + (0,75 + 1,165·0,02/0,0032)²] = 11,536 kN.
    /// </summary>
    /// <summary>
    /// Terça de beiral sobre o nó do pilar (pilar e tesoura W 410 terminando no nó, tesoura a 10 %): a chapa de topo do
    /// pilar sobe acima da mesa da tesoura, e a chapa de apoio da terça sobe junto, até a face de cima dela, sem cruzar.
    /// </summary>
    [Fact]
    public void Terca_de_beiral_apoia_acima_da_chapa_de_topo_do_pilar()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Of(string d) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == d).ToCoreSection();
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var eave = model.AddNode(2, 0, 0, 8);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), eave, Of("W 410 x 46,1"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        // Tesoura rotulada no pilar: chapa de extremidade articulada (contínua sairia joelho rígido, ADR 0166).
        model.AddMember(new Member(2, eave, model.AddNode(3, 3, 0, 8.3), Of("W 410 x 46,1"), steel) { Design = new MemberDesign { Role = MemberRole.Beam }, ConnectionAtStart = EndConnection.Pinned });
        model.AddMember(new Member(3, eave, model.AddNode(4, 0, 6, 8), purlin, steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });

        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), new Shear(4, 6, 0.5));
        var cleat = Assert.IsType<GenericConnection>(Assert.Single(made.Connections, c => c is GenericConnection { Template: nameof(PurlinTemplates.Cleat) }));
        model.Connections = made.Connections;
        Assert.Empty(ConnectionInterference.Find(model));
        var plate = cleat.Operations.OfType<PlateOperation>().Single();
        Assert.True(plate.Outline.Min(q => Math.Abs(q.V)) > 0.403 / 2 + 0.005, $"base {plate.Outline.Min(q => Math.Abs(q.V))}"); // acima da mesa (d/2 = 201,5 mm)
        Assert.Single(PurlinTemplates.Read(model, cleat));
    }

    /// <summary>
    /// Terça de U laminado (NBR 15980, U 152 x 12,2: d = 152,4, b_f = 48,77, t_w = 5,08, t_f = 8,71 mm). Alma e abas como
    /// retângulos: e = (152,4·5,08²/2 + 2·43,69·8,71·(5,08 + 43,69/2))/(152,4·5,08 + 2·43,69·8,71) = 14,63 mm. No U 76 x 6,1
    /// (t_w = 4,32 mm) a alma vai pela NBR 8800 apesar de fina, porque o perfil é laminado.
    /// </summary>
    [Fact]
    public void Terca_de_U_laminado_entra_na_chapa_de_apoio()
    {
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var catalog = ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == "U 152 x 12,2"));
        Member Purlin(string d) => new(1, new Node(1, 0, 0, 0), new Node(2, 0, 6, 0), new Section(d, 0.0015, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, d) }, steel);
        var s = PurlinDesign.Section(Purlin("U 152 x 12,2"))!;
        Assert.Equal(0.1524, s.Depth, 9);
        Assert.Equal(0.00508, s.Thickness, 9);
        Assert.Equal(0.014628, s.Eccentricity, 6);
        Assert.True(s.HotRolled);

        var thin = PurlinDesign.Section(Purlin("U 76 x 6,1"))!;
        Assert.False(thin.ThinWall);
        var trail = PurlinDesign.Check(thin, new PurlinLayout(2, 0.012, 0.040, 0.025, 0.0063, 0.005), "ASTM A36", 6, 8, 1);
        Assert.Contains(trail.All(), x => x.Title == "Pressão de contato na alma da terça");
        Assert.DoesNotContain(trail.All(), x => x.Title?.Contains("NBR 14762") == true);
    }

    [Fact]
    public void Emenda_de_terca_pelo_grupo_elastico()
    {
        var l = new PurlinSpliceLayout(2, 0.012, 0.040, 0.025, 0.0063);
        Assert.Equal(0.055, l.Lever, 9);
        var trail = PurlinDesign.CheckSplice(Ue, l, "ASTM A36", 4, 3, 1, 0);
        Assert.Equal(11.536, trail.All().Single(s => s.Title == "Força no parafuso mais solicitado (método elástico)").Value, 3);
        var bolt = trail.All().Single(s => s.Title == "Parafuso ao corte (NBR 14762)");
        Assert.Equal(11.536 / bolt.Value, bolt.Verdict!.Utilization, 3);
    }

    /// <summary>Duas terças em linha num nó solto viram emenda; a verificação pelo modelo passa.</summary>
    [Fact]
    public void Gera_emenda_entre_duas_tercas()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 0, 3, 4);
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, purlin, steel) { Design = role });
        model.AddMember(new Member(2, mid, model.AddNode(3, 0, 6, 4), purlin, steel) { Design = role });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(3, 2, 0.2));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.NotNull(PurlinTemplates.ReadSplice(model, c));
        Assert.Single(ConnectionGeometry.Plates(model, c));
        Assert.Equal(2, ConnectionGeometry.Bolts(model, c).Count);

        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, new Shear(3, 2, 0.2)));
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.StartsWith("Ligação", result.Trail.Title);
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);

        // Gravadas como uma peça só (terça contínua): nada a emendar.
        model.Connections = [];
        model.SetPiece(new MemberPiece("Terça", [1, 2]));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(3, 2, 0.2)).Connections);
    }

    /// <summary>
    /// Transpasse sobre o apoio, conta fechada: M = 6 kN·m, L = 0,9 m, e = 25 mm, 2 parafusos por ponta:
    /// F = 6/(0,9 − 0,05)/2 = 3,529 kN no parafuso da ponta.
    /// </summary>
    [Fact]
    public void Transpasse_leva_o_momento_como_binario()
    {
        var l = new PurlinLayout(2, 0.012, 0.040, 0.025, 0.008, 0.005);
        var trail = PurlinDesign.CheckLap(Ue, l, 0.9, 2, "ASTM A36", 2, 4, 0.3, 6);
        Assert.Equal(3.529, trail.All().Single(s => s.Title == "Força no parafuso da ponta do transpasse").Value, 3);
        Assert.Contains(trail.Steps, s => s.Title == "Chapa de apoio");
        Assert.Throws<ArgumentException>(() => PurlinDesign.CheckLap(Ue, l, 0.15, 2, "ASTM A36", 2, 4, 0.3, 6));
    }

    /// <summary>Terças contínuas no modelo (com momento no apoio) ganham transpasse em vez da chapa simples.</summary>
    [Fact]
    public void Tercas_com_momento_no_apoio_ficam_transpassadas()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, rafter, steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, purlin, steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), purlin, steel) { Design = role });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Moment(3, 2));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(2, c.Operations.OfType<ExtendOperation>().Count());
        Assert.DoesNotContain(c.Operations, o => o is CutOperation);
        var read = PurlinTemplates.ReadLap(model, c);
        Assert.NotNull(read);
        // Os dois grupos da chapa atravessam as duas almas, e há um grupo em cada ponta do transpasse.
        Assert.Equal(4, c.Operations.OfType<BoltOperation>().Count(b => b.Parts.Contains(-3) && b.Parts.Contains(-4)));

        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Moment(3, 2))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Contains(trail.All(), s => s.Title == "Força no parafuso da ponta do transpasse");
    }

    /// <summary>No beiral (pilar e tesoura no mesmo nó) a terça se apoia na tesoura, não no pilar: chapa acima do nó.</summary>
    [Fact]
    public void Terca_de_beiral_apoia_na_tesoura_e_nao_no_pilar()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var column = new Section("CS 300 x 62", 0.008, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var knee = model.AddNode(2, 0, 0, 6);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), knee, column, steel));
        model.AddMember(new Member(2, knee, model.AddNode(3, 10, 0, 7), rafter, steel));
        model.AddMember(new Member(3, knee, model.AddNode(4, 0, 6, 6), purlin, steel) { Design = new MemberDesign { Role = MemberRole.Purlin } });

        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(2, 4, 0.5)).Connections));
        Assert.Equal((2, 3), (c.SupportingMember, c.SupportedMember));
        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        Assert.True(plate.Min(x => x.Z) > 6, $"chapa abaixo do nó: {plate.Min(x => x.Z)}");
    }

    /// <summary>Longarina de fechamento (terça com a alma deitada) num nó do pilar: chapa soldada na face de fora do pilar, verificação passa.</summary>
    [Fact]
    public void Longarina_apoia_na_face_de_fora_do_pilar()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var column = new Section("CS 300 x 62", 0.008, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var girt = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 0), mid, column, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 0, 0, 6), column, steel));
        model.AddMember(new Member(3, mid, model.AddNode(4, 0, 6, 3), girt, steel) { Design = new MemberDesign { Role = MemberRole.Purlin }, RollAngle = Math.PI / 2 });
        // Pilar do outro lado do galpão: o lado de fora da longarina é x < 0.
        model.AddMember(new Member(4, model.AddNode(5, 10, 0, 0), model.AddNode(6, 10, 0, 6), column, steel));

        var made = BracingTemplates.Generate(model, new ConnectionPreference(), new Shear(1, 3, 0.5));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Contains(c.SupportingMember, new[] { 1, 2 });
        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        Assert.True(plate.Max(x => x.X) <= -0.15 + 1e-6, $"chapa dentro do pilar: x máx = {plate.Max(x => x.X)}");
        model.Connections = made.Connections;
        Assert.True(Assert.Single(ConnectionChecks.Run(model, new Shear(1, 3, 0.5))).Trail!.Verdict!.Ok);
    }

    /// <summary>
    /// Terça soldada, conta fechada (NBR 14762 10.2.3-a): U 150 × 2 mm, filete na ponta da alma com L = 150 − 2·2 = 146 mm;
    /// L/t = 73 ≥ 25, então F_Rd = 0,75·t·L·f_u/2,00 = 0,75·0,002·0,146·400e3/2 = 43,8 kN (t ≤ 2,5 mm: sem a garganta).
    /// Resultante √(6² + 8² + 1²) = 10,05 kN.
    /// </summary>
    [Fact]
    public void Terca_soldada_na_chapa_conta_fechada()
    {
        var l = new PurlinLayout(0, 0, 0, 0.010, 0.008, 0.005);
        Assert.True(l.Welded);
        var weld = PurlinDesign.Check(Ue, l, "ASTM A36", 6, 8, 1).All().Single(x => x.Title == "Solda da terça na chapa de apoio");
        Assert.Equal(43.8, weld.Value, 6);
        Assert.Equal(Math.Sqrt(101) / 43.8, weld.Verdict!.Utilization, 6);
    }

    /// <summary>Duas terças com preferência por solda: chapa de apoio com as terças soldadas, sem parafusos; lida de volta e verificada.</summary>
    [Fact]
    public void Gera_duas_tercas_soldadas_na_chapa()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var rafter = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.ColdFormedLippedChannel && x.p.Dimensions.GetValueOrDefault("bw") >= 150 && x.p.Dimensions["t"] <= 3);
        var purlin = new Section(p.Designation, 0.0006, 1e-6, 1e-7, 1e-9) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, rafter, steel));
        var role = new MemberDesign { Role = MemberRole.Purlin };
        model.AddMember(new Member(3, model.AddNode(4, 3, -5, 4), mid, purlin, steel) { Design = role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 5, 4), purlin, steel) { Design = role });

        var made = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), new Shear(4, 6, 0.5));
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Empty(c.Operations.OfType<BoltOperation>());
        Assert.Equal(3, c.Operations.OfType<WeldOperation>().Count());
        var reads = PurlinTemplates.Read(model, c);
        Assert.Equal(2, reads.Count);
        Assert.All(reads, r => Assert.True(r.Layout.Welded));
        var f = model.Members.Where(m => m.Id is 3 or 4).Select(m => PurlinDesign.Governing(new Shear(4, 6, 0.5), m, 2)).ToList();
        Assert.Equal(PurlinDesign.Size(reads[0].Section, steel.Name, f.Max(x => x.N), f.Max(x => x.VWeb), f.Max(x => x.VLat), welded: true), reads[0].Layout);
        model.Connections = made.Connections;
        var trail = Assert.Single(ConnectionChecks.Run(model, new Shear(4, 6, 0.5))).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Contains(trail.All(), x => x.Title == "Solda da terça na chapa de apoio");
    }

    private sealed class Moment(double v, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, 0, v, 0.2, 0, m, m), new SectionForces(1, 0, -v, -0.2, 0, m, m) };
    }

    private sealed class Shear(double n, double vy, double vz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, vy, vz, 0, 0, 0), new SectionForces(1, n, -vy, -vz, 0, 0, 0) };
    }
}
