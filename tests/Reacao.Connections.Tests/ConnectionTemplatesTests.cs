using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Modelos prontos viram operações da ligação genérica com as peças no lugar.</summary>
public class ConnectionTemplatesTests
{
    // Pilar CS 300 × 62 em pé no nó 1; viga VS 450 × 51 ao longo de +X global.
    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return model;
    }

    private static (double Min, double Max) Span(PartSolid s, Func<Vector3, double> axis)
    {
        var all = s.Faces.SelectMany(f => f).Select(axis).ToList();
        return (all.Min(), all.Max());
    }

    [Fact]
    public void Chapa_de_extremidade_fica_na_face_do_pilar()
    {
        var model = Model();
        var c = ConnectionDefaults.EndPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        // O pilar termina no nó: entram o prolongamento até a borda da chapa (6) e a chapa de topo (7).
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, g.Operations.Select(o => o.Id));
        Assert.Equal(0.15 + 0.0095, Assert.IsType<CutOperation>(g.Operations[0]).Distance, 1e-12);

        // Face do pilar a d/2 = 150 mm; chapa de 9,5 mm para dentro da viga, na altura da viga em torno do eixo.
        var plate = ConnectionGeometry.Plates(model, g).Single(p => p.Part == 2);
        var x = Span(plate, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.1595, x.Max, 1e-9);
        var z = Span(plate, p => p.Z);
        Assert.Equal(3 - 0.225, z.Min, 1e-9);
        Assert.Equal(3 + 0.225, z.Max, 1e-9);
    }

    [Fact]
    public void Chapa_de_cisalhamento_encosta_na_alma()
    {
        var model = Model();
        var c = ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var plate = ConnectionGeometry.Plates(model, g).Single(p => p.Part == 2);
        var x = Span(plate, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.15 + c.Plate.Width, x.Max, 1e-9);

        // Um lado na face da alma (t_w/2 = 3,15 mm), o outro a t_p dela.
        var y = Span(plate, p => Math.Abs(p.Y));
        Assert.Equal(0.00315, y.Min, 1e-9);
        Assert.Equal(0.00315 + 0.0095, y.Max, 1e-9);
        var bolts = Assert.IsType<BoltOperation>(g.Operations[2]);
        Assert.Equal(0.15 + c.Plate.Width - c.Bolts.EndDistance, bolts.At.X, 1e-12);
    }

    [Fact]
    public void Cantoneiras_viram_quatro_abas_sem_se_cruzar()
    {
        var model = Model();
        var c = ConnectionDefaults.DoubleAngle(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var plates = ConnectionGeometry.Plates(model, g);
        Assert.Equal(4, plates.Count);

        // Abas na viga, uma de cada lado da alma, do canto até 76 mm da face.
        foreach (var leg in new[] { plates[0], plates[2] })
        {
            var x = Span(leg, p => p.X);
            Assert.Equal(0.15 + 0.008, x.Min, 1e-9);
            Assert.Equal(0.15 + 0.076, x.Max, 1e-9);
            Assert.Equal(0.00315, Span(leg, p => Math.Abs(p.Y)).Min, 1e-9);
        }

        // Abas no apoio, na face, de t_w/2 até t_w/2 + 76 mm.
        foreach (var leg in new[] { plates[1], plates[3] })
        {
            Assert.Equal(0.15, Span(leg, p => p.X).Min, 1e-9);
            var y = Span(leg, p => Math.Abs(p.Y));
            Assert.Equal(0.00315, y.Min, 1e-9);
            Assert.Equal(0.00315 + 0.076, y.Max, 1e-9);
        }

        Assert.Equal(new[] { plates[0].Part, -2, plates[2].Part }, g.Operations.OfType<BoltOperation>().Last().Parts);
    }

    [Fact]
    public void Emenda_poe_talas_por_fora_das_mesas_e_dos_dois_lados_da_alma()
    {
        // Viga VS 450 × 51 contínua ao longo de +X, emendada no nó 1 em x = 3 (d 450, t_w 6,3 mm).
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("VS 450 x 51", 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "VS 450 x 51") };
        var n1 = model.AddNode(1, 3, 0, 3);
        model.AddMember(new Member(1, n1, model.AddNode(2, 6, 0, 3), section, steel));
        model.AddMember(new Member(2, model.AddNode(3, 0, 0, 3), n1, section, steel));
        var c = ConnectionDefaults.Splice(model, 1, 1, 1, 2);
        var g = ConnectionTemplates.ToGeneric(model, c);
        Assert.Equal((1, 2), (g.SupportingMember, g.SupportedMember));
        Assert.Equal(Enumerable.Range(1, 12), g.Operations.Select(o => o.Id));
        // As duas pontas recuam meia folga da junta (sem nó comum nas cascas das duas barras).
        Assert.Equal(new[] { 1, 2 }, g.Operations.OfType<CutOperation>().Select(x => x.Member).Order());

        var plates = ConnectionGeometry.Plates(model, g);
        Assert.Equal(4, plates.Count);
        Near((3 - c.FlangePlate.Width / 2, 3 + c.FlangePlate.Width / 2), Span(plates[0], q => q.X));
        Near((3 - c.WebPlate.Width / 2, 3 + c.WebPlate.Width / 2), Span(plates[3], q => q.X));

        // Talas da mesa: de 225 mm a 225 + t_f acima e abaixo do eixo (z = 3).
        Near((3.225, 3.225 + c.FlangePlate.Thickness), Span(plates[0], q => q.Z));
        Near((2.775 - c.FlangePlate.Thickness, 2.775), Span(plates[1], q => q.Z));
        // Talas da alma: uma de cada lado, encostadas nas faces a t_w/2 = 3,15 mm.
        Near((-0.00315 - c.WebPlate.Thickness, -0.00315), Span(plates[2], q => q.Y));
        Near((0.00315, 0.00315 + c.WebPlate.Thickness), Span(plates[3], q => q.Y));

        // Parafusos da mesa dos dois lados da junta, a EndDistance + gabarito/2 dela, atravessando a barra do seu lado.
        var bolts = g.Operations.OfType<BoltOperation>().ToList();
        Assert.Equal(6, bolts.Count);
        var x0 = c.FlangeBolts.EndDistance + c.FlangeBolts.Gauge / 2;
        Assert.Equal((x0, -1), (bolts[0].At.X, bolts[0].Parts[^1]));
        Assert.Equal((-x0, -2), (bolts[1].At.X, bolts[1].Parts[^1]));
        Assert.Equal(new[] { 7, 8, -2 }, bolts[5].Parts);
        Assert.Equal(6, ConnectionGeometry.Bolts(model, g).Count);
    }

    [Fact]
    public void Base_poe_a_placa_sob_o_pilar_e_os_chumbadores_nas_duas_linhas()
    {
        // Pilar CS 300 × 62 (d 300, b_f 300 mm) do nó 3 (z = 0) para cima; base tipo 1, 4 chumbadores, a_1 40, a_2 = 220 mm.
        var model = Model();
        var c = ConnectionDefaults.ColumnBase(model, 1, 3, 1) with { ShearLug = new ShearLug(0.1, 0.15, 0.016) };
        var g = ConnectionTemplates.ToGeneric(model, c);
        Assert.Equal((0, 1), (g.SupportingMember, g.SupportedMember));

        // L_x = d + 4·a_1 = 460 mm na altura do perfil, L_y = a_2 + 2·a_1 na largura; t_p abaixo do nó.
        var plates = ConnectionGeometry.Plates(model, g);
        var plate = plates.Single(p => p.Part == 1);
        Near((-c.PlateThickness, 0), Span(plate, q => q.Z));
        var (lx, ly) = (0.3 + 4 * c.A1, c.A2 + 2 * c.A1);
        var x = Span(plate, q => q.X);
        var y = Span(plate, q => q.Y);
        Assert.Equal(new[] { lx, ly }.Order(), new[] { x.Max - x.Min, y.Max - y.Min }.Order(), new Tolerance());

        // Duas linhas a ±(d/2 + a_1) = ±190 mm, dois chumbadores por linha a a_2.
        var anchors = Assert.IsType<AnchorOperation>(g.Operations[1]);
        Assert.Equal((2, 2), (anchors.Layout.Rows, anchors.Layout.Columns));
        Assert.Equal(2 * 0.19, anchors.Layout.Pitch, 1e-12);
        Assert.Equal(c.A2, anchors.Layout.Gauge, 1e-12);
        var rods = Assert.Single(ConnectionGeometry.Bolts(model, g));
        Assert.Equal(-12 * c.AnchorDiameter - c.PlateThickness, Span(rods, q => q.Z).Min, 1e-9);

        // Dente sob a placa e a barra só do pilar (a fundação não tem sólido).
        Near((-c.PlateThickness - 0.1, -c.PlateThickness), Span(plates.Single(p => p.Part == 4), q => q.Z));
        Assert.Equal(-1, Assert.Single(ConnectionGeometry.Members(model, g)).Part);
    }

    private sealed class Tolerance : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) < 1e-9;

        public int GetHashCode(double obj) => 0;
    }

    private static void Near((double Min, double Max) expected, (double Min, double Max) actual)
    {
        Assert.Equal(expected.Min, actual.Min, 1e-9);
        Assert.Equal(expected.Max, actual.Max, 1e-9);
    }

    [Fact]
    public void Viga_inclinada_leva_a_chapa_para_o_plano_da_mesa_do_pilar()
    {
        // Viga com 10% de inclinação chegando à mesa do CS 300 × 62 (face a x = 150 mm): a chapa de 9,5 mm fica de pé na
        // face da mesa, com a altura da viga projetada (450/cos θ), e a viga termina rente a ela, cortada pelo plano da
        // chapa; nada atravessa o pilar e as soldas aparecem na ponta da viga.
        var model = Model();
        var top = model.AddNode(5, 6, 0, 3.6);
        var rafter = model.AddMember(new Member(5, model.Nodes.First(n => n.Id == 1), top, model.Members.First(m => m.Id == 2).Section,
            model.Members.First(m => m.Id == 2).Material));
        var c = ConnectionDefaults.EndPlate(model, 1, 1, 1, 5);
        var g = ConnectionTemplates.ToGeneric(model, c);
        var cos = 6 / Math.Sqrt(36 + 0.36);

        var plate = ConnectionGeometry.Plates(model, g).Single(p => p.Part == 1);
        var x = Span(plate, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.1595, x.Max, 1e-9);
        var z = Span(plate, p => p.Z);
        Assert.Equal(0.45 / cos, z.Max - z.Min, 1e-9);
        // Centro onde o eixo da viga fura a face: z = 3 + 0,15·0,1.
        Assert.Equal(3 + 0.015, (z.Max + z.Min) / 2, 1e-9);

        var beam = ConnectionGeometry.Members(model, g).Single(p => p.Part == -5);
        Assert.Equal(0.1595, Span(beam, p => p.X).Min, 1e-9);
        Assert.Equal(new[] { 4, 5 }, ConnectionGeometry.Welds(model, g).Select(w => w.Part).Order());

        // Parafusos perpendiculares à mesa, centrados na face de contato, como na chapa de extremidade de sempre.
        var bolts = Span(Assert.Single(ConnectionGeometry.Bolts(model, g)), p => p.X);
        Assert.Equal(0.15, (bolts.Min + bolts.Max) / 2, 1e-9);
        _ = rafter;
    }
}
