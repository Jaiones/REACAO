using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas propostos do capítulo 5 (pórticos de nós rígidos) de McKENZIE, W. M. C. <i>Examples in Structural
/// Analysis</i>, 2ª ed., CRC Press, 2014, com as soluções do próprio livro: 5.1 a 5.4 (isostáticos, p. 328), 5.5 a
/// 5.8 (carga unitária, p. 350), 5.9 a 5.16 (distribuição de momentos sem deslocamento lateral, p. 376) e 5.17 a 5.22
/// (com deslocamento lateral, p. 427). Barras axialmente rígidas como no livro (área 10⁵·I em <c>Sec</c>). Os
/// momentos são comparados em valor absoluto (o livro usa "tração por dentro" positiva).
/// </summary>
public partial class McKenzieExamplesTests
{
    /// <summary>Comprimento total de uma barra subdividida.</summary>
    private static double Ch5Length(List<Member> bar) => bar.Sum(m => m.Length);

    /// <summary>
    /// Maior momento no vão da barra subdividida, amostrado a cada centímetro, do mesmo lado (tração em cima ou em
    /// baixo) que o momento no meio da barra; devolve o valor absoluto.
    /// </summary>
    private static double Ch5Span(AnalysisResult r, List<Member> bar)
    {
        var length = Ch5Length(bar);
        var sign = Math.Sign(MomentAt(r, bar, length / 2));
        var n = (int)Math.Ceiling(length / 0.01);
        return Enumerable.Range(0, n + 1).Max(i => sign * MomentAt(r, bar, Math.Min(length, i * 0.01)));
    }

    /// <summary>Confere uma lista de grandezas: (rótulo, livro, Reação, tolerância relativa, tolerância absoluta).</summary>
    private void Ch5Check(string problem, params (string Name, double Book, double Value, double Tolerance, double Absolute)[] rows)
    {
        foreach (var (name, book, value, tolerance, absolute) in rows)
        {
            Check(problem, name, book, value, tolerance, absolute);
        }
    }

    /// <summary>
    /// Mostra o valor impresso (com o sinal da conta exata, porque o livro troca de convenção de um problema para
    /// outro) e confere o Reação contra a conta exata independente: rigidez direta em Python/numpy, barras
    /// axialmente rígidas (EA = 10⁷·EI), feita para esta comparação.
    /// </summary>
    private void Ch5Exact(string problem, string name, double book, double exact, double value)
    {
        Report(problem, $"{name}, valor impresso", Math.Sign(exact) * Math.Abs(book), value);
        Check(problem, $"{name}, conta exata", exact, value, 1e-3, 1e-3);
    }

    // ───────────────── 5.1.3 Pórticos isostáticos ─────────────────

