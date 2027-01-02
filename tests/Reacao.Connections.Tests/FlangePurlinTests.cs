using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Terça e longarina em perfil I parafusadas pela mesa na mesa do apoio (galpão com módulo acima de 7,5 m).</summary>
public class FlangePurlinTests
{
    private static readonly MemberDesign Role = new() { Role = MemberRole.Purlin };

    private static Section W(string name) =>
        new(name, 0.0029, 1.229e-5, 3.87e-6, 4.75e-8) { Profile = new CatalogReference(ProfileCatalogs.All.First(c => c.Profiles.Any(p => p.Designation == name)).Name, name) };

    private static StructuralModel Model(string support, bool girt = false)
    {
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var model = new StructuralModel();
        var (a, b, c) = girt ? (model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 3), model.AddNode(3, 0, 0, 6)) : (model.AddNode(1, 0, 0, 4), model.AddNode(2, 3, 0, 4), model.AddNode(3, 6, 0, 4));
        model.AddMember(new Member(1, a, b, W(support), steel) { Design = new MemberDesign { Role = girt ? MemberRole.Column : MemberRole.Beam } });
        model.AddMember(new Member(2, b, c, W(support), steel) { Design = new MemberDesign { Role = girt ? MemberRole.Column : MemberRole.Beam } });
        var roll = girt ? Math.PI / 2 : 0;
        model.AddMember(new Member(3, model.AddNode(4, b.X, -8, b.Z), b, W("W 150 x 22,5"), steel) { Design = Role, RollAngle = roll });
        model.AddMember(new Member(4, b, model.AddNode(5, b.X, 8, b.Z), W("W 150 x 22,5"), steel) { Design = Role, RollAngle = roll });
        if (girt)
        {
            // Pilar do outro lado do galpão: o lado de fora é x < 0.
            model.AddMember(new Member(5, model.AddNode(6, 10, 0, 0), model.AddNode(7, 10, 0, 6), W(support), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        return model;
    }

    /// <summary>
    /// Conta fechada. W 150 x 22,5 (d = b_f = 152, t_w = 5,8, t_f = 6,6, r = 10 mm) sobre W 310 x 38,7 (b_f = 165), dois A307 de
    /// 12,7 mm a g = 50 mm, a 30 mm do eixo do apoio; N = 6, V = 4, V_lat = 2 kN, f_y = 345 MPa. Tração: z = (50 + 152)/2 = 101 mm,
    /// F_t = 4/2 + 2·76/101 = 3,505 kN. Corte: √(6² + 2²)/2 = 3,162 kN. Mesa da terça (EN 1993-1-8:2005, Tabelas 6.2 e 6.4, fileira
    /// de extremidade): m = (50 − 5,8)/2 − 8 = 14,1 mm, e = 51, e_1 = 20, ℓ_eff = 2·14,1 + 0,625·51 + 20 = 80,08 mm,
    /// M_pl = 80,08·6,6²/4·345/1,1 = 0,2735 kN·m, F_t,Rd = 0,75·126,68·415/1,35 = 29,21 kN, n = 1,25·m = 17,63 mm e
    /// F_Rd = (0,2735 + 0,01763·29,21)/0,03173 = 24,85 kN. Alma: b = 82,5 − 10 + 76 = 148,5 mm,
    /// M_Rd = 148,5·5,8²/4·345/1,1 = 0,3917 kN·m e M_Sd = 2·(76 − 6,6) = 0,1388 kN·m (NBR 8800:2024, 5.4.2.2).
    /// </summary>
    [Fact]
    public void Terca_I_na_mesa_em_conta_fechada()
    {
        var model = Model("W 310 x 38,7");
        var (purlin, support) = (model.GetMember(3), model.GetMember(1));
        var l = FlangePurlinDesign.Size(purlin, support, 6, 4, 2)!;
        Assert.Equal(new FlangePurlinLayout("ASTM A307", 0.0127, 0.050, 0.030), l with { Gauge = Math.Round(l.Gauge, 9), Lever = Math.Round(l.Lever, 9) });
        var trail = FlangePurlinDesign.Check(purlin, support, l, -6, 4, -2);
        double Value(string id) => trail.All().Single(s => s.Id == "ligacao.terca-i." + id).Value;
        Assert.Equal(3.505, Value("tracao"), 3);
        Assert.Equal(24.85, Value("mesa-terca"), 2);
        Assert.Equal(0.3917, Value("alma"), 4);
        Assert.Equal(0.1388 / 0.3917, trail.All().Single(s => s.Id == "ligacao.terca-i.alma").Verdict!.Utilization, 3);
        var shear = trail.All().Single(s => s.Title == "Parafuso ao corte");
        Assert.Equal(3.1623 / shear.Value, shear.Verdict!.Utilization, 4);
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));

        // Lateral grande: tomba a terça, e a escada sobe o parafuso sem esconder a alma que não aguenta.
        Assert.Contains(FlangePurlinDesign.Check(purlin, support, l, 0, 4, 8).All(), s => s.Id == "ligacao.terca-i.alma" && s.Verdict is { Ok: false });
        // Mesa de 100 mm do W 150 x 13,0: o de 12,7 mm é o único que cabe.
        Assert.Equal(0.0127, Assert.Single(FlangePurlinDesign.Ladder(Model("W 150 x 13,0").GetMember(3), Model("W 150 x 13,0").GetMember(1))).Diameter);
    }

