using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Torre reticulada com a força do vento repartida nas faces (<see cref="MemberWind.TowerFaces"/>, Tabela 30 da NBR
/// 6123:2023) nos dois motores, em 1ª e 2ª ordem. As componentes das faces têm de somar a força de arrasto na direção do vento, e as
/// reações dos montantes têm de equilibrar a torre em balanço. Os coeficientes de arrasto não entram na conferência.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class LatticeTowerBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const double Side = 2, Panel = 2;
    private const int Panels = 12;

    /// <summary>Direção do vento e normais das faces (graus), na ordem das faces da Tabela 30.</summary>
    [Theory]
    [InlineData(TowerWind.SquareFace, 0, new double[] { 180, 270, 0, 90 })]
    [InlineData(TowerWind.SquareDiagonal, 45, new double[] { 180, 270, 0, 90 })]
    [InlineData(TowerWind.TriangleFace, 0, new double[] { 180, 60, 300 })]
    [InlineData(TowerWind.TriangleAlongFace, -30, new double[] { 180, 60, 300 })]
    [InlineData(TowerWind.TriangleVertex, -60, new double[] { 180, 60, 300 })]
    public async Task Vento_repartido_nas_faces(TowerWind wind, double direction, double[] normals)
    {
        const double drag = 2; // Fa por metro de torre, kN/m
        static Vector3 Unit(double degrees) => new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180), 0);
        var d = Unit(direction);
        var (normal, tangential, _) = new MemberWind(Nbr6123.Edition2023).TowerFaces(wind, 0.5);
        var (model, faces) = Tower(normals.Select(Unit).ToArray());
        var load = model.AddLoadCase(new LoadCase("vento"));
        for (var f = 0; f < normals.Length; f++)
        {
            Vector3 n = Unit(normals[f]), t = Unit(normals[f] + 90);
            var force = n * (Math.Sign(Vector3.Dot(n, d)) * normal[f]) + t * (Math.Sign(Vector3.Dot(t, d)) * tangential[f]);
            for (var k = 0; k <= Panels; k++)
            {
                foreach (var leg in new[] { faces[f].A, faces[f].B })
                {
                    var q = force * (drag * Panel / 2 * (k is 0 or Panels ? 0.5 : 1));
                    load.Add(new NodalLoad(model.GetNode(100 * k + leg + 1), q.X, q.Y, k > 0 ? -5 : 0));
                }
            }
        }

        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-4);
        Assert.True(report.Agrees);

        const double height = Panel * Panels;
        var reactions = opensees.Results.Statics[0].Reactions;
        var total = new Vector3(-reactions.Values.Sum(r => r.Fx), -reactions.Values.Sum(r => r.Fy), 0);
        var across = Vector3.Cross(new Vector3(0, 0, 1), d);
        Output.WriteLine($"{wind}: ΣF/Fa {Vector3.Dot(total, d) / (drag * height):F3} na direção do vento e {Vector3.Dot(total, across) / (drag * height):F3} de través");
        Assert.Equal(1, Vector3.Dot(total, d) / (drag * height), 0.015);
        Assert.Equal(0, Vector3.Dot(total, across) / (drag * height), 0.005);

        // Montantes como grupo de áreas iguais: N = M·s/Σs², com s a distância ao centro na direção do vento.
        var weight = -reactions.Values.Sum(r => r.Fz) / normals.Length;
        var legs = Enumerable.Range(0, normals.Length).Select(i => model.GetNode(i + 1)).ToArray();
        var sum = legs.Sum(n => Math.Pow(n.X * d.X + n.Y * d.Y, 2));
        foreach (var n in legs)
        {
            var expected = -weight + drag * height * height / 2 * (n.X * d.X + n.Y * d.Y) / sum;
            Output.WriteLine($"  montante {n.Id}: {reactions[n.Id].Fz:F1} × {expected:F1} kN");
            Assert.Equal(expected, reactions[n.Id].Fz, 0.04 * drag * height * height / 2 / Side);
        }
    }

    /// <summary>Montantes contínuos nos vértices, anéis e diagonais em X rotulados em cada face e, na quadrada, em planta.</summary>
    private static (StructuralModel Model, (int A, int B)[] Faces) Tower(Vector3[] normals)
    {
        var model = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        Section Tube(string name, double diameter, double t)
        {
            var (a, i) = (Math.PI * diameter * t, Math.PI * Math.Pow(diameter, 3) * t / 8);
            return new Section(name, a, i, i, 2 * i);
        }

        var (leg, brace) = (Tube("montante", 0.14, 0.008), Tube("diagonal", 0.06, 0.004));
        // Vértices do polígono e a face entre vértices vizinhos.
        var count = normals.Length;
        var radius = Side / (2 * Math.Sin(Math.PI / count));
        var start = count == 4 ? 45.0 : 0.0;
        var corners = Enumerable.Range(0, count).Select(i => (start + 360.0 * i / count) * Math.PI / 180).Select(a => new Vector3(radius * Math.Cos(a), radius * Math.Sin(a), 0)).ToArray();
        var faces = normals.Select(n => Enumerable.Range(0, count).Select(i => (A: i, B: (i + 1) % count))
            .MaxBy(p => Vector3.Dot(corners[p.A] + corners[p.B], n))).ToArray();
        var id = 0;
        for (var k = 0; k <= Panels; k++)
        {
            for (var i = 0; i < count; i++)
            {
                var n = model.AddNode(100 * k + i + 1, corners[i].X, corners[i].Y, Panel * k);
                if (k == 0)
                {
                    model.AddSupport(new Support(n, new[] { true, true, true, false, false, true })); // o giro em torno do próprio eixo só a base segura
                    continue;
                }

                model.AddMember(new Member(++id, model.GetNode(n.Id - 100), n, leg, steel));
            }

            Node At(int level, int corner) => model.GetNode(100 * level + corner % count + 1);
            if (k > 0 && count == 4)
            {
                // Sem travamento em planta a torre quadrada vira losango.
                model.AddMember(new Member(++id, At(k, 0), At(k, 2), brace, steel, behavior: MemberBehavior.Truss));
                model.AddMember(new Member(++id, At(k, 1), At(k, 3), brace, steel, behavior: MemberBehavior.Truss));
            }

            for (var i = 0; k > 0 && i < count; i++)
            {
                foreach (var (a, b) in new[] { (At(k, i), At(k, i + 1)), (At(k - 1, i), At(k, i + 1)), (At(k, i), At(k - 1, i + 1)) })
                {
                    model.AddMember(new Member(++id, a, b, brace, steel, behavior: MemberBehavior.Truss));
                }
            }
        }

        return (model, faces);
    }
}
