using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de McKENZIE, W. M. C. <i>Examples in Structural Analysis</i>, 2ª ed., CRC Press, 2014
/// (o livro não entra no repositório): treliças (cap. 3), vigas (cap. 4), pórticos (cap. 5), método da rigidez
/// (cap. 7), análise plástica (cap. 8) e linhas de influência (cap. 9). Cada teste cita o exemplo e a página do
/// livro. O livro resolve à mão com coeficientes arredondados (u com duas casas, 0,333 no lugar de 1/3, distribuição
/// de momentos truncada); quando a diferença vem disso, o teste confere a solução exata da mesma conta e mostra o
/// valor impresso. Unidades: kN e m. Os exemplos sem EI numérico usam EI = 1 (o resultado sai multiplicado por EI).
/// </summary>
public partial class McKenzieExamplesTests
{
    private readonly ITestOutputHelper _out;

    public McKenzieExamplesTests(ITestOutputHelper output) => _out = output;

    private double Report(string example, string quantity, double book, double reacao)
    {
        var error = book == 0 ? reacao : (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{example} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        return error;
    }

    private void Check(string example, string quantity, double book, double reacao, double tolerance = 0.005, double absolute = 0)
    {
        var error = Report(example, quantity, book, reacao);
        Assert.True(Math.Abs(error) <= tolerance || Math.Abs(reacao - book) <= absolute,
            $"{example}, {quantity}: livro {book}, obtido {reacao} ({error:P2}).");
    }

    /// <summary>Material de módulo E (G para o cortante não entra: barras de Euler-Bernoulli).</summary>
    private static Material Mat(double e, double alpha = 0) => new("material", e, 0, 0, alpha);

    /// <summary>
    /// Seção plana. Sem área dada, a área é 10⁵·I (em m²): o encurtamento das barras fica desprezível, como no livro
    /// (axialmente rígidas), sem estragar o condicionamento da matriz.
    /// </summary>
    private static Section Sec(double inertia, double? area = null) => Section.Plane("seção", area ?? 1e5 * inertia, inertia);

    /// <summary>Pórtico plano com nós por coordenada e barras subdivididas.</summary>
    private sealed class Frame
    {
        private readonly Dictionary<(long, long), Node> _nodes = new();
        private int _node;
        private int _member;

        public StructuralModel Model { get; } = StructuralModel.Plane();

        public Node N(double x, double z)
        {
            var key = ((long)Math.Round(x * 1e6), (long)Math.Round(z * 1e6));
            if (!_nodes.TryGetValue(key, out var node))
            {
                node = Model.AddPlaneNode(++_node, x, z);
                _nodes[key] = node;
            }

            return node;
        }

        /// <summary>Barra de a até b em <paramref name="n"/> trechos; devolve os trechos em ordem.</summary>
        public List<Member> Bar(Node a, Node b, Section section, Material material, int n = 1, MemberBehavior behavior = MemberBehavior.Frame, EndConnection? atEnd = null)
        {
            var list = new List<Member>();
            var previous = a;
            for (var i = 1; i <= n; i++)
            {
                var next = i == n ? b : N(a.X + (b.X - a.X) * i / n, a.Z + (b.Z - a.Z) * i / n);
                list.Add(Model.AddMember(new Member(++_member, previous, next, section, material, behavior)
                {
                    ConnectionAtEnd = i == n && atEnd is not null ? atEnd : EndConnection.Rigid,
                }));
                previous = next;
            }

            return list;
        }

        public Member Truss(Node a, Node b, double area, double e) =>
            Bar(a, b, Section.Plane("barra", area, 1), Mat(e), 1, MemberBehavior.Truss)[0];
    }

    private static Support Fix(Node n, bool ux = false, bool uz = false, bool ry = false) =>
        new(n, new[] { ux, false, uz, false, ry, false });

    /// <summary>Momento fletor no ponto da barra subdividida a uma distância s do início.</summary>
    private static double MomentAt(AnalysisResult r, List<Member> bar, double s)
    {
        foreach (var m in bar)
        {
            if (s <= m.Length + 1e-9)
            {
                return r.InternalForcesAt(m.Id, Math.Max(0, s)).My;
            }

            s -= m.Length;
        }

        return r.InternalForcesAt(bar[^1].Id, bar[^1].Length).My;
    }

    private static LoadCase Uniform(LoadCase lc, IEnumerable<Member> bar, double value, LoadDirection direction = LoadDirection.GlobalZ, bool projected = false)
    {
        foreach (var m in bar)
        {
            lc.Add(new MemberUniformLoad(m, direction, value, projected));
        }

        return lc;
    }

    // ───────────────────────────── Capítulo 3: treliças ─────────────────────────────

    /// <summary>
    /// Exemplo 3.1 (p. 62): treliça de 4 painéis de 2 m e 2 m de altura (banzo de cima B–F, de baixo A–G), apoio fixo
    /// em A e rolete em G, 10 kN em C, D e E. Método das seções: F_DE = −20,0; F_EI = +7,07; F_HI = +15,0 kN.
    /// As diagonais que o corte não pega são escolhidas para a treliça ser estável; não mudam os esforços cortados.
    /// </summary>
    [Fact]
    public void Exemplo_3_1_trelica_metodo_das_secoes()
    {
        var f = new Frame();
        Node[] top = Enumerable.Range(0, 5).Select(i => f.N(2.0 * i, 2)).ToArray();
        Node[] bottom = Enumerable.Range(0, 5).Select(i => f.N(2.0 * i, 0)).ToArray();
        const double a = 1e-3, e = 2e8;
        var bars = new Dictionary<string, Member>();
        for (var i = 0; i < 4; i++)
        {
            bars[$"t{i}"] = f.Truss(top[i], top[i + 1], a, e);
            bars[$"b{i}"] = f.Truss(bottom[i], bottom[i + 1], a, e);
        }

        for (var i = 0; i < 5; i++)
        {
            f.Truss(bottom[i], top[i], a, e);
        }

        f.Truss(bottom[0], top[1], a, e);
        f.Truss(bottom[1], top[2], a, e);
        var ei = f.Truss(bottom[2], top[3], a, e);
        f.Truss(bottom[3], top[4], a, e);
        f.Model.AddSupport(Support.Pinned(bottom[0]));
        f.Model.AddSupport(Support.RollerZ(bottom[4]));
        var lc = new LoadCase("P");
        foreach (var n in new[] { top[1], top[2], top[3] })
        {
            lc.Add(new NodalLoad(n, Fz: -10));
        }

        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("3.1", "F_DE (kN)", -20.0, r.InternalForcesAt(bars["t2"].Id, 1).N, 1e-6);
        Check("3.1", "F_EI (kN)", 7.07, r.InternalForcesAt(ei.Id, 1).N, 0.002);
        Check("3.1", "F_HI (kN)", 15.0, r.InternalForcesAt(bars["b2"].Id, 1).N, 1e-6);
    }

    /// <summary>
    /// Exemplo 3.2 (p. 94): treliça plana ABC por coeficientes de tração, A(0; 0) fixo, B(4; 3), C(7; 0) com rolete;
    /// em B, 20 kN horizontal e 10 kN para baixo. Resultado: AB = +7,15; BC = −20,2; AC = +14,28 kN; reações
    /// |Ax| = 20, Az = −4,29, Cz = +14,28 kN.
    /// </summary>
    [Fact]
    public void Exemplo_3_2_trelica_plana_por_coeficientes_de_tracao()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(4, 3), c = f.N(7, 0);
        var ab = f.Truss(a, b, 1e-3, 2e8);
        var bc = f.Truss(b, c, 1e-3, 2e8);
        var ac = f.Truss(a, c, 1e-3, 2e8);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(c));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(b, Fx: 20, Fz: -10)));
        Check("3.2", "AB (kN)", 7.15, r.InternalForcesAt(ab.Id, 1).N, 0.002);
        Check("3.2", "BC (kN)", -20.2, r.InternalForcesAt(bc.Id, 1).N, 0.002);
        Check("3.2", "AC (kN)", 14.28, r.InternalForcesAt(ac.Id, 1).N, 0.002);
        Check("3.2", "|Ax| (kN)", 20.0, Math.Abs(r.Reaction(a.Id).Fx), 1e-6);
        Check("3.2", "Az (kN)", -4.29, r.Reaction(a.Id).Fz, 0.002);
        Check("3.2", "Cz (kN)", 14.28, r.Reaction(c.Id).Fz, 0.002);
    }

    /// <summary>
    /// Exemplo 3.3 (p. 95): treliça espacial com apoios fixos A(0; 20; 0), B(0; 0; 0), C(20; 10; 0) e nós D(10; 15; 10),
    /// E(10; 5; 10) (coordenadas tiradas da tabela de coeficientes do livro), 80 kN em X no nó E e 40 kN em Y no nó D.
    /// Resultado: BE = +60, CE = −60, DE = +40 kN, as outras barras zeradas; reações em B (−40; −20; −40) e em
    /// C (−40; −20; +40) kN.
    /// </summary>
    [Fact]
    public void Exemplo_3_3_trelica_espacial()
    {
        var model = new StructuralModel();
        var mat = Mat(2e8);
        var section = new Section("barra", 1e-3, 1, 1, 1);
        Node a = model.AddNode(1, 0, 20, 0), b = model.AddNode(2, 0, 0, 0), c = model.AddNode(3, 20, 10, 0);
        Node d = model.AddNode(4, 10, 15, 10), e = model.AddNode(5, 10, 5, 10);
        var id = 0;
        Member T(Node i, Node j) => model.AddMember(new Member(++id, i, j, section, mat, MemberBehavior.Truss));
        var members = new Dictionary<string, Member>
        {
            ["AD"] = T(a, d), ["AE"] = T(a, e), ["BE"] = T(b, e), ["CD"] = T(c, d), ["CE"] = T(c, e), ["DE"] = T(d, e),
        };
        foreach (var n in new[] { a, b, c })
        {
            model.AddSupport(Support.Fixed(n));
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(e, Fx: 80)).Add(new NodalLoad(d, Fy: 40)));
        var expected = new Dictionary<string, double> { ["AD"] = 0, ["AE"] = 0, ["BE"] = 60, ["CD"] = 0, ["CE"] = -60, ["DE"] = 40 };
        foreach (var (name, value) in expected)
        {
            Check("3.3", $"{name} (kN)", value, r.InternalForcesAt(members[name].Id, 1).N, 1e-9, 1e-6);
        }

        Check("3.3", "B, x (kN)", -40, r.Reaction(b.Id).Fx, 1e-6);
        Check("3.3", "B, y (kN)", -20, r.Reaction(b.Id).Fy, 1e-6);
        Check("3.3", "B, z (kN)", -40, r.Reaction(b.Id).Fz, 1e-6);
        Check("3.3", "C, z (kN)", 40, r.Reaction(c.Id).Fz, 1e-6);
    }

    /// <summary>Treliça ABCD dos exemplos 3.4 e 3.5: A(0; 0) fixo, B(4; 3), D(4; 0), C(7; 0) com rolete.</summary>
    private static (Frame F, Node A, Node B, Node C, Node D, Dictionary<string, Member> Bars) TrussABCD(double ea)
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(4, 3), c = f.N(7, 0), d = f.N(4, 0);
        var bars = new Dictionary<string, Member>
        {
            ["AB"] = f.Truss(a, b, 1, ea), ["BC"] = f.Truss(b, c, 1, ea), ["AD"] = f.Truss(a, d, 1, ea),
            ["DC"] = f.Truss(d, c, 1, ea), ["BD"] = f.Truss(b, d, 1, ea),
        };
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(c));
        return (f, a, b, c, d, bars);
    }

    /// <summary>
    /// Exemplo 3.4 (p. 116): a treliça ABCD com 10 kN para baixo e 20 kN horizontal em B, mesma rigidez AE em todas as
    /// barras. Carga unitária: deslocamento vertical de B = 101,01/AE, horizontal = 121,00/AE (resultante 157,62/AE a
    /// 50,15°) e vertical de D = 101,01/AE. O livro usa as forças u com duas casas; a conta exata (conferida também
    /// por uma montagem independente da matriz de rigidez da treliça) dá 100,900/AE, 120,318/AE e 100,900/AE.
    /// </summary>
    [Fact]
    public void Exemplo_3_4_deslocamentos_de_trelica_pela_carga_unitaria()
    {
        var t = TrussABCD(1);
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t.B, Fx: 20, Fz: -10)));
        Report("3.4", "δV em B (×AE), valor impresso", 101.01, -r.Displacement(t.B.Id).Uz);
        Report("3.4", "δH em B (×AE), valor impresso", 121.00, r.Displacement(t.B.Id).Ux);
        Report("3.4", "ângulo da resultante (°), valor impresso", 50.15, Math.Atan2(r.Displacement(t.B.Id).Ux, -r.Displacement(t.B.Id).Uz) * 180 / Math.PI);
        Check("3.4", "δV em B (×AE), conta exata", 100.900256, -r.Displacement(t.B.Id).Uz, 1e-6);
        Check("3.4", "δH em B (×AE), conta exata", 120.318049, r.Displacement(t.B.Id).Ux, 1e-6);
        Check("3.4", "δV em D (×AE), conta exata", 100.900256, -r.Displacement(t.D.Id).Uz, 1e-6);
    }

    /// <summary>
    /// Exemplo 3.5 (p. 120): a mesma treliça com AE = 100·10³ kN, BC 2 mm curta, CD 1,5 mm longa e AD e CD aquecidas
    /// de 5 °C (α = 12·10⁻⁶/°C), além das cargas do 3.4. Deslocamento vertical de D = 3,72 mm para baixo.
    /// </summary>
    [Fact]
    public void Exemplo_3_5_falta_de_ajuste_e_temperatura()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(4, 3), c = f.N(7, 0), d = f.N(4, 0);
        Member T(Node i, Node j) => f.Bar(i, j, Section.Plane("barra", 1, 1), Mat(1e5, 12e-6), 1, MemberBehavior.Truss)[0];
        T(a, b);
        var bc = T(b, c);
        var ad = T(a, d);
        var dc = T(d, c);
        T(b, d);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(c));
        var lc = new LoadCase("P, ajuste e temperatura")
            .Add(new NodalLoad(b, Fx: 20, Fz: -10))
            .Add(new MemberElongation(bc, -0.002))
            .Add(new MemberElongation(dc, 0.0015))
            .Add(new MemberTemperatureLoad(ad, 5))
            .Add(new MemberTemperatureLoad(dc, 5));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("3.5", "δV em D (mm)", 3.72, -r.Displacement(d.Id).Uz * 1000, 0.005);
    }

    /// <summary>
    /// Exemplo 3.6 (p. 135): quadrado de 3 m hiperestático (barras BC, CD, DA, AC, BD; A e B fixos), área de 175 mm²,
    /// E = 205 kN/mm², 10 kN para baixo em D. Resultado: BD = +7,91; AC = −6,23; BC = CD = +4,38; DA = −5,62 kN;
    /// VA = 4,38 e VB = 5,62 kN. O livro arredonda u = 0,71 (1/√2); a diferença de até 1% vem daí (BC exato:
    /// 10 − 7,888/√2 = 4,422 kN).
    /// </summary>
    [Fact]
    public void Exemplo_3_6_trelica_hiperestatica_1()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 3), c = f.N(3, 3), d = f.N(3, 0);
        const double area = 175e-6, e = 205e6;
        var bars = new Dictionary<string, Member>
        {
            ["BC"] = f.Truss(b, c, area, e), ["CD"] = f.Truss(c, d, area, e), ["DA"] = f.Truss(d, a, area, e),
            ["AC"] = f.Truss(a, c, area, e), ["BD"] = f.Truss(b, d, area, e),
        };
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(b));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(d, Fz: -10)));
        // Mesma conta do livro com u = 1/√2 exato: F_BD = −ΣPuL/Σu²L = (30√2 + 60)/(4,5 + 6√2).
        var s2 = Math.Sqrt(2);
        var fbd = (30 * s2 + 60) / (4.5 + 6 * s2);
        foreach (var (name, book, exact) in new[]
        {
            ("BD", 7.91, fbd), ("AC", -6.23, fbd - 10 * s2), ("BC", 4.38, 10 - fbd / s2), ("CD", 4.38, 10 - fbd / s2), ("DA", -5.62, -fbd / s2),
        })
        {
            Report("3.6", $"{name} (kN), valor impresso", book, r.InternalForcesAt(bars[name].Id, 1).N);
            Check("3.6", $"{name} (kN), u exato", exact, r.InternalForcesAt(bars[name].Id, 1).N, 1e-6);
        }

        Check("3.6", "VA (kN), u exato", 10 - fbd / s2, r.Reaction(a.Id).Fz, 1e-6);
        Check("3.6", "VB (kN), u exato", fbd / s2, r.Reaction(b.Id).Fz, 1e-6);
    }

    /// <summary>
    /// Exemplo 3.7 (p. 137): treliça de triângulos equiláteros de 3 m (base A, G, F, E; topo B, C, D), apoios fixos em
    /// A, G e E e rolete em F, 30 kN em B na direção da barra BG. Resultado: BG = −30 kN e todas as outras barras
    /// zeradas; VG = 25,98 kN, |HG| = 15,0 kN e as outras reações nulas.
    /// </summary>
    [Fact]
    public void Exemplo_3_7_trelica_hiperestatica_2()
    {
        var f = new Frame();
        var h = 3 * Math.Sin(Math.PI / 3);
        Node a = f.N(0, 0), g = f.N(3, 0), fn = f.N(6, 0), e = f.N(9, 0);
        Node b = f.N(1.5, h), c = f.N(4.5, h), d = f.N(7.5, h);
        const double area = 140e-6, mod = 205e6;
        var others = new List<Member>
        {
            f.Truss(a, b, area, mod), f.Truss(b, c, area, mod), f.Truss(c, d, area, mod), f.Truss(d, e, area, mod),
            f.Truss(d, fn, area, mod), f.Truss(c, fn, area, mod), f.Truss(c, g, area, mod),
        };
        var bg = f.Truss(b, g, area, mod);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(g));
        f.Model.AddSupport(Support.RollerZ(fn));
        f.Model.AddSupport(Support.Pinned(e));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(b, Fx: 15, Fz: -30 * Math.Sin(Math.PI / 3))));
        Check("3.7", "BG (kN)", -30.0, r.InternalForcesAt(bg.Id, 1).N, 1e-6);
        Assert.All(others, m => Assert.True(Math.Abs(r.InternalForcesAt(m.Id, 1).N) < 1e-6));
        Check("3.7", "VG (kN)", 25.98, r.Reaction(g.Id).Fz, 0.001);
        Check("3.7", "|HG| (kN)", 15.0, Math.Abs(r.Reaction(g.Id).Fx), 1e-6);
        Assert.True(Math.Abs(r.Reaction(fn.Id).Fz) < 1e-6);
    }

    // ───────────────────────────── Capítulo 4: vigas ─────────────────────────────

    /// <summary>Viga contínua no eixo x com trechos [x0, x1] de inércia dada, nós a cada <paramref name="step"/>.</summary>
    private static (Frame F, List<Member> Bar) Beam(IReadOnlyList<(double From, double To, double Inertia)> pieces, double step, double e = 1)
    {
        var f = new Frame();
        var bar = new List<Member>();
        foreach (var (from, to, inertia) in pieces)
        {
            var n = Math.Max(1, (int)Math.Round((to - from) / step));
            bar.AddRange(f.Bar(f.N(from, 0), f.N(to, 0), Sec(inertia), Mat(e), n));
        }

        return (f, bar);
    }

    private static IEnumerable<Member> Between(List<Member> bar, double from, double to) =>
        bar.Where(m => m.Start.X >= from - 1e-9 && m.End.X <= to + 1e-9);

    /// <summary>
    /// Exemplos 4.1 (p. 157), 4.2 (p. 167) e 4.3 (p. 169): vigas isostáticas. 4.1 — biapoiada de 3,6 m com 4 kN a cada
    /// 0,6 m: V = 10 kN, M = 10,2 kN·m a 1,5 m e 10,8 kN·m no meio. 4.2 — biapoiada de 3,6 m com 5 kN/m: M = 4,5; 8,1;
    /// 7,88 kN·m a 0,6; 1,8; 2,1 m e V = −1,5 kN a 2,1 m. 4.3 — balanço de 6 m com 6 kN/m e 15 kN a 3 m:
    /// MA = −153; VA = 51; MB = −27 kN·m; cortante em B de 33 e 18 kN.
    /// </summary>
    [Fact]
    public void Exemplos_4_1_a_4_3_vigas_isostaticas()
    {
        var (f1, b1) = Beam(new[] { (0.0, 3.6, 1.0) }, 0.1);
        f1.Model.AddSupport(Support.Pinned(f1.N(0, 0)));
        f1.Model.AddSupport(Support.RollerZ(f1.N(3.6, 0)));
        var lc1 = new LoadCase("P");
        for (var i = 1; i <= 5; i++)
        {
            lc1.Add(new NodalLoad(f1.N(0.6 * i, 0), Fz: -4));
        }

        var r1 = LinearStaticAnalysis.Run(f1.Model, lc1);
        Check("4.1", "VA (kN)", 10, r1.Reaction(f1.N(0, 0).Id).Fz, 1e-6);
        Check("4.1", "M a 1,5 m (kN·m)", 10.2, MomentAt(r1, b1, 1.5), 1e-6);
        Check("4.1", "M no meio (kN·m)", 10.8, MomentAt(r1, b1, 1.8), 1e-6);

        var (f2, b2) = Beam(new[] { (0.0, 3.6, 1.0) }, 0.3);
        f2.Model.AddSupport(Support.Pinned(f2.N(0, 0)));
        f2.Model.AddSupport(Support.RollerZ(f2.N(3.6, 0)));
        var r2 = LinearStaticAnalysis.Run(f2.Model, Uniform(new LoadCase("q"), b2, -5));
        Check("4.2", "M a 0,6 m (kN·m)", 4.5, MomentAt(r2, b2, 0.6), 1e-6);
        Check("4.2", "M a 1,8 m (kN·m)", 8.1, MomentAt(r2, b2, 1.8), 1e-6);
        Check("4.2", "M a 2,1 m (kN·m)", 7.88, MomentAt(r2, b2, 2.1), 0.001);
        Check("4.2", "|V| a 2,1 m (kN)", 1.5, Math.Abs(r2.InternalForcesAt(b2.First(m => m.Start.X >= 2.1 - 1e-9).Id, 0).Vz), 1e-6);

        var (f3, b3) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.5);
        f3.Model.AddSupport(Support.Fixed(f3.N(0, 0)));
        var lc3 = Uniform(new LoadCase("q"), b3, -6).Add(new NodalLoad(f3.N(3, 0), Fz: -15));
        var r3 = LinearStaticAnalysis.Run(f3.Model, lc3);
        Check("4.3", "MA (kN·m)", -153, MomentAt(r3, b3, 0), 1e-6);
        Check("4.3", "VA (kN)", 51, r3.Reaction(f3.N(0, 0).Id).Fz, 1e-6);
        Check("4.3", "MB (kN·m)", -27, MomentAt(r3, b3, 3), 1e-6);
        Check("4.3", "|V| antes de B (kN)", 33, Math.Abs(r3.InternalForcesAt(b3.Last(m => m.End.X <= 3 + 1e-9).Id, 0.5).Vz), 1e-6);
        Check("4.3", "|V| depois de B (kN)", 18, Math.Abs(r3.InternalForcesAt(b3.First(m => m.Start.X >= 3 - 1e-9).Id, 0).Vz), 1e-6);
    }

    /// <summary>
    /// Exemplos 4.4 (p. 184) e 4.5 (p. 186), método de Macaulay, EI = 1. 4.4 — biapoiada de 10 m com 5 kN a 2 m,
    /// 10 kN a 6 m e 8 kN a 9 m: VA = 8,8; VE = 14,2 kN; flecha no meio −305,5/EI; máxima −306/EI a 5,2 m.
    /// O livro arredonda a constante de integração do 4.4 (−93,265 em vez de −93,2).
    /// 4.5 — biapoiada de 6 m com 3 kN/m de 0 a 2 m, 5 kN/m de 2 a 6 m, 4 kN a 2 m e 6 kN a 4 m: VA = 16,33;
    /// VD = 19,67 kN; flecha máxima a 3,05 m, −114,36/EI (soma das parcelas impressas).
    /// </summary>
    [Fact]
    public void Exemplos_4_4_e_4_5_flechas_pelo_metodo_de_Macaulay()
    {
        var (f, bar) = Beam(new[] { (0.0, 10.0, 1.0) }, 0.05);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(10, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P")
            .Add(new NodalLoad(f.N(2, 0), Fz: -5)).Add(new NodalLoad(f.N(6, 0), Fz: -10)).Add(new NodalLoad(f.N(9, 0), Fz: -8)));
        Check("4.4", "VA (kN)", 8.8, r.Reaction(f.N(0, 0).Id).Fz, 1e-6);
        // O livro arredonda a constante de integração para −93,265; com os termos exatos ela é −93,2 e a flecha no
        // meio fica −305,167/EI.
        Report("4.4", "flecha no meio (×EI), valor impresso", -305.5, r.Displacement(f.N(5, 0).Id).Uz);
        Check("4.4", "flecha no meio (×EI), conta exata", 8.8 * 125 / 6 - 5 * 27 / 6.0 - 93.2 * 5, r.Displacement(f.N(5, 0).Id).Uz, 1e-6);
        var lowest = f.Model.Nodes.MinBy(n => r.Displacement(n.Id).Uz)!;
        Check("4.4", "flecha máxima (×EI)", -306, r.Displacement(lowest.Id).Uz, 0.002);
        Check("4.4", "posição da flecha máxima (m)", 5.2, lowest.X, 0.01);

        var (g, beam) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.05);
        g.Model.AddSupport(Support.Pinned(g.N(0, 0)));
        g.Model.AddSupport(Support.RollerZ(g.N(6, 0)));
        var lc = Uniform(new LoadCase("q"), Between(beam, 0, 2), -3);
        Uniform(lc, Between(beam, 2, 6), -5).Add(new NodalLoad(g.N(2, 0), Fz: -4)).Add(new NodalLoad(g.N(4, 0), Fz: -6));
        var s = LinearStaticAnalysis.Run(g.Model, lc);
        Check("4.5", "VA (kN)", 16.33, s.Reaction(g.N(0, 0).Id).Fz, 0.001);
        Check("4.5", "VD (kN)", 19.67, s.Reaction(g.N(6, 0).Id).Fz, 0.001);
        var low = g.Model.Nodes.MinBy(n => s.Displacement(n.Id).Uz)!;
        Check("4.5", "flecha máxima (×EI)", -114.36, s.Displacement(low.Id).Uz, 0.005);
        Check("4.5", "posição da flecha máxima (m)", 3.05, low.X, 0.02);
    }

    /// <summary>
    /// Exemplos 4.6 a 4.10 (p. 203 a 207), superposição. 4.6 — biapoiada de 6 m, 45 kN a 2 m e 5 kN/m: VA = 45; VC = 30;
    /// MB = 80. 4.7 — biapoiada de 8 m, 6 kN/m entre 2 e 6 m: MB = 24; M no meio = 36. 4.8 — apoios a 0 e 8 m, balanço
    /// até 10 m, 12 kN/m de 0 a 4 m, 20 kN a 6 m e 10 kN na ponta: VA = 38,5; VD = 39,5; MB = 58; MC = 39; MD = −20.
    /// 4.9 — balanço de 4 m, 8 kN/m e 30 kN a 3 m: VA = 62; MA = −154; MB = −4. 4.10 — apoios a 2 e 6 m numa viga de
    /// 0 a 7 m, 4 kN/m de 0 a 2 m, 15 kN a 4 m e 6 kN na ponta: VB = 16; VD = 13; MB = −8; MC = 8; MD = −6 (kN, kN·m).
    /// </summary>
    [Fact]
    public void Exemplos_4_6_a_4_10_superposicao()
    {
        AnalysisResult Solve(Frame f, LoadCase lc) => LinearStaticAnalysis.Run(f.Model, lc);

        var (f6, b6) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.5);
        f6.Model.AddSupport(Support.Pinned(f6.N(0, 0)));
        f6.Model.AddSupport(Support.RollerZ(f6.N(6, 0)));
        var r6 = Solve(f6, Uniform(new LoadCase("q"), b6, -5).Add(new NodalLoad(f6.N(2, 0), Fz: -45)));
        Check("4.6", "VA (kN)", 45, r6.Reaction(f6.N(0, 0).Id).Fz, 1e-6);
        Check("4.6", "VC (kN)", 30, r6.Reaction(f6.N(6, 0).Id).Fz, 1e-6);
        Check("4.6", "MB (kN·m)", 80, MomentAt(r6, b6, 2), 1e-6);

        var (f7, b7) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.5);
        f7.Model.AddSupport(Support.Pinned(f7.N(0, 0)));
        f7.Model.AddSupport(Support.RollerZ(f7.N(8, 0)));
        var r7 = Solve(f7, Uniform(new LoadCase("q"), Between(b7, 2, 6), -6));
        Check("4.7", "MB (kN·m)", 24, MomentAt(r7, b7, 2), 1e-6);
        Check("4.7", "M no meio (kN·m)", 36, MomentAt(r7, b7, 4), 1e-6);

        var (f8, b8) = Beam(new[] { (0.0, 10.0, 1.0) }, 0.5);
        f8.Model.AddSupport(Support.Pinned(f8.N(0, 0)));
        f8.Model.AddSupport(Support.RollerZ(f8.N(8, 0)));
        var r8 = Solve(f8, Uniform(new LoadCase("q"), Between(b8, 0, 4), -12).Add(new NodalLoad(f8.N(6, 0), Fz: -20)).Add(new NodalLoad(f8.N(10, 0), Fz: -10)));
        Check("4.8", "VA (kN)", 38.5, r8.Reaction(f8.N(0, 0).Id).Fz, 1e-6);
        Check("4.8", "VD (kN)", 39.5, r8.Reaction(f8.N(8, 0).Id).Fz, 1e-6);
        Check("4.8", "MB (kN·m)", 58, MomentAt(r8, b8, 4), 1e-6);
        Check("4.8", "MC (kN·m)", 39, MomentAt(r8, b8, 6), 1e-6);
        Check("4.8", "MD (kN·m)", -20, MomentAt(r8, b8, 8), 1e-6);

        var (f9, b9) = Beam(new[] { (0.0, 4.0, 1.0) }, 0.5);
        f9.Model.AddSupport(Support.Fixed(f9.N(0, 0)));
        var r9 = Solve(f9, Uniform(new LoadCase("q"), b9, -8).Add(new NodalLoad(f9.N(3, 0), Fz: -30)));
        Check("4.9", "VA (kN)", 62, r9.Reaction(f9.N(0, 0).Id).Fz, 1e-6);
        Check("4.9", "MA (kN·m)", -154, MomentAt(r9, b9, 0), 1e-6);
        Check("4.9", "MB (kN·m)", -4, MomentAt(r9, b9, 3), 1e-6);

        var (f10, b10) = Beam(new[] { (0.0, 7.0, 1.0) }, 0.5);
        f10.Model.AddSupport(Support.Pinned(f10.N(2, 0)));
        f10.Model.AddSupport(Support.RollerZ(f10.N(6, 0)));
        var r10 = Solve(f10, Uniform(new LoadCase("q"), Between(b10, 0, 2), -4).Add(new NodalLoad(f10.N(4, 0), Fz: -15)).Add(new NodalLoad(f10.N(7, 0), Fz: -6)));
        Check("4.10", "VB (kN)", 16, r10.Reaction(f10.N(2, 0).Id).Fz, 1e-6);
        Check("4.10", "VD (kN)", 13, r10.Reaction(f10.N(6, 0).Id).Fz, 1e-6);
        Check("4.10", "MB (kN·m)", -8, MomentAt(r10, b10, 2), 1e-6);
        Check("4.10", "MC (kN·m)", 8, MomentAt(r10, b10, 4), 1e-6);
        Check("4.10", "MD (kN·m)", -6, MomentAt(r10, b10, 6), 1e-6);
    }

    /// <summary>
    /// Exemplos 4.11 a 4.13 (p. 211 a 215), carga unitária: balanço de 4 m com 20 kN na ponta. 4.11 — EI constante:
    /// flecha 426,67/EI e rotação 160/EI. 4.12 — 1,5EI nos 2 m do engaste: 302,22/EI e 120/EI. 4.13 — I variando
    /// linearmente de 2I no engaste a I na ponta (uma barra de seção variável): 247,20/EI e 98,19/EI (com os logaritmos
    /// sem arredondar, 247,23/EI).
    /// </summary>
    [Fact]
    public void Exemplos_4_11_a_4_13_balanco_uniforme_em_degrau_e_variavel()
    {
        foreach (var (example, pieces, delta, theta) in new[]
        {
            ("4.11", new[] { (0.0, 4.0, 1.0) }, 426.67, 160.0),
            ("4.12", new[] { (0.0, 2.0, 1.5), (2.0, 4.0, 1.0) }, 302.22, 120.0),
        })
        {
            var (f, _) = Beam(pieces, 4);
            f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
            var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(4, 0), Fz: -20)));
            Check(example, "flecha (×EI)", delta, -r.Displacement(f.N(4, 0).Id).Uz, 1e-4);
            Check(example, "rotação (×EI)", theta, Math.Abs(r.Displacement(f.N(4, 0).Id).Ry), 1e-4);
        }

        var model = StructuralModel.Plane();
        Node a = model.AddPlaneNode(1, 0, 0), b = model.AddPlaneNode(2, 4, 0);
        model.AddMember(new Member(1, a, b, Sec(2), Mat(1)) { SectionAtEnd = Sec(1), InertiaVariation = InertiaVariation.Linear });
        model.AddSupport(Support.Fixed(a));
        var t = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: -20)));
        Check("4.13", "flecha (×EI)", 80 * ((32 - 64 + 16 * Math.Log(8)) - (8 - 32 + 16 * Math.Log(4))), -t.Displacement(2).Uz, 1e-6);
        Report("4.13", "flecha (×EI), valor impresso", 247.20, -t.Displacement(2).Uz);
        Check("4.13", "rotação (×EI)", 98.19, Math.Abs(t.Displacement(2).Ry), 1e-4);
    }

    /// <summary>
    /// Exemplo 4.14 (p. 216): viga biapoiada de 8 m, EI de 0 a 2 m e de 6 a 8 m e 2EI no meio, 15 kN a 2 m (B) e
    /// 6 kN/m de 2 a 6 m. Flecha em B = 153,5/EI. O livro usa 0,667 e 0,333 nos coeficientes; a conta exata dá 153,58.
    /// </summary>
    [Fact]
    public void Exemplo_4_14_biapoiada_de_inercia_variavel()
    {
        var (f, bar) = Beam(new[] { (0.0, 2.0, 1.0), (2.0, 6.0, 2.0), (6.0, 8.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(8, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 2, 6), -6).Add(new NodalLoad(f.N(2, 0), Fz: -15)));
        Check("4.14", "flecha em B (×EI)", 153.5, -r.Displacement(f.N(2, 0).Id).Uz, 0.002);
    }

    /// <summary>
    /// Exemplo 4.15 (p. 218): viga BCD (BC = 1,5 m, CD = 2 m; E = 10,5 kN/mm², I = 450·10⁶ mm⁴) presa em B por um
    /// tirante vertical de 1,5 m (E = 80 kN/mm², A = 300 mm²) e apoiada em C, 5 kN em D. Flecha em D = 5,48 mm
    /// (0,55 do tirante + 2,11 + 2,82 da viga).
    /// </summary>
    [Fact]
    public void Exemplo_4_15_viga_com_tirante()
    {
        var f = new Frame();
        Node a = f.N(0, -1.5), b = f.N(0, 0), c = f.N(1.5, 0), d = f.N(3.5, 0);
        var beam = Section.Plane("viga", 1, 450e-6);
        f.Bar(b, c, beam, Mat(10.5e6));
        f.Bar(c, d, beam, Mat(10.5e6));
        f.Truss(a, b, 300e-6, 80e6);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(c));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(d, Fz: -5)));
        Check("4.15", "flecha em D (mm)", 5.48, -r.Displacement(d.Id).Uz * 1000, 0.003);
        Check("4.15", "reação em C (kN)", 11.67, r.Reaction(c.Id).Fz, 0.001);
    }

    /// <summary>
    /// Exemplo 4.16 (p. 221): balanço de 6 m com 4 kN/m nos 2 m do engaste e 12 kN a 4 m; flecha na ponta = 477,05/EI
    /// pelos coeficientes arredondados do livro. Exata: P·a²(3L − a)/6 + w·a³(4L − a)/24 = 448 + 29,33 = 477,33/EI.
    /// </summary>
    [Fact]
    public void Exemplo_4_16_balanco_por_coeficientes()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 0, 2), -4).Add(new NodalLoad(f.N(4, 0), Fz: -12)));
        var tip = -r.Displacement(f.N(6, 0).Id).Uz;
        Report("4.16", "flecha na ponta (×EI), valor impresso", 477.05, tip);
        Check("4.16", "flecha na ponta (×EI), conta exata", 448 + 4 * 8 * 22 / 24.0, tip, 1e-6);
    }

    /// <summary>
    /// Exemplos 4.17 (p. 253) e 4.18 (p. 255), carga unitária em vigas hiperestáticas. 4.17 — engastada e apoiada de
    /// 6 m com 15 kN no meio: VC = 4,69; MA = −16,86; MB = 14,07; VA = 10,31 (exatos 4,6875; 16,875; 14,0625).
    /// 4.18 — viga de 8 m apoiada em A (0), B (3 m) e D (8 m), EI de A a B e 1,5EI de B a D, 8 kN/m em AB e 20 kN a
    /// 5,5 m: VB = 29,01; VA = 7,62; VD = 7,37; MB = −13,29; MC = 18,36 kN·m (o livro imprime MC com sinal trocado).
    /// O livro erra uma das áreas do diagrama: A4 = 0,5 × 5,0 × 22,5 = 56,25 kN·m², impressa como 52,25. A
    /// integração numérica independente de ∫Mm/EI e ∫m²/EI (regra dos trapézios com 800 001 pontos) dá
    /// VB = 29,537 kN; daí, pela estática, VA = 25,75 − 0,625·VB; VD = 18,25 − 0,375·VB; MB = 41,25 − 1,875·VB;
    /// MC = 45,625 − 0,9375·VB. O teste confere esses e mostra os do livro.
    /// </summary>
    [Fact]
    public void Exemplos_4_17_e_4_18_vigas_hiperestaticas_pela_carga_unitaria()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(6, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(3, 0), Fz: -15)));
        Check("4.17", "VC (kN)", 4.69, r.Reaction(f.N(6, 0).Id).Fz, 0.002);
        Check("4.17", "MA (kN·m)", -16.86, MomentAt(r, bar, 0), 0.002);
        Check("4.17", "MB (kN·m)", 14.07, MomentAt(r, bar, 3), 0.002);
        Check("4.17", "VA (kN)", 10.31, r.Reaction(f.N(0, 0).Id).Fz, 0.002);

        var (g, beam) = Beam(new[] { (0.0, 3.0, 1.0), (3.0, 8.0, 1.5) }, 0.25);
        g.Model.AddSupport(Support.Pinned(g.N(0, 0)));
        g.Model.AddSupport(Support.RollerZ(g.N(3, 0)));
        g.Model.AddSupport(Support.RollerZ(g.N(8, 0)));
        var s = LinearStaticAnalysis.Run(g.Model, Uniform(new LoadCase("q"), Between(beam, 0, 3), -8).Add(new NodalLoad(g.N(5.5, 0), Fz: -20)));
        const double vb = 29.53685;
        foreach (var (name, book, exact, value) in new[]
        {
            ("VB (kN)", 29.01, vb, s.Reaction(g.N(3, 0).Id).Fz),
            ("VA (kN)", 7.62, 25.75 - 0.625 * vb, s.Reaction(g.N(0, 0).Id).Fz),
            ("VD (kN)", 7.37, 18.25 - 0.375 * vb, s.Reaction(g.N(8, 0).Id).Fz),
            ("MB (kN·m)", -13.29, 41.25 - 1.875 * vb, MomentAt(s, beam, 3)),
            ("MC (kN·m)", 18.36, 45.625 - 0.9375 * vb, MomentAt(s, beam, 5.5)),
        })
        {
            Report("4.18", $"{name}, valor impresso", book, value);
            Check("4.18", $"{name}, conta corrigida", exact, value, 1e-4);
        }
    }

    /// <summary>
    /// Exemplos 4.19 (p. 272) e 4.20 (p. 275), distribuição de momentos. 4.19 — biengastada de 6 m com 20 kN a 2 m:
    /// MA = −17,78; MC = −8,89; VA = 14,81; VC = 5,19 kN; M sob a carga = 11,87 kN·m (exato 11,85). 4.20 — engastada e
    /// apoiada de 8 m com 10 kN/m: MA = −80 kN·m, VA = 50 e VB = 30 kN.
    /// </summary>
    [Fact]
    public void Exemplos_4_19_e_4_20_biengastada_e_engastada_apoiada()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        f.Model.AddSupport(Support.Fixed(f.N(6, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(2, 0), Fz: -20)));
        Check("4.19", "MA (kN·m)", -17.78, MomentAt(r, bar, 0), 0.001);
        Check("4.19", "MC (kN·m)", -8.89, MomentAt(r, bar, 6), 0.001);
        Check("4.19", "VA (kN)", 14.81, r.Reaction(f.N(0, 0).Id).Fz, 0.001);
        Check("4.19", "VC (kN)", 5.19, r.Reaction(f.N(6, 0).Id).Fz, 0.002);
        Check("4.19", "M sob a carga (kN·m)", 11.87, MomentAt(r, bar, 2), 0.002);

        var (g, beam) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.5);
        g.Model.AddSupport(Support.Fixed(g.N(0, 0)));
        g.Model.AddSupport(Support.RollerZ(g.N(8, 0)));
        var s = LinearStaticAnalysis.Run(g.Model, Uniform(new LoadCase("q"), beam, -10));
        Check("4.20", "MA (kN·m)", -80, MomentAt(s, beam, 0), 1e-6);
        Check("4.20", "VA (kN)", 50, s.Reaction(g.N(0, 0).Id).Fz, 1e-6);
        Check("4.20", "VB (kN)", 30, s.Reaction(g.N(8, 0).Id).Fz, 1e-6);
    }

    /// <summary>
    /// Exemplo 4.21 (p. 280): viga contínua de três vãos, engastada em A e apoiada em C, D e F; AC = 6 m (EI) com
    /// 10 kN a 2 m; CD = 8 m (2EI) com 10 kN/m; DF = 5 m (1,5EI) com 15 kN/m e 25 kN no meio. Distribuição de momentos
    /// (três ciclos): MA = 0,76; MC = −23,76; MD = −68,61 kN·m; VA = 2,58; VC = 41,81; VD = 109,33; VF = 36,28 kN.
    /// A distribuição parou cedo: o próprio livro diz que MD fica perto de 69,0; o valor exato é 69,12 (0,75%).
    /// </summary>
    [Fact]
    public void Exemplo_4_21_viga_continua_de_tres_vaos()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.0), (6.0, 14.0, 2.0), (14.0, 19.0, 1.5) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        foreach (var x in new[] { 6.0, 14.0, 19.0 })
        {
            f.Model.AddSupport(Support.RollerZ(f.N(x, 0)));
        }

        var lc = Uniform(new LoadCase("q"), Between(bar, 6, 14), -10);
        Uniform(lc, Between(bar, 14, 19), -15).Add(new NodalLoad(f.N(2, 0), Fz: -10)).Add(new NodalLoad(f.N(16.5, 0), Fz: -25));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("4.21", "MA (kN·m)", 0.76, MomentAt(r, bar, 0), 0.05, 0.05);
        Check("4.21", "MC (kN·m)", -23.76, MomentAt(r, bar, 6), 0.005);
        Check("4.21", "MD (kN·m)", -68.61, MomentAt(r, bar, 14), 0.01);
        Check("4.21", "VA (kN)", 2.58, r.Reaction(f.N(0, 0).Id).Fz, 0.02);
        Check("4.21", "VC (kN)", 41.81, r.Reaction(f.N(6, 0).Id).Fz, 0.005);
        Check("4.21", "VD (kN)", 109.33, r.Reaction(f.N(14, 0).Id).Fz, 0.01);
        Check("4.21", "VF (kN)", 36.28, r.Reaction(f.N(19, 0).Id).Fz, 0.01);
    }

    // ───────────────────────────── Capítulo 5: pórticos ─────────────────────────────

    /// <summary>
    /// Exemplo 5.1 (p. 319): pórtico assimétrico isostático, A(0; 0) com rolete, B(0; 4), C(5; 4), D(8; 0) fixo;
    /// 6 kN/m horizontal em AB, 12 kN em B e em C, 16 kN/m em BC e 16 kN horizontal em C. Resultado: HD = −40;
    /// VD = 46,5; VA = 57,5 kN; MB = −48,0; MC = −20,50 kN·m (tração por fora); máximo em BC de 16,61 kN·m a 2,84 m de
    /// B (exato: −48 + 45,5²/32 = 16,695, com x = 2,844 m); compressão de 61,2 kN em CD.
    /// </summary>
    [Fact]
    public void Exemplo_5_1_portico_isostatico_1()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(5, 4), d = f.N(8, 0);
        var mat = Mat(2e8);
        var ab = f.Bar(a, b, Sec(1e-4), mat, 4);
        var bc = f.Bar(b, c, Sec(1e-4), mat, 100);
        var cd = f.Bar(c, d, Sec(1e-4), mat, 5);
        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.Pinned(d));
        var lc = Uniform(new LoadCase("cargas"), ab, 6, LoadDirection.GlobalX);
        Uniform(lc, bc, -16).Add(new NodalLoad(b, Fz: -12)).Add(new NodalLoad(c, Fx: 16, Fz: -12));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("5.1", "HD (kN)", -40, r.Reaction(d.Id).Fx, 1e-6);
        Check("5.1", "VD (kN)", 46.5, r.Reaction(d.Id).Fz, 1e-6);
        Check("5.1", "VA (kN)", 57.5, r.Reaction(a.Id).Fz, 1e-6);
        Check("5.1", "|MB| (kN·m)", 48.0, Math.Abs(MomentAt(r, bc, 0)), 1e-6);
        Check("5.1", "|MC| (kN·m)", 20.5, Math.Abs(MomentAt(r, bc, 5)), 1e-6);
        var peak = Enumerable.Range(0, 501).Select(i => MomentAt(r, bc, i * 0.01)).Max();
        Report("5.1", "máximo em BC (kN·m), valor impresso (x = 2,84 m)", 16.61, peak);
        Check("5.1", "máximo em BC (kN·m), −48 + 45,5²/(2 × 16)", -48 + 45.5 * 45.5 / 32, peak, 1e-4);
        Check("5.1", "compressão em CD (kN)", -61.2, r.InternalForcesAt(cd[0].Id, 0).N, 1e-6);
        // Os dois momentos de canto tracionam o lado de fora: mesmo sinal, oposto ao do vão.
        Assert.True(MomentAt(r, bc, 0) * peak < 0 && MomentAt(r, bc, 5) * peak < 0);
    }

    /// <summary>
    /// Exemplo 5.2 (p. 323): pórtico de duas águas isostático com rótula na cumeeira D, apoios fixos em A(0; 1) e
    /// H(10; 0); C(0; 6), D(4; 8), E(7; 7), F(10; 6), B no meio de AC, G no meio de FH. Cargas: 12 kN/m na projeção
    /// horizontal de CD, 15 kN em C, 25 kN em D, 35 kN em E, 20 kN em F e, na horizontal, 12 kN em B, 8 kN em C, 5 kN
    /// em F e 8 kN em G. Resultado: VA = 64,07; |HA| = 4,30; VH = 78,93; |HH| = 37,30 kN; MB = 10,75; MC = 51,50;
    /// ME = 47,31; MF = 199,80; MG = 111,90 kN·m (todos com tração por fora). O livro arredonda HH para 37,30 kN no
    /// meio da conta; resolvendo as suas equações sem arredondar, |HA| = 4,324 e os momentos mudam até 0,6%.
    /// </summary>
    [Fact]
    public void Exemplo_5_2_portico_de_duas_aguas_triarticulado()
    {
        var f = new Frame();
        Node a = f.N(0, 1), b = f.N(0, 3.5), c = f.N(0, 6), d = f.N(4, 8), e = f.N(7, 7), fn = f.N(10, 6), g = f.N(10, 3), h = f.N(10, 0);
        var mat = Mat(2e8);
        var s = Sec(1e-4);
        var ab = f.Bar(a, b, s, mat);
        var bc = f.Bar(b, c, s, mat);
        var cd = f.Bar(c, d, s, mat, 4, atEnd: EndConnection.Pinned);
        var de = f.Bar(d, e, s, mat);
        var ef = f.Bar(e, fn, s, mat);
        var fg = f.Bar(fn, g, s, mat);
        var gh = f.Bar(g, h, s, mat);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(h));
        var lc = Uniform(new LoadCase("cargas"), cd, -12, LoadDirection.GlobalZ, projected: true)
            .Add(new NodalLoad(c, Fx: 8, Fz: -15)).Add(new NodalLoad(d, Fz: -25)).Add(new NodalLoad(e, Fz: -35))
            .Add(new NodalLoad(fn, Fx: 5, Fz: -20)).Add(new NodalLoad(b, Fx: 12)).Add(new NodalLoad(g, Fx: 8));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        // As equações do próprio livro, (3a) 752 − HH − 10·VH = 0 e (3b) 175 − 8·HH − 6·VH = 0, dão VH = 5841/74 e
        // HH = 752 − 10·VH; o livro segue com HH arredondado para 37,30, o que muda MB, MC e MF na 3ª casa.
        var vh = 5841.0 / 74;
        var hh = 752 - 10 * vh;
        var ha = -(33 + hh);
        foreach (var (name, book, exact, value) in new[]
        {
            ("VA (kN)", 64.07, 143 - vh, r.Reaction(a.Id).Fz),
            ("|HA| (kN)", 4.30, ha, Math.Abs(r.Reaction(a.Id).Fx)),
            ("VH (kN)", 78.93, vh, r.Reaction(h.Id).Fz),
            ("|HH| (kN)", 37.30, -hh, Math.Abs(r.Reaction(h.Id).Fx)),
            ("|MB| (kN·m)", 10.75, ha * 2.5, Math.Abs(MomentAt(r, ab, ab.Sum(m => m.Length)))),
            ("|MC| (kN·m)", 51.50, ha * 5 + 12 * 2.5, Math.Abs(MomentAt(r, bc, bc.Sum(m => m.Length)))),
            ("|ME| (kN·m)", 47.31, -(-60 + 5 + 32 + hh * 7 + vh * 3), Math.Abs(MomentAt(r, de, de.Sum(m => m.Length)))),
            ("|MF| (kN·m)", 199.80, -(24 + hh * 6), Math.Abs(MomentAt(r, fg, 0))),
            ("|MG| (kN·m)", 111.90, -hh * 3, Math.Abs(MomentAt(r, gh, 0))),
        })
        {
            Report("5.2", $"{name}, valor impresso", book, value);
            Check("5.2", $"{name}, equações do livro sem arredondar", exact, value, 1e-6);
        }

        Assert.True(Math.Abs(MomentAt(r, cd, cd.Sum(m => m.Length))) < 1e-6);
    }

    /// <summary>
    /// Exemplo 5.3 (p. 344): pórtico de duas águas assimétrico, rotulado em A(0; 0) e E(8; 0); B(0; 4), C(2; 7), D(8; 4);
    /// EI em AB, BC e DE e 1,5EI em CD, EI = 20·10³ kN·m², barras axialmente rígidas; 10 kN/m na projeção horizontal
    /// de BD e 15 kN horizontal em D para dentro. (i) HA = 12,33; VA = 47,5; HE = 2,67; VE = 32,5 kN; MB = −49,32;
    /// MC = −11,31; MD = 10,68 kN·m. (ii) Com o apoio A deslocado 15 mm para fora: HA = 11,30 kN e MB = 45,20 kN·m.
    /// </summary>
    [Fact]
    public void Exemplo_5_3_portico_hiperestatico_pela_carga_unitaria()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(2, 7), d = f.N(8, 4), e = f.N(8, 0);
        var mat = Mat(20e3);
        var ab = f.Bar(a, b, Sec(1), mat, 4);
        var bc = f.Bar(b, c, Sec(1), mat, 4);
        var cd = f.Bar(c, d, Sec(1.5), mat, 8);
        var de = f.Bar(d, e, Sec(1), mat, 4);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(e));
        var lc = Uniform(new LoadCase("cargas"), bc, -10, LoadDirection.GlobalZ, true);
        Uniform(lc, cd, -10, LoadDirection.GlobalZ, true).Add(new NodalLoad(d, Fx: -15));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("5.3", "HA (kN)", 12.33, r.Reaction(a.Id).Fx, 0.002);
        Check("5.3", "VA (kN)", 47.5, r.Reaction(a.Id).Fz, 1e-6);
        Check("5.3", "HE (kN)", 2.67, r.Reaction(e.Id).Fx, 0.01);
        Check("5.3", "VE (kN)", 32.5, r.Reaction(e.Id).Fz, 1e-6);
        Check("5.3", "|MB| (kN·m)", 49.32, Math.Abs(MomentAt(r, bc, 0)), 0.002);
        Check("5.3", "|MC| (kN·m)", 11.31, Math.Abs(MomentAt(r, cd, 0)), 0.01);
        Check("5.3", "|MD| (kN·m)", 10.68, Math.Abs(MomentAt(r, de, 0)), 0.005);
        Assert.True(MomentAt(r, bc, 0) * MomentAt(r, de, 0) < 0);

        var moved = LinearStaticAnalysis.Run(f.Model, lc.Add(new SupportDisplacement(a, Ux: -0.015)));
        Check("5.3 (ii)", "HA (kN)", 11.30, moved.Reaction(a.Id).Fx, 0.003);
        Check("5.3 (ii)", "|MB| (kN·m)", 45.20, Math.Abs(MomentAt(moved, bc, 0)), 0.003);
    }

    /// <summary>
    /// Exemplo 5.4 (p. 370): pórtico de dois vãos sem deslocamento lateral, rotulado em A(0; 6), D(4; 2) e E(10; 0);
    /// B(4; 6), C(10; 6); EI em AB e BD, 1,5EI em BC e CE, EI = 102,5·10³ kN·m², axialmente rígido; 16 kN no meio de
    /// AB, 20 kN a 4 m de B em BC, 6 kN/m horizontal em CE (para fora) e recalques de 3 mm em D e 2 mm em E.
    /// Distribuição de momentos: MBA = 34,96; MBD = 10,65; MBC = 24,31; MCB = 37,08 kN·m; HA = 21,52; HD = 2,66;
    /// HE = 11,82; VA = 16,74; VD = −4,31; VE = 23,57 kN.
    /// </summary>
    [Fact]
    public void Exemplo_5_4_portico_sem_deslocamento_lateral_com_recalques()
    {
        var f = new Frame();
        Node a = f.N(0, 6), b = f.N(4, 6), c = f.N(10, 6), d = f.N(4, 2), e = f.N(10, 0);
        var mat = Mat(102.5e3);
        var ab = f.Bar(a, b, Sec(1), mat, 4);
        var bc = f.Bar(b, c, Sec(1.5), mat, 6);
        var bd = f.Bar(b, d, Sec(1), mat, 4);
        var ce = f.Bar(c, e, Sec(1.5), mat, 6);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(d));
        f.Model.AddSupport(Support.Pinned(e));
        var lc = Uniform(new LoadCase("cargas"), ce, -6, LoadDirection.GlobalX)
            .Add(new NodalLoad(f.N(2, 6), Fz: -16)).Add(new NodalLoad(f.N(8, 6), Fz: -20))
            .Add(new SupportDisplacement(d, Uz: -0.003)).Add(new SupportDisplacement(e, Uz: -0.002));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("5.4", "|MBA| (kN·m)", 34.96, Math.Abs(MomentAt(r, ab, 4)), 0.005);
        Check("5.4", "|MBD| (kN·m)", 10.65, Math.Abs(MomentAt(r, bd, 0)), 0.01);
        Check("5.4", "|MBC| (kN·m)", 24.31, Math.Abs(MomentAt(r, bc, 0)), 0.005);
        Check("5.4", "|MCB| (kN·m)", 37.08, Math.Abs(MomentAt(r, bc, 6)), 0.005);
        Check("5.4", "HA (kN)", 21.52, r.Reaction(a.Id).Fx, 0.005);
        Check("5.4", "HD (kN)", 2.66, r.Reaction(d.Id).Fx, 0.01);
        Check("5.4", "HE (kN)", 11.82, r.Reaction(e.Id).Fx, 0.005);
        Check("5.4", "VA (kN)", 16.74, r.Reaction(a.Id).Fz, 0.005);
        Check("5.4", "VD (kN)", -4.31, r.Reaction(d.Id).Fz, 0.01);
        Check("5.4", "VE (kN)", 23.57, r.Reaction(e.Id).Fz, 0.005);
    }

    /// <summary>
    /// Exemplo 5.5 (p. 417): pórtico com deslocamento lateral, engastado em A(0; 0), rotulado em H(9; 0) (recalque de
    /// 3 mm) e com rolete vertical em F(13; 4); B(3; 4), C(6; 4), D(9; 4), E(10; 4), G(9; 2); EI em AB, DF e DH e 2EI em
    /// BD, EI = 10·10³ kN·m², axialmente rígido; 10 kN horizontal em B, 8 kN/m e 12 kN no meio de BD, 12 kN em E e
    /// 6 kN horizontal em G. Distribuição de momentos com deslocamento lateral: MA = −36,43; MB = 24,37; em D,
    /// 57,63 (BD), 40,59 e 17,04 kN·m; HA = −2,96; VA = 16,35; VF = −1,26 kN; máximo em BD de 41,03 kN·m.
    /// Distribuição de momentos com valores arredondados: tolerância de 1%.
    /// </summary>
    [Fact]
    public void Exemplo_5_5_portico_com_deslocamento_lateral()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(3, 4), c = f.N(6, 4), d = f.N(9, 4), e = f.N(10, 4), fn = f.N(13, 4), g = f.N(9, 2), h = f.N(9, 0);
        var mat = Mat(10e3);
        var ab = f.Bar(a, b, Sec(1), mat, 5);
        var bd = f.Bar(b, c, Sec(2), mat, 30);
        bd.AddRange(f.Bar(c, d, Sec(2), mat, 30));
        var df = f.Bar(d, e, Sec(1), mat, 2);
        df.AddRange(f.Bar(e, fn, Sec(1), mat, 6));
        var dh = f.Bar(d, g, Sec(1), mat, 2);
        dh.AddRange(f.Bar(g, h, Sec(1), mat, 2));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(h));
        f.Model.AddSupport(Support.RollerZ(fn));
        var lc = Uniform(new LoadCase("cargas"), bd, -8)
            .Add(new NodalLoad(b, Fx: 10)).Add(new NodalLoad(c, Fz: -12)).Add(new NodalLoad(e, Fz: -12)).Add(new NodalLoad(g, Fx: 6))
            .Add(new SupportDisplacement(h, Uz: -0.003));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("5.5", "|MA| (kN·m)", 36.43, Math.Abs(MomentAt(r, ab, 0)), 0.01);
        Check("5.5", "|MB| (kN·m)", 24.37, Math.Abs(MomentAt(r, bd, 0)), 0.005);
        Check("5.5", "|MD| em BD (kN·m)", 57.63, Math.Abs(MomentAt(r, bd, 6)), 0.01);
        Check("5.5", "|MD| em DH (kN·m)", 40.59, Math.Abs(MomentAt(r, dh, 0)), 0.01);
        Check("5.5", "|MD| em DF (kN·m)", 17.04, Math.Abs(MomentAt(r, df, 0)), 0.01);
        Check("5.5", "HA (kN)", -2.96, r.Reaction(a.Id).Fx, 0.03);
        Check("5.5", "VA (kN)", 16.35, r.Reaction(a.Id).Fz, 0.01);
        Check("5.5", "VF (kN)", -1.26, r.Reaction(fn.Id).Fz, 0.03);
        var peak = Enumerable.Range(0, 601).Select(i => MomentAt(r, bd, i * 0.01)).Max();
        Check("5.5", "máximo em BD (kN·m)", 41.03, peak, 0.01);
    }

    // ───────────────────────────── Capítulo 7: método da rigidez ─────────────────────────────

    /// <summary>
    /// Exemplo 7.1 (p. 531): viga de dois vãos de 6 m engastada em A e C e apoiada em B, 24 kN/m em AB e 24 kN no meio
    /// de BC, axialmente rígida. O livro imprime MA = −85,70; MB = 45,0; MC = 4,30 kN·m; VA = 78,85; VB = 84,0;
    /// VC = 5,15 kN, com os coeficientes de rigidez arredondados (0,67 e 0,34 em vez de 2/3 e 1/3). A conta exata
    /// (θB = −40,5/EI) dá MA = −85,5; MB = 45,0; MC = 4,5 kN·m; VA = 78,75; VB = 84,0; VC = 5,25 kN.
    /// </summary>
    [Fact]
    public void Exemplo_7_1_viga_de_dois_vaos_pelo_metodo_da_rigidez()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.0), (6.0, 12.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(6, 0)));
        f.Model.AddSupport(Support.Fixed(f.N(12, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 0, 6), -24).Add(new NodalLoad(f.N(9, 0), Fz: -24)));
        foreach (var (name, book, exact, value) in new[]
        {
            ("|MA| (kN·m)", 85.70, 85.5, Math.Abs(MomentAt(r, bar, 0))),
            ("|MB| (kN·m)", 45.0, 45.0, Math.Abs(MomentAt(r, bar, 6))),
            ("|MC| (kN·m)", 4.30, 4.5, Math.Abs(MomentAt(r, bar, 12))),
            ("VA (kN)", 78.85, 78.75, r.Reaction(f.N(0, 0).Id).Fz),
            ("VB (kN)", 84.0, 84.0, r.Reaction(f.N(6, 0).Id).Fz),
            ("VC (kN)", 5.15, 5.25, r.Reaction(f.N(12, 0).Id).Fz),
        })
        {
            Report("7.1", $"{name}, valor impresso", book, value);
            Check("7.1", $"{name}, conta exata", exact, value, 1e-6);
        }
    }

    /// <summary>
    /// Exemplo 7.2 (p. 537): pórtico ABCD engastado em A(0; 3) e D(4; 5), B(0; 0), C(4; 0); 2EI em AB, EI em BC, 3EI
    /// em CD, axialmente rígido; 5 kN horizontal no meio de AB, 3 kN/m em BC e 2 kN horizontal em C. O livro, com os
    /// coeficientes arredondados, dá MA = 8,77 kN·m; HA = 7,12; VA = 6,85 kN; MD = 0,98 kN·m; VD = 5,15; HD = 0,14 kN.
    /// Os arredondamentos pesam nos valores pequenos (MD e HD): tolerância absoluta de 0,03 kN·m e 0,01 kN nesses.
    /// </summary>
    [Fact]
    public void Exemplo_7_2_portico_pelo_metodo_da_rigidez()
    {
        var f = new Frame();
        Node a = f.N(0, 3), b = f.N(0, 0), c = f.N(4, 0), d = f.N(4, 5);
        var mat = Mat(1);
        var ab = f.Bar(a, b, Sec(2), mat, 2);
        var bc = f.Bar(b, c, Sec(1), mat, 4);
        var cd = f.Bar(c, d, Sec(3), mat, 5);
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Fixed(d));
        var lc = Uniform(new LoadCase("cargas"), bc, -3).Add(new NodalLoad(f.N(0, 1.5), Fx: 5)).Add(new NodalLoad(c, Fx: 2));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("7.2", "|MA| (kN·m)", 8.77, Math.Abs(MomentAt(r, ab, 0)), 0.01);
        Check("7.2", "|HA| (kN)", 7.12, Math.Abs(r.Reaction(a.Id).Fx), 0.01);
        Check("7.2", "VA (kN)", 6.85, Math.Abs(r.Reaction(a.Id).Fz), 0.01);
        Check("7.2", "|MD| (kN·m)", 0.98, Math.Abs(MomentAt(r, cd, 5)), 0.01, 0.03);
        Check("7.2", "VD (kN)", 5.15, Math.Abs(r.Reaction(d.Id).Fz), 0.01);
        Check("7.2", "|HD| (kN)", 0.14, Math.Abs(r.Reaction(d.Id).Fx), 0.01, 0.01);
    }

    // ───────────────────────────── Capítulo 8: análise plástica ─────────────────────────────

    /// <summary>
    /// Fator de colapso por rótulas plásticas evento a evento: rótulas de momento rígido-plásticas nas duas pontas de
    /// cada trecho (o mais fraco governa nos nós), com o momento de plastificação de cada trecho.
    /// </summary>
    private double Collapse(Frame f, LoadCase pattern, Func<Member, double> plasticMoment, Node control, int component)
    {
        // Rótulas em todas as pontas de barra que chegam a cada nó, menos a da barra mais forte quando o nó gira
        // livre: com todas as pontas rotuladas, o nó ficaria solto (um mecanismo trivial, sem trabalho).
        var hinges = new List<PlasticHinge>();
        var supported = f.Model.Supports.Where(x => x.Fixes[4]).Select(x => x.Node.Id).ToHashSet();
        foreach (var node in f.Model.Nodes)
        {
            var ends = f.Model.Members
                .SelectMany(m => new[] { (m, MemberEnd.Start, m.Start), (m, MemberEnd.End, m.End) })
                .Where(e => e.Item3.Id == node.Id)
                .Select(e => (Member: e.m, End: e.Item2))
                .OrderBy(e => plasticMoment(e.Member))
                .ToList();
            var count = supported.Contains(node.Id) ? ends.Count : ends.Count - 1;
            hinges.AddRange(ends.Take(count).Select(e => new PlasticHinge(e.Member, e.End, HingeComponent.MomentY, new[] { (0.0, plasticMoment(e.Member)) })));
        }

        var steps = PushoverAnalysis.Run(f.Model, pattern, hinges, new PushoverOptions
        {
            ControlNode = control, ControlComponent = component, TargetDisplacement = component == 2 ? -5 : 5, MaxEvents = 5000,
        });
        return steps.Max(s => s.LoadFactor);
    }

    /// <summary>
    /// Exemplos 8.1 a 8.3 (p. 599 a 601), vigas pelo método estático. 8.1 — biengastada de 8 m, 40 kN/m com fator 1,7:
    /// Mpl = 68·8²/16 = 272 kN·m. 8.2 — engastada e apoiada de 6 m com 24 kN a 4 m do engaste: Mpl = 24 kN·m.
    /// 8.3 — engastada e apoiada com carga uniforme: Mpl = 0,0858·w·L², rótula a 0,414L do apoio (aqui L = 6 m e
    /// w = 10 kN/m). O teste usa esses Mpl e confere que o colapso acontece com o fator de carga 1.
    /// </summary>
    [Fact]
    public void Exemplos_8_1_a_8_3_colapso_plastico_de_vigas()
    {
        var (f1, b1) = Beam(new[] { (0.0, 8.0, 1e-4) }, 0.1, 2e8);
        f1.Model.AddSupport(Support.Fixed(f1.N(0, 0)));
        f1.Model.AddSupport(Support.Fixed(f1.N(8, 0)));
        Check("8.1", "fator de colapso com Mpl = 272 kN·m", 1.0,
            Collapse(f1, Uniform(new LoadCase("q"), b1, -68), _ => 272, f1.N(4, 0), 2), 0.002);

        var (f2, _) = Beam(new[] { (0.0, 6.0, 1e-4) }, 0.5, 2e8);
        f2.Model.AddSupport(Support.Fixed(f2.N(0, 0)));
        f2.Model.AddSupport(Support.RollerZ(f2.N(6, 0)));
        Check("8.2", "fator de colapso com Mpl = 24 kN·m", 1.0,
            Collapse(f2, new LoadCase("P").Add(new NodalLoad(f2.N(4, 0), Fz: -24)), _ => 24, f2.N(4, 0), 2), 1e-6);

        var (f3, b3) = Beam(new[] { (0.0, 6.0, 1e-4) }, 0.05, 2e8);
        f3.Model.AddSupport(Support.Fixed(f3.N(0, 0)));
        f3.Model.AddSupport(Support.RollerZ(f3.N(6, 0)));
        var mpl = (1.5 - Math.Sqrt(2)) * 10 * 36;
        Check("8.3", "fator de colapso com Mpl = 0,0858·w·L²", 1.0,
            Collapse(f3, Uniform(new LoadCase("q"), b3, -10), _ => mpl, f3.N(3.5, 0), 2), 0.002);
    }

    /// <summary>
    /// Exemplo 8.4 (p. 605): viga contínua engastada em A e apoiada em D, F e G; AD (5 m, 2Mpl) com 50 kN a 2 m e 25 kN
    /// a 4 m; DF (4 m, Mpl) com 40 kN a 3 m de D; FG (6 m, 1,5Mpl) com 12 kN/m; fator de carga 1,7. Mpl mínimo pelo
    /// vão crítico FG = 46,64 kN·m (AD pediria 33,06 e DF 25,5). O teste confere o colapso com fator 1,7.
    /// </summary>
    [Fact]
    public void Exemplo_8_4_colapso_de_viga_continua()
    {
        var (f, bar) = Beam(new[] { (0.0, 5.0, 2e-4), (5.0, 9.0, 1e-4), (9.0, 15.0, 1.5e-4) }, 0.05, 2e8);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        foreach (var x in new[] { 5.0, 9.0, 15.0 })
        {
            f.Model.AddSupport(Support.RollerZ(f.N(x, 0)));
        }

        var lc = Uniform(new LoadCase("cargas"), Between(bar, 9, 15), -12)
            .Add(new NodalLoad(f.N(2, 0), Fz: -50)).Add(new NodalLoad(f.N(4, 0), Fz: -25)).Add(new NodalLoad(f.N(8, 0), Fz: -40));
        var factor = Collapse(f, lc, m => 46.64 * m.Section.InertiaY / 1e-4, f.N(12.4, 0), 2);
        Check("8.4", "fator de colapso com Mpl = 46,64 kN·m", 1.7, factor, 0.002);
    }

    /// <summary>
    /// Exemplo 8.5 (p. 628): pórtico rotulado em A(0; 3) e G(8; 0), C(0; 6), E(8; 6), Mpl uniforme; cargas de colapso
    /// 21 kN horizontal em B(0; 4,5), 34 kN em D(4; 6) e 21 kN horizontal em F(8; 3). Mpl = 58,70 kN·m (mecanismo
    /// combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Exemplo_8_5_colapso_de_portico()
    {
        var f = new Frame();
        Node a = f.N(0, 3), b = f.N(0, 4.5), c = f.N(0, 6), d = f.N(4, 6), e = f.N(8, 6), fn = f.N(8, 3), g = f.N(8, 0);
        var mat = Mat(2e8);
        foreach (var (p, q) in new[] { (a, b), (b, c), (c, d), (d, e), (e, fn), (fn, g) })
        {
            f.Bar(p, q, Sec(1e-4), mat, 6);
        }

        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(g));
        var lc = new LoadCase("colapso").Add(new NodalLoad(b, Fx: 21)).Add(new NodalLoad(d, Fz: -34)).Add(new NodalLoad(fn, Fx: 21));
        Check("8.5", "fator de colapso com Mpl = 58,70 kN·m", 1.0, Collapse(f, lc, _ => 58.70, e, 0), 0.002);
    }

    /// <summary>
    /// Exemplo 8.6 (p. 653): mecanismo de nó; viga ABCDE com roletes em A(0; 3) e E(6; 3), pilar CFG engastado em
    /// G(4; 0), Mpl uniforme; 30 kN em B(2; 3), 20 kN em D(5; 3) e 15 kN horizontal para a esquerda em F(4; 1,5).
    /// Mpl = 20,63 kN·m (vigas + deslocamento lateral + nó). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Exemplo_8_6_mecanismo_de_no()
    {
        var f = new Frame();
        Node a = f.N(0, 3), b = f.N(2, 3), c = f.N(4, 3), d = f.N(5, 3), e = f.N(6, 3), fn = f.N(4, 1.5), g = f.N(4, 0);
        var mat = Mat(2e8);
        foreach (var (p, q) in new[] { (a, b), (b, c), (c, d), (d, e), (c, fn), (fn, g) })
        {
            f.Bar(p, q, Sec(1e-4), mat, 4);
        }

        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.RollerZ(e));
        f.Model.AddSupport(Support.Fixed(g));
        var lc = new LoadCase("colapso").Add(new NodalLoad(b, Fz: -30)).Add(new NodalLoad(d, Fz: -20)).Add(new NodalLoad(fn, Fx: -15));
        Check("8.6", "fator de colapso com Mpl = 20,63 kN·m", 1.0, Collapse(f, lc, _ => 20.63, b, 2), 0.002);
    }

    /// <summary>
    /// Exemplo 8.7 (p. 692): pórtico de duas águas rotulado em A(0; 4) e engastado em F(12; 0); B(3; 5,25), C(6; 6,5),
    /// D(9; 5,25), E(12; 4); Mpl nas águas e 2Mpl no pilar EF; 20 kN em B, C e D e 10 kN horizontal em E.
    /// Mpl = 46,86 kN·m (mecanismo combinado de duas águas). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Exemplo_8_7_colapso_de_portico_de_duas_aguas()
    {
        var f = new Frame();
        Node a = f.N(0, 4), b = f.N(3, 5.25), c = f.N(6, 6.5), d = f.N(9, 5.25), e = f.N(12, 4), fn = f.N(12, 0);
        var mat = Mat(2e8);
        foreach (var (p, q) in new[] { (a, b), (b, c), (c, d), (d, e) })
        {
            f.Bar(p, q, Sec(1e-4), mat, 4);
        }

        f.Bar(e, fn, Sec(2e-4), mat, 4);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Fixed(fn));
        var lc = new LoadCase("colapso").Add(new NodalLoad(b, Fz: -20)).Add(new NodalLoad(c, Fz: -20)).Add(new NodalLoad(d, Fz: -20)).Add(new NodalLoad(e, Fx: 10));
        Check("8.7", "fator de colapso com Mpl = 46,86 kN·m", 1.0, Collapse(f, lc, m => 46.86 * m.Section.InertiaY / 1e-4, c, 2), 0.002);
    }

    // ───────────────────────────── Capítulo 9: linhas de influência ─────────────────────────────

    /// <summary>
    /// Exemplo 9.4 (p. 742): biapoiada de 12 m (A–D) com 20 kN a 6 m (C) e 12 kN/m de C a D, B a 3 m. Pelas linhas de
    /// influência: VA = 28; VD = 64; cortante em B = 28 kN; MC = 168 kN·m. Conferido pela análise direta e pelas linhas
    /// de influência do programa.
    /// </summary>
    [Fact]
    public void Exemplo_9_4_funcoes_pela_linha_de_influencia()
    {
        var (f, bar) = Beam(new[] { (0.0, 12.0, 1.0) }, 0.5);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(12, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 6, 12), -12).Add(new NodalLoad(f.N(6, 0), Fz: -20)));
        Check("9.4", "VA (kN)", 28, r.Reaction(f.N(0, 0).Id).Fz, 1e-6);
        Check("9.4", "VD (kN)", 64, r.Reaction(f.N(12, 0).Id).Fz, 1e-6);
        Check("9.4", "|V| em B (kN)", 28, Math.Abs(r.InternalForcesAt(bar.First(m => m.Start.X >= 3 - 1e-9).Id, 0).Vz), 1e-6);
        Check("9.4", "MC (kN·m)", 168, MomentAt(r, bar, 6), 1e-6);

        var line = MovingLoadAnalysis.InfluenceLine(f.Model, bar, 0.5, x => MomentAt(x, bar, 6));
        var fromLine = 20 * line.At(6) + Enumerable.Range(0, 600).Sum(i => 12 * 0.01 * line.At(6 + 0.01 * (i + 0.5)));
        Check("9.4", "MC pela linha de influência (kN·m)", 168, fromLine, 1e-4);
    }

    /// <summary>Carga distribuída de comprimento finito como trem de eixos próximos (passo de 1 cm).</summary>
    private static Vehicle Patch(double length, double load)
    {
        var n = (int)Math.Round(length / 0.01);
        return new Vehicle("faixa") { Axles = Enumerable.Range(0, n).Select(i => ((i + 0.5) * 0.01, load * 0.01)).ToList() };
    }

    /// <summary>
    /// Exemplo 9.5 (p. 743): biapoiada de 8 m, ponto B a 2 m; passam, independentes, 25 kN concentrados e 15 kN/m com
    /// 2 m de comprimento. Máximo do cortante em B = 37,50 kN e do momento em B = 76,88 kN·m.
    /// </summary>
    [Fact]
    public void Exemplo_9_5_maximos_com_cargas_moveis()
    {
        var (f, bar) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.01);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(8, 0)));
        var right = bar.First(m => m.Start.X >= 2 - 1e-9);
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bar, 0.01, new Func<AnalysisResult, double>[]
        {
            x => -x.InternalForcesAt(right.Id, 0).Vz,
            x => MomentAt(x, bar, 2),
        });
        var point = new Vehicle("25 kN") { Axles = new[] { (0.0, 25.0) } };
        double Best(InfluenceLine line, bool moment)
        {
            var p = line.Extremes(point, 0.01, moment);
            var q = line.Extremes(Patch(2, 15), 0.01, moment);
            return Math.Max(p.Max + q.Max, -(p.Min + q.Min));
        }

        Check("9.5", "cortante máximo em B (kN)", 37.50, Best(lines[0], false), 0.002);
        Check("9.5", "momento máximo em B (kN·m)", 76.88, Best(lines[1], true), 0.002);
    }

    /// <summary>
    /// Exemplo 9.6 (p. 745): viga contínua AB = 10 m (EI) e BC = 15 m (2EI), 40 kN/m fixos em AB e 20 kN que percorre os
    /// dois vãos. Pela linha de influência de MB (área −7,15 em AB e ordenada máxima −1,232 em BC):
    /// |MB| máximo = 40 × 7,15 + 20 × 1,232 = 310,64 kN·m.
    /// </summary>
    [Fact]
    public void Exemplo_9_6_momento_no_apoio_de_viga_continua()
    {
        var (f, bar) = Beam(new[] { (0.0, 10.0, 1.0), (10.0, 25.0, 2.0) }, 0.05);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(10, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(25, 0)));
        var fixedLoad = -MomentAt(LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 0, 10), -40)), bar, 10);
        var line = MovingLoadAnalysis.InfluenceLine(f.Model, bar, 0.05, x => -MomentAt(x, bar, 10));
        var moving = line.Extremes(new Vehicle("20 kN") { Axles = new[] { (0.0, 20.0) } }, 0.01, true).Max;
        Check("9.6", "área da linha de influência em AB × 40 (kN·m)", 40 * 7.15, fixedLoad, 0.002);
        Check("9.6", "|MB| máximo (kN·m)", 310.64, fixedLoad + moving, 0.002);
    }

    /// <summary>
    /// Exemplo 9.7 (p. 749): biapoiada de 8 m e trem de cargas de 5, 20 e 10 kN espaçadas de 3,0 e 1,5 m. Máximos com
    /// o trem nessa ordem: VA = 21,88 kN; cortante a L/3 = 18,13 kN; momento absoluto 54,20 kN·m sob a carga de 20 kN,
    /// com a seção a 4,429 m do apoio. O VA do livro (21,88) é o das três cargas sobre o vão, com 5 kN em A; com a
    /// carga de 5 kN já fora do vão (o trem entrando ou saindo), VA = 20 + 10 × 6,5/8 = 28,13 kN, maior: o livro não
    /// considera essa posição para VA (para o cortante a L/3 ele considera). O programa procura ainda os dois
    /// sentidos do trem (10 kN na frente), com VA = 28,44 kN. O teste confere os valores de cada hipótese.
    /// </summary>
    [Fact]
    public void Exemplo_9_7_trem_de_cargas()
    {
        var (f, bar) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.01);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(8, 0)));
        (double Distance, double Load)[] axles = { (0.0, 5.0), (3.0, 20.0), (4.5, 10.0) };
        var third = bar.First(m => m.Start.X <= 8.0 / 3 && m.End.X > 8.0 / 3);
        var section = bar.First(m => m.Start.X <= 4.429 && m.End.X > 4.429);
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bar, 0.01, new Func<AnalysisResult, double>[]
        {
            x => x.Reaction(1).Fz,
            x => -x.InternalForcesAt(third.Id, 8.0 / 3 - third.Start.X).Vz,
            x => x.InternalForcesAt(section.Id, 4.429 - section.Start.X).My,
        });

        // Trem só no sentido do livro: a carga de 5 kN fica à esquerda.
        double OneWay(InfluenceLine line, double from = -4.5, double to = 8) =>
            Enumerable.Range(0, (int)Math.Round((to - from) / 0.01) + 1).Select(i => from + 0.01 * i).Max(left => axles.Sum(a => a.Load * line.At(left + a.Distance)));
        var vehicle = new Vehicle("trem") { Axles = axles };
        Report("9.7", "VA máximo nos dois sentidos (kN)", 21.88, lines[0].Extremes(vehicle, 0.01).Max);
        Check("9.7", "VA máximo com as três cargas no vão (kN)", 21.88, OneWay(lines[0], 0, 3.5), 0.002);
        Report("9.7", "VA máximo com o trem entrando ou saindo (kN)", 21.88, OneWay(lines[0]));
        Check("9.7", "VA com 5 kN fora do vão: 20 + 10 × 6,5/8 (kN)", 28.125, OneWay(lines[0]), 1e-4);
        var negative = new InfluenceLine(lines[1].Stations, lines[1].Values.Select(v => -v).ToList());
        Check("9.7", "cortante máximo a L/3 (kN)", 18.13, Math.Max(OneWay(lines[1]), OneWay(negative)), 0.003);
        Check("9.7", "momento máximo absoluto (kN·m)", 54.20, OneWay(lines[2]), 0.002);
        Check("9.7", "momento máximo nos dois sentidos (kN·m)", 54.20, lines[2].Extremes(vehicle, 0.01, true).Max, 0.002);
    }
}
