using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Carga de área no modelo de análise (pano e laje): em qualquer plano, a soma das cargas que chegam às barras ou às
/// cascas é q·A na direção da carga, o momento em torno do centroide do pano é nulo quando o caminho da carga é
/// estaticamente exato (uma direção, com cada faixa de barra a barra: reações q·l/2 nas pontas; duas direções em
/// contorno simétrico), e cada barra leva a sua faixa de influência (Martha, Análise de Estruturas, 2. ed., cap. 3:
/// viga biapoiada; NBR 6118:2023, 14.7.6.1, áreas de influência). Somar com as reações não basta: carga na barra errada
/// fecha a soma, por isso o momento e a parcela de cada barra são conferidos.
/// </summary>
public class AreaLoadBalanceTests
{
    private const double Q = -2.5;
    private static readonly Section Beam = new("viga", 0.1, 2e-3, 3e-4, 1e-3);
    private static readonly Material Concrete = new("concreto", 30e6, 0.2, 12.5e6);

    private readonly ITestOutputHelper _out;

    public AreaLoadBalanceTests(ITestOutputHelper output) => _out = output;

    /// <summary>Plano qualquer: origem e eixos (e1, e2) girados de dois ângulos, para não coincidir com eixo global.</summary>
    private sealed record Plane(Vector3 Origin, Vector3 E1, Vector3 E2)
    {
        public Vector3 At(double x, double y) => Origin + E1 * x + E2 * y;

        public static Plane Tilted(double yaw, double slope)
        {
            var e1 = new Vector3(Math.Cos(yaw), Math.Sin(yaw), 0);
            var across = new Vector3(-Math.Sin(yaw), Math.Cos(yaw), 0);
            var e2 = across * Math.Cos(slope) + new Vector3(0, 0, Math.Sin(slope));
            return new Plane(new Vector3(3.7, -1.2, 4.5), e1, e2);
        }
    }

    public static IEnumerable<object[]> Planes => new[]
    {
        new object[] { 0.0, 0.0 },        // horizontal
        new object[] { 0.0, 0.1745 },     // telhado de 10°, cumeeira em x
        new object[] { 0.6, 0.5236 },     // 30°, girado em planta
        new object[] { 1.1, Math.PI / 2 }, // parede (vertical)
    };

    private static StructuralModel Model(Plane plane, IEnumerable<((double X, double Y) A, (double X, double Y) B)> bars)
    {
        var model = new StructuralModel();
        var nodes = new List<Node>();
        Node At((double X, double Y) p)
        {
            var q = plane.At(p.X, p.Y);
            var found = nodes.FirstOrDefault(n => (new Vector3(n.X, n.Y, n.Z) - q).Length < 1e-9);
            if (found is null)
            {
                found = model.AddNode(nodes.Count + 1, q.X, q.Y, q.Z);
                nodes.Add(found);
            }

            return found;
        }

        var id = 0;
        foreach (var (a, b) in bars)
        {
            model.AddMember(new Member(++id, At(a), At(b), Beam, Concrete));
        }

        return model;
    }

    /// <summary>Força e momento em torno de <paramref name="c"/> das cargas distribuídas do caso, e a força em cada barra.</summary>
    private static (Vector3 Force, Vector3 Moment, Dictionary<int, double> PerMember) Resultant(LoadCase lc, Vector3 c, Vector3 direction)
    {
        var force = Vector3.Zero;
        var moment = Vector3.Zero;
        var per = new Dictionary<int, double>();
        foreach (var l in lc.DistributedLoads)
        {
            var m = l.Member;
            var (a, b) = (new Vector3(m.Start.X, m.Start.Y, m.Start.Z), new Vector3(m.End.X, m.End.Y, m.End.Z));
            var (s, e) = (l.StartPosition, l.EndPosition ?? m.Length);
            Assert.Equal(l.StartValue, l.EndValue); // trechos constantes
            var axis = l.Direction switch
            {
                LoadDirection.GlobalX => new Vector3(1, 0, 0),
                LoadDirection.GlobalY => new Vector3(0, 1, 0),
                LoadDirection.GlobalZ => new Vector3(0, 0, 1),
                _ => throw new InvalidOperationException(l.Direction.ToString()),
            };
            var f = axis * (l.StartValue * (e - s));
            var mid = a + (b - a) * ((s + e) / 2 / m.Length);
            force += f;
            moment += Vector3.Cross(mid - c, f);
            per[m.Id] = per.GetValueOrDefault(m.Id) + Vector3.Dot(f, direction);
        }

        Assert.Empty(lc.NodalLoads);
        return (force, moment, per);
    }

