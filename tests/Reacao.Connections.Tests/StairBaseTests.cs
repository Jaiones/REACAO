using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

public class StairBaseTests
{
    /// <summary>
    /// Banzo de escada subindo 1 m a cada 1,6 m do apoio (α = 32,005°, sen α = 0,52999, cos α = 0,84800), com N = −20 kN
    /// (compressão) e V = 2 kN no pé. Decomposição pelos módulos: R_v = 20·0,52999 + 2·0,84800 = 12,296 kN na placa;
    /// H = 20·0,84800 + 2·0,52999 = 18,020 kN nos quatro chumbadores. A placa fica deitada sob o nó (face de cima na cota
    /// do nó), com L ao longo do banzo em planta e B na largura da mesa.
    /// </summary>
    [Theory]
    [InlineData("W 150 x 13")]
    [InlineData("U 152,4 x 12,2")]
    public void Pe_do_banzo_de_escada_no_apoio(string profile)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var foot = model.AddNode(1, 0, 0, 0);
        model.AddSupport(new Support(foot, new[] { true, true, true, false, false, false }));
        model.AddMember(new Member(1, foot, model.AddNode(2, 1.6, 0, 1), ProfileCatalogs.FindAll(profile).First().ToCoreSection(), steel)
            { Design = new MemberDesign { Role = MemberRole.Beam } });

        var forces = new Foot(-20, 2);
        var c = Assert.IsType<GenericConnection>(Assert.Single(BracingTemplates.Generate(model, new ConnectionPreference(), forces).Connections));
        Assert.Equal(nameof(BracingTemplates.StairBase), c.Template);
        var read = BracingTemplates.ReadStairBase(model, c)!.Value;
        Assert.Equal(Math.Atan(1 / 1.6), read.Slope, 9);
        var l = read.Layout;
        Assert.Equal(StairBaseDesign.Size(read.Depth, read.Width, read.Slope, TubeBaseDesign.Governing(forces, read.Stringer, 1)), l);

        var plate = ConnectionGeometry.Plates(model, c).Single().Faces.SelectMany(f => f).ToList();
        Assert.Equal(0, plate.Max(p => p.Z), 6);
        Assert.Equal(-l.Plate, plate.Min(p => p.Z), 6);
        Assert.Equal(l.Length, plate.Max(p => p.X) - plate.Min(p => p.X), 6);
        Assert.Equal(l.Width, plate.Max(p => p.Y) - plate.Min(p => p.Y), 6);

        model.Connections = [c];
        var result = Assert.Single(ConnectionChecks.Run(model, forces));
        Assert.True(result.Trail!.Verdict!.Ok, string.Join("\n", result.Trail.All().Where(x => x.Verdict is { Ok: false }).Select(x => x.Title)));
        var pressure = result.Trail.All().Single(x => x.Id == "ligacao.pe-escada.concreto");
        Assert.Equal(12.296 / (l.Length * l.Width), pressure.Value, 2);
    }

    private sealed class Foot(double n, double v) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = new[] { new DesignCombination("ELU", true) };

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            new[] { new SectionForces(0, n, v, 0, 0, 0, 0), new SectionForces(1, n, v, 0, 0, 0, 0) };
    }

    /// <summary>
    /// Tração e corte no mesmo chumbador (NBR 8800 6.3.3.4). Banzo a 45°, tração de 100 kN e cortante de 20 kN, chumbador
    /// ASTM A36 de 16 mm (f_ub = 400 MPa, A_b = 201,06 mm²): F_t,Sd = 100·0,7071/4 = 17,68 kN e F_v,Sd = (100 + 20)·0,7071/4 =
    /// 21,21 kN. F_t,Rd = 0,75·A_b·f_ub/1,35 = 44,68 kN (6.3.3.1) e F_v,Rd = 0,45·A_b·f_ub/1,35 = 26,81 kN (6.3.3.2, rosca no
    /// plano): (17,68/44,68)² + (21,21/26,81)² = 0,783, maior que cada verificação sozinha (0,40 e 0,79).
    /// </summary>
    [Fact]
    public void Chumbador_tracionado_e_cortado_pela_interacao()
    {
        var layout = new StairBaseLayout(0.40, 0.25, 0.019, 0.016, 0.05, 0.006, 25e3);
        var trail = StairBaseDesign.Check(0.15, 0.10, Math.PI / 4, layout, 0, 100, 20);
        var step = trail.All().Single(x => x.Id == "nbr8800.ligacao.parafuso.interacao");
        Assert.Equal(0.783, step.Value, 0.003);
    }
}
