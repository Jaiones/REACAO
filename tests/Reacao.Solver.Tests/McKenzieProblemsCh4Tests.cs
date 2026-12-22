using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas propostos do capítulo 4 (vigas) de McKENZIE, <i>Examples in Structural Analysis</i>, 2ª ed., 2014,
/// conferidos contra as soluções do próprio livro: 4.1 a 4.10 (p. 170 a 182), 4.11 a 4.15 (p. 191 a 201), 4.16 a
/// 4.23 (p. 222 a 251), 4.24 a 4.27 (p. 258 a 268) e 4.28 a 4.32 (p. 289 a 313). Onde o livro arredonda coeficientes
/// (0,333; 0,71; 0,42) ou para a distribuição de momentos cedo, o teste mostra o valor impresso e confere a conta
/// exata; os erros do livro estão descritos em cada teste. Sinais: carga para baixo negativa, reação para cima
/// positiva, momento positivo tracionando a face de baixo.
/// </summary>
public partial class McKenzieExamplesTests
{
    /// <summary>Carga linear (q0 em x0 a q1 em x1, para baixo) nos trechos da viga entre x0 e x1.</summary>
    private static LoadCase C4Linear(LoadCase lc, List<Member> bar, double x0, double x1, double q0, double q1)
    {
        double Q(double x) => q0 + (q1 - q0) * (x - x0) / (x1 - x0);
        foreach (var m in Between(bar, x0, x1))
        {
            lc.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -Q(m.Start.X), -Q(m.End.X)));
        }

        return lc;
    }

    /// <summary>Maior (ou menor) momento ao longo das barras, amostrado em 20 trechos por barra, e onde ocorre.</summary>
    private static (double M, double X) C4Moment(AnalysisResult r, IEnumerable<Member> bar, bool max = true)
    {
        var best = (M: max ? double.MinValue : double.MaxValue, X: 0.0);
        foreach (var m in bar)
        {
            for (var i = 0; i <= 20; i++)
            {
                var s = m.Length * i / 20;
                var v = r.InternalForcesAt(m.Id, s).My;
                if (max ? v > best.M : v < best.M)
                {
                    best = (v, m.Start.X + s);
                }
            }
        }

        return best;
    }

    /// <summary>Nó de menor deslocamento vertical (mais baixo) com x entre from e to.</summary>
    private static (double Uz, double X) C4Lowest(AnalysisResult r, Frame f, double from, double to)
    {
        var n = f.Model.Nodes.Where(n => n.X >= from - 1e-9 && n.X <= to + 1e-9).MinBy(n => r.Displacement(n.Id).Uz)!;
        return (r.Displacement(n.Id).Uz, n.X);
    }

    /// <summary>
    /// Vigas isostáticas dos problemas 4.1 a 4.10 (EI = 1, nós a cada 5 cm). Os problemas 4.11 a 4.15 reaproveitam
    /// as vigas 4.2, 4.3, 4.4, 4.10 e 4.6.
    /// </summary>
    private static (Frame F, List<Member> Bar, AnalysisResult R) C4Isostatica(int problem)
    {
        var length = problem switch { 4 or 7 => 9.0, 5 or 10 => 6.0, 8 => 11.0, 9 => 3.5, _ => 8.0 };
        var (f, bar) = Beam(new[] { (0.0, length, 1.0) }, 0.05);
        void Supports(double a, double b)
        {
            f.Model.AddSupport(Support.Pinned(f.N(a, 0)));
            f.Model.AddSupport(Support.RollerZ(f.N(b, 0)));
        }

        LoadCase P(LoadCase lc, double x, double p) => lc.Add(new NodalLoad(f.N(x, 0), Fz: -p));
        var lc = new LoadCase("cargas");
        switch (problem)
        {
            case 1:
                Supports(0, 8);
                P(Uniform(lc, bar, -8), 3, 12);
                break;
            case 2:
                Supports(0, 8);
                P(Uniform(Uniform(lc, Between(bar, 0, 2), -6), Between(bar, 2, 8), -12), 2, 15);
                break;
            case 3:
                Supports(0, 8);
                Uniform(Uniform(Uniform(lc, Between(bar, 0, 2), -3), Between(bar, 2, 6), -2), Between(bar, 6, 8), -4);
                P(P(P(lc, 2, 5), 4, 10), 6, 5);
                break;
            case 4:
                Supports(0, 9);
                P(P(Uniform(Uniform(lc, Between(bar, 0, 2), -3), Between(bar, 3, 9), -6), 2, 8), 6, 12);
                break;
            case 5:
                Supports(0, 4);
                P(Uniform(Uniform(lc, Between(bar, 0, 4), -2), Between(bar, 4, 6), -6), 6, 12);
                break;
            case 6:
                Supports(0, 6);
                P(Uniform(Uniform(lc, Between(bar, 0, 6), -10), Between(bar, 6, 8), -5), 7, 8);
                break;
            case 7:
                Supports(0, 9);
                C4Linear(C4Linear(C4Linear(lc, bar, 0, 1, 0, 6), bar, 1, 4, 6, 6), bar, 4, 5, 6, 0);
                P(Uniform(lc, Between(bar, 5, 9), -4), 5, 20);
                break;
            case 8:
                Supports(1, 9);
                Uniform(lc, Between(bar, 0, 1), -6);
                C4Linear(C4Linear(C4Linear(C4Linear(lc, bar, 1, 5, 0, 5), bar, 5, 9, 5, 0), bar, 9, 10, 0, 4), bar, 10, 11, 4, 0);
                break;
            case 9:
                f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
                P(Uniform(Uniform(lc, Between(bar, 0, 2), -8), Between(bar, 2, 3.5), -4), 2, 20);
                break;
            case 10:
                f.Model.AddSupport(Support.Fixed(f.N(6, 0)));
                P(P(Uniform(lc, Between(bar, 2, 6), -8), 1, 10), 4, 15);
                break;
        }

        return (f, bar, LinearStaticAnalysis.Run(f.Model, lc));
    }

    /// <summary>
    /// Problemas 4.1 a 4.10 (p. 170 a 172; soluções nas p. 173 a 182): reações e momentos máximos de vigas
    /// isostáticas. 4.1: VA = 39,5; VC = 36,5 kN; Mmáx = 83,3 kN·m. 4.2: VA = 48,75; VC = 50,25; Mmáx = 105,2.
    /// 4.3: VA = 20,25; VE = 21,75; Mmáx = 49,0. 4.4: VA = 27,56; VE = 34,44; Mmáx = 77,96 a 5,26 m. 4.5: VA = −5,0;
    /// VB = 37,0; MB = −36,0. 4.6: VA = 27,0; VB = 51,0; Mmáx = 36,5; MB = −18,0. 4.7 (cargas triangulares nas pontas
    /// do trecho de 6 kN/m): VA = 29,78; VE = 30,22; Mmáx = 88,9. 4.8 (cargas triangulares de 5 e 4 kN/m): VB = 15,87;
    /// VD = 14,13; Mmáx = 23,15; MB = −3,0; MD = −4,0 kN·m. 4.9 (balanço): VA = 42,0; MA = −72,5; MB = −4,5.
    /// 4.10 (balanço engastado em E): VE = 57,0; ME = −144,0; MC = −10,0; MD = −46,0.
    /// No 4.8 o livro escreve MD = +4,0 na conta, mas o diagrama o traça tracionando em cima (−4,0), e acha o ponto
    /// de cortante nulo com 9,78 no lugar de 9,87 (= 15,87 − 6,0): x = 3,956 m em vez de 3,974 m, sem efeito visível
    /// no momento (23,15 contra 23,17).
    /// </summary>
    [Fact]
    public void Problemas_4_1_a_4_10_vigas_isostaticas()
    {
        double V(Frame f, AnalysisResult r, double x) => r.Reaction(f.N(x, 0).Id).Fz;

        var (f1, b1, r1) = C4Isostatica(1);
        Check("4.1", "VA (kN)", 39.5, V(f1, r1, 0), 1e-6);
        Check("4.1", "VC (kN)", 36.5, V(f1, r1, 8), 1e-6);
        Check("4.1", "Mmáx (kN·m)", 83.3, C4Moment(r1, b1).M, 0.001);

        var (f2, b2, r2) = C4Isostatica(2);
        Check("4.2", "VA (kN)", 48.75, V(f2, r2, 0), 1e-6);
        Check("4.2", "VC (kN)", 50.25, V(f2, r2, 8), 1e-6);
        Check("4.2", "Mmáx (kN·m)", 105.2, C4Moment(r2, b2).M, 0.001);

        var (f3, b3, r3) = C4Isostatica(3);
        Check("4.3", "VA (kN)", 20.25, V(f3, r3, 0), 1e-6);
        Check("4.3", "VE (kN)", 21.75, V(f3, r3, 8), 1e-6);
        Check("4.3", "Mmáx (kN·m)", 49.0, C4Moment(r3, b3).M, 1e-6);

        var (f4, b4, r4) = C4Isostatica(4);
        Check("4.4", "VA (kN)", 27.56, V(f4, r4, 0), 0.001);
        Check("4.4", "VE (kN)", 34.44, V(f4, r4, 9), 0.001);
        var m4 = C4Moment(r4, b4);
        Check("4.4", "Mmáx (kN·m)", 77.96, m4.M, 0.001);
        Check("4.4", "posição de Mmáx (m)", 5.26, m4.X, 0.005);

        var (f5, b5, r5) = C4Isostatica(5);
        Check("4.5", "VA (kN)", -5.0, V(f5, r5, 0), 1e-6);
        Check("4.5", "VB (kN)", 37.0, V(f5, r5, 4), 1e-6);
        Check("4.5", "MB (kN·m)", -36.0, MomentAt(r5, b5, 4), 1e-6);

        var (f6, b6, r6) = C4Isostatica(6);
        Check("4.6", "VA (kN)", 27.0, V(f6, r6, 0), 1e-6);
        Check("4.6", "VB (kN)", 51.0, V(f6, r6, 6), 1e-6);
        Check("4.6", "Mmáx (kN·m)", 36.5, C4Moment(r6, b6).M, 0.002);
        Check("4.6", "MB (kN·m)", -18.0, MomentAt(r6, b6, 6), 1e-6);

        var (f7, b7, r7) = C4Isostatica(7);
        Check("4.7", "VA (kN)", 29.78, V(f7, r7, 0), 0.001);
        Check("4.7", "VE (kN)", 30.22, V(f7, r7, 9), 0.001);
        Check("4.7", "Mmáx (kN·m)", 88.9, C4Moment(r7, b7).M, 0.001);

        var (f8, b8, r8) = C4Isostatica(8);
        Check("4.8", "VB (kN)", 15.87, V(f8, r8, 1), 0.001);
        Check("4.8", "VD (kN)", 14.13, V(f8, r8, 9), 0.001);
        Check("4.8", "Mmáx (kN·m)", 23.15, C4Moment(r8, b8).M, 0.002);
        Check("4.8", "MB (kN·m)", -3.0, MomentAt(r8, b8, 1), 1e-6);
        Check("4.8", "MD (kN·m)", -4.0, MomentAt(r8, b8, 9), 1e-6);

        var (f9, b9, r9) = C4Isostatica(9);
        Check("4.9", "VA (kN)", 42.0, V(f9, r9, 0), 1e-6);
        Check("4.9", "MA (kN·m)", -72.5, MomentAt(r9, b9, 0), 1e-6);
        Check("4.9", "MB (kN·m)", -4.5, MomentAt(r9, b9, 2), 1e-6);

        var (f10, b10, r10) = C4Isostatica(10);
        Check("4.10", "VE (kN)", 57.0, V(f10, r10, 6), 1e-6);
        Check("4.10", "ME (kN·m)", -144.0, MomentAt(r10, b10, 6), 1e-6);
        Check("4.10", "MC (kN·m)", -10.0, MomentAt(r10, b10, 2), 1e-6);
        Check("4.10", "MD (kN·m)", -46.0, MomentAt(r10, b10, 4), 1e-6);
    }

    /// <summary>
    /// Problemas 4.11 a 4.15 (p. 191; soluções nas p. 192 a 201), método de Macaulay, EI = 1, nas vigas dos problemas
    /// 4.2, 4.3, 4.4, 4.10 e 4.6. 4.11: flecha máxima −705,03/EI a 3,96 m. 4.12: −309,84/EI a 4,02 m. 4.13: −656,5/EI
    /// a 4,61 m. 4.14 (balanço): −1127,49/EI na ponta A; −887,4 em B; −648,9 em C; −217,4/EI em D. 4.15: −126,69/EI
    /// a 2,85 m no vão e +83,47/EI (para cima) na ponta D.
    /// O livro arredonda os coeficientes (8,13 em vez de 48,75/6; 0,42 em vez de 5/12), o que explica 0,1% no 4.11 e
    /// no 4.12. Dois resultados estão errados: no 4.13 a flecha soma 0,25[x − 3]⁴ com 2,61 (= x − 2) no lugar de
    /// 1,61; corrigido, 656,5 − 0,25(2,61⁴ − 1,61⁴) = 646,6/EI (exata 646,78/EI). No 4.15 o 0,42 no lugar de 5/12
    /// pesa no termo x⁴: com os coeficientes exatos a flecha no vão é −128,53/EI a 2,88 m (θ = 13,5x² − 5x³/3 − 72 = 0)
    /// e a da ponta é +274/3 = +91,33/EI (4,5·8³ − 5·8⁴/12 + 8,5·2³ + 5·2⁴/24 − 4·1³/3 − 72·8).
    /// </summary>
    [Fact]
    public void Problemas_4_11_a_4_15_flechas_pelo_metodo_de_Macaulay()
    {
        var (f2, _, r2) = C4Isostatica(2);
        var d11 = C4Lowest(r2, f2, 0, 8);
        Check("4.11", "flecha máxima (×EI)", -705.03, d11.Uz, 0.002);
        Check("4.11", "posição (m)", 3.96, d11.X, 0.005);

        var (f3, _, r3) = C4Isostatica(3);
        var d12 = C4Lowest(r3, f3, 0, 8);
        Check("4.12", "flecha máxima (×EI)", -309.84, d12.Uz, 0.001);
        Check("4.12", "posição (m)", 4.02, d12.X, 0.005);

        var (f4, _, r4) = C4Isostatica(4);
        var d13 = C4Lowest(r4, f4, 0, 9);
        Report("4.13", "flecha máxima (×EI), valor impresso", -656.5, d13.Uz);
        Check("4.13", "flecha máxima (×EI), conta do livro corrigida", -(656.5 - 0.25 * (Math.Pow(2.61, 4) - Math.Pow(1.61, 4))), d13.Uz, 0.001);
        Check("4.13", "posição (m)", 4.61, d13.X, 0.005);

        var (f10, _, r10) = C4Isostatica(10);
        foreach (var (point, x, book) in new[] { ("A", 0.0, -1127.49), ("B", 1.0, -887.4), ("C", 2.0, -648.9), ("D", 4.0, -217.4) })
        {
            Check("4.14", $"flecha em {point} (×EI)", book, r10.Displacement(f10.N(x, 0).Id).Uz, 0.002);
        }

        var (f6, _, r6) = C4Isostatica(6);
        var d15 = C4Lowest(r6, f6, 0, 6);
        var tip = r6.Displacement(f6.N(8, 0).Id).Uz;
        Report("4.15", "flecha máxima no vão (×EI), valor impresso", -126.69, d15.Uz);
        Check("4.15", "flecha máxima no vão (×EI), coeficientes exatos", -128.53, d15.Uz, 0.001);
        Check("4.15", "posição (m)", 2.88, d15.X, 0.01);
        Report("4.15", "flecha na ponta D (×EI), valor impresso", 83.47, tip);
        Check("4.15", "flecha na ponta D (×EI), coeficientes exatos", 274 / 3.0, tip, 1e-4);
    }

    /// <summary>
    /// Problemas 4.16 (p. 222; solução nas p. 225 a 227) e 4.19 (p. 223; p. 234 a 238), carga unitária. 4.16 —
    /// biapoiada de 7,5 m com 24 kN/m de 3 a 6 m, EI = 50·10³ kN·m²: flecha em B (3 m) = 10,37 mm. 4.19 — viga de 8 m
    /// apoiada a 1 m (B) e a 7 m (E), 10 kN/m de 0 a 2 m, 20 kN a 5 m e 8 kN a 7,5 m, EI = 5·10³ kN·m²: deslocamento
    /// em G (ponta, 8 m) impresso três vezes diferente: −7,36 mm (integração), −7,20 mm (áreas) e −7,14 mm
    /// (coeficientes), negativo = para cima. A integração independente de ∫Mm dx (Python, scipy.quad) dá
    /// −35,5417 kN·m³ = −853/24, ou seja 7,108 mm para cima; o teste confere esse e mostra o impresso.
    /// </summary>
    [Fact]
    public void Problemas_4_16_e_4_19_flechas_pela_carga_unitaria()
    {
        var (f, bar) = Beam(new[] { (0.0, 7.5, 1.0) }, 0.25, 50e3);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(7.5, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 3, 6), -24));
        Check("4.16", "flecha em B (mm)", 10.37, -r.Displacement(f.N(3, 0).Id).Uz * 1000, 0.001);

        var (g, beam) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.25, 5e3);
        g.Model.AddSupport(Support.Pinned(g.N(1, 0)));
        g.Model.AddSupport(Support.RollerZ(g.N(7, 0)));
        var s = LinearStaticAnalysis.Run(g.Model, Uniform(new LoadCase("q"), Between(beam, 0, 2), -10)
            .Add(new NodalLoad(g.N(5, 0), Fz: -20)).Add(new NodalLoad(g.N(7.5, 0), Fz: -8)));
        var up = s.Displacement(g.N(8, 0).Id).Uz * 1000;
        Check("4.19", "VB (kN)", 26.0, s.Reaction(g.N(1, 0).Id).Fz, 1e-6);
        Check("4.19", "VE (kN)", 22.0, s.Reaction(g.N(7, 0).Id).Fz, 1e-6);
        Report("4.19", "subida de G (mm), valor impresso (integração)", 7.36, up);
        Report("4.19", "subida de G (mm), valor impresso (áreas)", 7.20, up);
        Check("4.19", "subida de G (mm), integração independente", 853 / 24.0 / 5e3 * 1000, up, 1e-4);
    }

    /// <summary>
    /// Problema 4.17 (p. 222; solução nas p. 228 a 230): viga AC de 8 m (EI de A a B e 2EI de B a C; E = 9 kN/mm²,
    /// I = 14,6·10⁹ mm⁴) apoiada em dois pilaretes, AE de 1 m (A = 80 mm²) e CD de 2 m (A = 120 mm²), ambos com
    /// E = 170 kN/mm²; 8 kN/m em toda a viga e 20 kN no meio (B). Flecha em B = 3,65 (flexão) + 3,60 (pilaretes) =
    /// 7,25 mm. Um apoio horizontal em A só impede o deslocamento de corpo rígido.
    /// </summary>
    [Fact]
    public void Problema_4_17_viga_sobre_pilaretes()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(4, 0), c = f.N(8, 0), e = f.N(0, -1), d = f.N(8, -2);
        var ab = f.Bar(a, b, Sec(14.6e-3), Mat(9e6), 8);
        var bc = f.Bar(b, c, Sec(2 * 14.6e-3), Mat(9e6), 8);
        f.Truss(e, a, 80e-6, 170e6);
        f.Truss(d, c, 120e-6, 170e6);
        f.Model.AddSupport(Support.Pinned(e));
        f.Model.AddSupport(Support.Pinned(d));
        f.Model.AddSupport(Fix(a, ux: true));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(Uniform(new LoadCase("q"), ab, -8), bc, -8).Add(new NodalLoad(b, Fz: -20)));
        Check("4.17", "reação em E (kN)", 42.0, r.Reaction(e.Id).Fz, 1e-6);
        Check("4.17", "flecha em B (mm)", 7.25, -r.Displacement(b.Id).Uz * 1000, 0.002);
    }

    /// <summary>
    /// Problema 4.18 (p. 222; solução nas p. 231 a 233): viga ABCD de 7 m biapoiada (A fixo; D sobre a ponta do
    /// balanço DE de 4 m e 2EI, engastado em E), 20 kN em B (2 m) e em C (5 m); EI varia linearmente de EI em A e D
    /// a 1,5EI em B e C e é constante entre B e C; EI = 15·10³ kN·m². Flecha em B = 182,07/EI = 12,14 mm.
    /// O livro usa 0,71 e 0,29 no lugar de 5/7 e 2/7 nas ordenadas da carga unitária; com as frações exatas as quatro
    /// parcelas são (100/7)·64·k + (40/7)·64·k + 80 + (2/7)·(20·4³/6), com k = ln 1,5 − 0,375, total 179,95/EI =
    /// 12,00 mm (1,2% abaixo do impresso).
    /// </summary>
    [Fact]
    public void Problema_4_18_viga_de_inercia_variavel_sobre_balanco()
    {
        var model = StructuralModel.Plane();
        Node a = model.AddPlaneNode(1, 0, 0), b = model.AddPlaneNode(2, 2, 0), c = model.AddPlaneNode(3, 5, 0),
            d = model.AddPlaneNode(4, 7, 0), e = model.AddPlaneNode(5, 11, 0);
        var mat = Mat(15e3);
        model.AddMember(new Member(1, a, b, Sec(1), mat) { SectionAtEnd = Sec(1.5), InertiaVariation = InertiaVariation.Linear });
        model.AddMember(new Member(2, b, c, Sec(1.5), mat));
        model.AddMember(new Member(3, c, d, Sec(1.5), mat) { SectionAtEnd = Sec(1), InertiaVariation = InertiaVariation.Linear, ConnectionAtEnd = EndConnection.Pinned });
        model.AddMember(new Member(4, d, e, Sec(2), mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Fixed(e));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(b, Fz: -20)).Add(new NodalLoad(c, Fz: -20)));
        var flecha = -r.Displacement(b.Id).Uz * 1000;
        var k = Math.Log(1.5) - 0.375;
        Report("4.18", "flecha em B (mm), valor impresso", 12.14, flecha);
        Check("4.18", "flecha em B (mm), frações exatas", (100.0 / 7 * 64 * k + 40.0 / 7 * 64 * k + 80 + 2.0 / 7 * 20 * 64 / 6) / 15e3 * 1000, flecha, 1e-4);
    }

    /// <summary>
    /// Problemas 4.20 (p. 223; solução nas p. 239 a 241) e 4.21 (p. 223; p. 242 a 244). 4.20 — viga ABC de 8 m
    /// apoiada em B (2 m) e pendurada em C por um tirante CD de 1,5 m (A = 50 mm²); EI em AB e 1,5EI em BC
    /// (E = 205 kN/mm², I = 60·10⁶ mm⁴); 15 kN/m em toda a viga e 5 kN na ponta A: deslocamento de A = −2,41 − 1,87 =
    /// −4,28 mm (para cima). O livro usa 0,333 no lugar de 1/3; exato: flexão −30/EI = −2,439 mm e tirante
    /// −(38,333·1,5/3)/AE = −1,870 mm, total −4,309 mm. 4.21 — viga ABC de 4 m, articulada em A e escorada em B (2 m)
    /// pela biela BD a 45° até D, 2 m abaixo de A (A = 1500 mm²); EI = 205·90 kN·m²; 4 kN/m em AB e 15 kN em C:
    /// flecha em C = 4,19 + 1,25 = 5,44 mm; força na biela 48,09 kN de compressão.
    /// </summary>
    [Fact]
    public void Problemas_4_20_e_4_21_vigas_com_tirante_e_biela()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(2, 0), c = f.N(8, 0), d = f.N(8, 1.5);
        var ab = f.Bar(a, b, Sec(60e-6), Mat(205e6), 4);
        var bc = f.Bar(b, c, Sec(1.5 * 60e-6), Mat(205e6), 12);
        var tie = f.Truss(c, d, 50e-6, 205e6);
        f.Model.AddSupport(Support.Pinned(b));
        f.Model.AddSupport(Support.Pinned(d));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(Uniform(new LoadCase("q"), ab, -15), bc, -15).Add(new NodalLoad(a, Fz: -5)));
        var up = r.Displacement(a.Id).Uz * 1000;
        Check("4.20", "tração no tirante (kN)", 38.33, r.InternalForcesAt(tie.Id, 0).N, 0.001);
        Report("4.20", "subida de A (mm), valor impresso", 4.28, up);
        Check("4.20", "subida de A (mm), conta exata", (30 / 12.3e3 + 38.333333 * 1.5 / 3 / 10.25e3) * 1000, up, 1e-4);

        var g = new Frame();
        Node ga = g.N(0, 0), gb = g.N(2, 0), gc = g.N(4, 0), gd = g.N(0, -2);
        var gab = g.Bar(ga, gb, Sec(90e-6), Mat(205e6), 4);
        g.Bar(gb, gc, Sec(90e-6), Mat(205e6), 4);
        var strut = g.Truss(gd, gb, 1500e-6, 205e6);
        g.Model.AddSupport(Support.Pinned(ga));
        g.Model.AddSupport(Support.Pinned(gd));
        var s = LinearStaticAnalysis.Run(g.Model, Uniform(new LoadCase("q"), gab, -4).Add(new NodalLoad(gc, Fz: -15)));
        Check("4.21", "compressão na biela (kN)", -48.09, s.InternalForcesAt(strut.Id, 0).N, 0.001);
        Check("4.21", "flecha em C (mm)", 5.44, -s.Displacement(gc.Id).Uz * 1000, 0.002);
    }

    /// <summary>
    /// Problemas 4.22 (p. 224; solução nas p. 245 a 248) e 4.23 (p. 224; p. 249 a 251): vigas apoiadas em treliças.
    /// 4.22 — viga BCD (EI = 205·500 kN·m²) articulada no nó B e apoiada no nó C de uma treliça (A e F fixos;
    /// A(0; 4), B(3; 4), C(6; 4), F(0; 0), E(3; 0); barras AB, BC, BF, BE, CE, FE com AE = 820·10³ kN); 6 kN/m em BCD
    /// e 12 kN na ponta D (9 m): flecha em D = 3,29 + 3,35 = 6,64 mm. 4.23 — balanço ABC de 8 m engastado em A (EI
    /// linear de 2EI em A a EI em B, constante de B a C; EI = 1080·10³ kN·m²) sustentando no nó C uma treliça C(8; 0),
    /// F(12; 0), E(16; 0) fixo, D(12; 3), barras CD, CF, DF, DE, EF com AE = 300·10³ kN; 120 kN em F e 40 kN para a
    /// esquerda em D: flecha em F = 4,07 + 5,75 = 9,82 mm e em C = 8,15 mm. Nos dois casos a viga só se apoia na
    /// vertical: a área da viga é tornada desprezível (EA de ~1 kN) para que ela não trave a treliça na horizontal.
    /// </summary>
    [Fact]
    public void Problemas_4_22_e_4_23_vigas_sobre_trelicas()
    {
        var f = new Frame();
        Node a = f.N(0, 4), b = f.N(3, 4), c = f.N(6, 4), d = f.N(9, 4), e = f.N(3, 0), fF = f.N(0, 0);
        var beam = Section.Plane("viga", 1e-5, 500e-6);
        var bc = f.Bar(b, c, beam, Mat(205e6), 6);
        var cd = f.Bar(c, d, beam, Mat(205e6), 6);
        foreach (var (p, q) in new[] { (a, b), (b, c), (b, fF), (b, e), (c, e), (fF, e) })
        {
            f.Truss(p, q, 4000e-6, 205e6);
        }

        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(fF));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(Uniform(new LoadCase("q"), bc, -6), cd, -6).Add(new NodalLoad(d, Fz: -12)));
        Check("4.22", "flecha em D (mm)", 6.64, -r.Displacement(d.Id).Uz * 1000, 0.002);

        var g = new Frame();
        Node ga = g.N(0, 0), gb = g.N(4, 0), gc = g.N(8, 0), gf = g.N(12, 0), ge = g.N(16, 0), gd = g.N(12, 3);
        g.Model.AddMember(new Member(100, ga, gb, Section.Plane("2EI", 1e-6, 2), Mat(1080e3))
        {
            SectionAtEnd = Section.Plane("EI", 1e-6, 1),
            InertiaVariation = InertiaVariation.Linear,
        });
        g.Model.AddMember(new Member(101, gb, gc, Section.Plane("EI", 1e-6, 1), Mat(1080e3)));
        foreach (var (p, q) in new[] { (gc, gd), (gc, gf), (gd, gf), (gd, ge), (ge, gf) })
        {
            g.Truss(p, q, 1, 300e3);
        }

        g.Model.AddSupport(Support.Fixed(ga));
        g.Model.AddSupport(Support.Pinned(ge));
        var s = LinearStaticAnalysis.Run(g.Model, new LoadCase("P").Add(new NodalLoad(gf, Fz: -120)).Add(new NodalLoad(gd, Fx: -40)));
        Check("4.23", "flecha em F (mm)", 9.82, -s.Displacement(gf.Id).Uz * 1000, 0.002);
        Check("4.23", "flecha em C (mm)", 8.15, -s.Displacement(gc.Id).Uz * 1000, 0.001);
        Check("4.23", "reação em E (kN)", 45.0, s.Reaction(ge.Id).Fz, 1e-4);
    }

    /// <summary>
    /// Problemas 4.24 a 4.26 (p. 258; soluções nas p. 259 a 265), vigas uma vez hiperestáticas pela carga unitária.
    /// 4.24 — dois vãos de 5 m (1,5EI e 2EI), 6 e 9 kN/m: VA = 10,45; VB = 46,61; VC = 17,94 kN; MB = −22,78;
    /// máximos 9,1 e 17,85 kN·m. 4.25 — vãos de 4 m (2EI, 8 kN/m) e 4 m (1,5EI) e balanço de 2 m (EI): a solução usa
    /// 15 kN na ponta D, embora o enunciado (p. 258) mostre 4 kN; com 15 kN: VA = 16,43; VB = 7,64; VC = 22,93 kN;
    /// MB = +1,72; MC = −30,0; máximo 16,9 kN·m. Com os 4 kN do enunciado, o Reação e uma análise independente
    /// (Python, elementos finitos com malha de 1 cm) dão VA = 104/7; VB = 114/7; VC = 34/7 kN; MB = −32/7 e
    /// MC = −8 kN·m. 4.26 — balanço de 3 m (EI) com 4 kN na ponta, apoio em B e trecho BC de 5 m com EI linear de EI a
    /// 2EI, engastado em C, 15 kN/m em tudo: VB = 101,45; VC = 22,55 kN; MB = −79,5; MC = −4,75; máximo 12,2 kN·m.
    /// MC vem de −512 + 5·VB e amplifica o arredondamento de VB (exato 101,478 → MC = −4,61).
    /// </summary>
    [Fact]
    public void Problemas_4_24_a_4_26_vigas_hiperestaticas_pela_carga_unitaria()
    {
        var (f, bar) = Beam(new[] { (0.0, 5.0, 1.5), (5.0, 10.0, 2.0) }, 0.25);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(5, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(10, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(Uniform(new LoadCase("q"), Between(bar, 0, 5), -6), Between(bar, 5, 10), -9));
        Check("4.24", "VA (kN)", 10.45, r.Reaction(f.N(0, 0).Id).Fz, 0.001);
        Check("4.24", "VB (kN)", 46.61, r.Reaction(f.N(5, 0).Id).Fz, 0.001);
        Check("4.24", "VC (kN)", 17.94, r.Reaction(f.N(10, 0).Id).Fz, 0.001);
        Check("4.24", "MB (kN·m)", -22.78, MomentAt(r, bar, 5), 0.001);
        Check("4.24", "máximo em AB (kN·m)", 9.1, C4Moment(r, Between(bar, 0, 5)).M, 0.002);
        Check("4.24", "máximo em BC (kN·m)", 17.85, C4Moment(r, Between(bar, 5, 10)).M, 0.003);

        foreach (var (load, book) in new[] { (15.0, true), (4.0, false) })
        {
            var (g, beam) = Beam(new[] { (0.0, 4.0, 2.0), (4.0, 8.0, 1.5), (8.0, 10.0, 1.0) }, 0.25);
            g.Model.AddSupport(Support.Pinned(g.N(0, 0)));
            g.Model.AddSupport(Support.RollerZ(g.N(4, 0)));
            g.Model.AddSupport(Support.RollerZ(g.N(8, 0)));
            var s = LinearStaticAnalysis.Run(g.Model, Uniform(new LoadCase("q"), Between(beam, 0, 4), -8).Add(new NodalLoad(g.N(10, 0), Fz: -load)));
            var label = book ? "4.25 (15 kN, solução)" : "4.25 (4 kN, enunciado)";
            foreach (var (name, expected, value, tol) in new[]
            {
                ("VA (kN)", book ? 16.43 : 104 / 7.0, s.Reaction(g.N(0, 0).Id).Fz, 0.001),
                ("VB (kN)", book ? 7.64 : 114 / 7.0, s.Reaction(g.N(4, 0).Id).Fz, 0.001),
                ("VC (kN)", book ? 22.93 : 34 / 7.0, s.Reaction(g.N(8, 0).Id).Fz, 0.001),
                ("MB (kN·m)", book ? 1.72 : -32 / 7.0, MomentAt(s, beam, 4), 0.005),
                ("MC (kN·m)", book ? -30.0 : -8.0, MomentAt(s, beam, 8), 1e-6),
            })
            {
                Check(label, name, expected, value, tol);
            }

            if (book)
            {
                Check(label, "máximo em AB (kN·m)", 16.9, C4Moment(s, Between(beam, 0, 4)).M, 0.003);
            }
        }

        var model = StructuralModel.Plane();
        Node a = model.AddPlaneNode(1, 0, 0), b = model.AddPlaneNode(2, 3, 0), c = model.AddPlaneNode(3, 8, 0);
        var ab = model.AddMember(new Member(1, a, b, Sec(1), Mat(1)));
        var bc = model.AddMember(new Member(2, b, c, Sec(1), Mat(1)) { SectionAtEnd = Sec(2), InertiaVariation = InertiaVariation.Linear });
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.Fixed(c));
        var t = LinearStaticAnalysis.Run(model, Uniform(new LoadCase("q"), new[] { ab, bc }, -15).Add(new NodalLoad(a, Fz: -4)));
        Check("4.26", "VB (kN)", 101.45, t.Reaction(b.Id).Fz, 0.001);
        Check("4.26", "VC (kN)", 22.55, t.Reaction(c.Id).Fz, 0.002);
        Check("4.26", "MB (kN·m)", -79.5, t.InternalForcesAt(bc.Id, 0).My, 1e-6);
        Report("4.26", "MC (kN·m), valor impresso", -4.75, t.InternalForcesAt(bc.Id, bc.Length).My);
        Check("4.26", "MC (kN·m), −512 + 5·VB", -512 + 5 * t.Reaction(b.Id).Fz, t.InternalForcesAt(bc.Id, bc.Length).My, 1e-6);
        Check("4.26", "MC (kN·m), análise independente", -4.611, t.InternalForcesAt(bc.Id, bc.Length).My, 0.002);
        Check("4.26", "máximo em BC (kN·m)", 12.2, C4Moment(t, new[] { bc }).M, 0.01);
    }

    /// <summary>
    /// Problema 4.27 (p. 258; solução nas p. 266 a 268): viga de 18 m apoiada em A, C (7 m) e F (18 m),
    /// EI = 100·10³ kN·m², 12 kN/m de A a C, 10 kN a 3 m, 8 kN a 10 m e 6 kN a 15 m; o apoio C recalca 4 mm. Livro:
    /// VC = 61,03; VA = 43,33; VF = 3,64 kN; MC = −31,27 kN·m na conta e 31,96 no diagrama; máximos 75,99 (B) e 10,92
    /// (E) kN·m. A solução independente pela flexibilidade (Python, integração de Mm com scipy.quad) dá VC = 61,236;
    /// VA = 43,134; VF = 3,631 kN; MC = −32,064; MB = 75,401; ME = 10,892 kN·m: o livro usa 0,61 e 0,39 no lugar de 11/18 e 7/18 e 4,28 no lugar de 77/18, e o
    /// MB impresso (3·VA − 54) carrega o erro de VA.
    /// </summary>
    [Fact]
    public void Problema_4_27_viga_hiperestatica_com_recalque()
    {
        var (f, bar) = Beam(new[] { (0.0, 18.0, 1.0) }, 0.25, 1e5);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(7, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(18, 0)));
        var lc = Uniform(new LoadCase("q"), Between(bar, 0, 7), -12).Add(new NodalLoad(f.N(3, 0), Fz: -10))
            .Add(new NodalLoad(f.N(10, 0), Fz: -8)).Add(new NodalLoad(f.N(15, 0), Fz: -6)).Add(new SupportDisplacement(f.N(7, 0), Uz: -0.004));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Check("4.27", "VC (kN)", 61.03, r.Reaction(f.N(7, 0).Id).Fz, 0.005);
        Check("4.27", "VA (kN)", 43.33, r.Reaction(f.N(0, 0).Id).Fz, 0.005);
        Check("4.27", "VF (kN)", 3.64, r.Reaction(f.N(18, 0).Id).Fz, 0.005);
        Report("4.27", "MC (kN·m), valor impresso na conta", -31.27, MomentAt(r, bar, 7));
        Check("4.27", "MC (kN·m), valor do diagrama", -31.96, MomentAt(r, bar, 7), 0.005);
        Report("4.27", "MB (kN·m), valor impresso", 75.99, MomentAt(r, bar, 3));
        foreach (var (name, exact, value) in new[]
        {
            ("VC (kN)", 61.2357, r.Reaction(f.N(7, 0).Id).Fz),
            ("VA (kN)", 43.1337, r.Reaction(f.N(0, 0).Id).Fz),
            ("VF (kN)", 3.6306, r.Reaction(f.N(18, 0).Id).Fz),
            ("MC (kN·m)", -32.0639, MomentAt(r, bar, 7)),
            ("MB (kN·m)", 75.4012, MomentAt(r, bar, 3)),
            ("ME (kN·m)", 10.8917, MomentAt(r, bar, 15)),
        })
        {
            Check("4.27", $"{name}, análise independente", exact, value, 1e-4);
        }
    }

    /// <summary>
    /// Problemas 4.28 a 4.32 (p. 289; soluções nas p. 290 a 313), distribuição de momentos. O livro arredonda os
    /// fatores de distribuição (0,67/0,33) e para depois de um a três ciclos; o Reação dá a solução exata.
    /// 4.28 — biengastada A–C apoiada em B, vãos de 2 m (40 kN/m) e 4 m (60 kN/m): MA = 9,0 (traciona em baixo);
    /// MB = −58,0; MC = −91,0; VA = 6,5; VB = 185,25; VC = 128,25; máximo 46,1. Exatos: 80/9; −520/9; −820/9 kN·m;
    /// VA = 20/3; VB = 185; VC = 385/3 kN.
    /// 4.29 — engastes em A e F, apoios em C (6 m) e D (16 m), EI até D e 2EI de D a F; 18 kN a 2 m, 6 kN/m em CD e
    /// 16 kN a 21 m: MA = −0,7; MC = −38,5; MD = −45,9; MF = −7,0; VA = 5,7; VC = 41,56; VD = 42,63; VF = 4,11; máximo
    /// em CD 32,85. 4.30 — engaste em A, apoios em B (3 m), C (6 m, recalca 5 mm) e D (12 m, fixo), EI, 1,5EI e 2EI com
    /// EI = 10·10³ kN·m², 40 kN/m em AB e 20 kN/m em CD: MA = −35,3; MB = −19,5; MC = −35,2; VA = 65,27; VB = 49,5;
    /// VC = 71,1; VD = 54,13; máximos 17,9 e 73,3. 4.31 — engaste em A, apoio em B (2 m), fixo em E (8 m), 10 kN/m em
    /// AB, 20 kN a 4 e a 6 m: a solução usa 2I em BE, embora a figura (p. 289) diga 1,5I; com 2I: MA = 8,96 (traciona
    /// em baixo); MB = −27,9; VA = −8,43; VB = 53,08; VE = 15,35; M em D = 30,7. Com 1,5I a distribuição exata dá
    /// MA = +10; MB = −30; VA = −10; VB = 55; VE = 15. 4.32 — engaste em A, apoios em C (4 m), D (10 m) e F (14 m),
    /// balanço até G (16 m); 1,5I, 2I, I e I; 35 kN a 2 m, 8 kN/m em CD, 20 kN a 13 m e 6 kN/m em FG: MA = −13,9;
    /// MC = −24,6; MD = −11,9; MF = −12,0; VA = 14,77; VC = 46,3; VD = 26,85; VF = 27,03. A tabela do livro repete um
    /// balanço em C e não converge; a solução exata (análise independente) é MA = −13,75; MC = −25,0; MD = −12,0;
    /// VA = 14,6875; VC = 46,479; VD = 26,833; VF = 27,0.
    /// </summary>
    [Fact]
    public void Problemas_4_28_a_4_32_distribuicao_de_momentos()
    {
        var (f8, b8) = Beam(new[] { (0.0, 6.0, 1.0) }, 0.25);
        f8.Model.AddSupport(Support.Fixed(f8.N(0, 0)));
        f8.Model.AddSupport(Support.RollerZ(f8.N(2, 0)));
        f8.Model.AddSupport(Support.Fixed(f8.N(6, 0)));
        var r8 = LinearStaticAnalysis.Run(f8.Model, Uniform(Uniform(new LoadCase("q"), Between(b8, 0, 2), -40), Between(b8, 2, 6), -60));
        foreach (var (name, book, exact, value) in new[]
        {
            ("MA (kN·m)", 9.0, 80 / 9.0, MomentAt(r8, b8, 0)),
            ("MB (kN·m)", -58.0, -520 / 9.0, MomentAt(r8, b8, 2)),
            ("MC (kN·m)", -91.0, -820 / 9.0, MomentAt(r8, b8, 6)),
            ("VA (kN)", 6.5, 20 / 3.0, r8.Reaction(f8.N(0, 0).Id).Fz),
            ("VB (kN)", 185.25, 185.0, r8.Reaction(f8.N(2, 0).Id).Fz),
            ("VC (kN)", 128.25, 385 / 3.0, r8.Reaction(f8.N(6, 0).Id).Fz),
        })
        {
            Report("4.28", $"{name}, valor impresso", book, value);
            Check("4.28", $"{name}, exato", exact, value, 1e-5);
        }

        Check("4.28", "máximo em BC (kN·m)", 46.1, C4Moment(r8, Between(b8, 2, 6)).M, 0.002);

        var (f9, b9) = Beam(new[] { (0.0, 16.0, 1.0), (16.0, 26.0, 2.0) }, 0.25);
        f9.Model.AddSupport(Support.Fixed(f9.N(0, 0)));
        f9.Model.AddSupport(Support.RollerZ(f9.N(6, 0)));
        f9.Model.AddSupport(Support.RollerZ(f9.N(16, 0)));
        f9.Model.AddSupport(Support.Fixed(f9.N(26, 0)));
        var r9 = LinearStaticAnalysis.Run(f9.Model, Uniform(new LoadCase("q"), Between(b9, 6, 16), -6)
            .Add(new NodalLoad(f9.N(2, 0), Fz: -18)).Add(new NodalLoad(f9.N(21, 0), Fz: -16)));
        Check("4.29", "MA (kN·m)", -0.7, MomentAt(r9, b9, 0), 0.005, 0.15);
        Check("4.29", "MC (kN·m)", -38.5, MomentAt(r9, b9, 6), 0.005);
        Check("4.29", "MD (kN·m)", -45.9, MomentAt(r9, b9, 16), 0.005);
        Check("4.29", "MF (kN·m)", -7.0, MomentAt(r9, b9, 26), 0.005);
        Check("4.29", "VA (kN)", 5.7, r9.Reaction(f9.N(0, 0).Id).Fz, 0.005, 0.06);
        Check("4.29", "VC (kN)", 41.56, r9.Reaction(f9.N(6, 0).Id).Fz, 0.005);
        Check("4.29", "VD (kN)", 42.63, r9.Reaction(f9.N(16, 0).Id).Fz, 0.005);
        Check("4.29", "VF (kN)", 4.11, r9.Reaction(f9.N(26, 0).Id).Fz, 0.006);
        Check("4.29", "máximo em CD (kN·m)", 32.85, C4Moment(r9, Between(b9, 6, 16)).M, 0.002);

        var (f0, b0) = Beam(new[] { (0.0, 3.0, 1.0), (3.0, 6.0, 1.5), (6.0, 12.0, 2.0) }, 0.25, 10e3);
        f0.Model.AddSupport(Support.Fixed(f0.N(0, 0)));
        f0.Model.AddSupport(Support.RollerZ(f0.N(3, 0)));
        f0.Model.AddSupport(Support.RollerZ(f0.N(6, 0)));
        f0.Model.AddSupport(Support.Pinned(f0.N(12, 0)));
        var r0 = LinearStaticAnalysis.Run(f0.Model, Uniform(Uniform(new LoadCase("q"), Between(b0, 0, 3), -40), Between(b0, 6, 12), -20)
            .Add(new SupportDisplacement(f0.N(6, 0), Uz: -0.005)));
        Check("4.30", "MA (kN·m)", -35.3, MomentAt(r0, b0, 0), 0.005);
        Check("4.30", "MB (kN·m)", -19.5, MomentAt(r0, b0, 3), 0.005, 0.15);
        Check("4.30", "MC (kN·m)", -35.2, MomentAt(r0, b0, 6), 0.005);
        Check("4.30", "VA (kN)", 65.27, r0.Reaction(f0.N(0, 0).Id).Fz, 0.005);
        Check("4.30", "VB (kN)", 49.5, r0.Reaction(f0.N(3, 0).Id).Fz, 0.005);
        Check("4.30", "VC (kN)", 71.1, r0.Reaction(f0.N(6, 0).Id).Fz, 0.005);
        Check("4.30", "VD (kN)", 54.13, r0.Reaction(f0.N(12, 0).Id).Fz, 0.005);
        Check("4.30", "máximo em AB (kN·m)", 17.9, C4Moment(r0, Between(b0, 0, 3)).M, 0.01);
        Check("4.30", "máximo em CD (kN·m)", 73.3, C4Moment(r0, Between(b0, 6, 12)).M, 0.002);

        foreach (var (inertia, book) in new[] { (2.0, true), (1.5, false) })
        {
            var (f1, b1) = Beam(new[] { (0.0, 2.0, 1.0), (2.0, 8.0, inertia) }, 0.25);
            f1.Model.AddSupport(Support.Fixed(f1.N(0, 0)));
            f1.Model.AddSupport(Support.RollerZ(f1.N(2, 0)));
            f1.Model.AddSupport(Support.Pinned(f1.N(8, 0)));
            var r1 = LinearStaticAnalysis.Run(f1.Model, Uniform(new LoadCase("q"), Between(b1, 0, 2), -10)
                .Add(new NodalLoad(f1.N(4, 0), Fz: -20)).Add(new NodalLoad(f1.N(6, 0), Fz: -20)));
            var label = book ? "4.31 (2I, solução)" : "4.31 (1,5I, figura)";
            var tol = book ? 0.012 : 1e-6;
            Check(label, "MA (kN·m)", book ? 8.96 : 10, MomentAt(r1, b1, 0), tol);
            Check(label, "MB (kN·m)", book ? -27.9 : -30, MomentAt(r1, b1, 2), tol);
            Check(label, "VA (kN)", book ? -8.43 : -10, r1.Reaction(f1.N(0, 0).Id).Fz, tol);
            Check(label, "VB (kN)", book ? 53.08 : 55, r1.Reaction(f1.N(2, 0).Id).Fz, tol);
            Check(label, "VE (kN)", book ? 15.35 : 15, r1.Reaction(f1.N(8, 0).Id).Fz, tol);
            if (book)
            {
                Check(label, "M em D (kN·m)", 30.7, MomentAt(r1, b1, 6), 0.005);
            }
        }

        var (f2, b2) = Beam(new[] { (0.0, 4.0, 1.5), (4.0, 10.0, 2.0), (10.0, 16.0, 1.0) }, 0.25);
        f2.Model.AddSupport(Support.Fixed(f2.N(0, 0)));
        f2.Model.AddSupport(Support.RollerZ(f2.N(4, 0)));
        f2.Model.AddSupport(Support.RollerZ(f2.N(10, 0)));
        f2.Model.AddSupport(Support.RollerZ(f2.N(14, 0)));
        var r2 = LinearStaticAnalysis.Run(f2.Model, Uniform(Uniform(new LoadCase("q"), Between(b2, 4, 10), -8), Between(b2, 14, 16), -6)
            .Add(new NodalLoad(f2.N(2, 0), Fz: -35)).Add(new NodalLoad(f2.N(13, 0), Fz: -20)));
        foreach (var (name, book, exact, value) in new[]
        {
            ("MA (kN·m)", -13.9, -13.75, MomentAt(r2, b2, 0)),
            ("MC (kN·m)", -24.6, -25.0, MomentAt(r2, b2, 4)),
            ("MD (kN·m)", -11.9, -12.0, MomentAt(r2, b2, 10)),
            ("MF (kN·m)", -12.0, -12.0, MomentAt(r2, b2, 14)),
            ("VA (kN)", 14.77, 14.6875, r2.Reaction(f2.N(0, 0).Id).Fz),
            ("VC (kN)", 46.3, 46.479, r2.Reaction(f2.N(4, 0).Id).Fz),
            ("VD (kN)", 26.85, 26.833, r2.Reaction(f2.N(10, 0).Id).Fz),
            ("VF (kN)", 27.03, 27.0, r2.Reaction(f2.N(14, 0).Id).Fz),
        })
        {
            Report("4.32", $"{name}, valor impresso", book, value);
            Check("4.32", $"{name}, análise independente", exact, value, 1e-4);
        }
    }
}
