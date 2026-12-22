using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Ligação genérica por operações (8.5) e a geometria das peças para a vista 3D.</summary>
public class GenericConnectionTests
{
    private static readonly (double U, double V)[] Rectangle = { (-0.1, -0.2), (0.1, -0.2), (0.1, 0.2), (-0.1, 0.2) };

    private static StructuralModel Model(bool reversed = false)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var section = new Section("I", 0.006, 1e-4, 1e-5, 1e-7);
        var n1 = model.AddNode(1, 0, 0, 3);
        var n2 = model.AddNode(2, 6, 0, 3);
        var n3 = model.AddNode(3, 0, 0, 0);
        model.AddMember(new Member(1, n3, n1, section, steel));
        model.AddMember(reversed ? new Member(2, n2, n1, section, steel) : new Member(2, n1, n2, section, steel));
        return model;
    }

    private static GenericConnection EndPlate(double x = 0) => new(1, 1, 1, 2, SupportFace.ColumnFlange, new ConnectionOperation[]
    {
        new CutOperation(1, 2, 0.15),
        new PlateOperation(2, Rectangle, 0.02, "ASTM A36", new PartPlacement(2, x, 0, 0, PartPlane.YZ)),
        new WeldOperation(3, 2, 2, true, new FilletWeld(0.008, 0.4, 485e3)),
        new BoltOperation(4, new BoltGroup(0.019, "ASTM F3125 A325", 2, 2, 0.3, 0.12, 0.05, 0.04), new PartPlacement(2, x, 0, 0, PartPlane.YZ), new[] { 2, -1 }),
    });

    [Theory]
    [InlineData(false, 0.15, 0.15)]
    [InlineData(true, 0.15, 0.15)]
    public void Chapa_de_extremidade_vira_prisma_no_eixo_da_viga(bool reversed, double x, double expected)
    {
        var solid = Assert.Single(ConnectionGeometry.Plates(Model(reversed), EndPlate(x)));
        Assert.Equal(2, solid.Part);
        Assert.Equal(6, solid.Faces.Count);

        // A normal da chapa é o x local, do nó para dentro da viga: +X global nos dois sentidos da barra.
        var points = solid.Faces.SelectMany(f => f).ToList();
        Assert.Equal(expected, points.Min(p => p.X), 1e-12);
        Assert.Equal(expected + 0.02, points.Max(p => p.X), 1e-12);
        var spans = new[] { points.Max(p => p.Y) - points.Min(p => p.Y), points.Max(p => p.Z) - points.Min(p => p.Z) }.Order().ToArray();
        Assert.Equal(0.2, spans[0], 1e-12);
        Assert.Equal(0.4, spans[1], 1e-12);
        Assert.Equal(3.0, (points.Max(p => p.Z) + points.Min(p => p.Z)) / 2, 1e-12);
    }

    [Fact]
    public void Faces_do_prisma_apontam_para_fora()
    {
        var solid = ConnectionGeometry.Plates(Model(), EndPlate()).Single();
        var center = solid.Faces.SelectMany(f => f).Aggregate(new Vector3(0, 0, 0), (a, p) => a + p) * (1.0 / solid.Faces.Sum(f => f.Length));
        foreach (var f in solid.Faces)
        {
            var (a, b, c) = (f[0], f[1], f[2]);
            var (e1, e2) = (b - a, c - a);
            var normal = new Vector3(e1.Y * e2.Z - e1.Z * e2.Y, e1.Z * e2.X - e1.X * e2.Z, e1.X * e2.Y - e1.Y * e2.X);
            var outward = a - center;
            Assert.True(normal.X * outward.X + normal.Y * outward.Y + normal.Z * outward.Z > 0);
        }
    }

    [Fact]
    public void Aplicar_e_desfazer_operacoes()
    {
        var c = EndPlate();
        var more = c.With(new CutOperation(5, 1, 0));
        Assert.Equal(5, more.Operations.Count);
        Assert.Equal(4, more.Without(5).Operations.Count);

        // A chapa não sai enquanto a solda e os parafusos dependem dela.
        Assert.Throws<ArgumentException>(() => c.Without(2));
        Assert.Equal(new[] { 1, 2, 3 }, c.Without(4).Operations.Select(o => o.Id));
    }

    [Fact]
    public void Referencias_impossiveis_sao_recusadas()
    {
        Assert.Throws<ArgumentException>(() => EndPlate().With(new CutOperation(1, 2, 0.1)));
        Assert.Throws<ArgumentException>(() => EndPlate().With(new CutOperation(9, 7, 0.1)));
        Assert.Throws<ArgumentException>(() => EndPlate().With(new WeldOperation(9, 8, 2, true, new FilletWeld(0.006, 0.1, 485e3))));
        Assert.Throws<ArgumentException>(() => EndPlate().With(new PlateOperation(9, Rectangle.Take(2).ToList(), 0.01, "ASTM A36", new PartPlacement(2, 0, 0, 0, PartPlane.XZ))));
    }
}
