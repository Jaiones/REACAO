using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public class RailingDesignTests
{
    /// <summary>
    /// Conta fechada: montante CHS 48,3 × 3,6 numa placa de 200 × 12,5 mm (A36), quatro parafusos de 16 mm a 30 mm das
    /// bordas (braço 140 mm), N = 0,5 kN de tração, V = 1 kN, M = 1,5 kN·m. Parafuso: 1,5/0,14/2 + 0,5/4 = 5,482 kN.
    /// Placa: a = 100 − 30 − 24,15 = 45,85 mm, M_Sd = 2·5,482·0,04585 = 0,5027 kN·m, M_Rd = 0,2·0,0125²/4·250e3/1,10 =
    /// 1,7756 kN·m. Solda: P = π·0,0483 = 0,15174 m, S = π·0,0483²/4 = 1,8322e−3 m², f = √[(0,5/P + 1,5/S)² + (1/P)²] = 821,99 kN/m.
    /// </summary>
    [Fact]
    public void Placa_do_montante_conta_fechada()
    {
        var s = new BraceSection(BraceShape.CircularTube, 5.06e-4, 0.0483, 0.0036, 0.0483 / Math.PI, 0.0483);
        var l = new RailPostLayout(0.20, 0.0125, 0.016, 0.030, 0.005);
        Assert.Equal(0.04585, RailingDesign.Arm(s, l), 9);
        var trail = RailingDesign.Check(s, l, 0.0095, SteelGrades.MR250.ToCoreMaterial().Name, 0.5, 1, 1.5);
        var bolt = trail.All().Single(x => x.Title == "Parafuso à tração (binário e tração)");
        Assert.Equal(5.4821 / bolt.Value, bolt.Verdict!.Utilization, 3);
        var plate = trail.All().Single(x => x.Title == "Placa à flexão na face do montante");
        Assert.Equal(1.7756, plate.Value, 4);
        Assert.Equal(0.5027 / 1.7756, plate.Verdict!.Utilization, 3);
        var weld = trail.All().Single(x => x.Title == "Solda do montante na placa, por metro");
        Assert.Equal(821.99 / weld.Value, weld.Verdict!.Utilization, 3);
    }

    /// <summary>Montante tubular em pé sobre a viga: gerado, lido de volta e verificado pelo modelo; a viga contínua no nó não atrapalha.</summary>
    [Fact]
    public void Gera_montante_de_guarda_corpo_na_viga()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var beam = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p)))
            .First(x => x.p.Shape == ProfileShape.CircularTube && x.p.Dimensions["d"] >= 40 && x.p.Dimensions["d"] <= 70 && x.p.Dimensions["t"] >= 3);
        var tube = new Section(p.Designation, 5e-4, 1e-7, 1e-7, 2e-7) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, beam, steel));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), beam, steel));
        model.AddMember(new Member(3, mid, model.AddNode(4, 3, 0, 5.1), tube, steel));

        var forces = new Base(0.3, 1.0, 0.6);
        var made = BracingTemplates.Generate(model, new ConnectionPreference(), forces);
        var c = Assert.IsType<GenericConnection>(Assert.Single(made.Connections));
        Assert.Equal(nameof(BracingTemplates.RailPost), c.Template);
        Assert.Equal((1, 3), (c.SupportingMember, c.SupportedMember));
        var read = BracingTemplates.ReadRailPost(model, c)!.Value;
        Assert.Equal(RailingDesign.Size(read.Section, 0.0095, steel.Name, RailingDesign.Governing(forces, model.Members.Last(), 2)), read.Layout);
        // A placa fica sobre a mesa de cima: z de 4 + d/2 até 4 + d/2 + t.
        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        Assert.Equal(4.225, plate.Min(x => x.Z), 6);
        Assert.Equal(4.225 + read.Layout.Plate, plate.Max(x => x.Z), 6);
        Assert.Single(ConnectionGeometry.Bolts(model, c)); // um sólido por operação de parafusos

        model.Connections = made.Connections;
        var result = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    /// <summary>
    /// Escada: banzo W 150 x 13 subindo 1 m a cada 1,6 m (α = 32,0°) e montante CHS 48,3 x 3,0 no meio dele. A placa
    /// de quatro parafusos não cabe na mesa de 100 mm: o montante é cortado pelo plano da mesa (no eixo, d/(2·cos α) acima
    /// do nó) e soldado direto nela. Solda como linha (NBR 8800:2024, 6.2.5), conta fechada: N = 0,3 kN,
    /// V = 1 kN, M = 0,6 kN·m, P = π·0,0483 = 0,15174 m, S = π·0,0483²/4 = 1,8322e−3 m², f = √[(N/P + M/S)² + (V/P)²]
    /// = 329,51 kN/m. O banzo marcado como viga não vira diagonal: chega à viga do patamar pela chapa de extremidade.
    /// </summary>
    [Fact]
    public void Montante_soldado_no_banzo_da_escada()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();
        var tube = S("Tubo Ø 48,30 x 3,00");
        var beam = new MemberDesign { Role = MemberRole.Beam };
        var (foot, mid, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 1.6, 0, 1), model.AddNode(3, 3.2, 0, 2));
        model.AddSupport(new Support(foot, new[] { true, true, true, false, false, false }));
        model.AddMember(new Member(1, foot, mid, S("W 150 x 13"), steel) { Design = beam });
        model.AddMember(new Member(2, mid, top, S("W 150 x 13"), steel) { Design = beam });
        model.AddMember(new Member(3, mid, model.AddNode(4, 1.6, 0, 2.1), tube, steel) { Design = beam });
        var (left, right) = (model.AddNode(5, 3.2, -1, 2), model.AddNode(6, 3.2, 1, 2));
        model.AddMember(new Member(4, left, top, S("W 250 x 25,3"), steel) { Design = beam });
        model.AddMember(new Member(5, top, right, S("W 250 x 25,3"), steel) { Design = beam });

        var forces = new Base(0.3, 1.0, 0.6);
        var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(false, false), forces, false);
        var c = made.Connections.OfType<GenericConnection>().Single(x => x.Template == nameof(BracingTemplates.RailPost));
        Assert.Equal((1, 3), (c.SupportingMember, c.SupportedMember));
        Assert.True(BracingTemplates.ReadRailPost(model, c)!.Value.Layout.Welded);
        var d = ProfileCatalogs.FindAll("W 150 x 13").First().Dimensions["d"] / 1000;
        Assert.Equal(d / 2 / Math.Cos(Math.Atan(1 / 1.6)), ConnectionOperations.Start(model, c, 3), 9);
        Assert.Empty(ConnectionGeometry.Plates(model, c));
        Assert.Contains(made.Connections, x => x is GenericConnection { Template: nameof(ClassicTemplates.StairEndPlate) } && x.SupportedMember == 2);
        Assert.DoesNotContain(made.Connections, x => x is GenericConnection { Template: "Gusset" or "Crossing" });

        model.Connections = [c];
        var result = Assert.Single(ConnectionChecks.Run(model, forces));
        var leg = BracingTemplates.ReadRailPost(model, c)!.Value.Layout.WeldLeg;
        Assert.Equal(329.51 / Nbr8800Connections.FilletWeld(leg, 1, 485e3).Resistance, result.Trail!.Verdict!.Utilization, 4);
    }

    /// <summary>
    /// Banzo U 152,4 x 12,2 de escada (32,0°), mesa mais estreita que o montante CHS 48,3: placa lateral encostada na face
    /// de trás da alma, quatro parafusos na alma dentro da altura livre d − 2·t_f, montante soldado na placa. Na alma, o
    /// momento também gira o grupo: cortante por parafuso v = V/4 + M/(2·√2·a), a = distância entre linhas; com N = 0,3 kN,
    /// V = 1 kN e M = 0,6 kN·m, a razão entre a cortante na alma e na mesa é (V/4 + M/(2·√2·a))/(V/4).
    /// </summary>
    [Fact]
    public void Montante_de_lado_na_alma_do_banzo_U()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section S(string d) => ProfileCatalogs.FindAll(d).First().ToCoreSection();
        var beam = new MemberDesign { Role = MemberRole.Beam };
        var (foot, mid, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 1.6, 0, 1), model.AddNode(3, 3.2, 0, 2));
        model.AddMember(new Member(1, foot, mid, S("U 152,4 x 12,2"), steel) { Design = beam });
        model.AddMember(new Member(2, mid, top, S("U 152,4 x 12,2"), steel) { Design = beam });
        model.AddMember(new Member(3, mid, model.AddNode(4, 1.6, 0, 2.1), S("Tubo Ø 48,30 x 3,00"), steel) { Design = beam });

        var forces = new Base(0.3, 1.0, 0.6);
        var c = BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections.OfType<GenericConnection>().Single(x => x.Node == 2);
        Assert.Equal(nameof(BracingTemplates.RailPostSide), c.Template);
        var read = BracingTemplates.ReadRailPost(model, c)!.Value;
        var u = BracingTemplates.Channel(read.Beam)!.Value;
        Assert.True(read.Layout.Lever + 2 * read.Layout.Diameter <= u.Depth - 2 * u.Flange + 1e-9);

        // A placa fica de lado, num plano vertical paralelo ao banzo, da face de trás da alma para fora.
        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        Assert.Equal(read.Layout.Plate, plate.Max(p => p.Y) - plate.Min(p => p.Y), 6);
        Assert.Equal(Math.Abs(u.Back), Math.Min(Math.Abs(plate.Min(p => p.Y)), Math.Abs(plate.Max(p => p.Y))), 6);

        model.Connections = [c];
        var result = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        Assert.Contains(result.Trail.All(), x => x.Title == "Pressão de contato na alma");
        double Shear(bool web) => RailingDesign.Check(read.Section, read.Layout, u.Web, steel.Name, 0.3, 1.0, 0.6, web: web).All().Single(x => x.Title == "Parafuso ao corte").Verdict!.Utilization;
        Assert.Equal((1.0 / 4 + 0.6 / (2 * Math.Sqrt(2) * read.Layout.Lever)) / (1.0 / 4), Shear(true) / Shear(false), 9);
    }

    private sealed class Base(double n, double v, double m) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, v, 0, 0, m, 0), new SectionForces(1, n, v, 0, 0, 0, 0) };
    }
}
