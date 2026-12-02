using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Mais problemas de R. C. Hibbeler, <i>Resistência dos Materiais</i>, 7ª ed., Pearson, 2010, conferidos com a resolução
/// comentada de S. R. D. dos Santos (2016): capítulo 4 (carga axial hiperestática, falta de ajuste e temperatura) e
/// capítulo 5 (torção hiperestática). Unidades kN e m. As páginas citadas são as da resolução. Os dados são
/// resumidos; o texto do livro e da resolução não está no repositório.
/// </summary>
public class HibbelerAxialTorsionTests
{
    private readonly ITestOutputHelper _out;

    public HibbelerAxialTorsionTests(ITestOutputHelper output) => _out = output;

    private void Check(string problem, string quantity, double book, double reacao, double relative = 0.002)
    {
        var error = (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{problem} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        Assert.True(Math.Abs(error) <= relative, $"{problem}, {quantity}: livro {book}, obtido {reacao}.");
    }

    private static Member Bar(StructuralModel m, Node a, Node b, double area, double e, double alpha = 0) =>
        m.AddMember(new Member(m.Members.Count + 1, a, b, Section.Plane("barra", area, 1e-9), new Material("material", e, 0, e / 2.6, alpha), MemberBehavior.Truss));

    private static double Circle(double d) => Math.PI * d * d / 4;

    private static double Ring(double outer, double inner) => Circle(outer) - Circle(inner);

    private static void Fix(StructuralModel m, Node n, bool ux, bool uz, bool ry = false) =>
        m.AddSupport(new Support(n, new[] { ux, false, uz, false, ry, false }));

    // ------------------------------------------------------------------ capítulo 4

    /// <summary>
    /// Duas peças em paralelo entre a base e a tampa rígida dividem a força na proporção de E·A. 4.33 (p. 135): tubo de
    /// aço (80/70 mm, 200 GPa) com núcleo de alumínio (70 mm, 68,9 GPa), 200 kN: Faço = 94,1 kN e Fal = 105,9 kN.
    /// 4.34 (p. 135): pilar de concreto de 300 × 300 mm (25 GPa) com quatro barras de 18 mm (200 GPa), 800 kN: σaço =
    /// 65,9 MPa e σconc = 8,24 MPa. 4.53 (p. 145): parafuso de aço de 10 mm em luva de bronze 20/10 mm (100 GPa),
    /// 20 kN: Faço = 8 kN e Fbr = 12 kN.
    /// </summary>
    [Fact]
    public void P4_pecas_em_paralelo()
    {
        (double First, double Second) Split(double a1, double e1, double a2, double e2, double load)
        {
            var m = StructuralModel.Plane();
            var bottom = m.AddPlaneNode(1, 0, 0);
            var top = m.AddPlaneNode(2, 0, 1);
            var b1 = Bar(m, bottom, top, a1, e1);
            var b2 = Bar(m, bottom, top, a2, e2);
            Fix(m, bottom, true, true);
            Fix(m, top, true, false);
            var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(top, Fz: -load)));
            return (Math.Abs(r.InternalForcesAt(b1.Id, 0.5).N), Math.Abs(r.InternalForcesAt(b2.Id, 0.5).N));
        }

        var (steel, aluminum) = Split(Ring(0.08, 0.07), 200e6, Circle(0.07), 68.9e6, 200);
        Check("4.33", "Faço (kN)", 94.1, steel, 0.002);
        Check("4.33", "Fal (kN)", 105.9, aluminum, 0.002);

        var rods = 4 * Circle(0.018);
        var concreteArea = 0.09 - rods;
        var (fs, fc) = Split(rods, 200e6, concreteArea, 25e6, 800);
        Check("4.34", "σaço (MPa)", 65.9, fs / rods / 1000, 0.002);
        Check("4.34", "σconc (MPa)", 8.24, fc / concreteArea / 1000, 0.002);

