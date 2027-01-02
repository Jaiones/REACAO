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

    private sealed class Shear(double n, double vy, double vz) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU1", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, vy, vz, 0, 0, 0), new SectionForces(1, n, -vy, -vz, 0, 0, 0) };
    }
}
