using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Wind;

/// <summary>
/// Sorteio, como o das edificações (<see cref="WindRandomSweepTests"/>), para o vento fora do gerador principal da
/// ABNT NBR 6123:2023: barras isoladas (Tabela 26), torres reticuladas (Figura 15 e Tabela 30), muros e placas
/// (Tabela 23), coberturas isoladas (Tabelas 24 e 25) e vento dinâmico (9.4). Cada sorteio confere a soma das forças
/// contra um teto de mão, a simetria (vento oposto dá força oposta; torre quadrada igual a cada 90°) e a continuidade
/// (1 % a mais num dado muda a força pouco, fora dos degraus que a própria norma tem).
/// </summary>
public class WindOtherSweepTests
{
    private static readonly Nbr6123 Code = Nbr6123.Edition2023;
    private static readonly Material Steel = new("aço", 200e6, 0, 77e6);

    private static Section Box(double cy, double cz) =>
        Section.Plane("caixa", 1e-3, 1e-5) with { Bounds = new SectionBounds(-cy / 2, cy / 2, -cz / 2, cz / 2) };

    private static Member Bar(int id, Vector3 a, Vector3 b, Section s) =>
        new(id, new Node(2 * id, a.X, a.Y, a.Z), new Node(2 * id + 1, b.X, b.Y, b.Z), s, Steel);

