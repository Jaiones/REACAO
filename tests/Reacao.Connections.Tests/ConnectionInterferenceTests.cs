using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>Interferência entre chapas (eixo separador): caixas de conta fechada.</summary>
public class ConnectionInterferenceTests
{
    private static (List<Vector3[]> Faces, List<Vector3> Vertices) Box(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        Vector3 P(double x, double y, double z) => new(x, y, z);
        var faces = new List<Vector3[]>
        {
            new[] { P(x0, y0, z0), P(x0, y1, z0), P(x1, y1, z0), P(x1, y0, z0) },
            new[] { P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1) },
            new[] { P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1) },
            new[] { P(x0, y1, z0), P(x0, y1, z1), P(x1, y1, z1), P(x1, y1, z0) },
            new[] { P(x0, y0, z0), P(x0, y0, z1), P(x0, y1, z1), P(x0, y1, z0) },
            new[] { P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1) },
        };
        return (faces, faces.SelectMany(f => f).ToList());
    }

    [Fact]
    public void Chapas_que_se_cruzam_dao_a_penetracao_e_as_que_encostam_nao()
    {
        // Chapa horizontal de 10 mm e chapa vertical de 8 mm que a atravessa: penetração de 8 mm (espessura da vertical).
        var flat = Box(0, 0, 0, 0.2, 0.2, 0.010);
        var upright = Box(0.1, 0, -0.05, 0.108, 0.2, 0.05);
        Assert.Equal(0.008, ConnectionInterference.Penetration(flat.Faces, flat.Vertices, upright.Faces, upright.Vertices)!.Value, 9);

        // Encostadas face a face (solda de uma na outra) e afastadas: nada.
        var onTop = Box(0, 0, 0.010, 0.2, 0.2, 0.020);
        Assert.Null(ConnectionInterference.Penetration(flat.Faces, flat.Vertices, onTop.Faces, onTop.Vertices));
        var apart = Box(0.3, 0, 0, 0.4, 0.2, 0.010);
        Assert.Null(ConnectionInterference.Penetration(flat.Faces, flat.Vertices, apart.Faces, apart.Vertices));
    }

    /// <summary>
    /// Chapa estendida dos dois lados do pilar: os enrijecedores das duas ligações ficam na mesma altura e são a mesma chapa
    /// de continuidade (os elementos finitos já contam assim), então não há interferência. Antes a proposta de pórtico com
    /// vigas dos dois lados saía reprovada por "Interferência" nos três enrijecedores (galeria, 26/12).
    /// </summary>
    [Fact]
    public void Enrijecedores_na_mesma_altura_dos_dois_lados_sao_a_mesma_chapa()
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string d) => new(d, 0.006, 1e-4, 1e-5, 1e-7) { Profile = new CatalogReference(ProfileCatalogs.Nbr5884.Name, d) };
        var top = model.AddNode(1, 0, 0, 3);
        model.AddMember(new Member(1, model.AddNode(2, 0, 0, 0), top, P("CS 300 x 62"), steel));
        model.AddMember(new Member(2, top, model.AddNode(3, 6, 0, 3), P("VS 450 x 51"), steel));
        model.AddMember(new Member(3, model.AddNode(4, -6, 0, 3), top, P("VS 450 x 51"), steel));
        model.Connections = [ClassicTemplates.ExtendedEndPlate(model, 1, 1, 1, 2, SupportFace.ColumnFlange), ClassicTemplates.ExtendedEndPlate(model, 2, 1, 1, 3, SupportFace.ColumnFlange)];
        Assert.Empty(ConnectionInterference.Find(model));
    }

    /// <summary>
    /// Chapa entalhada (côncava) vai ao teste de interferência em triângulos: a soma das áreas é a do contorno (quadrado de
    /// 130 mm menos o entalhe de 12 × 17 mm) e todos saem anti-horários.
    /// </summary>
    [Fact]
    public void Chapa_entalhada_vira_triangulos_com_a_mesma_area()
    {
        (double U, double V)[] notched = [(-0.065, -0.065), (-0.014, -0.065), (-0.014, -0.048), (-0.002, -0.048), (-0.002, -0.065), (0.065, -0.065), (0.065, 0.065), (-0.065, 0.065)];
        var triangles = ConnectionGeometry.Triangles(notched);
        static double Area((double U, double V)[] t) => ((t[1].U - t[0].U) * (t[2].V - t[0].V) - (t[1].V - t[0].V) * (t[2].U - t[0].U)) / 2;
        Assert.All(triangles, t => Assert.True(Area(t) > 0));
        Assert.Equal(0.130 * 0.130 - 0.012 * 0.017, triangles.Sum(Area), 9);
    }
}
