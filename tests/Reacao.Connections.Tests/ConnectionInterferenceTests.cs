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
}
