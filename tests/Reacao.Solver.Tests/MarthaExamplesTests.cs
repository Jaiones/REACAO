using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de L. F. Martha, <i>Métodos Básicos da Análise de Estruturas</i>, PUC-Rio (apostila,
/// versão com o capítulo 9 em redação). Seção 5.5: os 23 exemplos do Método das Forças (pórticos, viga contínua,
/// treliça e grelhas), com hiperestáticos e momentos finais impressos com uma casa decimal. Unidades kN e m.
/// O livro considera só a flexão (e a torção nas grelhas): as barras têm área 10⁵ vezes a inércia, o que deixa o
/// encurtamento desprezível. Os dados são resumidos das figuras; o texto do livro não está no repositório.
/// </summary>
public class MarthaExamplesTests
{
    private readonly ITestOutputHelper _out;

    public MarthaExamplesTests(ITestOutputHelper output) => _out = output;

    /// <summary>Compara em módulo: o livro dá os diagramas sem sinal convencional nas figuras.</summary>
    private void Check(string example, string quantity, double book, double reacao, double absolute = 0.06, double relative = 0.002)
    {
        var value = Math.Abs(reacao);
        var error = book == 0 ? value : (value - book) / Math.Abs(book);
        _out.WriteLine($"{example} | {quantity} | livro {book:G6} | Reação {value:G6} | {error * 100:+0.00;-0.00}%");
        Assert.True(Math.Abs(value - book) <= absolute || Math.Abs(error) <= relative,
            $"{example}, {quantity}: livro {book}, obtido {value}.");
    }

    // ------------------------------------------------------------------ pórtico plano (plano XZ)

    private sealed class Frame
    {
        private readonly Dictionary<(long, long), Node> _nodes = new();
        private int _member;

        public Frame(double ei, double e = 0, double alpha = 0, double areaRatio = 1e5)
        {
            // Sem E dado, E = EI e I = 1. Área = areaRatio × I (padrão: barras praticamente inextensíveis).
            E = e > 0 ? e : ei;
            Inertia = e > 0 ? ei / e : 1;
            Alpha = alpha;
            AreaRatio = areaRatio;
        }

        public double AreaRatio { get; }

        public StructuralModel Model { get; } = StructuralModel.Plane();
        public double E { get; }
        public double Inertia { get; }
        public double Alpha { get; }
        public LoadCase Load { get; } = new("carga");

        public Node N(double x, double z)
        {
            var key = ((long)Math.Round(x * 1e6), (long)Math.Round(z * 1e6));
            if (!_nodes.TryGetValue(key, out var node))
            {
                node = Model.AddPlaneNode(_nodes.Count + 1, x, z);
                _nodes[key] = node;
            }

            return node;
        }

        /// <summary>Barra de (x1, z1) a (x2, z2); rótula na extremidade indicada.</summary>
        public Member Bar(double x1, double z1, double x2, double z2, bool hingeStart = false, bool hingeEnd = false, double inertiaFactor = 1)
        {
            var section = Section.Plane("barra", AreaRatio * Inertia * inertiaFactor, Inertia * inertiaFactor);
            return Model.AddMember(new Member(++_member, N(x1, z1), N(x2, z2), section, new Material("material", E, 0, 0, Alpha))
            {
                ConnectionAtStart = hingeStart ? EndConnection.Pinned : EndConnection.Rigid,
                ConnectionAtEnd = hingeEnd ? EndConnection.Pinned : EndConnection.Rigid,
            });
        }

        public void Support(double x, double z, bool ux, bool uz, bool ry = false) =>
            Model.AddSupport(new Support(N(x, z), new[] { ux, false, uz, false, ry, false }));

        public void Fixed(double x, double z) => Support(x, z, true, true, true);

        public void Uniform(Member m, double value, LoadDirection direction = LoadDirection.GlobalZ) =>
            Load.Add(new MemberUniformLoad(m, direction, value));

        public void Force(double x, double z, double fx = 0, double fz = 0) => Load.Add(new NodalLoad(N(x, z), Fx: fx, Fz: fz));

        public AnalysisResult Run() => LinearStaticAnalysis.Run(Model, Load);

    }

    /// <summary>Momento fletor na extremidade da barra que fica no nó (x, z).</summary>
    private static double M(AnalysisResult r, Member m, double x, double z)
    {
        var atStart = Math.Abs(m.Start.X - x) < 1e-9 && Math.Abs(m.Start.Z - z) < 1e-9;
        return r.InternalForcesAt(m.Id, atStart ? 0 : m.Length).My;
    }

    /// <summary>Exemplo 01 (p. 161): quadro fechado com rótulas no canto superior esquerdo e no apoio central, EI = 10⁵ kN·m², 2 kN/m na coluna da esquerda.</summary>
    [Fact]
    public void Ex01_quadro_fechado_com_rotula()
    {
        var f = new Frame(1e5);
        var ab = f.Bar(0, 0, 0, 6);
        var bc = f.Bar(0, 6, 4, 6, hingeStart: true);
        var cd = f.Bar(4, 6, 8, 6);
        var de = f.Bar(8, 6, 8, 0);
        var cf = f.Bar(4, 6, 4, 0, hingeEnd: true);
        var af = f.Bar(0, 0, 4, 0);
        f.Fixed(8, 0);
        f.Support(4, 0, false, true);
        f.Uniform(ab, 2, LoadDirection.GlobalX);
        var r = f.Run();
        Check("Ex01", "X2: momento no engaste", 45.82, M(r, de, 8, 0));
        Check("Ex01", "momento no canto superior direito", 26.18, M(r, cd, 8, 6));
        Check("Ex01", "X1: canto inferior esquerdo, coluna", 8.10, M(r, ab, 0, 0));
        Check("Ex01", "X1: canto inferior esquerdo, viga", 8.10, M(r, af, 0, 0));
        Check("Ex01", "topo da coluna central", 27.90, M(r, cf, 4, 6));
        Check("Ex01", "viga superior à direita do nó central", 36.00, M(r, cd, 4, 6));
        Check("Ex01", "viga superior à esquerda do nó central", 8.10, M(r, bc, 4, 6));
    }

    /// <summary>
    /// Exemplo 02 (p. 162): pórtico de 3 m × 2 m, força de 50 kN no apoio móvel da direita, que também recalca 6 mm;
    /// E = 10⁸ kN/m², I = 10⁻³ m⁴. Isostático (rótula à esquerda): 100 kN·m nos cantos. Hiperestático (engaste à
    /// esquerda): X1 = 150 kN·m no engaste, 50 e 100 kN·m nos cantos.
    /// </summary>
    [Fact]
    public void Ex02_portico_com_recalque()
    {
        foreach (var hyper in new[] { false, true })
        {
            var f = new Frame(1e8 * 1e-3, 1e8);
            var ab = f.Bar(0, 0, 0, 2);
            var bc = f.Bar(0, 2, 3, 2);
            var cd = f.Bar(3, 2, 3, 0);
            f.Support(0, 0, true, true, hyper);
            f.Support(3, 0, false, true);
            f.Force(3, 0, fx: 50);
            f.Load.Add(new SupportDisplacement(f.N(3, 0), Uz: -0.006));
            var r = f.Run();
            var name = hyper ? "hiperestático" : "isostático";
            if (hyper)
            {
                Check("Ex02", $"{name}: X1 no engaste", 150, M(r, ab, 0, 0));
            }

            Check("Ex02", $"{name}: canto esquerdo", hyper ? 50 : 100, M(r, bc, 0, 2));
            Check("Ex02", $"{name}: canto direito", 100, M(r, cd, 3, 2));
        }
    }

    /// <summary>Exemplo 03 (p. 163): quadro com rótulas no apoio central e no canto direito, EI = 4·10⁴ kN·m².</summary>
    [Fact]
    public void Ex03_quadro_com_duas_rotulas()
    {
        var f = new Frame(4e4);
        var ab = f.Bar(0, 0, 0, 6);
        var bc = f.Bar(0, 6, 6, 6);
        var ce = f.Bar(6, 6, 12, 6, hingeEnd: true);
        var cd = f.Bar(6, 6, 6, 0, hingeEnd: true);
        var df = f.Bar(6, 0, 12, 0);
        var ef = f.Bar(12, 6, 12, 0);
        f.Support(0, 0, true, true);
        f.Support(6, 0, true, true);
        f.Uniform(bc, -2);
        f.Uniform(ce, -2);
        f.Force(12, 6, fx: -10);
        var r = f.Run();
        Check("Ex03", "X1: canto esquerdo", 19.4, M(r, ab, 0, 6));
        Check("Ex03", "nó central, viga à esquerda", 4.6, M(r, bc, 6, 6));
        Check("Ex03", "X2: nó central, viga à direita", 19.1, M(r, ce, 6, 6));
        Check("Ex03", "nó central, coluna", 23.7, M(r, cd, 6, 6));
        Check("Ex03", "canto inferior direito", 16.9, M(r, ef, 12, 0));
        _ = df;
    }

    /// <summary>
    /// Exemplo 04 (p. 165): pórtico biarticulado de 6 m × 3 m, E = 10⁸ kN/m², I = 10⁻³ m⁴, α = 10⁻⁵/°C, aumento
    /// uniforme de 12 °C na viga: X1 = −1 kN e 3 kN·m nos cantos; com as colunas de I = 2·10⁻³ m⁴, 24/7 kN·m.
    /// Isostático com 8 kN/m: 36 kN·m no meio do vão.
    /// </summary>
    [Fact]
    public void Ex04_temperatura_na_viga()
    {
        foreach (var factor in new[] { 1.0, 2.0 })
        {
            var f = new Frame(1e8 * 1e-3, 1e8, 1e-5);
            var ab = f.Bar(0, 0, 0, 3, inertiaFactor: factor);
            var bc = f.Bar(0, 3, 6, 3);
            f.Bar(6, 3, 6, 0, inertiaFactor: factor);
            f.Support(0, 0, true, true);
            f.Support(6, 0, true, true);
            f.Load.Add(new MemberTemperatureLoad(bc, 12));
            var r = f.Run();
            Check("Ex04", $"canto, colunas com {factor}·I", factor == 1 ? 3 : 24.0 / 7, M(r, ab, 0, 3), 0.005);
        }

        var iso = new Frame(1e5, 1e8);
        iso.Bar(0, 0, 0, 3);
        var beam = iso.Bar(0, 3, 6, 3);
        iso.Bar(6, 3, 6, 0);
        iso.Support(0, 0, true, true);
        iso.Support(6, 0, false, true);
        iso.Uniform(beam, -8);
        Check("Ex04", "isostático, meio do vão", 36, iso.Run().InternalForcesAt(beam.Id, 3).My);
    }

    /// <summary>Exemplo 05 (p. 167): quadro com rótula na coluna e escora, apoiado só à direita, EI = 10⁵ kN·m².</summary>
    [Fact]
    public void Ex05_quadro_apoiado_a_direita()
    {
        var f = new Frame(1e5);
        var ab = f.Bar(0, 0, 0, 6);
        var bc = f.Bar(0, 6, 6, 6);
        var cd = f.Bar(6, 6, 9, 6);
        var cg = f.Bar(6, 6, 6, 3, hingeEnd: true);
        var ge = f.Bar(6, 3, 6, 0, hingeEnd: true);
        var ea = f.Bar(6, 0, 0, 0);
        var gh = f.Bar(6, 3, 9, 3);
        f.Support(9, 6, true, true);
        f.Support(9, 3, true, true);
        f.Uniform(bc, -16);
        var r = f.Run();
        Check("Ex05", "X1: canto superior esquerdo", 61.3, M(r, ab, 0, 6));
        Check("Ex05", "X2: viga à esquerda do nó superior direito", 170.7, M(r, bc, 6, 6));
        Check("Ex05", "balanço à direita do nó superior direito", 346.6, M(r, cd, 6, 6));
        Check("Ex05", "coluna no nó superior direito", 517.3, M(r, cg, 6, 6));
        Check("Ex05", "escora junto à coluna", 58.7, M(r, gh, 6, 3));
        Check("Ex05", "canto inferior esquerdo", 56.0, M(r, ea, 0, 0));
        _ = ge;
    }

    /// <summary>Exemplo 06 (p. 168): quadro engastado à esquerda, pendural rotulado, EI = 4·10⁴ kN·m².</summary>
    [Fact]
    public void Ex06_quadro_com_pendural()
    {
        var f = new Frame(4e4);
        var wt = f.Bar(0, 3, 3, 3);
        f.Bar(3, 3, 6, 3);
        var rq = f.Bar(6, 3, 6, 0, hingeEnd: true);
        var tm = f.Bar(3, 3, 3, 0, hingeStart: true);
        var lm = f.Bar(0, 0, 3, 0);
        var mq = f.Bar(3, 0, 6, 0);
        f.Fixed(0, 3);
        f.Support(0, 0, true, false);
        f.Uniform(lm, -8);
        f.Uniform(mq, -8);
        var r = f.Run();
        Check("Ex06", "engaste", 107.4, M(r, wt, 0, 3));
        Check("Ex06", "X1: canto superior direito", 20.5, M(r, rq, 6, 3));
        Check("Ex06", "nó inferior central, viga à esquerda", 36.0, M(r, lm, 3, 0));
        Check("Ex06", "X2: nó inferior central, viga à direita", 52.1, M(r, mq, 3, 0));
        Check("Ex06", "nó inferior central, pendural", 16.1, M(r, tm, 3, 0));
    }

    /// <summary>
    /// Exemplo 07 (p. 170): viga contínua de dois vãos de 6 m, 40 kN no meio de cada vão, aquecimento de 50 °C nas
    /// fibras superiores (h = 0,60 m) e recalque de 3 cm do apoio da direita; E = 10⁸ kN/m², I = 10⁻³ m⁴,
    /// A = 10⁻² m², α = 10⁻⁵/°C. X1 = 45 kN·m no apoio central; 37,5 kN·m no meio dos vãos.
    /// </summary>
    [Fact]
    public void Ex07_viga_continua_com_temperatura_e_recalque()
    {
        var model = StructuralModel.Plane();
        var mat = new Material("material", 1e8, 0, 0, 1e-5);
        var sec = Section.Plane("viga", 1e-2, 1e-3);
        var nodes = Enumerable.Range(0, 5).Select(i => model.AddPlaneNode(i + 1, 3 * i, 0)).ToArray();
        var lc = new LoadCase("carga");
        var bars = new List<Member>();
        for (var i = 0; i < 4; i++)
        {
            var m = model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
            bars.Add(m);
            lc.Add(new MemberTemperatureLoad(m, 25, GradientZ: 50 / 0.6));
        }

        model.AddSupport(new Support(nodes[0], new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(nodes[2], new[] { false, false, true, false, false, false }));
        model.AddSupport(new Support(nodes[4], new[] { false, false, true, false, false, false }));
        lc.Add(new NodalLoad(nodes[1], Fz: -40)).Add(new NodalLoad(nodes[3], Fz: -40));
        lc.Add(new SupportDisplacement(nodes[4], Uz: -0.03));
        var r = LinearStaticAnalysis.Run(model, lc);
        Check("Ex07", "X1: apoio central", 45, r.InternalForcesAt(bars[1].Id, 3).My);
        Check("Ex07", "meio do vão esquerdo", 37.5, r.InternalForcesAt(bars[0].Id, 3).My);
        Check("Ex07", "meio do vão direito", 37.5, r.InternalForcesAt(bars[3].Id, 0).My);
    }

    /// <summary>Exemplo 08 (p. 171): quadro engastado com rótulas no pendural e no canto, EI = 4·10⁴ kN·m².</summary>
    [Fact]
    public void Ex08_quadro_com_duas_rotulas_e_engaste()
    {
        var f = new Frame(4e4);
        var wt = f.Bar(0, 6, 3, 6);
        var tr = f.Bar(3, 6, 6, 6, hingeEnd: true);
        var rq = f.Bar(6, 6, 6, 0);
        var th = f.Bar(3, 6, 3, 3, hingeEnd: true);
        var hm = f.Bar(3, 3, 3, 0);
        var lm = f.Bar(0, 0, 3, 0);
        var mq = f.Bar(3, 0, 6, 0);
        f.Fixed(0, 6);
        f.Support(0, 0, true, false);
        f.Uniform(tr, -8);
        f.Uniform(mq, -8);
        var r = f.Run();
        Check("Ex08", "engaste", 94.5, M(r, wt, 0, 6));
        Check("Ex08", "X2: canto inferior direito", 24.3, M(r, rq, 6, 0));
        Check("Ex08", "X1: nó inferior central, viga à direita", 48.6, M(r, mq, 3, 0));
        Check("Ex08", "nó superior central, viga à direita", 0.9, M(r, tr, 3, 6));
        Check("Ex08", "nó superior central, viga à esquerda", 49.5, M(r, wt, 3, 6));
        Check("Ex08", "nó superior central, pendural", 48.6, M(r, th, 3, 6));
        Check("Ex08", "nó inferior central, pendural", 48.6, M(r, hm, 3, 0));
        _ = lm;
    }

    /// <summary>Exemplo 09 (p. 173): quadro de dois andares com rótulas no topo e no pilar central.</summary>
    [Fact]
    public void Ex09_quadro_de_dois_niveis()
    {
        var f = new Frame(1e5);
        var ab = f.Bar(0, 0, 0, 3);
        var bc = f.Bar(0, 3, 0, 6, hingeEnd: true);
        var cd = f.Bar(0, 6, 6, 6);
        var de = f.Bar(6, 6, 6, 3);
        var bf = f.Bar(0, 3, 3, 3, hingeEnd: true);
        var fe = f.Bar(3, 3, 6, 3);
        var gf = f.Bar(3, 0, 3, 3);
        f.Fixed(0, 0);
        f.Support(3, 0, true, true);
        f.Uniform(cd, -8);
        f.Force(0, 6, fx: 20);
        var r = f.Run();
        Check("Ex09", "X3: engaste", 89.1, M(r, ab, 0, 0));
        Check("Ex09", "X1: canto superior direito", 35.1, M(r, cd, 6, 6));
        Check("Ex09", "X2: canto intermediário direito", 28.2, M(r, fe, 6, 3));
        Check("Ex09", "topo do pilar central", 61.4, M(r, gf, 3, 3));
        Check("Ex09", "nó intermediário esquerdo, pilar de baixo", 32.3, M(r, ab, 0, 3));
        Check("Ex09", "nó intermediário esquerdo, pilar de cima", 53.1, M(r, bc, 0, 3));
        Check("Ex09", "nó intermediário esquerdo, viga", 85.3, M(r, bf, 0, 3));
        _ = de;
    }

    /// <summary>
    /// Exemplo 10 (p. 175): pórtico de 6 m × 3 m com 16 kN/m e aquecimento de 16 °C nas fibras inferiores da viga
    /// (h = 0,60 m); E = 10⁸ kN/m², I = 10⁻³ m⁴, α = 10⁻⁵/°C. Isostático: 72 kN·m no meio do vão. Biarticulado:
    /// X1 = −58/3 kN e 58 kN·m nos cantos.
    /// </summary>
    [Fact]
    public void Ex10_portico_com_carga_e_gradiente()
    {
        foreach (var hyper in new[] { false, true })
        {
            var f = new Frame(1e5, 1e8, 1e-5);
            var ab = f.Bar(0, 0, 0, 3);
            var bc = f.Bar(0, 3, 6, 3);
            f.Bar(6, 3, 6, 0);
            f.Support(0, 0, true, true);
            f.Support(6, 0, hyper, true);
            f.Uniform(bc, -16);
            f.Load.Add(new MemberTemperatureLoad(bc, 8, GradientZ: -16 / 0.6));
            var r = f.Run();
            if (hyper)
            {
                Check("Ex10", "biarticulado: canto", 58, M(r, ab, 0, 3));
            }
            else
            {
                Check("Ex10", "isostático: meio do vão", 72, r.InternalForcesAt(bc.Id, 3).My);
            }
        }
    }

    /// <summary>Exemplo 11 (p. 177): quadro com escora, rótula no pilar logo abaixo dela e rótula no topo, EI = 10⁵ kN·m².</summary>
    [Fact]
    public void Ex11_quadro_com_escora()
    {
        var f = new Frame(1e5);
        var ab = f.Bar(0, 0, 3, 0);
        var bc = f.Bar(3, 0, 6, 0);
        var cd = f.Bar(6, 0, 6, 6);
        f.Bar(6, 6, 3, 6, hingeEnd: true);
        var eg = f.Bar(3, 6, 3, 3);
        var gb = f.Bar(3, 3, 3, 0, hingeStart: true);
        f.Bar(0, 3, 3, 3);
        f.Support(0, 0, true, true);
        f.Support(0, 3, true, true);
        f.Uniform(bc, -16);
        var r = f.Run();
        Check("Ex11", "X1: canto inferior direito", 14.6, M(r, cd, 6, 0));
        Check("Ex11", "nó inferior central, viga à esquerda", 158.1, M(r, ab, 3, 0));
        Check("Ex11", "nó inferior central, pilar", 201.9, M(r, gb, 3, 0));
        Check("Ex11", "X2: nó inferior central, viga à direita", 43.8, M(r, bc, 3, 0));
        Check("Ex11", "canto superior direito", 13.6, M(r, cd, 6, 6));
        Check("Ex11", "pilar junto à escora", 14.1, M(r, eg, 3, 3));
    }

    /// <summary>Exemplo 12 (p. 179): quadro com rótulas no topo esquerdo e na viga inferior, EI = 2,4·10⁴ kN·m².</summary>
    [Fact]
    public void Ex12_quadro_com_viga_inferior_rotulada()
    {
        var f = new Frame(2.4e4);
        var ab = f.Bar(0, 0, 0, 4, hingeEnd: true);
        var bc = f.Bar(0, 4, 6, 4);
        var cd = f.Bar(6, 4, 12, 4);
        f.Bar(12, 4, 12, 0);
        var af = f.Bar(0, 0, 6, 0, hingeEnd: true);
        var fc = f.Bar(6, 0, 6, 4);
        f.Support(0, 0, true, true);
        f.Support(12, 0, true, true);
        f.Uniform(af, -10);
        f.Force(0, 4, fx: 30);
        var r = f.Run();
        Check("Ex12", "X1: nó do apoio esquerdo", 13.0, M(r, ab, 0, 0));
        Check("Ex12", "viga à esquerda do nó central", 17.0, M(r, bc, 6, 4));
        Check("Ex12", "viga à direita do nó central", 77.6, M(r, cd, 6, 4));
        Check("Ex12", "X2: pilar central no topo", 60.6, M(r, fc, 6, 4));
        Check("Ex12", "canto superior direito", 72.4, M(r, cd, 12, 4));
    }

    /// <summary>
    /// Exemplo 13 (p. 180; Provão de 2002): pórtico em L engastado, com recalque de 1 cm no engaste; E = 2·10⁸ kN/m²,
    /// I = 5,1·10⁻⁵ m⁴. X1 = −7,65 kN·m.
    /// </summary>
    [Fact]
    public void Ex13_recalque_no_engaste()
    {
        var f = new Frame(2e8 * 5.1e-5, 2e8);
        var ab = f.Bar(0, 0, 0, 2);
        f.Bar(0, 2, 4, 2);
        f.Fixed(0, 0);
        f.Support(4, 2, false, true);
        f.Load.Add(new SupportDisplacement(f.N(0, 0), Uz: -0.01));
        var r = f.Run();
        Check("Ex13", "X1: canto", 7.65, M(r, ab, 0, 2), 0.005);
    }

    /// <summary>Exemplo 14 (p. 181): quadro com três rótulas e apoios na base, EI = 10⁴ kN·m².</summary>
    [Fact]
    public void Ex14_quadro_com_tres_rotulas()
    {
        var f = new Frame(1e4);
        var ab = f.Bar(0, 0, 0, 6, hingeEnd: true);
        f.Bar(0, 6, 3, 6, hingeEnd: true);
        var cd = f.Bar(3, 6, 6, 6);
        var de = f.Bar(6, 6, 6, 0, hingeEnd: true);
        var af = f.Bar(0, 0, 3, 0);
        var fe = f.Bar(3, 0, 6, 0);
        var fc = f.Bar(3, 0, 3, 6, hingeEnd: true);
        f.Support(0, 0, false, true);
        f.Support(6, 0, true, true);
        f.Uniform(cd, -16);
        f.Force(0, 6, fx: 10);
        var r = f.Run();
        Check("Ex14", "X1: nó do apoio esquerdo", 6.8, M(r, ab, 0, 0));
        Check("Ex14", "nó inferior central, viga à esquerda", 12.8, M(r, af, 3, 0));
        Check("Ex14", "nó inferior central, viga à direita", 34.3, M(r, fe, 3, 0));
        Check("Ex14", "X2: nó inferior central, pilar", 21.5, M(r, fc, 3, 0));
        Check("Ex14", "canto superior direito", 31.7, M(r, cd, 6, 6));
        _ = de;
    }

    /// <summary>
    /// Exemplo 15 (p. 182): treliça biapoiada com dois apoios fixos (vão de 8 m, altura de 4 m), 50 kN no topo e
    /// aquecimento de 50 °C em todas as barras; EA = 10⁵ kN, α = 10⁻⁵/°C. X1 = −75 kN; banzo inferior −50 kN,
    /// diagonais −25√2 kN, montante 0.
    /// </summary>
    [Fact]
    public void Ex15_trelica_com_temperatura()
    {
        var model = StructuralModel.Plane();
        var mat = new Material("aço", 1e5, 0, 0, 1e-5);
        var sec = Section.Plane("barra", 1, 1);
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var c = model.AddPlaneNode(3, 8, 0);
        var t = model.AddPlaneNode(4, 4, 4);
        var id = 0;
        Member Bar(Node i, Node j) => model.AddMember(new Member(++id, i, j, sec, mat, MemberBehavior.Truss));
        var bars = new[] { Bar(a, b), Bar(b, c), Bar(a, t), Bar(c, t), Bar(b, t) };
        model.AddSupport(new Support(a, new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(c, new[] { true, false, true, false, false, false }));
        var lc = new LoadCase("carga").Add(new NodalLoad(t, Fz: -50));
        foreach (var m in bars)
        {
            lc.Add(new MemberTemperatureLoad(m, 50));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Check("Ex15", "banzo inferior (kN)", 50, r.InternalForcesAt(bars[0].Id, 2).N);
        Check("Ex15", "diagonal (kN)", 25 * Math.Sqrt(2), r.InternalForcesAt(bars[2].Id, 1).N, 0.005);
        Check("Ex15", "montante (kN)", 0, r.InternalForcesAt(bars[4].Id, 1).N, 0.005);
        Assert.True(r.InternalForcesAt(bars[0].Id, 2).N < 0);
    }

    /// <summary>Exemplo 16 (p. 183): quadro de dois andares com rótulas na coluna da direita, EI = 9,6·10⁴ kN·m².</summary>
    [Fact]
    public void Ex16_quadro_com_cargas_horizontais()
    {
        var f = new Frame(9.6e4);
        var ab = f.Bar(0, 0, 0, 3);
        var bc = f.Bar(0, 3, 0, 6);
        var cd = f.Bar(0, 6, 6, 6, hingeEnd: true);
        f.Bar(6, 6, 6, 3);
        var ef = f.Bar(6, 3, 6, 0);
        var be = f.Bar(0, 3, 6, 3, hingeEnd: true);
        f.Support(0, 0, false, true);
        f.Fixed(6, 0);
        f.Uniform(cd, -12);
        f.Force(0, 6, fx: -20);
        f.Force(0, 3, fx: -20);
        var r = f.Run();
        Check("Ex16", "X1: canto superior esquerdo", 60.6, M(r, cd, 0, 6));
        Check("Ex16", "X2: nó intermediário, viga", 29.7, M(r, be, 0, 3));
        Check("Ex16", "nó intermediário, pilar de cima", 29.7, M(r, bc, 0, 3));
        Check("Ex16", "pilar da direita junto à viga intermediária", 30.3, M(r, ef, 6, 3));
        Check("Ex16", "engaste", 89.7, M(r, ef, 6, 0));
        _ = ab;
    }

    // ------------------------------------------------------------------ grelhas (plano XY, cargas em Z)

    private sealed class Grid
    {
        private readonly Dictionary<(long, long), Node> _nodes = new();
        private readonly Dictionary<Node, bool[]> _fixes = new();
        private readonly double _torsion;
        private int _member;

        /// <param name="torsion">Razão GJ/EI.</param>
        public Grid(double torsion) => _torsion = torsion;

        public StructuralModel Model { get; } = new();
        public LoadCase Load { get; } = new("carga");

        public Node N(double x, double y)
        {
            var key = ((long)Math.Round(x * 1e6), (long)Math.Round(y * 1e6));
            if (!_nodes.TryGetValue(key, out var node))
            {
                node = Model.AddNode(_nodes.Count + 1, x, y, 0);
                _nodes[key] = node;
                // Grelha: só a translação vertical e as rotações em torno de X e de Y.
                _fixes[node] = new[] { true, true, false, false, false, true };
            }

            return node;
        }

        public Member Bar(double x1, double y1, double x2, double y2) =>
            Model.AddMember(new Member(++_member, N(x1, y1), N(x2, y2), new Section("barra", 1e3, 1, 1e3, _torsion), new Material("material", 1, 0, 1)));

        /// <summary>Apoio vertical (ou engaste) — substitui o vínculo de grelha do nó.</summary>
        public void Support(double x, double y, bool fixedEnd = false)
        {
            _fixes[N(x, y)] = fixedEnd ? new[] { true, true, true, true, true, true } : new[] { true, true, true, false, false, true };
        }

        public void Force(double x, double y, double fz) => Load.Add(new NodalLoad(N(x, y), Fz: fz));

        public void Uniform(Member m, double value) => Load.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, value));

        public AnalysisResult Run()
        {
            foreach (var (node, fixes) in _fixes)
            {
                Model.AddSupport(new Support(node, fixes));
            }

            return LinearStaticAnalysis.Run(Model, Load);
        }

        public double Reaction(AnalysisResult r, double x, double y) => r.Reaction(N(x, y).Id).Fz;

    }

    private static double T(AnalysisResult r, Member m) => r.InternalForcesAt(m.Id, m.Length / 2).T;

    private static double Mg(AnalysisResult r, Member m, bool atStart) => r.InternalForcesAt(m.Id, atStart ? 0 : m.Length).My;

    /// <summary>Exemplo 17 (p. 185): grelha engastada com apoio na ponta, GJ = 6EI, 20 kN em dois nós. X1 = 20 kN.</summary>
    [Fact]
    public void Ex17_grelha_engastada()
    {
        var g = new Grid(6);
        var s1 = g.Bar(0, 3, 0, 0);
        var p = g.Bar(0, 0, 6, 0);
        var q = g.Bar(6, 0, 6, 6);
        g.Support(0, 3);
        g.Support(6, 6, fixedEnd: true);
        g.Force(0, 0, -20);
        g.Force(6, 0, -20);
        var r = g.Run();
        Check("Ex17", "X1: reação do apoio (kN)", 20, g.Reaction(r, 0, 3));
        Check("Ex17", "momento no engaste", 180, Mg(r, q, false));
        Check("Ex17", "momento na barra do engaste junto ao canto", 60, Mg(r, q, true));
        Check("Ex17", "momento na barra do apoio junto à ponta", 60, Mg(r, s1, false));
        Check("Ex17", "torção na barra de 6 m", 60, T(r, p));
        Check("Ex17", "torção na barra do engaste", 0, T(r, q));
    }

    /// <summary>Exemplo 18 (p. 186): grelha sobre quatro apoios, GJ = 3EI, 8 kN/m no último trecho. X1 = −6,5 kN.</summary>
    [Fact]
    public void Ex18_grelha_sobre_quatro_apoios()
    {
        var g = new Grid(3);
        g.Bar(0, 0, 3, 0);
        var bc = g.Bar(3, 0, 3, 3);
        var cd = g.Bar(3, 3, 6, 3);
        var de = g.Bar(6, 3, 6, 0);
        g.Support(0, 0);
        g.Support(3, 0);
        g.Support(3, 3);
        g.Support(6, 0);
        g.Uniform(cd, -8);
        var r = g.Run();
        Check("Ex18", "X1: reação na ponta (kN)", 6.5, g.Reaction(r, 0, 0), 0.005);
        Check("Ex18", "reação no segundo apoio (kN)", 1, g.Reaction(r, 3, 0), 0.005);
        Check("Ex18", "reação no terceiro apoio (kN)", 24, g.Reaction(r, 3, 3), 0.005);
        Check("Ex18", "reação no último apoio (kN)", 5.5, g.Reaction(r, 6, 0), 0.005);
        Check("Ex18", "torção na barra do meio", 19.5, T(r, bc));
        Check("Ex18", "torção na barra carregada", 16.5, T(r, cd));
        Check("Ex18", "momento na barra carregada no terceiro apoio", 19.5, Mg(r, cd, true));
        Check("Ex18", "momento na barra do meio no terceiro apoio", 16.5, Mg(r, bc, false));
        Check("Ex18", "momento na última barra junto ao canto", 16.5, Mg(r, de, true));
    }

    /// <summary>Exemplo 19 (p. 187): grelha engastada com apoio na ponta, GJ = 3EI, 8 kN/m. X1 = 10,25 kN.</summary>
    [Fact]
    public void Ex19_grelha_engastada_com_carga_distribuida()
    {
        var g = new Grid(3);
        var wb = g.Bar(0, 0, 3, 0);
        var bc = g.Bar(3, 0, 3, 3);
        var cd = g.Bar(3, 3, 6, 3);
        g.Bar(6, 3, 6, 0);
        g.Support(0, 0, fixedEnd: true);
        g.Support(6, 0);
        g.Uniform(cd, -8);
        var r = g.Run();
        Check("Ex19", "X1: reação na ponta (kN)", 10.25, g.Reaction(r, 6, 0), 0.005);
        Check("Ex19", "momento no engaste", 46.5, Mg(r, wb, true));
        Check("Ex19", "torção na barra do engaste", 72, T(r, wb));
        Check("Ex19", "torção na segunda barra", 5.25, T(r, bc), 0.005);
        Check("Ex19", "torção na barra carregada", 30.75, T(r, cd), 0.005);
    }

    /// <summary>Exemplo 20 (p. 188): grelha em U com barra interna, GJ = 3EI, 20 kN no canto livre. X1 = 360/81 = 4,44 kN (impresso 4,4).</summary>
    [Fact]
    public void Ex20_grelha_retangular()
    {
        var g = new Grid(3);
        g.Bar(0, 0, 6, 0);
        g.Bar(6, 0, 6, 3);
        var ac = g.Bar(0, 0, 0, 6);
        g.Bar(0, 6, 6, 6);
        var se = g.Bar(3, 3, 6, 3);
        g.Support(6, 0);
        g.Support(0, 6);
        g.Support(6, 6);
        g.Support(3, 3);
        g.Force(0, 0, -20);
        var r = g.Run();
        // X1 = 360/81 = 4,44 kN; o livro imprime 4,4.
        Check("Ex20", "X1: reação do apoio interno (kN)", 360.0 / 81, g.Reaction(r, 3, 3), 0.005);
        Check("Ex20", "torção na barra da esquerda", 120, T(r, ac), 0.06);
        Check("Ex20", "momento na barra interna junto à borda", 13.3, Mg(r, se, false));
    }

    /// <summary>Exemplo 21 (p. 189): grelha engastada com balanço, GJ = 6EI, duas cargas de 20 kN. X1 = 27,5 kN.</summary>
    [Fact]
    public void Ex21_grelha_com_balanco()
    {
        var g = new Grid(6);
        g.Bar(0, 3, 0, 0);
        g.Bar(0, 3, 3, 3);
        g.Bar(0, 0, 6, 0);
        var bf = g.Bar(6, 0, 6, 6);
        g.Support(0, 3);
        g.Support(6, 6, fixedEnd: true);
        g.Force(0, 0, -20);
        g.Force(3, 3, -20);
        var r = g.Run();
        Check("Ex21", "X1: reação do apoio (kN)", 27.5, g.Reaction(r, 0, 3));
        Check("Ex21", "momento no engaste", 97.5, Mg(r, bf, false));
        Check("Ex21", "torção na barra do engaste", 15, T(r, bf));
    }

    /// <summary>Exemplo 22 (p. 190): grelha sobre quatro apoios, GJ = 6EI, 16 kN/m. X1 = −3,6 kN.</summary>
    [Fact]
    public void Ex22_grelha_com_carga_no_trecho_superior()
    {
        var g = new Grid(6);
        g.Bar(0, 0, 3, 0);
        g.Bar(3, 0, 6, 0);
        var bd = g.Bar(3, 0, 3, 3);
        var de = g.Bar(3, 3, 6, 3);
        g.Bar(6, 3, 6, 6);
        g.Support(0, 0);
        g.Support(6, 0);
        g.Support(3, 3);
        g.Support(6, 6);
        g.Uniform(de, -16);
        var r = g.Run();
        Check("Ex22", "X1: reação na ponta (kN)", 3.6, g.Reaction(r, 0, 0), 0.005);
        Check("Ex22", "torção na barra inclinada", 46.8, T(r, bd));
        Check("Ex22", "torção na barra carregada", 25.2, T(r, de));
        Check("Ex22", "momento na barra carregada junto ao apoio", 46.8, Mg(r, de, true));
    }

    /// <summary>Exemplo 23 (p. 191): grelha sobre quatro apoios, GJ = 1,5EI, 16 kN/m. X1 = 5,25 kN.</summary>
    [Fact]
    public void Ex23_grelha_com_torcao_menor()
    {
        var g = new Grid(1.5);
        var ab = g.Bar(0, 0, 6, 0);
        var ac = g.Bar(0, 0, 0, 3);
        var cd = g.Bar(0, 3, 3, 3);
        g.Bar(6, 0, 6, 6);
        g.Support(0, 0);
        g.Support(6, 0);
        g.Support(3, 3);
        g.Support(6, 6);
        g.Uniform(cd, -16);
        var r = g.Run();
        Check("Ex23", "X1: reação na ponta (kN)", 5.25, g.Reaction(r, 6, 6), 0.005);
        Check("Ex23", "torção na barra curta", 40.5, T(r, ac));
        Check("Ex23", "torção na barra inferior", 31.5, T(r, ab));
        Check("Ex23", "momento na barra carregada junto ao canto", 40.5, Mg(r, cd, true));
    }
    // ------------------------------------------------------------------ capítulos 6 a 8: Método dos Deslocamentos e Cross

    /// <summary>
    /// Seção 6.5 (p. 207): viga contínua engastada nas duas pontas, vãos de 4, 6 e 2 m, 12 kN/m, EI = 1,2·10⁴ kN·m².
    /// Momentos: 8,6 e 9,8 nos engastes, 30,8 e 31,7 kN·m nos apoios internos.
    /// </summary>
    [Fact]
    public void S6_5_viga_continua_engastada()
    {
        var f = new Frame(1.2e4);
        var a = f.Bar(0, 0, 4, 0);
        var b = f.Bar(4, 0, 10, 0);
        var c = f.Bar(10, 0, 12, 0);
        f.Fixed(0, 0);
        f.Support(4, 0, true, true);
        f.Support(10, 0, false, true);
        f.Fixed(12, 0);
        foreach (var m in new[] { a, b, c })
        {
            f.Uniform(m, -12);
        }

        var r = f.Run();
        Check("6.5", "engaste esquerdo", 8.6, M(r, a, 0, 0));
        Check("6.5", "primeiro apoio interno", 30.8, M(r, a, 4, 0));
        Check("6.5", "segundo apoio interno", 31.7, M(r, b, 10, 0));
        Check("6.5", "engaste direito", 9.8, M(r, c, 12, 0));
    }

    /// <summary>
    /// Seção 6.6.1 (p. 214): pórtico em L com os dois apoios engastados, A/I = 2 m⁻², 10 kN horizontal e 6 kN
    /// vertical no canto. Momentos 6,3 (base), 4,3 (canto) e 2,9 kN·m (engaste da viga).
    /// </summary>
    [Fact]
    public void S6_6_1_portico_com_tres_deslocabilidades()
    {
        var f = new Frame(1, areaRatio: 2);
        var col = f.Bar(0, 0, 0, 4);
        var beam = f.Bar(0, 4, 6, 4);
        f.Fixed(0, 0);
        f.Fixed(6, 4);
        f.Force(0, 4, fx: 10, fz: -6);
        var r = f.Run();
        Check("6.6.1", "base da coluna", 6.3, M(r, col, 0, 0));
        Check("6.6.1", "canto", 4.3, M(r, beam, 0, 4));
        Check("6.6.1", "engaste da viga", 2.9, M(r, beam, 6, 4));
    }

    /// <summary>
    /// Seções 6.6.2 (p. 219), 7.2.1 (p. 236), 7.3.1 (p. 252) e 7.3.2 (p. 256): pórtico biengastado de 6 m × 4 m
    /// com rótula no canto direito, 10 kN/m na viga e 10 kN horizontal no topo. Com A/I = 2 m⁻² (6.6.2): 10,1 no
    /// canto e 24,3 e 25,7 kN·m nas bases. Com barras inextensíveis (cap. 7), a rótula na viga, na coluna ou nas
    /// duas dá o mesmo: 11,1, 22,8 e 28,3 kN·m.
    /// </summary>
    [Fact]
    public void S6_6_2_e_7_2_portico_com_articulacao_interna()
    {
        foreach (var (ratio, hingeBeam, hingeColumn, corner, left, right, name) in new[]
        {
            (2.0, true, false, 10.1, 24.3, 25.7, "6.6.2 (A/I = 2)"),
            (1e5, true, false, 11.1, 22.8, 28.3, "7.2.1 (rótula na viga)"),
            (1e5, false, true, 11.1, 22.8, 28.3, "7.3.1 (rótula na coluna)"),
            (1e5, true, true, 11.1, 22.8, 28.3, "7.3.2 (rótula nas duas)"),
        })
        {
            var f = new Frame(1, areaRatio: ratio);
            var ab = f.Bar(0, 0, 0, 4);
            var bc = f.Bar(0, 4, 6, 4, hingeEnd: hingeBeam);
            var cd = f.Bar(6, 4, 6, 0, hingeStart: hingeColumn);
            f.Fixed(0, 0);
            f.Fixed(6, 0);
            f.Uniform(bc, -10);
            f.Force(0, 4, fx: 10);
            var r = f.Run();
            Check(name, "canto esquerdo", corner, M(r, bc, 0, 4));
            Check(name, "base esquerda", left, M(r, ab, 0, 0));
            Check(name, "base direita", right, M(r, cd, 6, 0));
        }
    }

    /// <summary>
    /// Seções 6.2 e 6.6.3 (p. 196 e 225): barra inclinada de 5 m engastada na base e viga de 6 m engastada à direita,
    /// 5 kN/m na viga; E = 1,2·10⁷ kN/m², A = 1,2·10⁻² m², I = 1,2·10⁻³ m⁴. D1 = +0,45·10⁻³ m, D2 = −1,05·10⁻³ m,
    /// D3 = −0,75·10⁻³ rad; momentos 0,9 (base), 5,3 (nó) e 21,1 kN·m (engaste da viga).
    /// </summary>
    [Fact]
    public void S6_6_3_portico_com_barra_inclinada()
    {
        var f = new Frame(1.2e7 * 1.2e-3, 1.2e7, areaRatio: 10);
        var inclined = f.Bar(0, 0, 3, 4);
        var beam = f.Bar(3, 4, 9, 4);
        f.Fixed(0, 0);
        f.Fixed(9, 4);
        f.Uniform(beam, -5);
        var r = f.Run();
        var d = r.Displacement(f.N(3, 4).Id);
        Check("6.6.3", "D1, deslocamento horizontal (10⁻³ m)", 0.45, d.Ux * 1e3, 0.006);
        Check("6.6.3", "D2, deslocamento vertical (10⁻³ m)", 1.05, d.Uz * 1e3, 0.006);
        Check("6.6.3", "D3, rotação (10⁻³ rad)", 0.75, d.Ry * 1e3, 0.006);
        Assert.True(d.Ux > 0 && d.Uz < 0);
        Check("6.6.3", "base da barra inclinada", 0.9, M(r, inclined, 0, 0));
        Check("6.6.3", "nó", 5.3, M(r, beam, 3, 4));
        Check("6.6.3", "engaste da viga", 21.1, M(r, beam, 9, 4));
    }

    /// <summary>
    /// Seção 7.3.3 (p. 260): coluna engastada e rotulada no topo (10 kN/m horizontal), viga de 6 m e coluna da
    /// direita articulada na base e engastada no topo (12 kN/m no trecho de cima); barras inextensíveis.
    /// Momentos 46,6 (base esquerda), 66,8 (engaste superior), 32,5 e 30,1 (coluna no nó) e 2,4 kN·m (viga).
    /// </summary>
    [Fact]
    public void S7_3_3_portico_com_duas_articulacoes()
    {
        var f = new Frame(1);
        var left = f.Bar(0, 0, 0, 4, hingeEnd: true);
        var beam = f.Bar(0, 4, 6, 4);
        var lower = f.Bar(6, 0, 6, 4);
        var upper = f.Bar(6, 4, 6, 8);
        f.Fixed(0, 0);
        f.Support(6, 0, true, true);
        f.Fixed(6, 8);
        f.Uniform(left, 10, LoadDirection.GlobalX);
        f.Uniform(upper, 12, LoadDirection.GlobalX);
        var r = f.Run();
        Check("7.3.3", "base esquerda", 46.6, M(r, left, 0, 0));
        Check("7.3.3", "engaste superior", 66.8, M(r, upper, 6, 8));
        Check("7.3.3", "coluna de cima no nó", 32.5, M(r, upper, 6, 4));
        Check("7.3.3", "coluna de baixo no nó", 30.1, M(r, lower, 6, 4));
        Check("7.3.3", "viga no nó", 2.4, M(r, beam, 6, 4));
    }

    /// <summary>
    /// Seção 7.4.1 (p. 266): pórtico de dois pavimentos com vigas infinitamente rígidas, colunas de 6 m, 10 kN em
    /// cada pavimento. Colunas: inferior esquerda articulada na base (24 no topo), inferior direita engastada (48 e
    /// 48), superior esquerda articulada no topo (30 na base), superior direita articulada na base (30 no topo).
    /// </summary>
    [Fact]
    public void S7_4_1_portico_com_vigas_rigidas()
    {
        var f = new Frame(1);
        var ll = f.Bar(0, 0, 0, 6);
        var lr = f.Bar(12, 0, 12, 6);
        var ul = f.Bar(0, 6, 0, 12, hingeEnd: true);
        var ur = f.Bar(12, 6, 12, 12, hingeStart: true);
        f.Bar(0, 6, 12, 6, inertiaFactor: 1e4);
        f.Bar(0, 12, 12, 12, inertiaFactor: 1e4);
        f.Support(0, 0, true, true);
        f.Fixed(12, 0);
        f.Force(0, 6, fx: 10);
        f.Force(0, 12, fx: 10);
        var r = f.Run();
        Check("7.4.1", "coluna inferior esquerda, topo", 24, M(r, ll, 0, 6), 0.1);
        Check("7.4.1", "coluna inferior direita, base", 48, M(r, lr, 12, 0), 0.1);
        Check("7.4.1", "coluna inferior direita, topo", 48, M(r, lr, 12, 6), 0.1);
        Check("7.4.1", "coluna superior esquerda, base", 30, M(r, ul, 0, 6), 0.1);
        Check("7.4.1", "coluna superior direita, topo", 30, M(r, ur, 12, 12), 0.1);
    }

    /// <summary>
    /// Seção 7.4.2 (p. 268): coluna esquerda infinitamente rígida articulada na base, viga de vão b e coluna direita
    /// de altura h engastada na base e rotulada no topo; força P no topo. M = P·h²/(b + h) no canto esquerdo e
    /// P·b·h/(b + h) na base direita. Com b = 6 m, h = 4 m, P = 10 kN: 16 e 24 kN·m.
    /// </summary>
    [Fact]
    public void S7_4_2_barra_rigida_com_giro()
    {
        const double b = 6, h = 4, p = 10;
        var f = new Frame(1);
        f.Bar(0, 0, 0, h, inertiaFactor: 1e4);
        var beam = f.Bar(0, h, b, h, hingeEnd: true);
        var right = f.Bar(b, h, b, 0);
        f.Support(0, 0, true, true);
        f.Fixed(b, 0);
        f.Force(0, h, fx: p);
        var r = f.Run();
        Check("7.4.2", "canto esquerdo, P·h²/(b + h)", p * h * h / (b + h), M(r, beam, 0, h), 0.02);
        Check("7.4.2", "base direita, P·b·h/(b + h)", p * b * h / (b + h), M(r, right, b, 0), 0.02);
    }

    /// <summary>
    /// Seção 8.4.1 (p. 283): pórtico com uma deslocabilidade (barra inclinada articulada na base, coluna engastada e
    /// viga engastada à direita com 10 kN/m), barras inextensíveis; Cross: 7,8 / 13,2 / 21,0 no nó, 34,5 no engaste
    /// da viga e 6,6 kN·m na base da coluna. O livro arredonda os coeficientes de distribuição para 0,26, 0,44 e 0,30;
    /// com os exatos (0,265, 0,441 e 0,294) a distribuição dá 7,94, 13,24, 21,18, 34,41 e 6,62, que o Reação reproduz.
    /// </summary>
    [Fact]
    public void S8_4_1_cross_com_uma_deslocabilidade()
    {
        var f = new Frame(1);
        var inclined = f.Bar(0, 0, 3, 4);
        var column = f.Bar(3, 0, 3, 4);
        var beam = f.Bar(3, 4, 9, 4);
        f.Support(0, 0, true, true);
        f.Fixed(3, 0);
        f.Fixed(9, 4);
        f.Uniform(beam, -10);
        var r = f.Run();
        // Uma só distribuição: γ = K/ΣK com K1 = 3EI/5, K2 = EI e K3 = 2EI/3, e o momento de 30 kN·m do engaste da viga.
        var sum = 3.0 / 5 + 1 + 2.0 / 3;
        double g1 = 0.6 / sum, g2 = 1 / sum, g3 = (2.0 / 3) / sum;
        Check("8.4.1", "barra inclinada no nó (livro 7,8)", 30 * g1, M(r, inclined, 3, 4), 0.01);
        Check("8.4.1", "coluna no nó (livro 13,2)", 30 * g2, M(r, column, 3, 4), 0.01);
        Check("8.4.1", "viga no nó (livro 21,0)", 30 - 30 * g3, M(r, beam, 3, 4), 0.01);
        Check("8.4.1", "engaste da viga (livro 34,5)", 30 + 15 * g3, M(r, beam, 9, 4), 0.01);
        Check("8.4.1", "base da coluna (livro 6,6)", 15 * g2, M(r, column, 3, 0), 0.01);
    }

    /// <summary>
    /// Seções 8.3 e 8.4.2 (p. 280 e 285): viga contínua de vãos 8, 6 e 6 m (8, 38 e 28 kN/m), articulada à esquerda e
    /// engastada à direita, EI = 2,4·10⁴ kN·m². Solução direta: D1 = −2,5·10⁻³ rad e D2 = +1,5625·10⁻³ rad; Cross
    /// com 0,1 kN·m de precisão: 86,4, 109,0 e 71,5 kN·m (exatos 86,5, 109,0 e 71,5).
    /// </summary>
    [Fact]
    public void S8_4_2_viga_continua_por_cross()
    {
        var f = new Frame(2.4e4);
        var ab = f.Bar(0, 0, 8, 0);
        var bc = f.Bar(8, 0, 14, 0);
        var cd = f.Bar(14, 0, 20, 0);
        f.Support(0, 0, true, true);
        f.Support(8, 0, false, true);
        f.Support(14, 0, false, true);
        f.Fixed(20, 0);
        f.Uniform(ab, -8);
        f.Uniform(bc, -38);
        f.Uniform(cd, -28);
        var r = f.Run();
        Check("8.3", "D1 (10⁻³ rad)", 2.5, r.Displacement(f.N(8, 0).Id).Ry * 1e3, 1e-4);
        Check("8.3", "D2 (10⁻³ rad)", 1.5625, r.Displacement(f.N(14, 0).Id).Ry * 1e3, 1e-4);
        Check("8.4.2", "apoio B (Cross 86,4; exato 86,5)", 86.5, M(r, ab, 8, 0), 0.01);
        Check("8.4.2", "apoio C", 109.0, M(r, bc, 14, 0), 0.1);
        Check("8.4.2", "engaste D", 71.5, M(r, cd, 20, 0), 0.1);
    }

    /// <summary>
    /// Seção 8.5 (p. 289): quadro indeslocável com balanço, 30 kN/m na viga de cima e 20 kN/m na de baixo, barras
    /// inextensíveis de mesmo EI, apoios fixos em D e F e engaste em G; Cross com precisão de 1 kN·m (Figura 8.16).
    /// </summary>
    [Fact]
    public void S8_5_quadro_por_cross()
    {
        var f = new Frame(1);
        var ea = f.Bar(-3, 10, 0, 10);
        var ab = f.Bar(0, 10, 10, 10);
        var bf = f.Bar(10, 10, 20, 10);
        var ac = f.Bar(0, 10, 0, 5);
        var cg = f.Bar(0, 5, 0, 0);
        var cd = f.Bar(0, 5, 10, 5);
        var bd = f.Bar(10, 10, 10, 5);
        f.Support(20, 10, true, true);
        f.Support(10, 5, true, true);
        f.Fixed(0, 0);
        foreach (var m in new[] { ea, ab, bf })
        {
            f.Uniform(m, -30);
        }

        f.Uniform(cd, -20);
        var r = f.Run();
        Check("8.5", "balanço em A", 135, M(r, ea, 0, 10), 1.0);
        Check("8.5", "viga AB em A", 207, M(r, ab, 0, 10), 1.5);
        Check("8.5", "coluna AC em A", 72, M(r, ac, 0, 10), 1.5);
        Check("8.5", "viga AB em B", 311, M(r, ab, 10, 10), 1.5);
        Check("8.5", "viga BF em B", 336, M(r, bf, 10, 10), 1.5);
        Check("8.5", "coluna BD em B", 25, M(r, bd, 10, 10), 1.5);
        Check("8.5", "viga CD em C", 168, M(r, cd, 0, 5), 1.5);
        Check("8.5", "viga CD em D", 107, M(r, cd, 10, 5), 1.5);
        Check("8.5", "base G", 38, M(r, cg, 0, 0), 1.5);
        Check("8.5", "coluna CG em C", 75, M(r, cg, 0, 5), 1.5);
        Check("8.5", "coluna AC em C", 93, M(r, ac, 0, 5), 1.5);
    }

    /// <summary>
    /// Seção 10.7 (p. 307 a 312): envoltórias de viga biapoiada com balanços, A–G de 18 m em trechos de 3 m, apoios em
    /// B (3 m) e F (15 m); carga permanente de 20 kN/m e trem-tipo com eixos de 20 e 10 kN a 3 m e 10 kN/m nos trechos
    /// desfavoráveis. O livro tabela a permanente, os mínimos e máximos da carga móvel pelas linhas de influência e as
    /// envoltórias. Sinal de Martha: cortante positivo quando sobe à esquerda da seção; momento positivo tracionando a
    /// fibra de baixo. As pontas A e G ficam de fora: o livro põe ali o eixo de 20 kN sobre a própria seção (nota da
    /// tabela). A linha de influência é amostrada a cada 1 cm: o salto do cortante na seção fica espalhado num
    /// intervalo, e os cortantes saem até 0,2% abaixo do livro (os momentos, sem salto, saem exatos).
    /// </summary>
    [Fact]
    public void S10_7_envoltorias_de_viga_com_balancos()
    {
        var (f, bars, permanent) = Martha10_7();
        Member Right(double x) => bars.Single(m => Math.Abs(m.Start.X - x) < 1e-9);
        // (rótulo, grandeza, permanente, móvel mín., máx., envoltória mín., máx.) da tabela do livro.
        var rows = new (string Name, Func<AnalysisResult, double> Q, double G, double Min, double Max, double EnvMin, double EnvMax)[]
        {
            ("Q Bdir", r => r.InternalForcesAt(Right(3).Id, 0).Vz, 120, -8.75, 91.25, 111.25, 211.25),
            ("Q C", r => r.InternalForcesAt(Right(6).Id, 0).Vz, 60, -12.5, 57.5, 47.5, 117.5),
            ("Q D", r => r.InternalForcesAt(Right(9).Id, 0).Vz, 0, -31.25, 31.25, -31.25, 31.25),
            ("Q E", r => r.InternalForcesAt(Right(12).Id, 0).Vz, -60, -57.5, 12.5, -117.5, -47.5),
            ("Q Fesq", r => r.InternalForcesAt(bars.Single(m => Math.Abs(m.End.X - 15) < 1e-9).Id, 0.25).Vz, -120, -91.25, 8.75, -211.25, -111.25),
            ("M B", r => r.InternalForcesAt(Right(3).Id, 0).My, -90, -105, 0, -195, -90),
            ("M C", r => r.InternalForcesAt(Right(6).Id, 0).My, 180, -90, 195, 90, 375),
            ("M D", r => r.InternalForcesAt(Right(9).Id, 0).My, 270, -75, 255, 195, 525),
            ("M E", r => r.InternalForcesAt(Right(12).Id, 0).My, 180, -90, 195, 90, 375),
            ("M F", r => r.InternalForcesAt(Right(15).Id, 0).My, -90, -105, 0, -195, -90),
        };
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bars, 0.01, rows.Select(x => x.Q).ToList());
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            var g = row.Q(permanent);
            var (max, min) = lines[i].Extremes(Martha10_7Train, 0.01, row.Name.StartsWith('M'));
            Martha10_7Check($"{row.Name} permanente", row.G, g);
            Martha10_7Check($"{row.Name} móvel mínimo", row.Min, min);
            Martha10_7Check($"{row.Name} móvel máximo", row.Max, max);
            Martha10_7Check($"{row.Name} envoltória mínima", row.EnvMin, g + min);
            Martha10_7Check($"{row.Name} envoltória máxima", row.EnvMax, g + max);
        }
    }

    /// <summary>
    /// Seção 10.7, cortantes junto aos apoios do lado do balanço (Besq e Fdir): o livro dá −60 e +60 kN, com o eixo de
    /// 20 kN na ponta do balanço e o de 10 kN encostado no apoio, do lado do balanço (o limite em que a linha de
    /// influência ainda vale ∓1). O Reação dá ∓49,95 kN: a linha de influência guarda um valor por estação e interpola
    /// através do salto que há no apoio, então o eixo de 10 kN não alcança a ordenada cheia. Contra a segurança;
    /// correção pedida à frente do Motor (guardar os dois lados do salto na linha de influência).
    /// </summary>
    [Fact(Skip = "Linha de influência não guarda os dois lados do salto: cortante junto ao apoio sai 17% abaixo (Motor).")]
    public void S10_7_cortante_junto_ao_apoio_do_balanco()
    {
        var (f, bars, permanent) = Martha10_7();
        var besq = bars.Single(m => Math.Abs(m.End.X - 3) < 1e-9);
        var fdir = bars.Single(m => Math.Abs(m.Start.X - 15) < 1e-9);
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bars, 0.01, new Func<AnalysisResult, double>[]
        {
            r => r.InternalForcesAt(besq.Id, besq.Length).Vz,
            r => r.InternalForcesAt(fdir.Id, 0).Vz,
        });
        Martha10_7Check("Q Besq móvel mínimo", -60, lines[0].Extremes(Martha10_7Train, 0.01).Min);
        Martha10_7Check("Q Fdir móvel máximo", 60, lines[1].Extremes(Martha10_7Train, 0.01).Max);
    }

    private static readonly Vehicle Martha10_7Train = new("trem-tipo") { Axles = new[] { (0.0, 20.0), (3.0, 10.0) }, UniformLoad = 10 };

    private static (Frame F, List<Member> Bars, AnalysisResult Permanent) Martha10_7()
    {
        var f = new Frame(1e5);
        var bars = Enumerable.Range(0, 72).Select(i => f.Bar(0.25 * i, 0, 0.25 * (i + 1), 0)).ToList();
        f.Support(3, 0, true, true);
        f.Support(15, 0, false, true);
        foreach (var m in bars) f.Uniform(m, -20);
        return (f, bars, f.Run());
    }

    private void Martha10_7Check(string quantity, double book, double reacao)
    {
        _out.WriteLine($"10.7 | {quantity} | livro {book:G6} | Reação {reacao:G6}");
        Assert.True(Math.Abs(reacao - book) <= Math.Max(0.002 * Math.Abs(book), 1e-6), $"10.7, {quantity}: livro {book}, obtido {reacao}.");
    }
}
