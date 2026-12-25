using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Barras e parafusos da ligação como sólidos para a vista 3D.</summary>
public class ConnectionGeometrySolidsTests
{
    private static (StructuralModel Model, GenericConnection Connection) EndPlate()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section Profile(string designation) =>
            new(designation, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, designation) };
        var n1 = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(3, 0, 0, 0), n1, Profile("CS 300 x 62"), steel));
        model.AddMember(new Member(2, n1, model.AddNode(2, 6, 0, 3), Profile("VS 450 x 51"), steel));
        return (model, ConnectionTemplates.ToGeneric(model, ConnectionDefaults.EndPlate(model, 1, 1, 1, 2)));
    }

    private static (double Min, double Max) Span(PartSolid s, Func<Vector3, double> axis)
    {
        var all = s.Faces.SelectMany(f => f).Select(axis).ToList();
        return (all.Min(), all.Max());
    }

    [Fact]
    public void Barras_vao_do_corte_ate_o_comprimento_pedido()
    {
        var (model, c) = EndPlate();
        var solids = ConnectionGeometry.Members(model, c, 0.6);
        Assert.Equal(new[] { -1, -2 }, solids.Select(s => s.Part));

        // Viga cortada a 150 + 9,5 mm do nó, com 450 mm de altura em torno do eixo e 12 lados mais as duas tampas.
        var beam = solids.Single(s => s.Part == -2);
        Assert.Equal(14, beam.Faces.Count);
        Assert.Equal(0.1595, Span(beam, p => p.X).Min, 1e-9);
        Assert.Equal(0.6, Span(beam, p => p.X).Max, 1e-9);
        Assert.Equal(0.45, Span(beam, p => p.Z).Max - Span(beam, p => p.Z).Min, 1e-9);

        // Pilar que termina no nó: prolongado até a borda de cima da chapa (meia altura da viga, 225 mm acima do nó).
        var column = solids.Single(s => s.Part == -1);
        Assert.Equal(3.225, Span(column, p => p.Z).Max, 1e-9);
        Assert.Equal(2.4, Span(column, p => p.Z).Min, 1e-9);
    }

    [Fact]
    public void Parafusos_saem_num_solido_por_grupo()
    {
        var (model, c) = EndPlate();
        var bolts = Assert.Single(ConnectionGeometry.Bolts(model, c));
        var op = c.Operations.OfType<BoltOperation>().Single();
        Assert.Equal(op.Id, bolts.Part);

        // Cada parafuso: fuste de 12 lados (14 faces), cabeça e porca sextavadas (8 faces cada).
        Assert.Equal(op.Layout.Count * 30, bolts.Faces.Count);

        // Grade centrada na chapa: gabarito de 100 mm entre colunas.
        var y = Span(bolts, p => p.Y);
        Assert.Equal(0.1 + 2 * 1.7 * op.Layout.Diameter / 2, y.Max - y.Min, 1e-9);
    }

    [Fact]
    public void Soldas_da_chapa_de_extremidade_ficam_na_ponta_da_viga()
    {
        // Ponta da viga (cortada a 159,5 mm) encostada na chapa: filetes de 6 mm entre x = 0,1595 e 0,1655, só no
        // contorno do perfil; a solda das mesas (4) e a da alma (5) repartem as arestas, a da alma só na altura.
        var (model, c) = EndPlate();
        var welds = ConnectionGeometry.Welds(model, c).ToDictionary(w => w.Part);
        Assert.Equal(new[] { 4, 5 }, welds.Keys.Order());
        foreach (var w in welds.Values)
        {
            var x = Span(w, p => p.X);
            Assert.Equal(0.1595, x.Min, 1e-9);
            Assert.Equal(0.1595 + 0.006, x.Max, 1e-9);
            Assert.All(w.Faces.SelectMany(f => f), p => Assert.InRange(p.Z, 3 - 0.225 - 0.006 - 1e-9, 3 + 0.225 + 0.006 + 1e-9));
        }

        // Alma: dois cordões verticais (um de cada lado), da face de dentro de uma mesa à da outra: 2 × 5 faces.
        Assert.Equal(10, welds[5].Faces.Count);
        Assert.Equal(0.45 - 2 * 0.0095, Span(welds[5], p => p.Z).Max - Span(welds[5], p => p.Z).Min, 1e-9);
    }

    [Fact]
    public void Solda_da_chapa_de_cisalhamento_fica_na_mesa_do_pilar()
    {
        var model = EndPlate().Model;
        var c = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var weld = Assert.Single(ConnectionGeometry.Welds(model, c));
        Assert.Equal(c.Operations.OfType<WeldOperation>().Single().Id, weld.Part);
        // Borda da chapa na face da mesa (x = 150 mm), filete de 7 mm para fora da mesa (garganta ≥ 0,5·t_p da chapa de 9,5 mm), dos dois lados da chapa.
        var x = Span(weld, p => p.X);
        Assert.Equal(0.15, x.Min, 1e-9);
        Assert.Equal(0.157, x.Max, 1e-9);
    }

    [Fact]
    public void No_pilar_continuo_a_solda_corre_a_borda_inteira_da_chapa()
    {
        // Pilar que segue acima do nó (barra 4): o sólido do pilar passa do nó, e a borda vertical da chapa de
        // cisalhamento, que sobe acima do nó, ganha o cordão inteiro, dos dois lados.
        var model = EndPlate().Model;
        var column = model.Members.First(m => m.Id == 1);
        model.AddMember(new Member(4, model.Nodes.First(n => n.Id == 1), model.AddNode(4, 0, 0, 6), column.Section, column.Material));
        var c = ConnectionTemplates.ToGeneric(model, ConnectionDefaults.ShearPlate(model, 1, 1, 1, 2));
        var plate = ConnectionGeometry.Plates(model, c).Single();
        var weld = Assert.Single(ConnectionGeometry.Welds(model, c));
        // O cordão cobre a borda inteira e dá a volta nas pontas (perna de 7 mm acima e abaixo).
        Assert.Equal(Span(plate, p => p.Z).Min - 0.007, Span(weld, p => p.Z).Min, 1e-9);
        Assert.Equal(Span(plate, p => p.Z).Max + 0.007, Span(weld, p => p.Z).Max, 1e-9);
        var column3d = ConnectionGeometry.Members(model, c, 0.6).Single(p => p.Part == -1);
        Assert.Equal(3.6, Span(column3d, p => p.Z).Max, 1e-9);
        Assert.Equal(2.4, Span(column3d, p => p.Z).Min, 1e-9);
    }

    [Fact]
    public void Cantoneira_e_tubo_saem_pelo_contorno_do_catalogo_cortados_como_o_perfil_I()
    {
        Section Of(ProfileShape shape)
        {
            var (catalog, p) = ProfileCatalogs.All.SelectMany(c => c.Profiles.Select(p => (c, p))).First(x => x.p.Shape == shape && x.p.Properties.Contour is not null);
            return new Section(p.Designation, 0.002, 1e-6, 1e-6, 1e-8) { Profile = new CatalogReference(catalog.Name, p.Designation) };
        }

        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var node = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), node, new Section("CS 300 x 62", 0.008, 1e-4, 1e-5, 1e-7)
            { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, "CS 300 x 62") }, steel));
        model.AddMember(new Member(2, node, model.AddNode(3, 4, 0, 3), Of(ProfileShape.Angle), steel));
        model.AddMember(new Member(3, node, model.AddNode(4, -4, 0, 3), Of(ProfileShape.CircularTube), steel));
        var c = new GenericConnection(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionOperation[] { new CutOperation(1, 2, 0.2), new CutOperation(2, 3, 0.25) }, new[] { 3 });
        var solids = ConnectionGeometry.Members(model, c).ToDictionary(s => s.Part);

        // Os pontos começam no corte (medido ao longo da barra a partir do nó).
        double Start(int member)
        {
            var m = model.Members.First(x => x.Id == member);
            var dir = new Vector3(m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z).Normalized();
            return solids[-member].Faces.SelectMany(f => f).Min(q => Vector3.Dot(q - new Vector3(0, 0, 3), dir));
        }

        Assert.Equal(0.2, Start(2), 6);
        Assert.Equal(0.25, Start(3), 6);
        // Tubo oco: na seção do corte há pontos no raio externo e no interno.
        var radii = solids[-3].Faces.SelectMany(f => f).Where(q => Math.Abs(Vector3.Dot(q - new Vector3(0, 0, 3), new Vector3(-1, 0, 0)) - 0.25) < 1e-6)
            .Select(q => Math.Sqrt(q.Y * q.Y + (q.Z - 3) * (q.Z - 3))).ToList();
        Assert.True(radii.Min() < 0.95 * radii.Max());
    }
}
