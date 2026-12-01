using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Mais problemas de R. C. Hibbeler, <i>Resistência dos Materiais</i>, 7ª ed., Pearson, 2010, conferidos com a resolução
/// comentada de S. R. D. dos Santos (2016): capítulo 12 (linha elástica por integração, funções de descontinuidade,
/// superposição e vigas hiperestáticas). Problemas com resposta literal são resolvidos com valores escolhidos
/// (L = 4 m, a = 2 m, P = 10 kN, w = 10 kN/m, M0 = 10 kN·m, EI = 2·10⁴ kN·m²) e comparados com a fórmula da
/// resposta; os numéricos usam os dados do livro. v é a deflexão (positiva para cima) e θ = dv/dx. As páginas citadas
/// são as da resolução. Os dados são resumidos; o texto do livro e da resolução não está no repositório.
/// </summary>
public class HibbelerDeflectionTests
{
    private const double E = 2e8, I0 = 1e-4, EI = E * I0, L = 4, a = 2, P = 10, w = 10, M0 = 10;
    private readonly ITestOutputHelper _out;

    public HibbelerDeflectionTests(ITestOutputHelper output) => _out = output;

    private void Check(string problem, string quantity, double book, double reacao, double relative = 0.002)
    {
        var error = (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{problem} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        Assert.True(Math.Abs(error) <= relative, $"{problem}, {quantity}: livro {book}, obtido {reacao}.");
    }

    // ------------------------------------------------------------------ 12.1 e 12.2: integração direta

    /// <summary>
    /// 12.22 (p. 736): biapoiada com binário M0 em A: θmáx = θA = M0·L/(3EI), vmáx = √3·M0·L²/(27EI).
    /// 12.27 (p. 740): biapoiada com carga triangular de pico w0 no meio: θA = 5w0L³/(192EI), vmáx = w0L⁴/(120EI).
    /// 12.28 (p. 741): balanço engastado em B com carga triangular de 0 (ponta A) a w0 (engaste):
    /// vA = w0L⁴/(30EI), θA = w0L³/(24EI).
    /// </summary>
    [Fact]
    public void P12_22_27_28_integracao()
    {
        var b = new Line(Enumerable.Range(0, 41).Select(i => L * i / 40).ToArray()).Pin(0).Roller(L).M(0, M0);
        Check("12.22", "θA·EI/(M0L)", 1.0 / 3, Math.Abs(b.Theta(0)) * EI / (M0 * L));
        var vmax = Enumerable.Range(0, 4001).Select(i => Math.Abs(b.V(L * i / 4000))).Max();
        Check("12.22", "vmáx·EI/(M0L²)", Math.Sqrt(3) / 27, vmax * EI / (M0 * L * L));

        var c = new Line(new[] { 0, L / 2, L }).Pin(0).Roller(L).W(0, L / 2, 0, w).W(L / 2, L, w, 0);
        Check("12.27", "θA·EI/(wL³)", 5.0 / 192, Math.Abs(c.Theta(0)) * EI / (w * L * L * L));
        Check("12.27", "vmáx·EI/(wL⁴)", 1.0 / 120, -c.V(L / 2) * EI / Math.Pow(w * L, 1) / Math.Pow(L, 3));

        var d = new Line(new[] { 0, L }).Fixed(L).W(0, L, 0, w);
        Check("12.28", "vA·EI/(w0L⁴)", -1.0 / 30, d.V(0) * EI / (w * Math.Pow(L, 4)));
        Check("12.28", "θA·EI/(w0L³)", 1.0 / 24, d.Theta(0) * EI / (w * Math.Pow(L, 3)));
    }

    /// <summary>
    /// 12.25 e 12.26 (p. 738-739): balanço de 2a engastado em A com w na metade da ponta (C a B): θC = −wa³/EI,
    /// vB = −41wa⁴/(24EI), θB = −7wa³/(6EI), vC = −7wa⁴/(12EI).
    /// </summary>
    [Fact]
    public void P12_25_e_12_26_balanco_com_carga_na_metade()
    {
        var b = new Line(new[] { 0, a, 2 * a }).Fixed(0).W(a, 2 * a, w);
        double Unit(int power) => w * Math.Pow(a, power) / EI;
        Check("12.25", "θC", -1, b.Theta(a) / Unit(3));
        Check("12.25", "vB", -41.0 / 24, b.V(2 * a) / Unit(4));
        Check("12.26", "θB", -7.0 / 6, b.Theta(2 * a) / Unit(3));
        Check("12.26", "vC", -7.0 / 12, b.V(a) / Unit(4));
    }

    /// <summary>
    /// 12.3 (p. 718): biapoiada com P no meio: θA = −PL²/(16EI), vmáx = −PL³/(48EI). 12.4 (p. 719): pino A, rolete B
    /// a L e balanço de L/2 com P na ponta: v na ponta = −PL³/(8EI). 12.5 (p. 720): balanço engastado à direita com P
    /// a uma distância a da ponta livre: v na ponta = −P[3a(L − a)² + 2(L − a)³]/(6EI). 12.7 (p. 722): biapoiada com
    /// duas forças P a a das pontas: θA = Pa(a − L)/(2EI), v no meio = Pa(4a² − 3L²)/(24EI). 12.8 (p. 723): mancais a
    /// a das pontas, distantes b, forças P nas pontas: θA = Pab/(2EI), v no meio = Pab²/(8EI) (para cima).
    /// </summary>
    [Fact]
    public void P12_3_a_12_8_vigas_com_forcas()
    {
        var b = new Line(new[] { 0, L / 2, L }).Pin(0).Roller(L).P(L / 2, P);
        Check("12.3", "θA·EI/(PL²)", -1.0 / 16, b.Theta(0) * EI / (P * L * L));
        Check("12.3", "vmáx·EI/(PL³)", -1.0 / 48, b.V(L / 2) * EI / (P * L * L * L));

        var c = new Line(new[] { 0, L, 1.5 * L }).Pin(0).Roller(L).P(1.5 * L, P);
        Check("12.4", "v ponta·EI/(PL³)", -1.0 / 8, c.V(1.5 * L) * EI / (P * L * L * L));

        const double x = 1.5;
        var d = new Line(new[] { 0, x, L }).Fixed(L).P(x, P);
        Check("12.5", "v ponta", -P * (3 * x * (L - x) * (L - x) + 2 * Math.Pow(L - x, 3)) / (6 * EI), d.V(0));

        const double s = 1.2;
        var f = new Line(new[] { 0, s, L - s, L }).Pin(0).Roller(L).P(s, P).P(L - s, P);
        Check("12.7", "θA", P * s * (s - L) / (2 * EI), f.Theta(0));
        Check("12.7", "v meio", P * s * (4 * s * s - 3 * L * L) / (24 * EI), f.V(L / 2));

        const double span = 3;
        var g = new Line(new[] { 0, a, a + span / 2, a + span, 2 * a + span }).Roller(a).Pin(a + span).P(0, P).P(2 * a + span, P);
        Check("12.8", "θA", P * a * span / (2 * EI), g.Theta(a));
        Check("12.8", "v meio", P * a * span * span / (8 * EI), g.V(a + span / 2));
    }

    /// <summary>
    /// 12.9 e 12.10 (p. 724-725): balanço engastado em A com dois trechos, AB de inércia IAB e BC (ponta, comprimento
    /// l) de inércia IBC, P na ponta C: vC = −(P/3E)[(L³ − l³)/IAB + l³/IBC], θC = −(P/2E)[(L² − l²)/IAB + l²/IBC]
    /// (com θ medido a partir de C, como na resolução, o sinal muda). 12.11 e 12.12 (p. 726-727): rolete A, e em B um
    /// apoio que deixa subir e descer mas impede o giro, P no meio: θA = −3PL²/(8EI), vC = −PL³/(6EI) e
    /// vB = −11PL³/(48EI).
    /// </summary>
    [Fact]
    public void P12_9_a_12_12_inercia_variavel_e_apoio_deslizante()
    {
        const double l = 1.5, iab = 2e-4, ibc = 1e-4;
        var b = new Line(new[] { 0, L - l, L }, inertiaAt: x => x < L - l ? iab : ibc).Fixed(0).P(L, P);
        Check("12.9", "vC", -P / (3 * E) * ((L * L * L - l * l * l) / iab + l * l * l / ibc), b.V(L));
        Check("12.10", "|θC|", P / (2 * E) * ((L * L - l * l) / iab + l * l / ibc), Math.Abs(b.Theta(L)));

        var c = new Line(new[] { 0, L / 2, L }).Roller(0).Slide(L).P(L / 2, P);
        Check("12.11", "θA·EI/(PL²)", -3.0 / 8, c.Theta(0) * EI / (P * L * L));
        Check("12.11", "vC·EI/(PL³)", -1.0 / 6, c.V(L / 2) * EI / (P * L * L * L));
        Check("12.12", "vB·EI/(PL³)", -11.0 / 48, c.V(L) * EI / (P * L * L * L));
    }

    /// <summary>
    /// 12.14 e 12.15 (p. 729-730): biapoiada com binário M0 em A: θA = −M0L/(3EI), vmáx = −0,0642M0L²/(EI), v no meio
    /// = −M0L²/(16EI), θB = M0L/(6EI). 12.18 e 12.19 (p. 732-733): pino A, rolete B a L, balanço até C a 2L com binário
    /// M0 em C: vC = −5M0L²/(6EI), |θC| = 4M0L/(3EI), θA = M0L/(6EI). 12.20 e 12.21 (p. 734-735): balanço de L engastado
    /// em A com w nos primeiros a: θB = −wa³/(6EI), vB = wa³(a − 4L)/(24EI).
    /// </summary>
    [Fact]
    public void P12_14_a_12_21_binarios_e_carga_parcial()
    {
        var b = new Line(Enumerable.Range(0, 41).Select(i => L * i / 40).ToArray()).Pin(0).Roller(L).M(0, -M0);
        Check("12.14", "θA·EI/(M0L)", -1.0 / 3, b.Theta(0) * EI / (M0 * L));
        Check("12.14", "vmáx·EI/(M0L²)", -0.0642, Enumerable.Range(0, 4001).Select(i => b.V(L * i / 4000)).Min() * EI / (M0 * L * L), 0.002);
        Check("12.15", "v meio·EI/(M0L²)", -1.0 / 16, b.V(L / 2) * EI / (M0 * L * L));
        Check("12.15", "θB·EI/(M0L)", 1.0 / 6, b.Theta(L) * EI / (M0 * L));

        var c = new Line(new[] { 0, L, 2 * L }).Pin(0).Roller(L).M(2 * L, -M0);
        Check("12.18", "vC·EI/(M0L²)", -5.0 / 6, c.V(2 * L) * EI / (M0 * L * L));
        Check("12.18", "|θC|·EI/(M0L)", 4.0 / 3, Math.Abs(c.Theta(2 * L)) * EI / (M0 * L));
        Check("12.19", "θA·EI/(M0L)", 1.0 / 6, c.Theta(0) * EI / (M0 * L));

        var d = new Line(new[] { 0, a, L }).Fixed(0).W(0, a, w);
        Check("12.20", "θB", -w * a * a * a / (6 * EI), d.Theta(L));
        Check("12.21", "vB", w * a * a * a * (a - 4 * L) / (24 * EI), d.V(L));
    }

    // ------------------------------------------------------------------ 12.3: funções de descontinuidade

    /// <summary>
    /// 12.35, 12.43 e 12.44 (p. 747, 753): biapoiada de 2a com w na metade esquerda: θA = −3wa³/(16EI),
    /// θB = 7wa³/(48EI), vC (no meio) = −5wa⁴/(48EI).
    /// </summary>
    [Fact]
    public void P12_35_43_44_biapoiada_com_carga_na_metade()
    {
        var b = new Line(new[] { 0, a, 2 * a }).Pin(0).Roller(2 * a).W(0, a, w);
        double Unit(int power) => w * Math.Pow(a, power) / EI;
        Check("12.35", "θA", -3.0 / 16, b.Theta(0) / Unit(3));
        Check("12.35", "θB", 7.0 / 48, b.Theta(2 * a) / Unit(3));
        Check("12.43", "vC", -5.0 / 48, b.V(a) / Unit(4));
    }

    /// <summary>
    /// 12.39 (p. 750): biapoiada de 10 m, 3 kN/m nos 4 m da esquerda e 50 kN a 7 m: v(7 m) = −835/EI kN·m³ e
    /// θA = −279/EI kN·m². 12.47 (p. 756): apoios a 0 e 5 m, balanço até 8 m, 2 kN/m no vão e 8 kN na ponta C:
    /// θA = 9,58/EI e vC = −161/EI. 12.49 (p. 757): balanço C de 2 m à esquerda do rolete A, pino B a 5 m; 150 kN/m
    /// de C a A, caindo linearmente a zero em B: vC = −720/EI e θA = 210/EI.
    /// </summary>
    [Fact]
    public void P12_39_47_49_cargas_numericas()
    {
        var b = new Line(new[] { 0.0, 4, 7, 10 }).Pin(0).Roller(10).W(0, 4, 3).P(7, 50);
        Check("12.39", "v(7)·EI", -835, b.V(7) * EI, 0.002);
        Check("12.39", "θA·EI", -279, b.Theta(0) * EI, 0.002);

        var c = new Line(new[] { 0.0, 5, 8 }).Pin(0).Roller(5).W(0, 5, 2).P(8, 8);
        Check("12.47", "θA·EI", 9.58, c.Theta(0) * EI, 0.003);
        Check("12.47", "vC·EI", -161, c.V(8) * EI, 0.003);

        var d = new Line(new[] { 0.0, 2, 5 }).Roller(2).Pin(5).W(0, 2, 150).W(2, 5, 150, 0);
        Check("12.49", "vC·EI", -720, d.V(0) * EI, 0.002);
        Check("12.49", "θA·EI", 210, d.Theta(2) * EI, 0.002);
    }

    /// <summary>
    /// 12.50 a 12.52 (p. 758-760): balanço C de comprimento L à esquerda do rolete A, vão AB de L com pino em B, w
    /// só no balanço: θA = wL³/(6EI), vC = −7wL⁴/(24EI), θB = −wL³/(12EI).
    /// </summary>
    [Fact]
    public void P12_50_a_12_52_balanco_carregado()
    {
        var b = new Line(new[] { 0, L, 2 * L }).Roller(L).Pin(2 * L).W(0, L, w);
        double Unit(int power) => w * Math.Pow(L, power) / EI;
        Check("12.50", "θA", 1.0 / 6, b.Theta(L) / Unit(3));
        Check("12.51", "vC", -7.0 / 24, b.V(0) / Unit(4));
        Check("12.52", "θB", -1.0 / 12, b.Theta(2 * L) / Unit(3));
    }

    /// <summary>
    /// 12.54 (p. 762): pino A, rolete B a 8 m, balanço até C a 12 m com 75 kN na ponta: θC = −1400/EI e
    /// ΔC = −4800/EI. 12.55 (p. 762): balanço com P na ponta: θB = −PL²/(2EI), ΔB = −PL³/(3EI). 12.61 (p. 766):
    /// biapoiada de 4a com três forças P a a, 2a e 3a: θA = −5Pa²/(2EI), Δ no meio = −19Pa³/(6EI). 12.66 (p. 770):
    /// pino A, rolete B a 6 m, binário de 8 kN·m na ponta C a 9 m: θA = 8/EI, θB = −16/EI, θC = −40/EI. 12.67
    /// (p. 771): P na ponta livre A, rolete B a a, e em C (a 3a) apoio que deixa subir e descer e impede o giro:
    /// θA = 5Pa²/(2EI), ΔA = −7Pa³/(3EI).
    /// </summary>
    [Fact]
    public void P12_54_a_12_67_macaulay()
    {
        var b = new Line(new[] { 0.0, 8, 12 }).Pin(0).Roller(8).P(12, 75);
        Check("12.54", "θC·EI", -1400, b.Theta(12) * EI);
        Check("12.54", "ΔC·EI", -4800, b.V(12) * EI);

        var c = new Line(new[] { 0, L }).Fixed(0).P(L, P);
        Check("12.55", "θB·EI/(PL²)", -0.5, c.Theta(L) * EI / (P * L * L));
        Check("12.55", "ΔB·EI/(PL³)", -1.0 / 3, c.V(L) * EI / (P * L * L * L));

        var d = new Line(new[] { 0, a, 2 * a, 3 * a, 4 * a }).Pin(0).Roller(4 * a).P(a, P).P(2 * a, P).P(3 * a, P);
        Check("12.61", "θA·EI/(Pa²)", -2.5, d.Theta(0) * EI / (P * a * a));
        Check("12.61", "ΔC·EI/(Pa³)", -19.0 / 6, d.V(2 * a) * EI / (P * a * a * a));

        var f = new Line(new[] { 0.0, 6, 9 }).Pin(0).Roller(6).M(9, 8);
        Check("12.66", "|θA|·EI", 8, Math.Abs(f.Theta(0)) * EI);
        Check("12.66", "|θB|·EI", 16, Math.Abs(f.Theta(6)) * EI);
        Check("12.66", "|θC|·EI", 40, Math.Abs(f.Theta(9)) * EI);

        var g = new Line(new[] { 0, a, 3 * a }).Roller(a).Slide(3 * a).P(0, P);
        Check("12.67", "θA·EI/(Pa²)", 2.5, g.Theta(0) * EI / (P * a * a));
        Check("12.67", "ΔA·EI/(Pa³)", -7.0 / 3, g.V(0) * EI / (P * a * a * a));
    }

    /// <summary>
    /// 12.57 e 12.58 (p. 764): balanço de 2a engastado em A com P na ponta B e binário Pa no meio C, no sentido que soma
    /// à flecha: θB = −3Pa²/EI, ΔC = −4Pa³/(3EI), θC = −5Pa²/(2EI), ΔB = −25Pa³/(6EI). 12.62 (p. 767): balanço
    /// engastado em C com AB (ponta, L/2) de inércia I e BC de 2I, P na ponta A: θmáx = 5PL²/(16EI),
    /// Δmáx = −3PL³/(16EI). 12.64 e 12.65 (p. 769-770): eixo biapoiado de 4a com binários M0 iguais em C (a a) e D (a
    /// 3a): |θC| = M0a/(6EI) (12.64 pede θA, que a resolução dá só pela figura).
    /// </summary>
    [Fact]
    public void P12_57_a_12_65_binarios()
    {
        Line Cantilever(double sense) => new Line(new[] { 0, a, 2 * a }).Fixed(0).P(2 * a, P).M(a, sense * P * a);
        var b = Math.Abs(Cantilever(1).V(2 * a)) > Math.Abs(Cantilever(-1).V(2 * a)) ? Cantilever(1) : Cantilever(-1);
        Check("12.57", "θB·EI/(Pa²)", -3, b.Theta(2 * a) * EI / (P * a * a));
        Check("12.57", "ΔC·EI/(Pa³)", -4.0 / 3, b.V(a) * EI / (P * a * a * a));
        Check("12.58", "θC·EI/(Pa²)", -2.5, b.Theta(a) * EI / (P * a * a));
        Check("12.58", "ΔB·EI/(Pa³)", -25.0 / 6, b.V(2 * a) * EI / (P * a * a * a));

        var c = new Line(new[] { 0, L / 2, L }, inertiaAt: x => x < L / 2 ? I0 : 2 * I0).Fixed(L).P(0, P);
        Check("12.62", "θmáx·EI/(PL²)", 5.0 / 16, Math.Abs(c.Theta(0)) * EI / (P * L * L));
        Check("12.62", "Δmáx·EI/(PL³)", -3.0 / 16, c.V(0) * EI / (P * L * L * L));

        var d = new Line(new[] { 0, a, 3 * a, 4 * a }).Pin(0).Roller(4 * a).M(a, M0).M(3 * a, M0);
        Check("12.65", "|θC|·EI/(M0a)", 1.0 / 6, Math.Abs(d.Theta(a)) * EI / (M0 * a));
    }

    /// <summary>
    /// 12.71 (p. 774): eixo biapoiado de 2a com P a a/2 e 3a/2: Δmáx = −11Pa³/(48EI). 12.72 (p. 775): pino A, rolete
    /// B a 2a, P no meio do vão e F na ponta C do balanço (a 3a): com F = P/4 a deflexão em C é nula. 12.78 (p. 779):
    /// biapoiada de a + b com binário M0 a a: ΔC = M0ab(b − a)/(3EI(a + b)) e θB = M0(b³ + 3ab² − 2a³)/(6EI(a + b)²).
    /// 12.79 e 12.80 (p. 780): eixo com P em x = 0, 2a e 4a e mancais em a e 3a: |θB| = 3Pa²/(4EI), |ΔC| = 13Pa³/(12EI),
    /// |θC| = 5Pa²/(4EI), |ΔD| = Pa³/(3EI).
    /// </summary>
    [Fact]
    public void P12_71_a_12_80_eixos()
    {
        var b = new Line(new[] { 0, a / 2, a, 1.5 * a, 2 * a }).Pin(0).Roller(2 * a).P(a / 2, P).P(1.5 * a, P);
        Check("12.71", "Δmáx·EI/(Pa³)", -11.0 / 48, b.V(a) * EI / (P * a * a * a));

        var c = new Line(new[] { 0, a, 2 * a, 3 * a }).Pin(0).Roller(2 * a).P(a, P).P(3 * a, P / 4);
        Assert.True(Math.Abs(c.V(3 * a)) < 1e-12, $"12.72: deflexão em C {c.V(3 * a)}");
        _out.WriteLine($"12.72 | ΔC com F = P/4 | livro 0 | Reação {c.V(3 * a):E2}");

        const double bb = 3;
        var d = new Line(new[] { 0, a, a + bb }).Pin(0).Roller(a + bb).M(a, M0);
        Check("12.78", "|ΔC|", M0 * a * bb * (bb - a) / (3 * EI * (a + bb)), Math.Abs(d.V(a)));
        Check("12.78", "|θB|", M0 * (bb * bb * bb + 3 * a * bb * bb - 2 * a * a * a) / (6 * EI * (a + bb) * (a + bb)), Math.Abs(d.Theta(a + bb)));

        var f = new Line(new[] { 0, a, 2 * a, 3 * a, 4 * a }).Pin(a).Roller(3 * a).P(0, P).P(2 * a, P).P(4 * a, P);
        Check("12.79", "|θB|·EI/(Pa²)", 0.75, Math.Abs(f.Theta(3 * a)) * EI / (P * a * a));
        Check("12.79", "|ΔC|·EI/(Pa³)", 13.0 / 12, Math.Abs(f.V(4 * a)) * EI / (P * a * a * a));
        Check("12.80", "|θC|·EI/(Pa²)", 1.25, Math.Abs(f.Theta(4 * a)) * EI / (P * a * a));
        Check("12.80", "|ΔD|·EI/(Pa³)", 1.0 / 3, Math.Abs(f.V(2 * a)) * EI / (P * a * a * a));
    }

    /// <summary>
    /// 12.84 (p. 783): eixo biapoiado com inércia 2I no meio (de L/4 a 3L/4) e I nas pontas, P no meio:
    /// Δmáx = 3PL³/(256EI). 12.86 (p. 784): biapoiada de 3a com w no primeiro e no último terço: θB = −7wa³/(12EI) e
    /// ΔC = −25wa⁴/(48EI). 12.87 (p. 785): mancais A (0) e B (2a), P em C (a) e na ponta D (3a): |θA| = Pa²/(12EI) e
    /// |ΔD| = 3Pa³/(4EI). 12.88 (p. 786): T de aço (I = 30·10⁶ mm⁴, E = 200 GPa), biapoiado de 2 m com 25 kN/m e 25 kN
    /// no meio: θB = 0,00243 rad e ΔC = 1,56 mm.
    /// </summary>
    [Fact]
    public void P12_84_a_12_88_superposicao()
    {
        var b = new Line(new[] { 0, L / 4, L / 2, 3 * L / 4, L }, inertiaAt: x => x > L / 4 && x < 3 * L / 4 ? 2 * I0 : I0)
            .Pin(0).Roller(L).P(L / 2, P);
        Check("12.84", "Δmáx·EI/(PL³)", -3.0 / 256, b.V(L / 2) * EI / (P * L * L * L));

        var c = new Line(new[] { 0, a, 1.5 * a, 2 * a, 3 * a }).Pin(0).Roller(3 * a).W(0, a, w).W(2 * a, 3 * a, w);
        Check("12.86", "|θB|·EI/(wa³)", 7.0 / 12, Math.Abs(c.Theta(3 * a)) * EI / (w * a * a * a));
        Check("12.86", "ΔC·EI/(wa⁴)", -25.0 / 48, c.V(1.5 * a) * EI / (w * Math.Pow(a, 4)));

        var d = new Line(new[] { 0, a, 2 * a, 3 * a }).Pin(0).Roller(2 * a).P(a, P).P(3 * a, P);
        Check("12.87", "|θA|·EI/(Pa²)", 1.0 / 12, Math.Abs(d.Theta(0)) * EI / (P * a * a));
        Check("12.87", "|ΔD|·EI/(Pa³)", 0.75, Math.Abs(d.V(3 * a)) * EI / (P * a * a * a));

        var f = new Line(new[] { 0.0, 1, 2 }, inertia: 30e-6).Pin(0).Roller(2).W(0, 2, 25).P(1, 25);
        Check("12.88", "|θB| (rad)", 0.00243, Math.Abs(f.Theta(2)), 0.002);
        Check("12.88", "ΔC (mm)", -1.56, f.V(1) * 1000, 0.003);
    }

    // ------------------------------------------------------------------ 12.5 a 12.9: superposição e hiperestáticas

    /// <summary>
    /// 12.93 (p. 789): apoios a a e 2a, balanços de a com binários M0 nas pontas e P no meio: com M0 = Pa/6 a deflexão
    /// no meio é nula. 12.143 (p. 827): o mesmo com w no vão central: M0 = 5wa²/48. 12.98 (p. 792): haste presa em A
    /// por pino com mola de torção k e força P na ponta: Δ = PL²/k + PL³/(3EI). 12.136 (p. 821): pino A, rolete B a 2a,
    /// w no balanço BC de a: θA = wa³/(6EI), ΔC = 11wa⁴/(24EI). 12.137 (p. 822): balanço C de L com w, rolete A, pino B
    /// a 2L: deflexão máxima entre A e B = wL⁴/(18√3·EI). 12.138 (p. 823): pino A, rolete B a 2a, balanço até C a 3a e P
    /// a a: θB = Pa²/(4EI), ΔC = Pa³/(4EI).
    /// </summary>
    [Fact]
    public void P12_93_a_12_143_superposicao()
    {
        double Center(double moment, bool uniform)
        {
            var line = new Line(new[] { 0, a, 1.5 * a, 2 * a, 3 * a }).Pin(a).Roller(2 * a).M(0, moment).M(3 * a, -moment);
            if (uniform)
            {
                line.W(a, 2 * a, w);
            }
            else
            {
                line.P(1.5 * a, P);
            }

            return line.V(1.5 * a);
        }

        double Zero(bool uniform)
        {
            // Binário (com o sentido) que anula a deflexão no meio: a resposta é linear no binário.
            var v0 = Center(0, uniform);
            return -v0 / (Center(1, uniform) - v0);
        }

        Check("12.93", "M0/(Pa)", 1.0 / 6, Math.Abs(Zero(false)) / (P * a));
        Check("12.143", "M0/(wa²)", 5.0 / 48, Math.Abs(Zero(true)) / (w * a * a));

        const double k = 5000;
        var b = new Line(new[] { 0, L }).RotationalSpring(0, k).P(L, P);
        Check("12.98", "Δ", P * L * L / k + P * L * L * L / (3 * EI), -b.V(L));

        var c = new Line(new[] { 0, 2 * a, 3 * a }).Pin(0).Roller(2 * a).W(2 * a, 3 * a, w);
        Check("12.136", "|θA|·EI/(wa³)", 1.0 / 6, Math.Abs(c.Theta(0)) * EI / (w * a * a * a));
        Check("12.136", "|ΔC|·EI/(wa⁴)", 11.0 / 24, Math.Abs(c.V(3 * a)) * EI / (w * Math.Pow(a, 4)));

        var d = new Line(Enumerable.Range(0, 81).Select(i => 2 * L * i / 80).ToArray()).Roller(L).Pin(2 * L).W(0, L, w);
        var between = Enumerable.Range(0, 2001).Select(i => Math.Abs(d.V(L + L * i / 2000))).Max();
        Check("12.137", "vmáx·EI/(wL⁴)", 1 / (18 * Math.Sqrt(3)), between * EI / (w * Math.Pow(L, 4)));

        var f = new Line(new[] { 0, a, 2 * a, 3 * a }).Pin(0).Roller(2 * a).P(a, P);
        Check("12.138", "|θB|·EI/(Pa²)", 0.25, Math.Abs(f.Theta(2 * a)) * EI / (P * a * a));
        Check("12.138", "|ΔC|·EI/(Pa³)", 0.25, Math.Abs(f.V(3 * a)) * EI / (P * a * a * a));
    }

    /// <summary>
    /// 12.139 (p. 823): W200 × 36 (I = 34,4·10⁶ mm⁴) biapoiada de 4,8 m, 100 kN/m na metade esquerda e binário de
    /// 7,5 kN·m em B no sentido que soma à flecha: ΔC = 51,80 mm no meio.
    /// </summary>
    [Fact]
    public void P12_139_perfil_com_carga_parcial_e_binario()
    {
        double Center(double moment) => new Line(new[] { 0, 2.4, 4.8 }, inertia: 34.4e-6).Pin(0).Roller(4.8).W(0, 2.4, 100).M(4.8, moment).V(2.4);
        var deflection = Math.Max(Math.Abs(Center(7.5)), Math.Abs(Center(-7.5)));
        Check("12.139", "ΔC (mm)", 51.80, deflection * 1000, 0.002);
    }

    /// <summary>
    /// 12.108 (p. 801): engastada em A, rolete em B, P a a do engaste: com a = (2 − √2)L o maior momento positivo
    /// (sob a carga) iguala o negativo (no engaste). 12.113 (p. 805): engastada em A, rolete em B com binário M0 em B:
    /// MA = M0/2, By = 3M0/(2L). 12.114 (p. 805): biengastada com binários M0 opostos a L/3 e 2L/3: Ay = By = 0 e
    /// MA = MB = M0/3. 12.142 (p. 826): biengastada com carga triangular de w0 em A a zero em B: MA = w0L²/20 e
    /// MB = w0L²/30.
    /// </summary>
    [Fact]
    public void P12_108_a_12_142_hiperestaticas()
    {
        var x = (2 - Math.Sqrt(2)) * L;
        var b = new Line(new[] { 0, x, L }).Fixed(0).Roller(L).P(x, P);
        Check("12.108", "M sob a carga / M no engaste", 1, Math.Abs(b.Moment(x) / b.Moment(0)), 1e-6);

        var c = new Line(new[] { 0, L }).Fixed(0).Roller(L).M(L, M0);
        Check("12.113", "MA/M0", 0.5, Math.Abs(c.Reaction(0).My) / M0);
        Check("12.113", "By·L/M0", 1.5, Math.Abs(c.Reaction(L).Fz) * L / M0);

        var d = new Line(new[] { 0, L / 3, 2 * L / 3, L }).Fixed(0).Fixed(L).M(L / 3, M0).M(2 * L / 3, -M0);
        Check("12.114", "MA/M0", 1.0 / 3, Math.Abs(d.Reaction(0).My) / M0);
        Check("12.114", "MB/M0", 1.0 / 3, Math.Abs(d.Reaction(L).My) / M0);
        Assert.True(Math.Abs(d.Reaction(0).Fz) < 1e-9 && Math.Abs(d.Reaction(L).Fz) < 1e-9, "12.114: Ay e By deveriam ser nulos.");

        var f = new Line(new[] { 0, L }).Fixed(0).Fixed(L).W(0, L, w, 0);
        Check("12.142", "MA/(w0L²)", 1.0 / 20, Math.Abs(f.Reaction(0).My) / (w * L * L));
        Check("12.142", "MB/(w0L²)", 1.0 / 30, Math.Abs(f.Reaction(L).My) / (w * L * L));
    }

    /// <summary>
    /// 12.122 (p. 811): eixo em três mancais (0, 2 e 4 m) com 400 N a 1 e 3 m: By = 550 N, Ay = Cy = 125 N. 12.129
    /// (p. 816): viga contínua de dois vãos L com w: By = 5wL/4, Ay = Cy = 3wL/8. 12.130 (p. 817): o mesmo com mola k no
    /// apoio central: F = 5wkL⁴/(4(6EI + kL³)).
    /// </summary>
    [Fact]
    public void P12_122_a_12_130_continuas()
    {
        var b = new Line(new[] { 0.0, 1, 2, 3, 4 }).Pin(0).Roller(2).Roller(4).P(1, 0.4).P(3, 0.4);
        Check("12.122", "By (N)", 550, b.Reaction(2).Fz * 1000);
        Check("12.122", "Ay (N)", 125, b.Reaction(0).Fz * 1000);

        var c = new Line(new[] { 0, L, 2 * L }).Pin(0).Roller(L).Roller(2 * L).W(0, 2 * L, w);
        Check("12.129", "By/(wL)", 1.25, c.Reaction(L).Fz / (w * L));
        Check("12.129", "Ay/(wL)", 3.0 / 8, c.Reaction(0).Fz / (w * L));

        const double k = 3000;
        var d = new Line(new[] { 0, L, 2 * L }).Pin(0).Spring(L, k).Roller(2 * L).W(0, 2 * L, w);
        Check("12.130", "F mola", 5 * w * k * Math.Pow(L, 4) / (4 * (6 * EI + k * L * L * L)), -d.V(L) * k);
    }

    /// <summary>
    /// 12.131 (p. 818): viga AB biapoiada de 3 m (I = 200·10⁶ mm⁴) com haste de aço CD de 18 mm e 1,25 m soldada no
    /// meio e presa embaixo; a haste esfria 80 °C (α = 12·10⁻⁶/°C, E = 200 GPa): FCD = 31,07 kN.
    /// </summary>
    [Fact]
    public void P12_131_haste_resfriada()
    {
        var model = StructuralModel.Plane();
        var a1 = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, 1.5, 0);
        var b1 = model.AddPlaneNode(3, 3, 0);
        var d = model.AddPlaneNode(4, 1.5, -1.25);
        var steel = new Material("aço", E, 0, E / 2.6, 12e-6);
        var beam = Section.Plane("viga", 1, 200e-6);
        model.AddMember(new Member(1, a1, c, beam, steel));
        model.AddMember(new Member(2, c, b1, beam, steel));
        var rod = model.AddMember(new Member(3, d, c, Section.Plane("haste", Math.PI * 0.009 * 0.009, 1e-9), steel, MemberBehavior.Truss));
        model.AddSupport(new Support(a1, new[] { true, false, true, false, false, false }));
        model.AddSupport(new Support(b1, new[] { false, false, true, false, false, false }));
        model.AddSupport(new Support(d, new[] { true, false, true, false, false, false }));
        var lc = new LoadCase("ΔT").Add(new MemberTemperatureLoad(rod, -80));
        var r = LinearStaticAnalysis.Run(model, lc);
        Check("12.131", "FCD (kN)", 31.07, Math.Abs(r.InternalForcesAt(3, 0.5).N), 0.002);
    }