    private static Vector3 Centroid(IReadOnlyList<Vector3> polygon)
    {
        // Centroide de área: triângulos em leque, com área vetorial.
        var normal = PlaneGeometry.Normal(polygon);
        var sum = Vector3.Zero;
        var area = 0.0;
        for (var i = 1; i + 1 < polygon.Count; i++)
        {
            var t = Vector3.Dot(Vector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]), normal) / 2;
            sum += (polygon[0] + polygon[i] + polygon[i + 1]) * (t / 3);
            area += t;
        }

        return sum * (1 / area);
    }

    private (Vector3 Force, Vector3 Moment, Dictionary<int, double> PerMember, Vector3 Direction, double Area, double Size) Run(
        StructuralModel model, LoadPanel panel, LoadDirection direction)
    {
        model.SetLoadPanel(panel);
        model.AddLoadCase(new LoadCase("q")).Add(new PanelLoad(panel.Id, Q, direction));
        var built = AnalysisModel.Build(model);
        Assert.Empty(built.LostLoads);
        var normal = PlaneGeometry.Normal(panel.Outline);
        var dir = direction == LoadDirection.LocalZ ? normal : new Vector3(0, 0, 1);
        var (f, m, per) = Resultant(built.Model.LoadCases[0], Centroid(panel.Outline), dir);
        var area = PlaneGeometry.Area(panel.Outline);
        var size = panel.Outline.Max(p => (p - panel.Outline[0]).Length);
        Near(Q * area, Vector3.Dot(f, dir), relative: 1e-9);
        Near(0, (f - dir * Vector3.Dot(f, dir)).Length, absolute: 1e-9 * Math.Abs(Q) * area);
        _out.WriteLine($"F = {Vector3.Dot(f, dir):F4} (q·A = {Q * area:F4}), |M| = {m.Length:E3}");
        return (f, m, per, dir, area, size);
    }

    /// <summary>
    /// Uma direção, vigas a 0, 2, 5 e 6 m (espaçamento 2, 3 e 1 m) num pano de 6 × 6 m, e a viga de baixo maior que o
    /// pano (de −2 a 8 m, coincide com a borda só em parte). Cada viga leva q·b·6, com b = 1,0; 2,5; 2,0 e 0,5 m (metade
    /// de cada vão vizinho), as laterais (paralelas ao vão) nada, e o momento em torno do centroide é nulo.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Uma_direcao_com_espacamento_desigual_em_qualquer_plano(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        var model = Model(p, new[]
        {
            ((-2.0, 0.0), (8.0, 0.0)), ((0.0, 2.0), (6.0, 2.0)), ((0.0, 5.0), (6.0, 5.0)), ((0.0, 6.0), (6.0, 6.0)),
            ((0.0, 0.0), (0.0, 6.0)), ((6.0, 0.0), (6.0, 6.0)),
        });
        var outline = new[] { p.At(0, 0), p.At(6, 0), p.At(6, 6), p.At(0, 6) };
        foreach (var direction in new[] { LoadDirection.GlobalZ, LoadDirection.LocalZ })
        {
            if (direction == LoadDirection.GlobalZ && Math.Abs(slope - Math.PI / 2) < 1e-9)
            {
                continue; // parede com carga vertical: força no próprio plano
            }

            var copy = Model(p, model.Members.Select(m => ((Proj(p, m.Start)), Proj(p, m.End))));
            var (_, moment, per, _, area, size) = Run(copy, new LoadPanel(1, outline, PanelDistribution.OneWay) { SpanDirection = p.E2 }, direction);
            Assert.True(moment.Length <= 2e-3 * Math.Abs(Q) * area * size, $"momento {moment.Length}");
            var widths = new[] { 1.0, 2.5, 2.0, 0.5, 0, 0 };
            for (var i = 0; i < widths.Length; i++)
            {
                // A grade do pano (200 células no maior lado) põe a divisa entre barras a até uma célula do meio do vão.
                Near(Q * widths[i] * 6, per.GetValueOrDefault(i + 1), relative: 0, absolute: 2 * Math.Abs(Q) * 6 * size / PanelLoadDistribution.DefaultResolution);
            }
        }
    }

    private static (double, double) Proj(Plane p, Node n)
    {
        var d = new Vector3(n.X, n.Y, n.Z) - p.Origin;
        return (Vector3.Dot(d, p.E1), Vector3.Dot(d, p.E2));
    }

    /// <summary>
    /// Paralelogramo (lados de baixo e de cima nas vigas, vão ao longo dos lados inclinados): toda faixa vai de viga a
    /// viga, então cada viga leva metade, q·A/2, e o momento em torno do centroide é nulo.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Uma_direcao_em_paralelogramo(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        var model = Model(p, new[] { ((0.0, 0.0), (6.0, 0.0)), ((2.0, 4.0), (8.0, 4.0)) });
        var outline = new[] { p.At(0, 0), p.At(6, 0), p.At(8, 4), p.At(2, 4) };
        var span = p.E1 * 2 + p.E2 * 4;
        var (_, moment, per, _, area, size) = Run(model, new LoadPanel(1, outline, PanelDistribution.OneWay) { SpanDirection = span }, LoadDirection.LocalZ);
        Assert.True(moment.Length <= 2e-3 * Math.Abs(Q) * area * size, $"momento {moment.Length}");
        Near(Q * area / 2, per[1], relative: 0.005);
        Near(Q * area / 2, per[2], relative: 0.005);
    }

    /// <summary>
    /// Duas direções em retângulo 8 × 5 m com as quatro bordas em barras: trapézios nos lados maiores e triângulos nos
    /// menores pelas retas a 45° (NBR 6118:2023, 14.7.6.1): lado menor q·b²/4 = q·6,25, lado maior q·(a·b/2 − b²/4)
    /// = q·13,75; momento nulo pela simetria.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Duas_direcoes_em_retangulo(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        var model = Model(p, new[] { ((0.0, 0.0), (8.0, 0.0)), ((8.0, 0.0), (8.0, 5.0)), ((8.0, 5.0), (0.0, 5.0)), ((0.0, 5.0), (0.0, 0.0)) });
        var outline = new[] { p.At(0, 0), p.At(8, 0), p.At(8, 5), p.At(0, 5) };
        var (_, moment, per, _, area, size) = Run(model, new LoadPanel(1, outline), LoadDirection.LocalZ);
        Assert.True(moment.Length <= 2e-3 * Math.Abs(Q) * area * size, $"momento {moment.Length}");
        Near(Q * 13.75, per[1], relative: 0.01);
        Near(Q * 6.25, per[2], relative: 0.01);
        Near(Q * 13.75, per[3], relative: 0.01);
        Near(Q * 6.25, per[4], relative: 0.01);
    }

    /// <summary>
    /// Duas direções em contorno em L (côncavo, com o canto de dentro), barras em todos os seis lados: a força total é
    /// q·A e nada fica de fora. O momento não é conferido: a área de influência não é estaticamente exata em contorno
    /// irregular.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Duas_direcoes_em_contorno_em_L(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        var pts = new (double, double)[] { (0, 0), (7, 0), (7, 3), (3, 3), (3, 6), (0, 6) };
        var model = Model(p, pts.Select((a, i) => (a, pts[(i + 1) % pts.Length])));
        var (_, _, per, _, _, _) = Run(model, new LoadPanel(1, pts.Select(a => p.At(a.Item1, a.Item2)).ToList()), LoadDirection.LocalZ);
        Assert.Equal(6, per.Count);
        Assert.All(per.Values, v => Assert.True(v < 0));
    }

    /// <summary>
    /// Laje (casca) de 6 × 4 m com abertura de 2 × 1 m, pressão uniforme na normal, em qualquer plano: a soma das pressões
    /// das cascas vezes as áreas é q·(A − A_abertura), e o momento em torno do centroide da área líquida é nulo.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Laje_com_abertura_leva_a_pressao_da_area_liquida(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        var model = new StructuralModel();
        var outline = new[] { p.At(0, 0), p.At(6, 0), p.At(6, 4), p.At(0, 4) };
        var hole = new[] { p.At(1, 1), p.At(3, 1), p.At(3, 2), p.At(1, 2) };
        model.SetPlate(new Plate(1, outline, 0.12, Concrete, 0.25) { Openings = new[] { hole } });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, Q));
        var built = AnalysisModel.Build(model);
        var normal = PlaneGeometry.Normal(outline);
        var force = Vector3.Zero;
        var moment = Vector3.Zero;
        // Centroide da área líquida: (A·c − a·c_a)/(A − a).
        var (a0, a1) = (24.0, 2.0);
        var c = (Centroid(outline) * a0 - Centroid(hole) * a1) * (1 / (a0 - a1));
        foreach (var sp in built.Model.LoadCases[0].ShellPressures)
        {
            Assert.Equal(ShellLoadDirection.LocalZ, sp.Direction);
            var sh = sp.Shell;
            var local = PlaneGeometry.Normal(sh.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToList());
            var f = local * (sp.Value * sh.Area);
            var mid = Centroid(sh.Nodes.Select(n => new Vector3(n.X, n.Y, n.Z)).ToList());
            force += f;
            moment += Vector3.Cross(mid - c, f);
        }

        _out.WriteLine($"laje: F = {Vector3.Dot(force, normal):F4} (q·A = {Q * 22:F4}), |M| = {moment.Length:E3}");
        Near(Q * 22, Vector3.Dot(force, normal), relative: 1e-9);
        Assert.True(moment.Length <= 1e-9 * Math.Abs(Q) * 22 * 6, $"momento {moment.Length}");
    }

    /// <summary>
    /// Laje inclinada sobre quatro vigas com as coordenadas arredondadas a 0,1 mm, como a tela grava: a malha da laje
    /// precisa cair nas vigas (as vigas cortadas nos nós da malha, sem nó solto sobre barra) e toda a pressão chegar aos
    /// apoios. Antes do #955 a folga de 1e-6 deixava o pano de telhado inclinado sem carga; aqui a laje com casca.
    /// </summary>
    [Theory]
    [MemberData(nameof(Planes))]
    public void Laje_inclinada_com_nos_arredondados_leva_a_carga_aos_apoios(double yaw, double slope)
    {
        var p = Plane.Tilted(yaw, slope);
        static double R(double v) => Math.Round(v, 4);
        Vector3 At(double x, double y) { var v = p.At(x, y); return new Vector3(R(v.X), R(v.Y), R(v.Z)); }
        var corners = new[] { At(0, 0), At(6, 0), At(6, 4), At(0, 4) };
        var model = new StructuralModel();
        var nodes = corners.Select((c, i) => model.AddNode(i + 1, c.X, c.Y, c.Z)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[(i + 1) % 4], Beam, Concrete));
            model.AddSupport(Support.Pinned(nodes[i]));
        }

        model.SetPlate(new Plate(1, corners, 0.12, Concrete, 0.5));
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, Q));
        var built = AnalysisModel.Build(model);
        Assert.Empty(built.LostLoads);
        Assert.True(built.Model.Members.Count > 4, "as vigas não foram cortadas nos nós da malha");
        var issues = built.Model.Validate();
        Assert.DoesNotContain(issues, x => x.Diagnostic?.Code == "NO_SOBRE_BARRA" || x.Code == "NO_SOLTO");

        var result = LinearStaticAnalysis.Run(built.Model, built.Model.LoadCases[0]);
        var normal = PlaneGeometry.Normal(corners);
        var reaction = model.Supports.Aggregate(Vector3.Zero, (sum, s) =>
        {
            var r = result.Reaction(s.Node.Id);
            return sum + new Vector3(r.Fx, r.Fy, r.Fz);
        });
        var area = Vector3.Cross(corners[1] - corners[0], corners[3] - corners[0]).Length;
        _out.WriteLine($"reação na normal {Vector3.Dot(reaction, normal):F4}, q·A = {-Q * area:F4}");
        Near(-Q * area, Vector3.Dot(reaction, normal), relative: 1e-6);
    }
}