    /// <summary>Resultante horizontal (kN) das cargas distribuídas de um caso de barras.</summary>
    private static Vector3 Sum(LoadCase c) => c.UniformLoads.Aggregate(Vector3.Zero, (s, l) => s + l.Direction switch
    {
        LoadDirection.GlobalX => new Vector3(l.Value * l.Member.Length, 0, 0),
        LoadDirection.GlobalY => new Vector3(0, l.Value * l.Member.Length, 0),
        LoadDirection.GlobalZ => new Vector3(0, 0, l.Value * l.Member.Length),
        _ => throw new NotSupportedException(l.Direction.ToString()),
    });

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(1, 60).Select(i => new object[] { i });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Isolated_bar(int seed)
    {
        var rnd = new Random(seed * 104729);
        var cy = 0.05 + rnd.NextDouble() * 0.3;
        var cz = 0.05 + rnd.NextDouble() * 0.3;
        var axis = new Vector3(rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1, rnd.NextDouble() * 2 - 1).Normalized();
        var length = 2 + rnd.NextDouble() * 10;
        var bar = Bar(1, new Vector3(0, 0, 3), new Vector3(0, 0, 3) + axis * length, Box(cy, cz));
        var d = rnd.NextDouble() * 360;
        Vector3 F(double dir) => Sum(MemberWindLoads.IsolatedBars("V", [bar], Code, _ => 1.0, dir).Case);

        var f = F(d);
        // Teto: o maior Ca da Tabela 26 (2,1 no retângulo de faces planas, com folga para a força lateral) na maior face.
        Assert.InRange(f.Length, 0, 2.5 * Math.Max(cy, cz) * length * Math.Sqrt(2));
        // Simetria: vento oposto, força oposta.
        var back = F(d + 180);
        Assert.Equal(-f.X, back.X, 1e-6 + 1e-3 * f.Length);
        Assert.Equal(-f.Y, back.Y, 1e-6 + 1e-3 * f.Length);
        // Continuidade em planta: 1° a mais muda a força em até 10 % do teto (sen²α e α da tabela variam devagar).
        var next = F(d + 1);
        Assert.InRange((next - f).Length, 0, 0.1 * 2.5 * Math.Max(cy, cz) * length + 1e-9);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Square_tower(int seed)
    {
        var rnd = new Random(seed * 7907);
        var w = 1 + rnd.NextDouble() * 3;
        var panel = 1 + rnd.NextDouble() * 2;
        var c = 0.04 + rnd.NextDouble() * 0.12;
        var s = Box(c, c);
        var corners = new[] { (0.0, 0.0), (w, 0.0), (w, w), (0.0, w) };
        var list = new List<Member>();
        var id = 1;
        for (var k = 0; k < 4; k++)
        {
            var (x0, y0) = corners[k];
            var (x1, y1) = corners[(k + 1) % 4];
            list.Add(Bar(id++, new(x0, y0, 0), new(x0, y0, 2 * panel), s));
            foreach (var z in new[] { 0, panel, 2 * panel }) list.Add(Bar(id++, new(x0, y0, z), new(x1, y1, z), s));
            list.Add(Bar(id++, new(x0, y0, 0), new(x1, y1, panel), s));
            list.Add(Bar(id++, new(x1, y1, panel), new(x0, y0, 2 * panel), s));
        }
        var d = rnd.NextDouble() * 360;
        MemberWindCase T(double dir) => MemberWindLoads.Tower("V", list, Code, TowerSection.Square, _ => 1.0, dir);

        var t = T(d);
        var f = Sum(t.Case);
        // Soma: Ca da Figura 15 vai até 4,0 (φ → 0) e Kα até 1,16 na diagonal.
        Assert.InRange(f.Length, 0.5 * t.ShadowArea, 4.0 * 1.16 * t.ShadowArea + 1e-9);
        // Simetria da torre quadrada: a 90° a mais a força tem o mesmo módulo, girada de 90°.
        var turned = Sum(T(d + 90).Case);
        Assert.Equal(f.Length, turned.Length, 1e-3 * f.Length);
        Assert.Equal(-f.Y, turned.X, 1e-3 * f.Length);
        Assert.Equal(f.X, turned.Y, 1e-3 * f.Length);
        // A força aponta para onde o vento sopra (dentro de 45°: Tabela 30 tem componente t).
        var wind = new Vector3(Math.Cos(d * Math.PI / 180), Math.Sin(d * Math.PI / 180), 0);
        Assert.True(Vector3.Dot(f, wind) > 0.7 * f.Length);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Wall_or_plate(int seed)
    {
        var rnd = new Random(seed * 6151);
        var h = 1 + rnd.NextDouble() * 4;
        var ratio = 1 + rnd.NextDouble() * 79;   // ℓ/ha de 1 a 80
        var gap = rnd.NextDouble() < 0.5 ? 0 : rnd.NextDouble() * h;
        var ends = rnd.NextDouble() < 0.3;
        var forces = Code.Coefficients.WallOrPlate(ratio * h, h, gap, ends);
        Assert.NotEmpty(forces);
        Assert.All(forces, x => Assert.InRange(x.Cf, 0.5, 2.5));
        // Continuidade: ℓ 1 % maior muda o Cf de cada caso em até 10 % (a tabela interpola entre linhas).
        var next = Code.Coefficients.WallOrPlate(ratio * h * 1.01, h, gap, ends);
        Assert.Equal(forces.Count, next.Count);
        foreach (var (a, b) in forces.Zip(next))
            Assert.InRange(Math.Abs(a.Cf - b.Cf), 0, 0.1 * a.Cf + 1e-9);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Isolated_roof(int seed)
    {
        var rnd = new Random(seed * 3571);
        var a = 6 + rnd.NextDouble() * 30;    // ao longo da geratriz (X)
        var b = 4 + rnd.NextDouble() * 16;    // vão (Y)
        var h = 3 + rnd.NextDouble() * 5;
        var gable = rnd.NextDouble() < 0.5;
        var theta = gable ? 5 + rnd.NextDouble() * 25 : rnd.NextDouble() * 30;
        var (qMax, gen, model) = Canopy(a, b, h, theta, gable);
        var area = a * b / Math.Cos(theta * Math.PI / 180);
        var rs = gen.Cases.Select(c => Resultant(model, c.Case)).ToList();
        Assert.All(rs, r => Assert.InRange(r.Length, 0, 3.5 * qMax * area));
        Assert.Contains(rs, r => r.Length > 0.05 * qMax * area);
        // Vento perpendicular à geratriz sempre tem caso (cobertura baixa usa a tabela com aviso, não fica sem levantamento).
        Assert.Contains(gen.Cases, c => c.Direction == 90);
        Assert.Contains(gen.Cases, c => c.Direction == 270);
        if (gable)
        {
            // Duas águas simétricas: em cada carregamento, 90° e 270° são espelhos em Y.
            var cases = gen.Cases.ToList();
            foreach (var loading in new[] { "carregamento 1", "carregamento 2" })
            {
                var at90 = rs[cases.FindIndex(c => c.Direction == 90 && c.Case.Name.EndsWith(loading, StringComparison.Ordinal))];
                var at270 = rs[cases.FindIndex(c => c.Direction == 270 && c.Case.Name.EndsWith(loading, StringComparison.Ordinal))];
                Assert.Equal(at90.Y, -at270.Y, 1e-6 + 1e-3 * at90.Length);
                Assert.Equal(at90.Z, at270.Z, 1e-6 + 1e-3 * at90.Length);
            }
        }
        // Continuidade em θ (1 % a mais), longe dos limites das tabelas.
        if (theta is > 1 and < 29)
        {
            var (_, g2, m2) = Canopy(a, b, h, theta * 1.01, gable);
            foreach (var (c1, c2) in gen.Cases.Zip(g2.Cases))
                Assert.InRange((Resultant(model, c1.Case) - Resultant(m2, c2.Case)).Length, 0, 0.1 * qMax * area + 1e-9);
        }
    }

    private static (double QMax, WindGeneration Gen, StructuralModel Model) Canopy(double a, double b, double h, double theta, bool gable)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, a, b, 0);
        var rise = Math.Tan(theta * Math.PI / 180);
        Vector3 P(double x, double y, double z) => new(x, y, z);
        if (gable)
        {
            var top = h + b / 2 * rise;
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, h), P(a, 0, h), P(a, b / 2, top), P(0, b / 2, top)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, b / 2, top), P(a, b / 2, top), P(a, b, h), P(0, b, h)]));
        }
        else
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, h), P(a, 0, h), P(a, b, h + b * rise), P(0, b, h + b * rise)]));
        var g = WindCaseGenerator.Generate(m, Code, 30, 1, TerrainCategory.III, null, 3, [0.0], [0, 90, 180, 270]);
        return (g.DynamicPressure, g, m);
    }

    private static Vector3 Resultant(StructuralModel m, LoadCase c) => c.PanelLoads.Aggregate(Vector3.Zero, (sum, l) =>
    {
        var o = m.FindLoadPanel(l.Panel)!.Outline;
        var dir = l.Direction switch
        {
            LoadDirection.LocalZ => PlaneGeometry.Normal(o),
            LoadDirection.GlobalX => new Vector3(1, 0, 0),
            LoadDirection.GlobalY => new Vector3(0, 1, 0),
            _ => throw new NotSupportedException(l.Direction.ToString()),
        };
        return sum + dir * (l.Value * PlaneGeometry.Area(o));
    });

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Dynamic_along_wind(int seed)
    {
        var rnd = new Random(seed * 2903);
        var w = 10 + rnd.NextDouble() * 30;
        var floors = 9 + rnd.Next(25);   // h ≥ 27 m: as Figuras 20 a 24 começam em 25 m
        var storey = 3 + rnd.NextDouble();
        var height = floors * storey;
        var f = 0.2 + rnd.NextDouble() * 0.8;
        var v0 = 30 + rnd.NextDouble() * 15;
        var m = new StructuralModel();
        var masses = new Dictionary<int, double>();
        var shape = new Dictionary<int, double>();
        var id = 0;
        for (var k = 0; k <= floors; k++)
            foreach (var (x, y) in new[] { (0.0, 0.0), (w, 0.0), (w, w), (0.0, w) })
            {
                m.AddNode(++id, x, y, k * storey);
                masses[id] = k == 0 ? 0 : 100;
                shape[id] = Math.Pow((double)k / floors, 1.5);
            }
        var dyn = new DynamicWind(Code);
        DynamicWindCase Run(double dir, double v) => dyn.AlongWindCase(m, dir, masses, shape, f, v, 1, 1, TerrainCategory.III, 0.01, 1.3);
        double Total(DynamicWindCase c, Func<NodalLoad, double> pick) => c.Case.NodalLoads.Sum(pick);

        var c0 = Run(0, v0);
        var fx = Total(c0, l => l.Fx);
        // Soma: força positiva no sentido do vento e menor que um teto de mão: média + flutuante com ξ, q no topo e
        // Ca·área inteira, folga 3 (a parcela flutuante pode superar a média no topo).
        Assert.True(fx > 0);
        Assert.InRange(fx, 0, 3 * (1 + c0.Xi) * 1.3 * c0.ReferencePressure * 4 * w * height);
        Assert.Equal(0, Total(c0, l => l.Fy), 1e-9);
        // Simetria: 180° dá a mesma força, com o sinal trocado.
        Assert.Equal(-fx, Total(Run(180, v0), l => l.Fx), 1e-6 * fx);
        // Planta quadrada: 90° dá a mesma força em Y.
        Assert.Equal(fx, Total(Run(90, v0), l => l.Fy), 1e-6 * fx);
        // Continuidade: V0 1 % maior aumenta a força, e no máximo ~2,1 % mais (cresce com V0² e ξ muda devagar).
        var up = Total(Run(0, v0 * 1.01), l => l.Fx);
        Assert.InRange(up / fx, 1.0, 1.035);
    }
}