    /// <summary>As duas terças em linha vão numa ligação só; os parafusos atravessam a face da mesa do apoio, e o perfil fica com os furos.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gera_le_e_verifica_terca_e_longarina(bool girt)
    {
        var model = Model("W 310 x 38,7", girt);
        var forces = new Shear(4, 1, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal((nameof(PurlinTemplates.FlangePurlin), 3), (c.Template, c.SupportedMember));
        Assert.Equal(new[] { 4 }, c.OtherMembers);
        Assert.Equal(2, PurlinTemplates.ReadFlange(model, c).Count);

        model.Connections = [c];
        // A face de fora do apoio fica a d/2 = 155 mm do nó: acima da viga, ou em x = −0,155 no pilar. Um par de parafusos por terça, a 30 mm do eixo do apoio e a 50 mm um do outro.
        var bolts = ConnectionGeometry.Bolts(model, c).Select(b => b.Faces.SelectMany(f => f).ToList()).ToList();
        Assert.Equal(2, bolts.Count);
        Assert.All(bolts, b =>
        {
            var along = b.Select(v => girt ? -v.X : v.Z - 4).ToList();
            Assert.True(along.Min() < 0.155 && along.Max() > 0.155, $"parafuso de {along.Min():0.000} a {along.Max():0.000}");
            Assert.Equal(0.030, Math.Abs(b.Average(v => v.Y)), 2);
            var across = b.Select(v => girt ? v.Z - 3 : v.X - 3).ToList();
            Assert.InRange(across.Max() - across.Min(), 0.050 + 0.0127, 0.050 + 0.03);
        });
        Assert.Empty(ConnectionInterference.Find(model));

        var trail = Assert.Single(ConnectionChecks.Run(model, forces)).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Equal(new[] { "Terça 3", "Terça 4" }, trail.Steps.Select(s => s.Title));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);

        // Furos na mesa do apoio (5.4.2.6) e área líquida da terça (5.2.4), com só uma mesa ligada.
        Assert.NotEmpty(((IFlangeHoles)new ConnectionNetSections(model)).FlangeHoles(1));
    }