    /// <summary>
    /// Problema 5.1 (p. 328; solução p. 330): pórtico com rótula no canto D, apoios fixos em A(0; 0) e F(9; 0);
    /// B(0; 5), C(3; 5), D(9; 5), E(9; 2,5); 12 kN horizontal em B, 24 kN em C, 6 kN/m em CD e 15 kN horizontal em E.
    /// Livro: HA = −19,5; VA = 17,17; HF = −7,5; VF = 42,83 kN; MB = 97,50; MC = 149,0; ME = −18,75 kN·m; MD = 0.
    /// </summary>
    [Fact]
    public void Problema_5_1_portico_isostatico_com_rotula_no_canto()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 5), c = f.N(3, 5), d = f.N(9, 5), e = f.N(9, 2.5), fn = f.N(9, 0);
        var mat = Mat(2e8);
        var ab = f.Bar(a, b, Sec(1e-4), mat, 2);
        var bc = f.Bar(b, c, Sec(1e-4), mat, 3);
        var cd = f.Bar(c, d, Sec(1e-4), mat, 6, atEnd: EndConnection.Pinned);
        var de = f.Bar(d, e, Sec(1e-4), mat);
        var ef = f.Bar(e, fn, Sec(1e-4), mat);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(fn));
        var lc = Uniform(new LoadCase("cargas"), cd, -6)
            .Add(new NodalLoad(b, Fx: 12)).Add(new NodalLoad(c, Fz: -24)).Add(new NodalLoad(e, Fx: 15));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.1",
            ("HA (kN)", -19.5, r.Reaction(a.Id).Fx, 0.005, 0),
            ("VA (kN)", 17.17, r.Reaction(a.Id).Fz, 0.005, 0),
            ("HF (kN)", -7.5, r.Reaction(fn.Id).Fx, 0.005, 0),
            ("VF (kN)", 42.83, r.Reaction(fn.Id).Fz, 0.005, 0),
            ("|MB| (kN·m)", 97.50, Math.Abs(MomentAt(r, bc, 0)), 0.005, 0),
            ("|MC| (kN·m)", 149.0, Math.Abs(MomentAt(r, bc, 3)), 0.005, 0),
            ("|ME| (kN·m)", 18.75, Math.Abs(MomentAt(r, ef, 0)), 0.005, 0),
            ("MD (kN·m)", 0, MomentAt(r, cd, 6), 0, 1e-6));
        Assert.True(Math.Abs(MomentAt(r, de, 0)) < 1e-6 && ab.Count > 0);
    }

    /// <summary>
    /// Problema 5.2 (p. 328; solução p. 333): pórtico inclinado com rótula em C, apoios fixos em A(0; 0) e H(13; 1);
    /// B(1; 3,5) e C(2; 7) na perna esquerda, D(5; 6,33), E(8; 5,67), F(11; 5) na viga, G(12; 3) na perna direita;
    /// 5 kN horizontal em B e em C, 16 kN em D e em E e 8 kN em G. Livro: VH = 26,55; HH = −11,34; HA = 1,34;
    /// VA = 13,45 kN; MB = 8,76; MD = 47,97; ME = 47,79; MF = −0,26; MG = 3,87 kN·m. As equações do livro sem
    /// arredondar dão VH = 2363/89 = 26,551 e MF = −0,27 kN·m (tolerância absoluta de 0,02 kN·m nesse).
    /// </summary>
    [Fact]
    public void Problema_5_2_portico_inclinado_triarticulado()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(1, 3.5), c = f.N(2, 7), d = f.N(5, 7 - 2.0 / 3), e = f.N(8, 7 - 4.0 / 3), fn = f.N(11, 5),
            g = f.N(12, 3), h = f.N(13, 1);
        var mat = Mat(2e8);
        var s = Sec(1e-4);
        var ab = f.Bar(a, b, s, mat);
        f.Bar(b, c, s, mat, atEnd: EndConnection.Pinned);
        var cd = f.Bar(c, d, s, mat);
        var de = f.Bar(d, e, s, mat);
        var ef = f.Bar(e, fn, s, mat);
        var fg = f.Bar(fn, g, s, mat);
        var gh = f.Bar(g, h, s, mat);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(h));
        var lc = new LoadCase("cargas")
            .Add(new NodalLoad(b, Fx: 5)).Add(new NodalLoad(c, Fx: 5)).Add(new NodalLoad(d, Fz: -16))
            .Add(new NodalLoad(e, Fz: -16)).Add(new NodalLoad(g, Fz: -8));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.2",
            ("VH (kN)", 26.55, r.Reaction(h.Id).Fz, 0.005, 0),
            ("HH (kN)", -11.34, r.Reaction(h.Id).Fx, 0.005, 0),
            ("HA (kN)", 1.34, r.Reaction(a.Id).Fx, 0.005, 0),
            ("VA (kN)", 13.45, r.Reaction(a.Id).Fz, 0.005, 0),
            ("|MB| (kN·m)", 8.76, Math.Abs(MomentAt(r, ab, Ch5Length(ab))), 0.005, 0),
            ("|MD| (kN·m)", 47.97, Math.Abs(MomentAt(r, de, 0)), 0.005, 0),
            ("|ME| (kN·m)", 47.79, Math.Abs(MomentAt(r, ef, 0)), 0.005, 0),
            ("|MF| (kN·m)", 0.26, Math.Abs(MomentAt(r, fg, 0)), 0, 0.02),
            ("|MG| (kN·m)", 3.87, Math.Abs(MomentAt(r, gh, 0)), 0.005, 0),
            ("MC (kN·m)", 0, MomentAt(r, cd, 0), 0, 1e-6));
    }

    /// <summary>
    /// Problema 5.3 (p. 329; solução p. 336): pórtico de duas águas engastado em A(0; 0) e com rolete vertical em
    /// E(16; 0), rótula na cumeeira C(8; 9); B(0; 6), D(16; 6); 8 kN/m na projeção horizontal de BD, 40 kN em C, 20 kN
    /// em B e em D, 6 kN horizontal em B, 4 kN/m horizontal em AB e 2 kN/m horizontal em DE. Livro: HA = −42,0;
    /// VA = 165,0; VE = 43,0 kN; MA = −1120,0; MB = −940,0; MD = +36,0 kN·m.
    /// </summary>
    [Fact]
    public void Problema_5_3_portico_de_duas_aguas_engastado_e_com_rolete()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 6), c = f.N(8, 9), d = f.N(16, 6), e = f.N(16, 0);
        var mat = Mat(2e8);
        var ab = f.Bar(a, b, Sec(1e-4), mat, 6);
        var bc = f.Bar(b, c, Sec(1e-4), mat, 8, atEnd: EndConnection.Pinned);
        var cd = f.Bar(c, d, Sec(1e-4), mat, 8);
        var de = f.Bar(d, e, Sec(1e-4), mat, 6);
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.RollerZ(e));
        var lc = Uniform(new LoadCase("cargas"), ab, 4, LoadDirection.GlobalX);
        Uniform(lc, de, 2, LoadDirection.GlobalX);
        Uniform(lc, bc, -8, LoadDirection.GlobalZ, true);
        Uniform(lc, cd, -8, LoadDirection.GlobalZ, true)
            .Add(new NodalLoad(b, Fx: 6, Fz: -20)).Add(new NodalLoad(c, Fz: -40)).Add(new NodalLoad(d, Fz: -20));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.3",
            ("HA (kN)", -42.0, r.Reaction(a.Id).Fx, 1e-6, 0),
            ("VA (kN)", 165.0, r.Reaction(a.Id).Fz, 1e-6, 0),
            ("VE (kN)", 43.0, r.Reaction(e.Id).Fz, 1e-6, 0),
            ("|MA| (kN·m)", 1120.0, Math.Abs(r.Reaction(a.Id).My), 1e-6, 0),
            ("|MB| (kN·m)", 940.0, Math.Abs(MomentAt(r, bc, 0)), 1e-6, 0),
            ("|MD| (kN·m)", 36.0, Math.Abs(MomentAt(r, de, 0)), 1e-6, 0));
        // MA e MB tracionam o lado de fora; MD, o de dentro: sinais opostos.
        Assert.True(MomentAt(r, bc, 0) * MomentAt(r, de, 0) < 0);
    }

    /// <summary>
    /// Problema 5.4 (p. 329; solução p. 339): pórtico com rótula em C, apoios fixos em A(0; 0) e F(12; 0); B(0; 5),
    /// C(3; 5), D(7,5; 6), E(12; 7); 8 kN horizontal e 10 kN em B, 12 kN/m em BC, 25 kN em C, 30 kN em D, 15 kN e
    /// 10 kN horizontal em E. Livro: VF = 53,67; VA = 62,33; HA = 20,60; HF = −38,60 kN; MB = −103,0; MD = −67,59;
    /// ME = −270,2 kN·m. (O livro imprime "2710,0 − 12VF = 0", mas a soma da sua equação (3) é 644; o VF impresso,
    /// 644/12, está certo.)
    /// </summary>
    [Fact]
    public void Problema_5_4_portico_com_viga_inclinada_e_rotula()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 5), c = f.N(3, 5), d = f.N(7.5, 6), e = f.N(12, 7), fn = f.N(12, 0);
        var mat = Mat(2e8);
        f.Bar(a, b, Sec(1e-4), mat, 5);
        var bc = f.Bar(b, c, Sec(1e-4), mat, 6, atEnd: EndConnection.Pinned);
        var cd = f.Bar(c, d, Sec(1e-4), mat, 3);
        var de = f.Bar(d, e, Sec(1e-4), mat, 3);
        var ef = f.Bar(e, fn, Sec(1e-4), mat, 7);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(fn));
        var lc = Uniform(new LoadCase("cargas"), bc, -12)
            .Add(new NodalLoad(b, Fx: 8, Fz: -10)).Add(new NodalLoad(c, Fz: -25)).Add(new NodalLoad(d, Fz: -30))
            .Add(new NodalLoad(e, Fx: 10, Fz: -15));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.4",
            ("VF (kN)", 53.67, r.Reaction(fn.Id).Fz, 0.005, 0),
            ("VA (kN)", 62.33, r.Reaction(a.Id).Fz, 0.005, 0),
            ("HA (kN)", 20.60, r.Reaction(a.Id).Fx, 0.005, 0),
            ("HF (kN)", -38.60, r.Reaction(fn.Id).Fx, 0.005, 0),
            ("|MB| (kN·m)", 103.0, Math.Abs(MomentAt(r, bc, 0)), 0.005, 0),
            ("|MD| (kN·m)", 67.59, Math.Abs(MomentAt(r, de, 0)), 0.005, 0),
            ("|ME| (kN·m)", 270.2, Math.Abs(MomentAt(r, ef, 0)), 0.005, 0),
            ("MC (kN·m)", 0, MomentAt(r, cd, 0), 0, 1e-6));
    }

    // ───────────────── 5.2.2 Carga unitária, uma redundante ─────────────────

    /// <summary>
    /// Problema 5.5 (p. 350; solução p. 352): o pórtico do problema 5.1 sem a rótula em D (EI constante, biapoiado
    /// em A e F). Livro: HA = −6,63; VA = 5,17; HF = −20,37; VF = 18,83 kN; MB = 33,15; MC = 48,65; MD = −64,35;
    /// ME = −50,93 kN·m.
    /// </summary>
    [Fact]
    public void Problema_5_5_portico_biarticulado_pela_carga_unitaria()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 5), c = f.N(3, 5), d = f.N(9, 5), e = f.N(9, 2.5), fn = f.N(9, 0);
        var mat = Mat(1);
        f.Bar(a, b, Sec(1), mat, 5);
        var bc = f.Bar(b, c, Sec(1), mat, 3);
        var cd = f.Bar(c, d, Sec(1), mat, 6);
        var de = f.Bar(d, e, Sec(1), mat, 3);
        f.Bar(e, fn, Sec(1), mat, 3);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(fn));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 12)).Add(new NodalLoad(c, Fz: -24)).Add(new NodalLoad(e, Fx: 15));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.5",
            ("HA (kN)", -6.63, r.Reaction(a.Id).Fx, 0.005, 0),
            ("VA (kN)", 5.17, r.Reaction(a.Id).Fz, 0.005, 0),
            ("HF (kN)", -20.37, r.Reaction(fn.Id).Fx, 0.005, 0),
            ("VF (kN)", 18.83, r.Reaction(fn.Id).Fz, 0.005, 0),
            ("|MB| (kN·m)", 33.15, Math.Abs(MomentAt(r, bc, 0)), 0.005, 0),
            ("|MC| (kN·m)", 48.65, Math.Abs(MomentAt(r, bc, 3)), 0.005, 0),
            ("|MD| (kN·m)", 64.35, Math.Abs(MomentAt(r, cd, 6)), 0.005, 0),
            ("|ME| (kN·m)", 50.93, Math.Abs(MomentAt(r, de, 2.5)), 0.005, 0));
    }

    /// <summary>
    /// Problema 5.6 (p. 350; solução p. 356): pórtico engastado em A(0; 0), B(2; 4), C(4,5; 4), apoio D(7; 4) que
    /// recalca 0,5 mm por kN de reação (mola vertical de 2000 kN/m); EI = 20·10³ kN·m²; 8 kN/m em BD e 40 kN em C.
    /// Livro: VD = 41,0; VA = 39,0 kN; MA = −73,0; MB = +5,0; MC = +77,5 kN·m.
    /// </summary>
    [Fact]
    public void Problema_5_6_portico_com_apoio_elastico()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(2, 4), c = f.N(4.5, 4), d = f.N(7, 4);
        var mat = Mat(20e3);
        var ab = f.Bar(a, b, Sec(1), mat, 4);
        var bd = f.Bar(b, c, Sec(1), mat, 5);
        bd.AddRange(f.Bar(c, d, Sec(1), mat, 5));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(new Support(d, new[] { false, false, false, false, false, false }, new[] { 0, 0, 2000.0, 0, 0, 0 }));
        var lc = Uniform(new LoadCase("cargas"), bd, -8).Add(new NodalLoad(c, Fz: -40));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        var vd = -2000 * r.Displacement(d.Id).Uz;
        Ch5Check("P5.6",
            ("VD = −k·uz (kN)", 41.0, vd, 0.005, 0),
            ("VA (kN)", 39.0, r.Reaction(a.Id).Fz, 0.005, 0),
            ("|MA| (kN·m)", 73.0, Math.Abs(MomentAt(r, ab, 0)), 0.005, 0),
            ("|MB| (kN·m)", 5.0, Math.Abs(MomentAt(r, bd, 0)), 0, 0.05), // MB = −200 + 5·VD: o livro arredonda VD para 41,0
            ("|MC| (kN·m)", 77.5, Math.Abs(MomentAt(r, bd, 2.5)), 0.005, 0));
    }

    /// <summary>
    /// Problema 5.7 (p. 351; solução p. 360): pórtico biarticulado em A(0; 7) e E(7; 0); B(2; 7), C(4; 7), D(7; 4);
    /// EI constante; 40 kN em B e 10 kN horizontal em D. Livro: HA = −2,13; VA = 24,99; HE = −7,87; VE = 15,01 kN;
    /// MB = 49,98; MC = 19,96 kN·m e MD = "+31,48" kN·m (a conta impressa, −40,0 + (2,13 + 4,0), tem dois erros de
    /// digitação; o certo é −40,0 + 2,13 × 4,0 = −31,48 kN·m, tração por fora).
    /// </summary>
    [Fact]
    public void Problema_5_7_portico_com_canto_chanfrado()
    {
        var f = new Frame();
        Node a = f.N(0, 7), b = f.N(2, 7), c = f.N(4, 7), d = f.N(7, 4), e = f.N(7, 0);
        var mat = Mat(1);
        var ab = f.Bar(a, b, Sec(1), mat, 2);
        var bc = f.Bar(b, c, Sec(1), mat, 2);
        f.Bar(c, d, Sec(1), mat, 3);
        var de = f.Bar(d, e, Sec(1), mat, 4);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(e));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fz: -40)).Add(new NodalLoad(d, Fx: 10));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.7",
            ("HA (kN)", -2.13, r.Reaction(a.Id).Fx, 0.005, 0),
            ("VA (kN)", 24.99, r.Reaction(a.Id).Fz, 0.005, 0),
            ("HE (kN)", -7.87, r.Reaction(e.Id).Fx, 0.005, 0),
            ("VE (kN)", 15.01, r.Reaction(e.Id).Fz, 0.005, 0),
            ("|MB| (kN·m)", 49.98, Math.Abs(MomentAt(r, ab, 2)), 0.005, 0),
            ("|MC| (kN·m)", 19.96, Math.Abs(MomentAt(r, bc, 2)), 0.005, 0),
            ("|MD| (kN·m)", 31.48, Math.Abs(MomentAt(r, de, 0)), 0.005, 0));
        Assert.True(MomentAt(r, ab, 2) * MomentAt(r, de, 0) < 0);
    }

    /// <summary>
    /// Problema 5.8 (p. 351; solução p. 364): pórtico rotulado em A(0; 0), engastado em E(13; 1), com rótula em
    /// D(11; 5); B(2; 7), C(6,5; 6); 1,5EI em AB, 2EI em BD e EI em DE; 8 kN horizontal em B, 30 kN em C e 4 kN
    /// horizontal em D. Livro: ME = −35,90 kN·m; HA = 5,36; VA = 13,27; HE = −17,32; VE = 16,73 kN; MB = −10,94;
    /// MC = +62,05 kN·m.
    /// </summary>
    [Fact]
    public void Problema_5_8_portico_inclinado_com_rotula_e_engaste()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(2, 7), c = f.N(6.5, 6), d = f.N(11, 5), e = f.N(13, 1);
        var mat = Mat(1);
        var ab = f.Bar(a, b, Sec(1.5), mat, 4);
        var bc = f.Bar(b, c, Sec(2), mat, 4);
        f.Bar(c, d, Sec(2), mat, 4, atEnd: EndConnection.Pinned);
        var de = f.Bar(d, e, Sec(1), mat, 4);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Fixed(e));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 8)).Add(new NodalLoad(c, Fz: -30)).Add(new NodalLoad(d, Fx: 4));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch5Check("P5.8",
            ("|ME| (kN·m)", 35.90, Math.Abs(MomentAt(r, de, Ch5Length(de))), 0.005, 0),
            ("HA (kN)", 5.36, r.Reaction(a.Id).Fx, 0.005, 0),
            ("VA (kN)", 13.27, r.Reaction(a.Id).Fz, 0.005, 0),
            ("HE (kN)", -17.32, r.Reaction(e.Id).Fx, 0.005, 0),
            ("VE (kN)", 16.73, r.Reaction(e.Id).Fz, 0.005, 0),
            ("|MB| (kN·m)", 10.94, Math.Abs(MomentAt(r, ab, Ch5Length(ab))), 0.005, 0),
            ("|MC| (kN·m)", 62.05, Math.Abs(MomentAt(r, bc, Ch5Length(bc))), 0.005, 0));
    }

    // ───────────────── 5.3.2 e 5.4.2 Distribuição de momentos ─────────────────
    // O livro arredonda os fatores de distribuição para duas casas (0,44 no lugar de 0,444; 0,59 no lugar de 0,598) e
    // para a distribuição depois de poucos ciclos; por isso os valores impressos se afastam até ~2,5% da solução
    // exata (mais nos valores pequenos). Cada teste mostra o valor impresso e confere a conta exata (Ch5Exact).

    /// <summary>
    /// Problemas 5.9 (p. 376; solução p. 378) e 5.17 (p. 427; solução p. 429): pórtico em L engastado em A(0; 0),
    /// B(0; 5), C(8; 5); EI em AB, 2EI em BC; 25 kN no meio de BC. Em 5.9, C engastado: MA = 5,5; MB = 11,0;
    /// MC = 32,0; máximo em BC = 28,5 kN·m; HA = 3,3; VC = 15,13; VA = 9,87 kN (exato, com FD = 4/9: MB = 100/9).
    /// Em 5.17, C com rolete vertical (com deslocamento lateral): MA = 7,75; MB = 7,74; máximo em BC = 46,13 kN·m;
    /// VC = 11,53; VA = 13,47 kN; HA = 0 (exato: MA = MB = 7,895 kN·m).
    /// </summary>
    [Fact]
    public void Problemas_5_9_e_5_17_portico_em_L()
    {
        foreach (var sway in new[] { false, true })
        {
            var p = sway ? "P5.17" : "P5.9";
            var f = new Frame();
            Node a = f.N(0, 0), b = f.N(0, 5), c = f.N(8, 5);
            var ab = f.Bar(a, b, Sec(1), Mat(1), 5);
            var bc = f.Bar(b, c, Sec(2), Mat(1), 8);
            f.Model.AddSupport(Support.Fixed(a));
            f.Model.AddSupport(sway ? Support.RollerZ(c) : Support.Fixed(c));
            var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(4, 5), Fz: -25)));
            Ch5Exact(p, "|MA| (kN·m)", sway ? 7.75 : 5.5, sway ? 7.8947 : 5.5556, Math.Abs(MomentAt(r, ab, 0)));
            Ch5Exact(p, "|MB| (kN·m)", sway ? 7.74 : 11.0, sway ? 7.8947 : 11.1111, Math.Abs(MomentAt(r, bc, 0)));
            Ch5Exact(p, "máximo em BC (kN·m)", sway ? 46.13 : 28.5, sway ? 46.0526 : 28.4722, Ch5Span(r, bc));
            Ch5Exact(p, "VA (kN)", sway ? 13.47 : 9.87, sway ? 13.4868 : 9.8958, r.Reaction(a.Id).Fz);
            Ch5Exact(p, "VC (kN)", sway ? 11.53 : 15.13, sway ? 11.5132 : 15.1042, r.Reaction(c.Id).Fz);
            Ch5Exact(p, "HA (kN)", sway ? 0 : 3.3, sway ? 0 : 3.3333, r.Reaction(a.Id).Fx);
            if (!sway)
            {
                Ch5Exact(p, "|MC| (kN·m)", 32.0, 31.9444, Math.Abs(MomentAt(r, bc, 8)));
            }
        }
    }

    /// <summary>
    /// Problemas 5.10 (p. 376; solução p. 381) e 5.19 (p. 427; solução p. 440): pórtico engastado em A(0; 0), perna
    /// inclinada até B(2; 4), viga BC até C(7; 4); EI constante; 8 kN/m em BC e 40 kN no meio. Em 5.10, C rotulado:
    /// MA = 18,44; MB = 36,88; máximo em BC = 56,56 kN·m; VC = 32,62; VA = 47,38; HA = −HC = 37,53 kN (exato:
    /// FD = 0,5985, MB = 37,41 kN·m). Em 5.19, C com rolete vertical: MA = 58,81; MB = 15,20; máximo em BC = 82,6 kN·m;
    /// VC = 43,0; VA = 37,0 kN; HA = 0.
    /// </summary>
    [Fact]
    public void Problemas_5_10_e_5_19_portico_com_perna_inclinada()
    {
        foreach (var sway in new[] { false, true })
        {
            var p = sway ? "P5.19" : "P5.10";
            var f = new Frame();
            Node a = f.N(0, 0), b = f.N(2, 4), c = f.N(7, 4);
            var ab = f.Bar(a, b, Sec(1), Mat(1), 4);
            var bc = f.Bar(b, c, Sec(1), Mat(1), 10);
            f.Model.AddSupport(Support.Fixed(a));
            f.Model.AddSupport(sway ? Support.RollerZ(c) : Support.Pinned(c));
            var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), bc, -8).Add(new NodalLoad(f.N(4.5, 4), Fz: -40)));
            Ch5Exact(p, "|MA| (kN·m)", sway ? 58.81 : 18.44, sway ? 59.0122 : 18.7034, Math.Abs(MomentAt(r, ab, 0)));
            Ch5Exact(p, "|MB| (kN·m)", sway ? 15.20 : 36.88, sway ? 14.9913 : 37.4068, Math.Abs(MomentAt(r, bc, 0)));
            Ch5Exact(p, "máximo em BC (kN·m)", sway ? 82.6 : 56.56, sway ? 82.4957 : 56.2966, Ch5Span(r, bc));
            Ch5Exact(p, "VA (kN)", sway ? 37.0 : 47.38, sway ? 37.0017 : 47.4814, r.Reaction(a.Id).Fz);
            Ch5Exact(p, "VC (kN)", sway ? 43.0 : 32.62, sway ? 42.9983 : 32.5186, r.Reaction(c.Id).Fz);
            Ch5Exact(p, "HA (kN)", sway ? 0 : 37.53, sway ? 0 : 37.7682, r.Reaction(a.Id).Fx);
        }
    }

    /// <summary>
    /// Problema 5.11 (p. 376; solução p. 384): viga A(0; 0)–B(6; 0)–C(10; 0) rotulada em A e engastada em C, pilar
    /// B–D(6; −3,5) engastado em D; 1,5EI em AB, EI em BC e BD; 30 kN no meio de AB, 45 kN no meio de BC e 10 kN/m
    /// horizontal (+x) em BD. Livro: MBA = 28,17; MBC = 29,8; MBD = 1,63; MC = 18,8; MD = 14,5 kN·m; máximos de 30,92
    /// (AB), 20,7 (BC) e 7,93 kN·m (BD); VA = 10,31; VC = 19,75; VD = 44,94; HD = 21,18 kN. HA e HC não saem da
    /// distribuição (o livro só dá a soma) e não são conferidos.
    /// </summary>
    [Fact]
    public void Problema_5_11_portico_em_T_sem_deslocamento_lateral()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(6, 0), c = f.N(10, 0), d = f.N(6, -3.5);
        var ab = f.Bar(a, b, Sec(1.5), Mat(1), 6);
        var bc = f.Bar(b, c, Sec(1), Mat(1), 4);
        var db = f.Bar(d, b, Sec(1), Mat(1), 7);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Fixed(c));
        f.Model.AddSupport(Support.Fixed(d));
        var lc = Uniform(new LoadCase("cargas"), db, 10, LoadDirection.GlobalX)
            .Add(new NodalLoad(f.N(3, 0), Fz: -30)).Add(new NodalLoad(f.N(8, 0), Fz: -45));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        const string p = "P5.11";
        Ch5Exact(p, "|MBA| (kN·m)", 28.17, 28.1867, Math.Abs(MomentAt(r, ab, 6)));
        Ch5Exact(p, "|MBC| (kN·m)", 29.8, 29.9177, Math.Abs(MomentAt(r, bc, 0)));
        Ch5Exact(p, "|MBD| (kN·m)", 1.63, 1.7310, Math.Abs(MomentAt(r, db, 3.5)));
        Ch5Exact(p, "|MC| (kN·m)", 18.8, 18.7912, Math.Abs(MomentAt(r, bc, 4)));
        Ch5Exact(p, "|MD| (kN·m)", 14.5, 14.4470, Math.Abs(MomentAt(r, db, 0)));
        Ch5Exact(p, "máximo em AB (kN·m)", 30.92, 30.9066, Ch5Span(r, ab));
        Ch5Exact(p, "máximo em BC (kN·m)", 20.7, 20.6456, Ch5Span(r, bc));
        Ch5Exact(p, "máximo em BD (kN·m)", 7.93, 7.8835, Ch5Span(r, db));
        Ch5Exact(p, "VA (kN)", 10.31, 10.3022, r.Reaction(a.Id).Fz);
        Ch5Exact(p, "VC (kN)", 19.75, 19.7184, r.Reaction(c.Id).Fz);
        Ch5Exact(p, "VD (kN)", 44.94, 44.9794, r.Reaction(d.Id).Fz);
        Ch5Exact(p, "HD (kN)", 21.18, -21.1332, r.Reaction(d.Id).Fx);
    }

    /// <summary>
    /// Problema 5.12 (p. 376; solução p. 389): barra inclinada A(0; 6)–B(6; 3,5) rotulada em A, balanço BC até o
    /// rolete C(10; 3,5) e pilar B–D(6; 0) engastado em D; 2EI em AB, EI em BC e BD; 12 kN/m em BC e 24 kN a 3 m de B.
    /// Livro: MBA = 11,28; MBC = 25,73; MBD = 14,45; MD = 7,23; sob a carga 29,57 kN·m; VC = 35,57; HD = 6,19;
    /// VD = 35,73; VA = 0,7 kN (exato: FD 0,328/0,266/0,406 em vez de 0,32/0,27/0,41; MBA = 11,56 kN·m, VA = 0,63 kN).
    /// </summary>
    [Fact]
    public void Problema_5_12_portico_com_barra_inclinada_e_rolete()
    {
        var f = new Frame();
        Node a = f.N(0, 6), b = f.N(6, 3.5), c = f.N(10, 3.5), d = f.N(6, 0);
        var ab = f.Bar(a, b, Sec(2), Mat(1), 5);
        var bc = f.Bar(b, c, Sec(1), Mat(1), 4);
        var db = f.Bar(d, b, Sec(1), Mat(1), 4);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(c));
        f.Model.AddSupport(Support.Fixed(d));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("cargas"), bc, -12).Add(new NodalLoad(f.N(9, 3.5), Fz: -24)));
        const string p = "P5.12";
        Ch5Exact(p, "|MBA| (kN·m)", 11.28, 11.5551, Math.Abs(MomentAt(r, ab, Ch5Length(ab))));
        Ch5Exact(p, "|MBC| (kN·m)", 25.73, 25.8615, Math.Abs(MomentAt(r, bc, 0)));
        Ch5Exact(p, "|MBD| (kN·m)", 14.45, 14.3063, Math.Abs(MomentAt(r, db, 3.5)));
        Ch5Exact(p, "|MD| (kN·m)", 7.23, 7.1532, Math.Abs(MomentAt(r, db, 0)));
        Ch5Exact(p, "|M| sob os 24 kN (kN·m)", 29.57, 29.5346, Math.Abs(MomentAt(r, bc, 3)));
        Ch5Exact(p, "VA (kN)", 0.7, 0.6289, r.Reaction(a.Id).Fz);
        Ch5Exact(p, "VC (kN)", 35.57, 35.5346, r.Reaction(c.Id).Fz);
        Ch5Exact(p, "VD (kN)", 35.73, 35.8365, r.Reaction(d.Id).Fz);
        Ch5Exact(p, "HD (kN)", 6.19, 6.1313, r.Reaction(d.Id).Fx);
    }

    /// <summary>
    /// Problemas 5.13 (p. 377; solução p. 393) e 5.20 (p. 428; solução p. 445): pórtico em Z, A(0; 4) engastado,
    /// B(4; 4), C(4; 0), D(8; 0) rotulado; EI constante; 12 kN/m em AB e 36 kN no meio de CD. Em 5.13, rolete vertical
    /// em C: MA = 22,35; MB = 3,31; MC = 12,72; máximos de 12,16 (AB) e 29,64 kN·m (CD); VA = 28,76; VC = 40,42;
    /// VD = 14,82; HD = −HA = 2,35 kN. Em 5.20, sem o apoio em C: MA = 113,51; MB = 47,14; MC = 7,47; máximo em
    /// CD = 39,74 kN·m; VA = 64,15; VD = 19,89; HD = −HA = 9,84 kN (exato: MA = 113,25; MB = 47,25; MC = 7,5 kN·m;
    /// HD = 9,9375 kN).
    /// </summary>
    [Fact]
    public void Problemas_5_13_e_5_20_portico_em_Z()
    {
        foreach (var sway in new[] { false, true })
        {
            var p = sway ? "P5.20" : "P5.13";
            var f = new Frame();
            Node a = f.N(0, 4), b = f.N(4, 4), c = f.N(4, 0), d = f.N(8, 0);
            var ab = f.Bar(a, b, Sec(1), Mat(1), 4);
            f.Bar(b, c, Sec(1), Mat(1), 4);
            var cd = f.Bar(c, d, Sec(1), Mat(1), 4);
            f.Model.AddSupport(Support.Fixed(a));
            f.Model.AddSupport(Support.Pinned(d));
            if (!sway)
            {
                f.Model.AddSupport(Support.RollerZ(c));
            }

            var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("cargas"), ab, -12).Add(new NodalLoad(f.N(6, 0), Fz: -36)));
            Ch5Exact(p, "|MA| (kN·m)", sway ? 113.51 : 22.35, sway ? 113.25 : 22.3846, Math.Abs(MomentAt(r, ab, 0)));
            Ch5Exact(p, "|MB| (kN·m)", sway ? 47.14 : 3.31, sway ? 47.25 : 3.2308, Math.Abs(MomentAt(r, ab, 4)));
            Ch5Exact(p, "|MC| (kN·m)", sway ? 7.47 : 12.72, sway ? 7.5 : 12.6923, Math.Abs(MomentAt(r, cd, 0)));
            Ch5Exact(p, "máximo em CD (kN·m)", sway ? 39.74 : 29.64, sway ? 39.75 : 29.6538, Ch5Span(r, cd));
            Ch5Exact(p, "VA (kN)", sway ? 64.15 : 28.76, sway ? 64.125 : 28.7885, r.Reaction(a.Id).Fz);
            Ch5Exact(p, "VD (kN)", sway ? 19.89 : 14.82, sway ? 19.875 : 14.8269, r.Reaction(d.Id).Fz);
            Ch5Exact(p, "HD (kN)", sway ? 9.84 : 2.35, sway ? 9.9375 : 2.3654, r.Reaction(d.Id).Fx);
            Ch5Exact(p, "HA (kN)", sway ? -9.84 : -2.35, sway ? -9.9375 : -2.3654, r.Reaction(a.Id).Fx);
            if (!sway)
            {
                Ch5Exact(p, "máximo em AB (kN·m)", 12.16, 12.1477, Ch5Span(r, ab));
                Ch5Exact(p, "VC (kN)", 40.42, 40.3846, r.Reaction(c.Id).Fz);
            }
        }
    }

    /// <summary>
    /// Problemas 5.14 (p. 377; solução p. 398) e 5.21 (p. 428; solução p. 451): A(0; 0) engastado, barra inclinada até
    /// B(4; 4), viga BC até C(10; 4), pilar contínuo D(10; 8)–C–E(10; 0) rotulado em D e engastado em E; 2EI em AB,
    /// 1,5EI em BC, EI em CD e CE; 20 kN/m em BC. Em 5.14 há uma escora horizontal em B: MA = 21,3; MB = 42,6;
    /// MCB = 48,2; MCD = 21,1; MCE = 27,1; ME = 13,6; máximo em BC = 44,9 kN·m; VA = 59,1; HA = 75,1; HB = 70,2;
    /// HD = 5,28; HE = −10,18 kN. Em 5.21, sem a escora (com deslocamento lateral), o livro dá MA = 30,13; MB = 1,38;
    /// MCB = 79,33; MCD = 3,39; MCE = 75,95; ME = 59,8; máximo em BC = 53,89 kN·m; VA = 40,27; HA = 33,10;
    /// HE = −33,93; HD = 0,83 kN — mas resolve errado o par de equações do pórtico deslocado: de H'A = V'A − 14,1 e
    /// H'A = 2,5V'A − 3,09 sai V'A = −7,34 kN, não −11,46. Com isso P' = 38,60 (não 42,72), o fator de deslocamento
    /// é 70,2/38,60 = 1,819 (não 1,643) e MA = 21,3 − 1,819 × 31,3 = 35,6 kN·m. Os valores impressos de 5.21 nem
    /// fecham o equilíbrio de momentos em C da parte à esquerda (sobram 40 kN·m). A solução exata (Reação e conta
    /// independente) dá MA = 35,37 kN·m. VD e VE dependem do encurtamento das barras (o livro só dá a soma) e não são
    /// conferidos.
    /// </summary>
    [Fact]
    public void Problemas_5_14_e_5_21_portico_com_pilar_continuo()
    {
        foreach (var sway in new[] { false, true })
        {
            var p = sway ? "P5.21" : "P5.14";
            var f = new Frame();
            Node a = f.N(0, 0), b = f.N(4, 4), c = f.N(10, 4), d = f.N(10, 8), e = f.N(10, 0);
            var ab = f.Bar(a, b, Sec(2), Mat(1), 4);
            var bc = f.Bar(b, c, Sec(1.5), Mat(1), 12);
            var cd = f.Bar(c, d, Sec(1), Mat(1), 4);
            var ec = f.Bar(e, c, Sec(1), Mat(1), 4);
            f.Model.AddSupport(Support.Fixed(a));
            f.Model.AddSupport(Support.Pinned(d));
            f.Model.AddSupport(Support.Fixed(e));
            if (!sway)
            {
                f.Model.AddSupport(Support.RollerX(b));
            }

            var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), bc, -20));
            Ch5Exact(p, "|MA| (kN·m)", sway ? 30.13 : 21.3, sway ? 35.3652 : 21.5814, Math.Abs(MomentAt(r, ab, 0)));
            Ch5Exact(p, "|MB| (kN·m)", sway ? 1.38 : 42.6, sway ? 2.3341 : 43.1629, Math.Abs(MomentAt(r, bc, 0)));
            Ch5Exact(p, "|MCB| (kN·m)", sway ? 79.33 : 48.2, sway ? 82.3562 : 47.8930, Math.Abs(MomentAt(r, bc, 6)));
            Ch5Exact(p, "|MCD| (kN·m)", sway ? 3.39 : 21.1, sway ? 0.7502 : 20.5256, Math.Abs(MomentAt(r, cd, 0)));
            Ch5Exact(p, "|MCE| (kN·m)", sway ? 75.95 : 27.1, sway ? 81.6060 : 27.3674, Math.Abs(MomentAt(r, ec, 4)));
            Ch5Exact(p, "|ME| (kN·m)", sway ? 59.8 : 13.6, sway ? 64.9847 : 13.6837, Math.Abs(MomentAt(r, ec, 0)));
            Ch5Exact(p, "máximo em BC (kN·m)", sway ? 53.89 : 44.9, sway ? 54.9698 : 44.4876, Ch5Span(r, bc));
            Ch5Exact(p, "VA (kN)", sway ? 40.27 : 59.1, sway ? 45.8849 : 59.2117, r.Reaction(a.Id).Fz);
            Ch5Exact(p, "HA (kN)", sway ? 33.10 : 75.1, sway ? 36.4601 : 75.3977, r.Reaction(a.Id).Fx);
            Ch5Exact(p, "HD (kN)", sway ? 0.83 : 5.28, sway ? 0.1876 : 5.1314, r.Reaction(d.Id).Fx);
            Ch5Exact(p, "HE (kN)", sway ? 33.93 : 10.18, sway ? -36.6477 : -10.2628, r.Reaction(e.Id).Fx);
            if (!sway)
            {
                Ch5Exact(p, "HB (kN)", 70.2, -70.2664, r.Reaction(b.Id).Fx);
            }
        }
    }

    /// <summary>
    /// Problema 5.15 (p. 377; solução p. 404): cruz com viga A(0; 0)–B(5; 0)–C(9; 0) rotulada em A e C e pilar
    /// D(5; 3,5)–B–E(5; −4,5) engastado em D e E; 1,5EI em AB, 2EI em BC, EI em BD e BE; 50 kN no meio de BC. Livro:
    /// MBA = 7,9; MBC = 25,1; MBD = 9,7; MBE = 7,5; MD = 4,9; ME = 3,8; máximo em BC = 37,45 kN·m; VA = 1,58;
    /// VC = 18,73; HD = 4,17; HE = 2,51 kN. O livro arredonda as rigidezes antes de somar (k total = 1,12 em vez de
    /// 1,108): exato, MBA = 7,62 e MBC = 24,81 kN·m (diferença de até 4% no valor pequeno). HA, HC, VD e VE não saem da
    /// distribuição e não são conferidos.
    /// </summary>
    [Fact]
    public void Problema_5_15_portico_em_cruz()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(5, 0), c = f.N(9, 0), d = f.N(5, 3.5), e = f.N(5, -4.5);
        var ab = f.Bar(a, b, Sec(1.5), Mat(1), 5);
        var bc = f.Bar(b, c, Sec(2), Mat(1), 4);
        var bd = f.Bar(b, d, Sec(1), Mat(1), 2);
        var eb = f.Bar(e, b, Sec(1), Mat(1), 2);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(c));
        f.Model.AddSupport(Support.Fixed(d));
        f.Model.AddSupport(Support.Fixed(e));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(7, 0), Fz: -50)));
        const string p = "P5.15";
        Ch5Exact(p, "|MBA| (kN·m)", 7.9, 7.6155, Math.Abs(MomentAt(r, ab, 5)));
        Ch5Exact(p, "|MBC| (kN·m)", 25.1, 24.8075, Math.Abs(MomentAt(r, bc, 0)));
        Ch5Exact(p, "|MBD| (kN·m)", 9.7, 9.6705, Math.Abs(MomentAt(r, bd, 0)));
        Ch5Exact(p, "|MBE| (kN·m)", 7.5, 7.5215, Math.Abs(MomentAt(r, eb, 4.5)));
        Ch5Exact(p, "|MD| (kN·m)", 4.9, 4.8352, Math.Abs(MomentAt(r, bd, 3.5)));
        Ch5Exact(p, "|ME| (kN·m)", 3.8, 3.7607, Math.Abs(MomentAt(r, eb, 0)));
        Ch5Exact(p, "máximo em BC (kN·m)", 37.45, 37.5963, Ch5Span(r, bc));
        Ch5Exact(p, "VA (kN)", 1.58, -1.5231, r.Reaction(a.Id).Fz);
        Ch5Exact(p, "VC (kN)", 18.73, 18.7981, r.Reaction(c.Id).Fz);
        Ch5Exact(p, "HD (kN)", 4.17, -4.1445, r.Reaction(d.Id).Fx);
        Ch5Exact(p, "HE (kN)", 2.51, 2.5072, r.Reaction(e.Id).Fx);
    }

    /// <summary>
    /// Problemas 5.16 (p. 377; solução p. 409) e 5.18 (p. 427; solução p. 435): pórtico A(0; 0) engastado, B(0; 4),
    /// C(6; 4), D(6; −2) rotulado; EI constante; 8 kN/m horizontal (+x) em AB, 25 kN/m em BC, 16 kN e 20 kN a 2 m e
    /// 4 m de B e 6 kN/m horizontal (+x) em CD. Em 5.16 há escora horizontal em C: MA = 28,52; MB = 89,1;
    /// MC = 38,66; máximos de 86,67 (BC) e 49,74 kN·m (CD); HA = 13,41; VA = 100,75; HC = 56,97; HD = 24,44;
    /// VD = 85,25 kN. Em 5.18, sem a escora: MA = 99,62; MB = 15,12; MC = 77,16; máximos de 104,0 (BC) e 79,31 kN·m
    /// (CD); HA = 37,14; HD = 30,86; VD = 104,0; VA = 82,0 kN (na equação de ΣMA o livro escreve 30,86 × 1,0 onde é
    /// 30,86 × 2,0, mas o VD impresso usa o braço certo).
    /// </summary>
    [Fact]
    public void Problemas_5_16_e_5_18_portico_com_cargas_laterais()
    {
        foreach (var sway in new[] { false, true })
        {
            var p = sway ? "P5.18" : "P5.16";
            var f = new Frame();
            Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(6, 4), d = f.N(6, -2);
            var ab = f.Bar(a, b, Sec(1), Mat(1), 4);
            var bc = f.Bar(b, c, Sec(1), Mat(1), 6);
            var cd = f.Bar(c, d, Sec(1), Mat(1), 6);
            f.Model.AddSupport(Support.Fixed(a));
            f.Model.AddSupport(Support.Pinned(d));
            if (!sway)
            {
                f.Model.AddSupport(Support.RollerX(c));
            }

            var lc = Uniform(new LoadCase("cargas"), ab, 8, LoadDirection.GlobalX);
            Uniform(lc, cd, 6, LoadDirection.GlobalX);
            Uniform(lc, bc, -25).Add(new NodalLoad(f.N(2, 4), Fz: -16)).Add(new NodalLoad(f.N(4, 4), Fz: -20));
            var r = LinearStaticAnalysis.Run(f.Model, lc);
            Ch5Exact(p, "|MA| (kN·m)", sway ? 99.62 : 28.52, sway ? 99.7986 : 28.6919, Math.Abs(MomentAt(r, ab, 0)));
            Ch5Exact(p, "|MB| (kN·m)", sway ? 15.12 : 89.1, sway ? 15.4324 : 89.3838, Math.Abs(MomentAt(r, bc, 0)));
            Ch5Exact(p, "|MC| (kN·m)", sway ? 77.16 : 38.66, sway ? 77.4507 : 38.6263, Math.Abs(MomentAt(r, cd, 0)));
            Ch5Exact(p, "máximo em BC (kN·m)", sway ? 104.0 : 86.67, sway ? 103.6795 : 86.4130, Ch5Span(r, bc));
            Ch5Exact(p, "máximo em CD (kN·m)", sway ? 79.31 : 49.74, sway ? 79.6111 : 49.7668, Ch5Span(r, cd));
            Ch5Exact(p, "HA (kN)", sway ? 37.14 : 13.41, sway ? -37.0915 : 13.5189, r.Reaction(a.Id).Fx);
            Ch5Exact(p, "VA (kN)", sway ? 82.0 : 100.75, sway ? 81.9970 : 100.7929, r.Reaction(a.Id).Fz);
            Ch5Exact(p, "HD (kN)", sway ? 30.86 : 24.44, sway ? -30.9085 : -24.4377, r.Reaction(d.Id).Fx);
            Ch5Exact(p, "VD (kN)", sway ? 104.0 : 85.25, sway ? 104.0030 : 85.2071, r.Reaction(d.Id).Fz);
            if (!sway)
            {
                Ch5Exact(p, "HC (kN)", 56.97, -57.0812, r.Reaction(c.Id).Fx);
            }
        }
    }

    /// <summary>
    /// Problema 5.22 (p. 428; solução p. 457): o pórtico do Exemplo 5.4 com o apoio A(0; 4) trocado por rolete vertical
    /// (com deslocamento lateral); B(4; 4), C(10; 4), D(4; 0) e E(10; −2) rotulados, recalques de 3 mm em D e 2 mm em E;
    /// EI em AB e BD, 1,5EI em BC e CE, EI = 102,5·10³ kN·m²; 16 kN no meio de AB, 20 kN a 4 m de B e 6 kN/m
    /// horizontal em CE no sentido −x, o mesmo do Exemplo 5.4 (a solução parte dos momentos daquele exemplo; a seta da
    /// figura do problema aponta para +x, mas HD e HE positivos na solução só fecham com a carga em −x). Livro:
    /// MBA = 56,12; MBD = 71,83; MBC = 15,71; MC = 0,27 kN·m; HD = 17,95; HE = 18,04; VA = 22,03; VD = 3,29;
    /// VE = 10,68 kN.
    /// </summary>
    [Fact]
    public void Problema_5_22_portico_com_deslocamento_lateral_e_recalques()
    {
        var f = new Frame();
        Node a = f.N(0, 4), b = f.N(4, 4), c = f.N(10, 4), d = f.N(4, 0), e = f.N(10, -2);
        var mat = Mat(102.5e3);
        var ab = f.Bar(a, b, Sec(1), mat, 4);
        var bc = f.Bar(b, c, Sec(1.5), mat, 6);
        var db = f.Bar(d, b, Sec(1), mat, 4);
        var ce = f.Bar(c, e, Sec(1.5), mat, 6);
        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.Pinned(d));
        f.Model.AddSupport(Support.Pinned(e));
        var lc = Uniform(new LoadCase("cargas"), ce, -6, LoadDirection.GlobalX)
            .Add(new NodalLoad(f.N(2, 4), Fz: -16)).Add(new NodalLoad(f.N(8, 4), Fz: -20))
            .Add(new SupportDisplacement(d, Uz: -0.003)).Add(new SupportDisplacement(e, Uz: -0.002));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        const string p = "P5.22";
        Ch5Exact(p, "|MBA| (kN·m)", 56.12, 56.1591, Math.Abs(MomentAt(r, ab, 4)));
        Ch5Exact(p, "|MBD| (kN·m)", 71.83, 71.7870, Math.Abs(MomentAt(r, db, 4)));
        Ch5Exact(p, "|MBC| (kN·m)", 15.71, 15.6279, Math.Abs(MomentAt(r, bc, 0)));
        Ch5Exact(p, "|MC| (kN·m)", 0.27, 0.3195, Math.Abs(MomentAt(r, bc, 6)));
        Ch5Exact(p, "HD (kN)", 17.95, 17.9467, r.Reaction(d.Id).Fx);
        Ch5Exact(p, "HE (kN)", 18.04, 18.0533, r.Reaction(e.Id).Fx);
        Ch5Exact(p, "VA (kN)", 22.03, 22.0398, r.Reaction(a.Id).Fz);
        Ch5Exact(p, "VD (kN)", 3.29, 3.2848, r.Reaction(d.Id).Fz);
        Ch5Exact(p, "VE (kN)", 10.68, 10.6754, r.Reaction(e.Id).Fz);
    }
}
