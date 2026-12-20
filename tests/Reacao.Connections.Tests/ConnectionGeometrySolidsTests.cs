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
}