        var (bolt, sleeve) = Split(Circle(0.01), 200e6, Ring(0.02, 0.01), 100e6, 20);
        Check("4.53", "Faço (kN)", 8, bolt);
        Check("4.53", "Fbr (kN)", 12, sleeve);
    }

    /// <summary>
    /// 4.36 (p. 136): tubo de aço (raios 20/15 mm) entre paredes, 16 kN aplicados a 0,3 m de A num vão de 1 m:
    /// FA = 11,2 kN e FC = 4,8 kN. 4.39 (p. 138): dois cabos de aço de 12,5 mm² sustentam 7,5 kN, AB com 1250 mm e AC
    /// com 1252,5 mm (2,5 mm mais longo, entra como falta de ajuste): TAB = 6,251 kN e TAC = 1,249 kN.
    /// </summary>
    [Fact]
    public void P4_36_e_4_39_paredes_e_falta_de_ajuste()
    {
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, 0.3, 0);
        var c = m.AddPlaneNode(3, 1, 0);
        var area = Ring(0.04, 0.03);
        Bar(m, a, b, area, 200e6);
        Bar(m, b, c, area, 200e6);
        Fix(m, a, true, true);
        Fix(m, c, true, true);
        Fix(m, b, false, true);
        var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(b, Fx: -16)));
        Check("4.36", "FA (kN)", 11.2, Math.Abs(r.Reaction(1).Fx));
        Check("4.36", "FC (kN)", 4.8, Math.Abs(r.Reaction(3).Fx));

        var n = StructuralModel.Plane();
        var load = n.AddPlaneNode(1, 0, 0);
        // Os dois cabos saem do mesmo ponto; os topos ficam a 5 mm de cada lado (inclinação desprezível).
        var topB = n.AddPlaneNode(2, -0.005, 1.25);
        var topC = n.AddPlaneNode(3, 0.005, 1.25);
        var ab = Bar(n, load, topB, 12.5e-6, 200e6);
        var ac = Bar(n, load, topC, 12.5e-6, 200e6);
        Fix(n, topB, true, true);
        Fix(n, topC, true, true);
        Fix(n, load, true, false);
        var lc = new LoadCase("P").Add(new NodalLoad(load, Fz: -7.5)).Add(new MemberElongation(ac, 0.0025));
        var s = LinearStaticAnalysis.Run(n, lc);
        // AC tem 1252,5 mm de comprimento livre; com a geometria de 1250 mm a rigidez fica 0,2% maior.
        Check("4.39", "TAB (kN)", 6.251, s.InternalForcesAt(ab.Id, 0.5).N, 0.003);
        Check("4.39", "TAC (kN)", 1.249, s.InternalForcesAt(ac.Id, 0.5).N, 0.003);
    }

    /// <summary>
    /// Barras rígidas sobre tirantes. 4.50 (p. 143): viga rígida em três barras iguais a 0, d e 2d com P a d/2:
    /// σAB = 7P/(12A), σCD = P/(3A), σEF = P/(12A). 4.57 (p. 147): barra rígida vertical articulada na base A, hastes
    /// horizontais de alumínio de 25 mm (70 GPa) em C (a 0,3 m, comprimento 0,6 m) e E (a 0,9 m, comprimento 0,3 m),
    /// 10 kN a 0,6 m: FCD = 1,053 kN e FEF = 6,316 kN. 4.68 (p. 152): barra rígida de 3 m articulada em A com
    /// 90 kN/m, cabos de 36 mm² (200 GPa) do ponto C (a 2 m, 2 m acima) até B (a 1 m) e D (a 3 m): TBC = 45,28 kN e
    /// TCD = 135,84 kN.
    /// </summary>
    [Fact]
    public void P4_barras_rigidas_em_tirantes()
    {
        var rigid = new Material("rígido", 1e12, 0, 4e11);
        var beam = Section.Plane("rígida", 10, 10);

        {
            const double d = 1, hanger = 2, area = 1e-4, e = 200e6, p = 12;
            var m = StructuralModel.Plane();
            var bottom = new[] { m.AddPlaneNode(1, 0, 0), m.AddPlaneNode(2, d / 2, 0), m.AddPlaneNode(3, d, 0), m.AddPlaneNode(4, 2 * d, 0) };
            m.AddMember(new Member(1, bottom[0], bottom[1], beam, rigid));
            m.AddMember(new Member(2, bottom[1], bottom[2], beam, rigid));
            m.AddMember(new Member(3, bottom[2], bottom[3], beam, rigid));
            var hangers = new[] { bottom[0], bottom[2], bottom[3] }.Select((nd, i) =>
            {
                var top = m.AddPlaneNode(10 + i, nd.X, hanger);
                Fix(m, top, true, true);
                return Bar(m, nd, top, area, e);
            }).ToArray();
            Fix(m, bottom[0], true, false);
            var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(bottom[1], Fz: -p)));
            Check("4.50", "σAB·A/P", 7.0 / 12, r.InternalForcesAt(hangers[0].Id, 1).N / p);
            Check("4.50", "σCD·A/P", 1.0 / 3, r.InternalForcesAt(hangers[1].Id, 1).N / p);
            Check("4.50", "σEF·A/P", 1.0 / 12, r.InternalForcesAt(hangers[2].Id, 1).N / p);
        }

        {
            var m = StructuralModel.Plane();
            var nodes = new[] { 0, 0.3, 0.6, 0.9, 1.2 }.Select((z, i) => m.AddPlaneNode(i + 1, 0, z)).ToArray();
            for (var i = 0; i < 4; i++)
            {
                m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, rigid));
            }

            Fix(m, nodes[0], true, true);
            var d = m.AddPlaneNode(10, -0.6, 0.3);
            var f = m.AddPlaneNode(11, -0.3, 0.9);
            Fix(m, d, true, true);
            Fix(m, f, true, true);
            var cd = Bar(m, nodes[1], d, Circle(0.025), 70e6);
            var ef = Bar(m, nodes[3], f, Circle(0.025), 70e6);
            var r = LinearStaticAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(nodes[2], Fx: 10)));
            Check("4.57", "FCD (kN)", 1.053, Math.Abs(r.InternalForcesAt(cd.Id, 0.1).N), 0.003);
            Check("4.57", "FEF (kN)", 6.316, Math.Abs(r.InternalForcesAt(ef.Id, 0.1).N), 0.002);
        }

        {
            var m = StructuralModel.Plane();
            var nodes = new[] { 0.0, 1, 2, 3 }.Select((x, i) => m.AddPlaneNode(i + 1, x, 0)).ToArray();
            for (var i = 0; i < 3; i++)
            {
                m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], beam, rigid));
            }

            Fix(m, nodes[0], true, true);
            var c = m.AddPlaneNode(10, 2, 2);
            Fix(m, c, true, true);
            var bc = Bar(m, nodes[1], c, 36e-6, 200e6);
            var cd = Bar(m, nodes[3], c, 36e-6, 200e6);
            var lc = new LoadCase("w");
            foreach (var member in m.Members.Take(3))
            {
                lc.Add(new MemberDistributedLoad(member, LoadDirection.GlobalZ, -90, -90));
            }

            var r = LinearStaticAnalysis.Run(m, lc);
            Check("4.68", "TBC (kN)", 45.28, r.InternalForcesAt(bc.Id, 0.5).N, 0.002);
            Check("4.68", "TCD (kN)", 135.84, r.InternalForcesAt(cd.Id, 0.5).N, 0.002);
        }
    }

    /// <summary>
    /// Temperatura entre paredes rígidas. 4.79 (p. 158): aço (300 mm, 200 mm², 200 GPa, α = 12·10⁻⁶) e latão (300 mm,
    /// 450 mm², 100 GPa, α = 21·10⁻⁶) aquecidos 10 °C: F = 6,99 kN. 4.82 (p. 160): tubo de aço de 2,4 m entre colares
    /// com ΔT = 20 + 30x °C: σ = 134,4 MPa. 4.85 (p. 161): ΔT variando linearmente de TA a TB: F = αAE(TB − TA)/2 com a
    /// barra montada em TA (aqui TA = 0 e TB = 50 °C).
    /// </summary>
    [Fact]
    public void P4_temperatura_entre_paredes()
    {
        var m = StructuralModel.Plane();
        var a = m.AddPlaneNode(1, 0, 0);
        var b = m.AddPlaneNode(2, 0.3, 0);
        var c = m.AddPlaneNode(3, 0.6, 0);
        var steel = Bar(m, a, b, 200e-6, 200e6, 12e-6);
        var brass = Bar(m, b, c, 450e-6, 100e6, 21e-6);
        Fix(m, a, true, true);
        Fix(m, c, true, true);
        Fix(m, b, false, true);
        var r = LinearStaticAnalysis.Run(m, new LoadCase("ΔT").Add(new MemberTemperatureLoad(steel, 10)).Add(new MemberTemperatureLoad(brass, 10)));
        Check("4.79", "F (kN)", 6.99, Math.Abs(r.Reaction(1).Fx), 0.002);

        double Gradient(double start, double end, double length, double area)
        {
            var n = StructuralModel.Plane();
            var p = n.AddPlaneNode(1, 0, 0);
            var q = n.AddPlaneNode(2, length, 0);
            var tube = Bar(n, p, q, area, 200e6, 12e-6);
            Fix(n, p, true, true);
            Fix(n, q, true, true);
            var s = LinearStaticAnalysis.Run(n, new LoadCase("ΔT").Add(new MemberTemperatureLoad(tube, start, UniformAtEnd: end)));
            return Math.Abs(s.InternalForcesAt(tube.Id, length / 2).N);
        }

        Check("4.82", "σ (MPa)", 134.4, Gradient(20, 20 + 30 * 2.4, 2.4, 1e-3) / 1e-3 / 1000);
        Check("4.85", "F", 12e-6 * 1e-3 * 200e6 * 50 / 2, Gradient(0, 50, 3, 1e-3), 1e-6);
    }

    // ------------------------------------------------------------------ capítulo 5: torção hiperestática

    /// <summary>Eixo ao longo de x, engastado nas duas pontas, com trechos de diâmetros dados e G = 75 GPa.</summary>
    private sealed class Shaft
    {
        private const double G = 75e6;
        private readonly List<Member> _members = new();

        public Shaft(double[] stations, Func<double, double> diameter, int pieces = 1)
        {
            var xs = new List<double>();
            for (var i = 0; i + 1 < stations.Length; i++)
            {
                for (var k = 0; k < pieces; k++)
                {
                    xs.Add(stations[i] + (stations[i + 1] - stations[i]) * k / pieces);
                }
            }

            xs.Add(stations[^1]);
            Model = new StructuralModel();
            Nodes = xs.Select((x, i) => Model.AddNode(i + 1, x, 0, 0)).ToArray();
            var material = new Material("aço", 200e6, 0, G);
            for (var i = 0; i + 1 < Nodes.Length; i++)
            {
                var d = diameter((Nodes[i].X + Nodes[i + 1].X) / 2);
                var j = Math.PI * Math.Pow(d, 4) / 32;
                _members.Add(Model.AddMember(new Member(i + 1, Nodes[i], Nodes[i + 1], new Section("eixo", Circle(d), j / 2, j / 2, j), material)));
            }

            foreach (var n in Nodes)
            {
                var end = n == Nodes[0] || n == Nodes[^1];
                Model.AddSupport(new Support(n, new[] { true, true, true, end, true, true }));
            }
        }

        public StructuralModel Model { get; }

        public Node[] Nodes { get; }

        public LoadCase Load { get; } = new("T");

        public Shaft Torque(double x, double value)
        {
            Load.Add(new NodalLoad(Nodes.First(n => Math.Abs(n.X - x) < 1e-9), Mx: value));
            return this;
        }

        /// <summary>Torque distribuído t(x) entre x1 e x2, com as cargas nodais equivalentes (regra de Simpson em N·t).</summary>
        public Shaft Distributed(double x1, double x2, Func<double, double> t)
        {
            foreach (var m in _members.Where(m => m.Start.X >= x1 - 1e-12 && m.End.X <= x2 + 1e-12))
            {
                double a = m.Start.X, b = m.End.X, h = b - a, mid = (a + b) / 2;
                Load.Add(new NodalLoad(m.Start, Mx: h / 6 * (t(a) + 4 * 0.5 * t(mid))));
                Load.Add(new NodalLoad(m.End, Mx: h / 6 * (4 * 0.5 * t(mid) + t(b))));
            }

            return this;
        }

        public (double Start, double End) Reactions()
        {
            var r = LinearStaticAnalysis.Run(Model, Load);
            return (Math.Abs(r.Reaction(Nodes[0].Id).Mx), Math.Abs(r.Reaction(Nodes[^1].Id).Mx));
        }
    }

    /// <summary>
    /// 5.73 (p. 218): eixo de 50 mm biengastado, 300 N·m a 0,4 m num eixo de 1,2 m: TAC = 200 N·m, TCB = 100 N·m.
    /// 5.77 (p. 220): eixo de 40 mm, binário de 200 N·m a 0,4 m num eixo de 1 m: TA = 120 N·m, TB = 80 N·m. 5.76
    /// (p. 219): AC de 12 mm (125 mm) e CB de 25 mm (500 mm), 750 N·m a 325 mm de A: TA = 78,816 N·m e τmáx =
    /// 232,30 MPa. 5.83 (p. 223): AC de 10 mm (100 mm) e CB de 20 mm (400 mm) com 300 N·m/m ao longo de CB: TA = 12 N·m
    /// e TB = 108 N·m. 5.85 (p. 224): AB de 30 mm (1,2 m) com torque distribuído de 1500 N·m/m em A a zero em B e BC de
    /// 15 mm (0,96 m): TC = 21,74 N·m e TA = 878,26 N·m. 5.87 (p. 225): eixo uniforme com t = t0[1 + (x/L)²], x medido a
    /// partir de B (2t0 em A): TA = 3t0L/4 e TB = 7t0L/12. Torques em kN·m.
    /// </summary>
    [Fact]
    public void P5_torcao_hiperestatica()
    {
        var (a73, b73) = new Shaft(new[] { 0, 0.4, 1.2 }, _ => 0.05).Torque(0.4, 0.3).Reactions();
        Check("5.73", "TAC (N·m)", 200, a73 * 1000);
        Check("5.73", "TCB (N·m)", 100, b73 * 1000);

        var (a77, b77) = new Shaft(new[] { 0, 0.4, 1.0 }, _ => 0.04).Torque(0.4, 0.2).Reactions();
        Check("5.77", "TA (N·m)", 120, a77 * 1000);
        Check("5.77", "TB (N·m)", 80, b77 * 1000);

        var (a76, _) = new Shaft(new[] { 0, 0.125, 0.325, 0.625 }, x => x < 0.125 ? 0.012 : 0.025).Torque(0.325, 0.75).Reactions();
        Check("5.76", "TA (N·m)", 78.816, a76 * 1000, 0.002);
        Check("5.76", "τmáx (MPa)", 232.30, 16 * a76 / (Math.PI * Math.Pow(0.012, 3)) / 1000, 0.002);

        var (a83, b83) = new Shaft(new[] { 0, 0.1, 0.5 }, x => x < 0.1 ? 0.01 : 0.02, 20).Distributed(0.1, 0.5, _ => 0.3).Reactions();
        Check("5.83", "TA (N·m)", 12, a83 * 1000, 0.002);
        Check("5.83", "TB (N·m)", 108, b83 * 1000, 0.002);

        var (a85, c85) = new Shaft(new[] { 0, 1.2, 2.16 }, x => x < 1.2 ? 0.03 : 0.015, 40).Distributed(0, 1.2, x => 1.5 - 1.25 * x).Reactions();
        Check("5.85", "TA (N·m)", 878.26, a85 * 1000, 0.002);
        Check("5.85", "TC (N·m)", 21.74, c85 * 1000, 0.003);

        const double length = 2, t0 = 0.1;
        var (a87, b87) = new Shaft(new[] { 0, length }, _ => 0.05, 40).Distributed(0, length, x => t0 * (1 + (length - x) * (length - x) / (length * length))).Reactions();
        Check("5.87", "TA/(t0L)", 0.75, a87 / (t0 * length), 0.002);
        Check("5.87", "TB/(t0L)", 7.0 / 12, b87 / (t0 * length), 0.002);
    }
}