    // ------------------------------------------------------------------ capítulo 13: flambagem e colunas excêntricas

    /// <summary>Coluna vertical de 32 barras no plano XZ, base em z = 0, com os vínculos dados (Ux, Uz, Ry) na base e no topo.</summary>
    private static (StructuralModel Model, Node[] Nodes) Column(double length, double inertia, double area, double modulus,
        (bool Ux, bool Uz, bool Ry) bottom, (bool Ux, bool Uz, bool Ry)? top, int count = 32)
    {
        var m = StructuralModel.Plane();
        var mat = new Material("material", modulus, 0, modulus / 2.6);
        var nodes = Enumerable.Range(0, count + 1).Select(i => m.AddPlaneNode(i + 1, 0, length * i / count)).ToArray();
        for (var i = 0; i < count; i++)
        {
            m.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Section.Plane("coluna", area, inertia), mat));
        }

        m.AddSupport(new Support(nodes[0], new[] { bottom.Ux, false, bottom.Uz, false, bottom.Ry, false }));
        if (top is { } t)
        {
            m.AddSupport(new Support(nodes[^1], new[] { t.Ux, false, t.Uz, false, t.Ry, false }));
        }

        return (m, nodes);
    }

    private static double Critical(StructuralModel m, Node top) =>
        BucklingAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(top, Fz: -1))).Modes[0].Factor;

    /// <summary>
    /// 13.42 (p. 868): coluna biengastada: Pcr = 4π²EI/L². 13.43 (p. 869): engastada e articulada: Pcr = 20,19EI/L².
    /// 13.44 (p. 870): articulada na base e, no topo, apoio que impede o giro e deixa deslocar lateralmente:
    /// Pcr = π²EI/(4L²). 13.4 (p. 829): a seção do 13.3 (I = 184.166,7 mm⁴, L = 4 m, aço), engastada e articulada:
    /// 46,4 kN. 13.16 e 13.17 (p. 840-841): perfil I de abas 200 × 10 mm e alma 150 × 10 mm (Iy = 13,3458·10⁶ mm⁴),
    /// L = 9 m: biengastada 1300 kN e biarticulada 325,2 kN. 13.20 e 13.21 (p. 843): madeira 50 × 100 mm, E = 12 GPa,
    /// L = 3 m: biarticulada 13,7 kN e engastada e articulada 28 kN (a resolução usa K = 0,7).
    /// </summary>
    [Fact]
    public void P13_colunas_ideais()
    {
        var unit = EI / (L * L);
        var c1 = Column(L, I0, 1, E, (true, true, true), (true, false, true));
        Check("13.42", "Pcr·L²/(EI)", 4 * Math.PI * Math.PI, Critical(c1.Model, c1.Nodes[^1]) / unit, 0.002);
        var c2 = Column(L, I0, 1, E, (true, true, true), (true, false, false));
        Check("13.43", "Pcr·L²/(EI)", 20.19, Critical(c2.Model, c2.Nodes[^1]) / unit, 0.002);
        var c3 = Column(L, I0, 1, E, (true, true, false), (false, false, true));
        Check("13.44", "Pcr·L²/(EI)", Math.PI * Math.PI / 4, Critical(c3.Model, c3.Nodes[^1]) / unit, 0.002);

        var c4 = Column(4, 184166.667e-12, 1, E, (true, true, true), (true, false, false));
        Check("13.4", "Pcr (kN)", 46.4, Critical(c4.Model, c4.Nodes[^1]), 0.005);

        const double iy = 13.3458e-6;
        var c5 = Column(9, iy, 1, E, (true, true, true), (true, false, true));
        Check("13.16", "Pcr (kN)", 1300, Critical(c5.Model, c5.Nodes[^1]), 0.002);
        var c6 = Column(9, iy, 1, E, (true, true, false), (true, false, false));
        Check("13.17", "Pcr (kN)", 325.2, Critical(c6.Model, c6.Nodes[^1]), 0.002);

        var wood = 0.1 * Math.Pow(0.05, 3) / 12;
        var c7 = Column(3, wood, 1, 12e6, (true, true, false), (true, false, false));
        Check("13.20", "Pcr (kN)", 13.7, Critical(c7.Model, c7.Nodes[^1]), 0.003);
        var c8 = Column(3, wood, 1, 12e6, (true, true, true), (true, false, false));
        Check("13.21", "Pcr (kN)", 28, Critical(c8.Model, c8.Nodes[^1]), 0.005);
    }

    /// <summary>
    /// 13.2 (p. 825): barra rígida articulada na base com mola horizontal k no topo: Pcr = kL.
    /// </summary>
    [Fact]
    public void P13_2_barra_rigida_com_mola()
    {
        const double k = 50;
        var (m, nodes) = Column(L, 1e3, 1, E, (true, true, false), null, 4);
        m.AddSupport(new Support(nodes[^1], new[] { false, false, false, false, false, false }, new[] { k, 0, 0, 0, 0, 0 }));
        Check("13.2", "Pcr/(kL)", 1, Critical(m, nodes[^1]) / (k * L), 1e-4);
    }

    /// <summary>
    /// Vigas-coluna em 2ª ordem (P-Delta). 13.45 (p. 871): biarticulada com F no meio e P axial:
    /// Mmáx = (F/2)·√(EI/P)·tg(√(P/EI)·L/2). 13.46 (p. 872): biarticulada com peso w e P axial:
    /// Mmáx = (wEI/P)·[sec(√(P/EI)·L/2) − 1]. 13.54 (p. 858): haste de bronze de 100 mm (E = 101 GPa) em balanço de
    /// 2 m com P = 173,7 kN excêntrica de 10 mm: deflexão no topo 16,5 mm. 13.53 (p. 857): a mesma haste com 200 kN e
    /// L = 1,7064 m chega a 69 MPa. 13.66 (p. 888): W360 × 79 (Ix = 227·10⁶ mm⁴, A = 10.100 mm², d = 354 mm) em
    /// balanço de 5,5 m, P = 375 kN excêntrica de 250 mm: deflexão no topo 34,85 mm e tensão máxima 120,4 MPa.
    /// </summary>
    [Fact]
    public void P13_vigas_coluna_em_segunda_ordem()
    {
        const double axial = 0.5 * 9.8696 * EI / (L * L), force = 10;
        var k = Math.Sqrt(axial / EI);
        var (m1, n1) = Column(L, I0, 1, E, (true, true, false), (true, false, false));
        var lc1 = new LoadCase("F").Add(new NodalLoad(n1[^1], Fz: -axial)).Add(new NodalLoad(n1[16], Fx: force));
        var r1 = PDeltaAnalysis.Run(m1, lc1);
        Check("13.45", "Mmáx (kN·m)", force / 2 * Math.Sqrt(EI / axial) * Math.Tan(k * L / 2), Math.Abs(r1.InternalForcesAt(17, 0).My), 0.002);

        var (m2, n2) = Column(L, I0, 1, E, (true, true, false), (true, false, false));
        var lc2 = new LoadCase("w").Add(new NodalLoad(n2[^1], Fz: -axial));
        foreach (var member in m2.Members)
        {
            lc2.Add(new MemberDistributedLoad(member, LoadDirection.GlobalX, w, w));
        }

        var r2 = PDeltaAnalysis.Run(m2, lc2);
        Check("13.46", "Mmáx (kN·m)", w * EI / axial * (1 / Math.Cos(k * L / 2) - 1), Math.Abs(r2.InternalForcesAt(17, 0).My), 0.003);

        (double Top, double Stress) Eccentric(double length, double inertia, double area, double modulus, double p, double e, double c)
        {
            var (m, n) = Column(length, inertia, area, modulus, (true, true, true), null);
            var r = PDeltaAnalysis.Run(m, new LoadCase("P").Add(new NodalLoad(n[^1], Fz: -p, My: p * e)));
            var top = Math.Abs(r.Displacement(n[^1].Id).Ux);
            var moment = Math.Abs(r.Reaction(n[0].Id).My);
            return (top, (p / area + moment * c / inertia) / 1000);
        }

        var rod = Math.PI * Math.Pow(0.05, 4) / 4;
        Check("13.54", "deflexão no topo (mm)", 16.5, Eccentric(2, rod, Math.PI * 0.05 * 0.05, 101e6, 173.7, 0.010, 0.05).Top * 1000, 0.003);
        Check("13.53", "tensão máxima (MPa)", 69, Eccentric(1.7064, rod, Math.PI * 0.05 * 0.05, 101e6, 200, 0.010, 0.05).Stress, 0.002);
        var (topW, stressW) = Eccentric(5.5, 227e-6, 10100e-6, E, 375, 0.25, 0.177);
        Check("13.66", "deflexão no topo (mm)", 34.85, topW * 1000, 0.002);
        Check("13.66", "tensão máxima (MPa)", 120.4, stressW, 0.002);
    }

    // ------------------------------------------------------------------ capítulo 6: reações e momentos (estática)

    /// <summary>
    /// Reações de vigas do capítulo 6 (diagramas de força cortante e momento fletor). Binários positivos no sentido
    /// anti-horário. 6.1 (p. 256): 24 kN na ponta, mancais a 0,25 e 1,05 m: RA = 31,5 kN, RB = 7,5 kN. 6.3 (p. 258):
    /// mancais em 0 e 1,225 m, 400 N a 0,35 m, 550 N a 0,85 m e 175 N a 1,525 m: RA = 411,23 N, RD = 713,775 N. 6.4
    /// (p. 259): biapoiada de 5 m com 10 kN a cada metro: R = 20 kN e Mmáx = 30 kN·m. 6.5 (p. 260): 60 kN nas pontas
    /// dos balanços de 1 m e 35 kN a 2; 3,5 e 5 m, apoios a 1 e 6 m: R = 112,5 kN. 6.16 (p. 269):
    /// balanço de 5 m com 10 kN/m para baixo na metade do engaste e para cima na outra: MA = 62,5 kN·m. 6.19 (p. 272):
    /// 30 kN/m em 1,5 m de balanço, rolete A a 1,5 m, binário horário de 45 kN·m a 3 m e pino B a 4,5 m:
    /// FA = 41,25 kN e FB = 3,75 kN. 6.20 (p. 273): balanço engastado com 30 kN/m em 2,4 m, 50 kN a 2,4 m, 40 kN e
    /// binário de 200 kN·m na ponta (3,6 m): MA = 550,4 kN·m e VA = 162 kN. 6.23 (p. 276): binário horário de 30 kN·m
    /// na ponta e 30 kN/m em 1,5 m, rolete A a 1,5 m, 30 kN/m de 3 a 4,5 m e apoio B a 4,5 m: FA = 57,5 kN e FB =
    /// 32,5 kN. 6.25 (p. 278): engaste A, 40 kN a 0,9 m, rótula B a 2,4 m, 5 kN/m até o rolete C a 4,8 m: MA = 50,4 kN·m
    /// e FC = 6 kN. 6.31 (p. 283): 10 kN na ponta, apoio A a 2 m, 3 kN/m de 5 a 8 m e apoio B a 8 m: FA = 15,6 kN e
    /// FB = 3,42 kN. 6.33 (p. 285): biapoiada de 9 m com carga triangular de 50 kN/m nas pontas a zero no meio:
    /// R = 112,5 kN. 6.38 (p. 290): balanço de 3 m com carga trapezoidal de 12 a 18 kN/m (máxima no engaste B):
    /// MB = 63 kN·m e FB = 45 kN.
    /// </summary>
    [Fact]
    public void P6_reacoes_de_vigas()
    {
        var b1 = new Line(new[] { 0, 0.25, 1.05 }).Pin(0.25).Roller(1.05).P(0, 24);
        Check("6.1", "RA (kN)", 31.5, b1.Reaction(0.25).Fz);
        Check("6.1", "RB (kN)", -7.5, b1.Reaction(1.05).Fz);

        var b3 = new Line(new[] { 0, 0.35, 0.85, 1.225, 1.525 }).Pin(0).Roller(1.225).P(0.35, 0.4).P(0.85, 0.55).P(1.525, 0.175);
        Check("6.3", "RA (N)", 411.23, b3.Reaction(0).Fz * 1000);
        Check("6.3", "RD (N)", 713.775, b3.Reaction(1.225).Fz * 1000);

        var b4 = new Line(new[] { 0.0, 1, 2, 2.5, 3, 4, 5 }).Pin(0).Roller(5).P(1, 10).P(2, 10).P(3, 10).P(4, 10);
        Check("6.4", "R (kN)", 20, b4.Reaction(0).Fz);
        Check("6.4", "Mmáx (kN·m)", 30, Math.Abs(b4.Moment(2.5)));

        var b5 = new Line(new[] { 0.0, 1, 2, 3.5, 5, 6, 7 }).Pin(1).Roller(6).P(0, 60).P(2, 35).P(3.5, 35).P(5, 35).P(7, 60);
        Check("6.5", "RA (kN)", 112.5, b5.Reaction(1).Fz);
        Check("6.5", "RB (kN)", 112.5, b5.Reaction(6).Fz);

        var b16 = new Line(new[] { 0.0, 2.5, 5 }).Fixed(0).W(0, 2.5, 10).W(2.5, 5, -10);
        Check("6.16", "|MA| (kN·m)", 62.5, Math.Abs(b16.Reaction(0).My));

        var b19 = new Line(new[] { 0.0, 1.5, 3, 4.5 }).Roller(1.5).Pin(4.5).W(0, 1.5, 30).M(3, -45);
        Check("6.19", "FA (kN)", 41.25, b19.Reaction(1.5).Fz);
        Check("6.19", "FB (kN)", 3.75, b19.Reaction(4.5).Fz);

        double Ma(double moment) => Math.Abs(new Line(new[] { 0.0, 2.4, 3.6 }).Fixed(0).W(0, 2.4, 30).P(2.4, 50).P(3.6, 40).M(3.6, moment).Reaction(0).My);
        var b20 = new Line(new[] { 0.0, 2.4, 3.6 }).Fixed(0).W(0, 2.4, 30).P(2.4, 50).P(3.6, 40);
        // O binário da ponta soma ao momento das forças no engaste (como na figura).
        Check("6.20", "|MA| (kN·m)", 550.4, Math.Max(Ma(200), Ma(-200)));
        Check("6.20", "VA (kN)", 162, b20.Reaction(0).Fz);

        var b23 = new Line(new[] { 0.0, 1.5, 3, 4.5 }).Roller(1.5).Pin(4.5).M(0, -30).W(0, 1.5, 30).W(3, 4.5, 30);
        Check("6.23", "FA (kN)", 57.5, b23.Reaction(1.5).Fz);
        Check("6.23", "FB (kN)", 32.5, b23.Reaction(4.5).Fz);

        var b25 = new Line(new[] { 0.0, 0.9, 2.4, 4.8 }, hinges: new[] { 2.4 }).Fixed(0).Roller(4.8).P(0.9, 40).W(2.4, 4.8, 5);
        Check("6.25", "|MA| (kN·m)", 50.4, Math.Abs(b25.Reaction(0).My));
        Check("6.25", "FC (kN)", 6, b25.Reaction(4.8).Fz);

        var b31 = new Line(new[] { 0.0, 2, 5, 8 }).Pin(2).Roller(8).P(0, 10).W(5, 8, 3);
        Check("6.31", "FA (kN)", 15.6, b31.Reaction(2).Fz, 0.003);
        Check("6.31", "FB (kN)", 3.42, b31.Reaction(8).Fz, 0.003);

        var b33 = new Line(new[] { 0.0, 4.5, 9 }).Pin(0).Roller(9).W(0, 4.5, 50, 0).W(4.5, 9, 0, 50);
        Check("6.33", "R (kN)", 112.5, b33.Reaction(0).Fz);

        var b38 = new Line(new[] { 0.0, 3 }).Fixed(3).W(0, 3, 12, 18);
        Check("6.38", "|MB| (kN·m)", 63, Math.Abs(b38.Reaction(3).My));
        Check("6.38", "FB (kN)", 45, b38.Reaction(3).Fz);
    }

    /// <summary>
    /// Viga reta no plano XZ, de x = 0 ao fim, dividida nas estações dadas (apoios, cargas e pontos de leitura). Cargas
    /// para baixo positivas; binários positivos no sentido anti-horário (de x para z).
    /// </summary>
    private sealed class Line
    {
        private readonly double[] _x;
        private readonly List<Member> _members = new();
        private readonly Dictionary<double, Node> _nodes = new();
        private AnalysisResult? _result;

        public Line(double[] stations, double inertia = I0, Func<double, double>? inertiaAt = null, double modulus = E, double[]? hinges = null)
        {
            _x = stations.Distinct().OrderBy(x => x).ToArray();
            Model = StructuralModel.Plane();
            for (var i = 0; i < _x.Length; i++)
            {
                _nodes[_x[i]] = Model.AddPlaneNode(i + 1, _x[i], 0);
            }

            var material = new Material("material", modulus, 0, modulus / 2.6);
            for (var i = 0; i + 1 < _x.Length; i++)
            {
                var middle = (_x[i] + _x[i + 1]) / 2;
                var inertiaHere = inertiaAt?.Invoke(middle) ?? inertia;
                var hinge = hinges?.Any(h => Math.Abs(h - _x[i + 1]) < 1e-9) == true;
                _members.Add(Model.AddMember(new Member(i + 1, _nodes[_x[i]], _nodes[_x[i + 1]], Section.Plane("viga", 1, inertiaHere), material)
                {
                    ConnectionAtEnd = hinge ? EndConnection.Pinned : EndConnection.Rigid,
                }));
            }
        }

        public StructuralModel Model { get; }

        public LoadCase Load { get; } = new("carga");

        public Node At(double x) => _nodes[_x.First(s => Math.Abs(s - x) < 1e-9)];

        private void Support(double x, bool ux, bool uz, bool ry) => Model.AddSupport(new Support(At(x), new[] { ux, false, uz, false, ry, false }));

        public Line Pin(double x) { Support(x, true, true, false); return this; }

        public Line Roller(double x) { Support(x, false, true, false); return this; }

        public Line Fixed(double x) { Support(x, true, true, true); return this; }

        /// <summary>Rolete que deixa a barra subir e descer mas impede o giro (e o deslocamento axial).</summary>
        public Line Slide(double x) { Support(x, true, false, true); return this; }

        public Line RotationalSpring(double x, double k) { Model.AddSupport(new Support(At(x), new[] { true, false, true, false, false, false }, new[] { 0, 0, 0, 0, k, 0 })); return this; }

        public Line Spring(double x, double k) { Model.AddSupport(new Support(At(x), new[] { false, false, false, false, false, false }, new[] { 0, 0, k, 0, 0, 0 })); return this; }

        public Line P(double x, double value) { Load.Add(new NodalLoad(At(x), Fz: -value)); return this; }

        public Line M(double x, double value) { Load.Add(new NodalLoad(At(x), My: -value)); return this; }

        /// <summary>Carga distribuída linear de q1 em x1 a q2 em x2 (para baixo).</summary>
        public Line W(double x1, double x2, double q1, double? q2 = null)
        {
            var end = q2 ?? q1;
            foreach (var m in _members)
            {
                double s = m.Start.X, f = m.End.X;
                if (f <= x1 + 1e-12 || s >= x2 - 1e-12)
                {
                    continue;
                }

                var from = Math.Max(s, x1);
                var to = Math.Min(f, x2);
                double Q(double x) => q1 + (end - q1) * (x - x1) / (x2 - x1);
                Load.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -Q(from), -Q(to), from - s, to - s));
            }

            return this;
        }

        public AnalysisResult Result => _result ??= LinearStaticAnalysis.Run(Model, Load);

        public double V(double x)
        {
            var m = _members.First(mm => x >= mm.Start.X - 1e-12 && x <= mm.End.X + 1e-12);
            return Result.DeflectionAt(m.Id, x - m.Start.X).Uz;
        }

        /// <summary>Inclinação dv/dx (diferença central da linha elástica, de um lado só nas pontas).</summary>
        public double Theta(double x)
        {
            var h = 1e-5 * (_x[^1] - _x[0]);
            if (x - h < _x[0])
            {
                return (-3 * V(x) + 4 * V(x + h) - V(x + 2 * h)) / (2 * h);
            }

            if (x + h > _x[^1])
            {
                return (3 * V(x) - 4 * V(x - h) + V(x - 2 * h)) / (2 * h);
            }

            // Se x é nó, a inclinação é contínua; a diferença central serve.
            return (V(x + h) - V(x - h)) / (2 * h);
        }

        public SupportReaction Reaction(double x) => Result.Reaction(At(x).Id);

        /// <summary>Momento fletor na seção x (positivo comprimindo em cima).</summary>
        public double Moment(double x)
        {
            var m = _members.First(mm => x >= mm.Start.X - 1e-12 && x <= mm.End.X + 1e-12);
            return Result.InternalForcesAt(m.Id, x - m.Start.X).My;
        }
    }
}