    /// <summary>
    /// Terça W 150 x 22,5 sobre banzo Ø 114,3 × 4,25 (f_y = 250 MPa): assento em tê. Conta fechada com V = 6, V_lat = 1 e N = 4 kN iguais nas
    /// duas terças (N se equilibra). Parede: N_Rd = 250·4,25²·24/1,1 = 98,52 kN (β = 1, sem compressão no banzo) e M_ip,Rd = t·N_Rd, com
    /// M_ip = 2·1·(60 + t + 76) mm (EN 1993-1-8:2005, 7.4.2, Tabela 7.5). Chapa em pé: b = 114,3 mm, V/(b·t·f_y/1,1) + M_ip/(b·t²/4·f_y/1,1).
    /// </summary>
    [Fact]
    public void Terca_I_sobre_banzo_de_tubo_vai_no_assento_em_te()
    {
        var mr250 = SteelGrades.MR250.ToCoreMaterial();
        var tube = ProfileCatalogs.FindAll("Tubo Ø 114,30 x 4,25").First().ToCoreSection();
        var w = ProfileCatalogs.FindAll("W 150 x 22,5").First().ToCoreSection();
        var model = new StructuralModel();
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, tube, mr250));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), tube, mr250));
        model.AddMember(new Member(3, model.AddNode(4, 3, -8, 4), mid, w, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = Role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 8, 4), w, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = Role });
        var forces = new OnPurlins(4, 1, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal((nameof(PurlinTemplates.FlangeSeat), 3), (c.Template, c.SupportedMember));
        var l = PurlinTemplates.ReadSeat(model, c)!.Value.Layout;
        Assert.True(l.Length >= 0.1143);

        model.Connections = [c];
        var trail = Assert.Single(ConnectionChecks.Run(model, forces)).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        var nRd = 250e3 * 0.00425 * 0.00425 * 24 / 1.1;
        var mip = 2 * (0.060 + l.Plate + 0.076);
        Assert.Equal(12 / nRd + mip / (l.Stub * nRd), trail.All().Single(s => s.Id == "ligacao.terca.parede-banzo").Value, 3);
        Assert.Equal(12 / (0.1143 * l.Stub * 250e3 / 1.1) + mip / (0.1143 * l.Stub * l.Stub / 4 * 250e3 / 1.1), trail.All().Single(s => s.Id == "ligacao.terca-i.te.chapa").Value, 3);
        Assert.Equal(2, trail.All().Count(s => s.Id == "ligacao.terca-i.assento"));

        // O tê fica em cima do banzo, e cada par de parafusos atravessa a chapa deitada.
        var plates = ConnectionGeometry.Plates(model, c);
        Assert.Equal(0.1143 / 2 + 0.060 + l.Plate, plates.SelectMany(p => p.Faces).SelectMany(f => f).Max(v => v.Z) - 4, 3);
        Assert.All(ConnectionGeometry.Bolts(model, c), b =>
        {
            var z = b.Faces.SelectMany(f => f).Select(v => v.Z - 4).ToList();
            Assert.True(z.Min() < 0.117 && z.Max() > 0.117 + l.Plate, $"parafuso de {z.Min():0.000} a {z.Max():0.000}");
        });
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
        // Lateral grande: nem o maior assento segura, e a verificação diz.
        Assert.False(Assert.Single(ConnectionChecks.Run(model, new OnPurlins(4, 12, 6))).Trail!.Verdict!.Ok);
    }

    /// <summary>O mesmo assento no banzo de tubo quadrado, com o pé reto na face dele e a parede pela conta do tubo retangular.</summary>
    [Fact]
    public void Terca_I_sobre_banzo_de_tubo_quadrado_vai_no_assento_em_te()
    {
        var mr250 = SteelGrades.MR250.ToCoreMaterial();
        var tube = ProfileCatalogs.FindAll("Tubo 150 x 150 x 6,35").First().ToCoreSection();
        var w = ProfileCatalogs.FindAll("W 150 x 22,5").First().ToCoreSection();
        var model = new StructuralModel();
        var mid = model.AddNode(2, 3, 0, 4);
        model.AddMember(new Member(1, model.AddNode(1, 0, 0, 4), mid, tube, mr250));
        model.AddMember(new Member(2, mid, model.AddNode(3, 6, 0, 4), tube, mr250));
        model.AddMember(new Member(3, model.AddNode(4, 3, -8, 4), mid, w, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = Role });
        model.AddMember(new Member(4, mid, model.AddNode(5, 3, 8, 4), w, SteelGrades.A572Grade50.ToCoreMaterial()) { Design = Role });
        var forces = new OnPurlins(4, 1, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal(nameof(PurlinTemplates.FlangeSeat), c.Template);
        model.Connections = [c];
        var trail = Assert.Single(ConnectionChecks.Run(model, forces)).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        Assert.Single(trail.All(), s => s.Id == "ligacao.terca.parede-banzo");
        // O pé da chapa em pé apoia na face de cima do tubo, e não entra nele.
        Assert.Equal(4.075, ConnectionGeometry.Plates(model, c).SelectMany(p => p.Faces).SelectMany(f => f).Min(v => v.Z), 3);
        Assert.Empty(ConnectionInterference.Find(model));
    }

    /// <summary>
    /// Longarina W 150 x 22,5 no pilar de canto W 310 x 38,7 (d = 310, b_f = 165, t_f = 9,7, t_w = 5,8 mm) pelo lado da alma: chapa entre as mesas.
    /// Conta fechada com N = 4, V = 6 e V_lat = 1 kN: L = 310 − 2·9,7 = 290,6 mm, a = L/2 − e e b = L/2 + e; F_t = 6/2 + 1·152/(g + 152);
    /// M_Sd = F_t·a·b/L sobre (B/2)·t²/4·250/1,1. Ponta da mesa: M_Sd = 4·(165 − 5,8)/2 mm sobre (B + 159,2)·9,7²/4·345/1,1 (NBR 8800:2024, 5.4.2.2).
    /// </summary>
    [Fact]
    public void Longarina_I_no_pilar_de_canto_vai_na_chapa_entre_as_mesas()
    {
        var steel = SteelGrades.A572Grade50.ToCoreMaterial();
        var column = ProfileCatalogs.FindAll("W 310 x 38,7").First().ToCoreSection();
        var girt = ProfileCatalogs.FindAll("W 150 x 22,5").First().ToCoreSection();
        var model = new StructuralModel();
        var node = model.AddNode(2, 0, 0, 3);
        // Alma do pilar no plano XZ (o eixo forte resiste em x); a longarina do oitão corre em x, por fora de y < 0.
        var (foot, top) = (model.AddNode(1, 0, 0, 0), model.AddNode(3, 0, 0, 6));
        var turn = Math.Abs(new Member(1, foot, node, column, steel).LocalAxes()[column.AxisOnLocalY == SectionAxis.Y ? 1 : 2, 0]) > 0.9 ? 0 : Math.PI / 2;
        model.AddMember(new Member(1, foot, node, column, steel) { RollAngle = turn });
        model.AddMember(new Member(2, node, top, column, steel) { RollAngle = turn });
        model.AddMember(new Member(3, node, model.AddNode(4, 5, 0, 3), girt, steel) { Design = Role, RollAngle = Math.PI / 2 });
        // O resto do galpão, para o lado de fora ser y < 0.
        model.AddMember(new Member(4, model.AddNode(5, 0, 10, 0), model.AddNode(6, 0, 10, 6), column, steel));
        var forces = new Shear(4, 1, 6);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal((nameof(PurlinTemplates.FlangeInfill), 3), (c.Template, c.SupportedMember));
        var l = PurlinTemplates.ReadInfill(model, c)!.Value.Layout;

        model.Connections = [c];
        var trail = Assert.Single(ConnectionChecks.Run(model, forces)).Trail!;
        Assert.True(trail.Verdict!.Ok, string.Join("\n", trail.All().Where(s => s.Verdict is { Ok: false }).Select(s => s.Title)));
        var span = 0.310 - 2 * 0.0097;
        var ft = 3 + 0.152 / (l.Bolts.Gauge + 0.152);
        double Use(string id) => trail.All().Single(s => s.Id == "ligacao.terca-i." + id).Verdict!.Utilization;
        Assert.Equal(ft * (span / 2 - l.Bolts.Lever) * (span / 2 + l.Bolts.Lever) / span / (l.Width / 2 * l.Plate * l.Plate / 4 * 250e3 / 1.1), Use("chapa"), 3);
        Assert.Equal(4 * 0.0796 / ((l.Width + 0.1592) * 0.0097 * 0.0097 / 4 * 345e3 / 1.1), Use("mesa-pilar"), 3);

        // Chapa rente às pontas das mesas (82,5 mm do eixo, para fora), entre as duas.
        var plate = Assert.Single(ConnectionGeometry.Plates(model, c)).Faces.SelectMany(f => f).ToList();
        Assert.Equal(-0.0825, plate.Min(v => v.Y), 3);
        Assert.Equal(-0.0825 + l.Plate, plate.Max(v => v.Y), 3);
        Assert.Equal(span, plate.Max(v => v.X) - plate.Min(v => v.X), 3);
        Assert.All(ConnectionGeometry.Bolts(model, c), x =>
        {
            var y = x.Faces.SelectMany(f => f).Select(v => v.Y).ToList();
            Assert.True(y.Min() < -0.0825 && y.Max() > -0.0825 + l.Plate, $"parafuso de {y.Min():0.000} a {y.Max():0.000}");
        });
        Assert.Empty(ConnectionInterference.Find(model));
        Assert.Empty(BracingTemplates.Generate(model, new ConnectionPreference()).Connections);
    }

    private sealed class OnPurlins(double n, double vy, double vz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => memberId < 3
            ? new[] { new SectionForces(0, 0, 0, 0, 0, 0, 0), new SectionForces(1, 0, 0, 0, 0, 0, 0) }
            : new[] { new SectionForces(0, n, vy, vz, 0, 0, 0), new SectionForces(1, n, -vy, -vz, 0, 0, 0) };
    }

    private sealed class Shear(double n, double vy, double vz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, vy, vz, 0, 0, 0), new SectionForces(1, n, -vy, -vz, 0, 0, 0) };
    }
}
