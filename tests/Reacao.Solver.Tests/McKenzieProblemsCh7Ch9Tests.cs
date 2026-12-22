using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas propostos (com solução no livro) dos capítulos 7 a 9 de McKENZIE, <i>Examples in Structural Analysis</i>,
/// 2ª ed., CRC Press, 2014: método da rigidez (7.10, p. 546), análise plástica (8.4, p. 609; 8.7, p. 635; 8.10,
/// p. 657; 8.15, p. 696) e linhas de influência (9.9, p. 752). Mesmos ajudantes e estilo dos exemplos resolvidos.
/// </summary>
public partial class McKenzieExamplesTests
{
    // ───────────────────────────── Capítulo 7: problemas do método da rigidez ─────────────────────────────

    /// <summary>
    /// Mostra o valor impresso e confere a conta exata. O livro resolve com coeficientes de rigidez de duas casas
    /// (0,67 por 2/3, 0,38 por 0,375); a conta exata foi refeita à parte pelo método da rigidez (numpy, barras
    /// axialmente rígidas). Tolerância de 0,1%: aqui a área é 10⁵·I, não infinita.
    /// </summary>
    private void Ch7Compare(string problem, params (string Name, double Book, double Exact, double Value)[] rows)
    {
        foreach (var (name, book, exact, value) in rows)
        {
            Report(problem, $"{name}, valor impresso", book, value);
            Check(problem, $"{name}, conta exata", exact, value, 1e-3);
        }
    }

    /// <summary>
    /// Problema 7.1 (p. 546; solução p. 548 a 553): viga engastada em A, apoiada em B (4 m) e rotulada em C (10 m);
    /// EI em AB, 2EI em BC; 10 kN/m em AB e 40 kN a 3 m de B. Livro: VA = 13,94 kN; MA = 5,35 kN·m; VB = 50,89 kN;
    /// VC = 15,17 kN. Conta exata: 14,06; 5,42; 50,80; 15,14 (diferença de até 1,2%, do arredondamento).
    /// </summary>
    [Fact]
    public void Problema_7_1_viga_continua_pelo_metodo_da_rigidez()
    {
        var (f, bar) = Beam(new[] { (0.0, 4.0, 1.0), (4.0, 10.0, 2.0) }, 0.5);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(4, 0)));
        f.Model.AddSupport(Support.Pinned(f.N(10, 0)));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("q"), Between(bar, 0, 4), -10).Add(new NodalLoad(f.N(7, 0), Fz: -40)));
        Ch7Compare("P7.1",
            ("VA (kN)", 13.94, 14.0625, r.Reaction(f.N(0, 0).Id).Fz),
            ("|MA| (kN·m)", 5.35, 5.4167, Math.Abs(MomentAt(r, bar, 0))),
            ("VB (kN)", 50.89, 50.7986, r.Reaction(f.N(4, 0).Id).Fz),
            ("VC (kN)", 15.17, 15.1389, r.Reaction(f.N(10, 0).Id).Fz));
    }

    /// <summary>
    /// Problema 7.2 (p. 546; solução p. 554 a 561): pórtico com A(0; 0) rotulado, B(0; 3) impedido na horizontal,
    /// C(8; 3) e D(8; 0) engastado; EI em AB, 2EI em BC, 1,5EI em CD; 50 kN no meio de BC. Livro: VA = 23,33;
    /// HA = 10,16; HB = 11,59; VD = 26,67; HD = 21,75 kN; MD = 21,75 kN·m.
    /// </summary>
    [Fact]
    public void Problema_7_2_portico_sem_deslocamento_lateral()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 3), c = f.N(8, 3), d = f.N(8, 0);
        f.Bar(a, b, Sec(1), Mat(1), 3);
        f.Bar(b, c, Sec(2), Mat(1), 8);
        var cd = f.Bar(c, d, Sec(1.5), Mat(1), 3);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Fix(b, ux: true));
        f.Model.AddSupport(Support.Fixed(d));
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("P").Add(new NodalLoad(f.N(4, 3), Fz: -50)));
        Check("P7.2", "VA (kN)", 23.33, r.Reaction(a.Id).Fz);
        Check("P7.2", "|HA| (kN)", 10.16, Math.Abs(r.Reaction(a.Id).Fx));
        Check("P7.2", "|HB| (kN)", 11.59, Math.Abs(r.Reaction(b.Id).Fx));
        Check("P7.2", "VD (kN)", 26.67, r.Reaction(d.Id).Fz);
        Check("P7.2", "|HD| (kN)", 21.75, Math.Abs(r.Reaction(d.Id).Fx));
        Check("P7.2", "|MD| (kN·m)", 21.75, Math.Abs(MomentAt(r, cd, 3)));
    }

    /// <summary>
    /// Problema 7.3 (p. 546; solução p. 562 a 570): viga ABC com A(0; 0) rotulado, B(6; 0) e C(10; 0) apoiado, pilar
    /// BD de 6 m engastado em D; EI em AB, 1,5EI em BC, 2EI em BD; 10 kN/m em AC, 40 kN a 3 m de A e 16 kN horizontal
    /// no meio de BD. Livro: VA = 37,15; VC = 7,30; VD = 95,55; HD = 17,09 kN; MD = 30,46 kN·m. Conta exata: 37,31; 7,20; 95,49; 17,24 kN; 30,48 kN·m
    /// (diferença de até 1,3%, do arredondamento).
    /// </summary>
    [Fact]
    public void Problema_7_3_viga_continua_com_pilar()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(6, 0), c = f.N(10, 0), d = f.N(6, -6);
        var ab = f.Bar(a, b, Sec(1), Mat(1), 6);
        var bc = f.Bar(b, c, Sec(1.5), Mat(1), 4);
        var bd = f.Bar(b, d, Sec(2), Mat(1), 6);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(c));
        f.Model.AddSupport(Support.Fixed(d));
        var lc = Uniform(new LoadCase("cargas"), ab.Concat(bc), -10).Add(new NodalLoad(f.N(3, 0), Fz: -40)).Add(new NodalLoad(f.N(6, -3), Fx: 16));
        var r = LinearStaticAnalysis.Run(f.Model, lc);
        Ch7Compare("P7.3",
            ("VA (kN)", 37.15, 37.3099, r.Reaction(a.Id).Fz),
            ("VC (kN)", 7.30, 7.2042, r.Reaction(c.Id).Fz),
            ("VD (kN)", 95.55, 95.4859, r.Reaction(d.Id).Fz),
            ("|HD| (kN)", 17.09, 17.2394, Math.Abs(r.Reaction(d.Id).Fx)),
            ("|MD| (kN·m)", 30.46, 30.4789, Math.Abs(MomentAt(r, bd, 6))));
    }

    /// <summary>
    /// Problema 7.4 (p. 547; solução p. 571 a 579): pórtico com deslocamento lateral, A(0; 0) engastado, B(0; 3),
    /// C(8; 3) e D(8; 6) engastado; EI em AB, 2EI em BC, 1,5EI em CD; 50 kN horizontal em B e 12 kN/m em BC.
    /// Livro: VA = 47,48; HA = 18,27 kN; MA = 67,17 kN·m; VD = 48,22; HD = 31,23 kN; MD = 101,4 kN·m.
    /// Conta exata: VA = 47,79; HA = 19,56 kN; MA = 66,44 kN·m; VD = 48,21; HD = 30,44 kN; MD = 100,78 kN·m. As
    /// horizontais do livro somam 49,5 kN e não fecham o equilíbrio com os 50 kN aplicados (HA 6,6% abaixo): erro do
    /// livro, vindo do arredondamento dos coeficientes no sistema com deslocamento lateral.
    /// </summary>
    [Fact]
    public void Problema_7_4_portico_com_deslocamento_lateral()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 3), c = f.N(8, 3), d = f.N(8, 6);
        var ab = f.Bar(a, b, Sec(1), Mat(1), 3);
        var bc = f.Bar(b, c, Sec(2), Mat(1), 8);
        var cd = f.Bar(c, d, Sec(1.5), Mat(1), 3);
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Fixed(d));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("cargas"), bc, -12).Add(new NodalLoad(b, Fx: 50)));
        Ch7Compare("P7.4",
            ("VA (kN)", 47.48, 47.7917, r.Reaction(a.Id).Fz),
            ("|HA| (kN)", 18.27, 19.5556, Math.Abs(r.Reaction(a.Id).Fx)),
            ("|MA| (kN·m)", 67.17, 66.4444, Math.Abs(MomentAt(r, ab, 0))),
            ("|VD| (kN)", 48.22, 48.2083, Math.Abs(r.Reaction(d.Id).Fz)),
            ("|HD| (kN)", 31.23, 30.4444, Math.Abs(r.Reaction(d.Id).Fx)),
            ("|MD| (kN·m)", 101.4, 100.7778, Math.Abs(MomentAt(r, cd, 3))));
        Check("P7.4", "HA + HD = 50 kN (equilíbrio)", 50, Math.Abs(r.Reaction(a.Id).Fx) + Math.Abs(r.Reaction(d.Id).Fx), 1e-6);
    }

    /// <summary>
    /// Problema 7.5 (p. 547; solução p. 580 a 587): viga AB de 6 m (2EI) com A(0; 4) sobre rolete vertical, pilar BC de
    /// 4 m (EI) engastado em C(6; 0); 24 kN a 2 m de A e 8 kN/m horizontal em BC. Livro: VA = 12,38; VC = 11,62;
    /// HC = 32,0 kN; MC = 43,19 kN·m. Conta exata: 12,44; 11,56; 32,0 kN; 42,67 kN·m
    /// (MC 1,2% abaixo do impresso, do arredondamento).
    /// </summary>
    [Fact]
    public void Problema_7_5_portico_em_L_com_carga_lateral()
    {
        var f = new Frame();
        Node a = f.N(0, 4), b = f.N(6, 4), c = f.N(6, 0);
        f.Bar(a, b, Sec(2), Mat(1), 6);
        var bc = f.Bar(b, c, Sec(1), Mat(1), 4);
        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.Fixed(c));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("cargas"), bc, 8, LoadDirection.GlobalX).Add(new NodalLoad(f.N(2, 4), Fz: -24)));
        Ch7Compare("P7.5",
            ("VA (kN)", 12.38, 12.4444, r.Reaction(a.Id).Fz),
            ("VC (kN)", 11.62, 11.5556, r.Reaction(c.Id).Fz),
            ("|HC| (kN)", 32.0, 32.0, Math.Abs(r.Reaction(c.Id).Fx)),
            ("|MC| (kN·m)", 43.19, 42.6667, Math.Abs(MomentAt(r, bc, 4))));
    }

    /// <summary>
    /// Problema 7.6 (p. 547; solução p. 588 a 596): pilar AB de 4 m (EI) engastado em A(0; 0), viga BC de 8 m (2EI) com
    /// C sobre rolete e CD de 3 m (1,5EI) rotulada em D(11; 4); 25 kN a 3 m de B e 12 kN/m em CD. Livro: VA = 15,0;
    /// HA = 6,02 kN; MA = 7,92 kN·m; VC = 34,87; VD = 11,13; HD = 6,02 kN. Conta exata: 15,02; 5,94 kN; 7,92 kN·m; 34,88;
    /// 11,10; 5,94 kN (H 1,3% abaixo do impresso, do arredondamento).
    /// </summary>
    [Fact]
    public void Problema_7_6_portico_com_viga_continua()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(8, 4), d = f.N(11, 4);
        var ab = f.Bar(a, b, Sec(1), Mat(1), 4);
        f.Bar(b, c, Sec(2), Mat(1), 8);
        var cd = f.Bar(c, d, Sec(1.5), Mat(1), 6);
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.RollerZ(c));
        f.Model.AddSupport(Support.Pinned(d));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("cargas"), cd, -12).Add(new NodalLoad(f.N(3, 4), Fz: -25)));
        Ch7Compare("P7.6",
            ("VA (kN)", 15.0, 15.0184, r.Reaction(a.Id).Fz),
            ("|HA| (kN)", 6.02, 5.9433, Math.Abs(r.Reaction(a.Id).Fx)),
            ("|MA| (kN·m)", 7.92, 7.9243, Math.Abs(MomentAt(r, ab, 0))),
            ("VC (kN)", 34.87, 34.8821, r.Reaction(c.Id).Fz),
            ("VD (kN)", 11.13, 11.0995, r.Reaction(d.Id).Fz),
            ("|HD| (kN)", 6.02, 5.9433, Math.Abs(r.Reaction(d.Id).Fx)));
    }

    // ───────────────────────────── Capítulo 8: problemas de análise plástica ─────────────────────────────

    /// <summary>
    /// Como <see cref="Collapse"/>, mas sem rótula plástica em barra de treliça nem em ponta já rotulada, e com o
    /// sentido do deslocamento de controle escolhido (carga horizontal para a esquerda).
    /// </summary>
    private double Ch8Collapse(Frame f, LoadCase pattern, Func<Member, double> plasticMoment, Node control, int component, double target)
    {
        var hinges = new List<PlasticHinge>();
        var supported = f.Model.Supports.Where(x => x.Fixes[4]).Select(x => x.Node.Id).ToHashSet();
        foreach (var node in f.Model.Nodes)
        {
            var ends = f.Model.Members
                .Where(m => m.Behavior != MemberBehavior.Truss)
                .SelectMany(m => new[] { (m, MemberEnd.Start, m.Start, m.ConnectionAtStart), (m, MemberEnd.End, m.End, m.ConnectionAtEnd) })
                .Where(e => e.Item3.Id == node.Id && e.Item4 == EndConnection.Rigid)
                .Select(e => (Member: e.m, End: e.Item2))
                .OrderBy(e => plasticMoment(e.Member))
                .ToList();
            var count = supported.Contains(node.Id) ? ends.Count : ends.Count - 1;
            hinges.AddRange(ends.Take(count).Select(e => new PlasticHinge(e.Member, e.End, HingeComponent.MomentY, new[] { (0.0, plasticMoment(e.Member)) })));
        }

        var steps = PushoverAnalysis.Run(f.Model, pattern, hinges, new PushoverOptions
        {
            ControlNode = control, ControlComponent = component, TargetDisplacement = target, MaxEvents = 5000,
        });
        return steps.Max(s => s.LoadFactor);
    }

    /// <summary>Barras de pórtico em sequência, cada uma (de, até, Mpl relativo) dividida em trechos de cerca de <paramref name="step"/>.</summary>
    private static void Ch8Bars(Frame f, double step, params (Node From, Node To, double Relative)[] bars)
    {
        foreach (var (from, to, relative) in bars)
        {
            var length = Math.Sqrt(Math.Pow(to.X - from.X, 2) + Math.Pow(to.Z - from.Z, 2));
            f.Bar(from, to, Sec(1e-4 * relative), Mat(2e8), Math.Max(1, (int)Math.Round(length / step)));
        }
    }

    /// <summary>Mpl de cada trecho: o Mpl de referência vezes o valor relativo (guardado na inércia da seção).</summary>
    private static Func<Member, double> Ch8Mpl(double mpl) => m => mpl * m.Section.InertiaY / 1e-4;

    /// <summary>
    /// Problemas 8.1 e 8.2 (p. 609; solução p. 610 a 613), λ = 1,7. 8.1 — viga AE de dois vãos de 4 m, engastada em A
    /// e E, apoiada em C, 20λ kN a 2 m e 15λ kN a 6 m: Mpl = 17,0 kN·m. 8.2 — a mesma viga rotulada em A e apoiada em
    /// E: Mpl = 22,67 kN·m. O teste confere o fator de colapso 1,7 com esses Mpl.
    /// </summary>
    [Fact]
    public void Problemas_8_1_e_8_2_vigas_continuas_de_dois_vaos()
    {
        foreach (var (name, end, mpl) in new[] { ("P8.1", true, 17.0), ("P8.2", false, 34.0 / 1.5) })
        {
            var (f, _) = Beam(new[] { (0.0, 8.0, 1e-4) }, 0.25, 2e8);
            f.Model.AddSupport(end ? Support.Fixed(f.N(0, 0)) : Support.Pinned(f.N(0, 0)));
            f.Model.AddSupport(Support.RollerZ(f.N(4, 0)));
            f.Model.AddSupport(end ? Support.Fixed(f.N(8, 0)) : Support.RollerZ(f.N(8, 0)));
            var lc = new LoadCase("cargas").Add(new NodalLoad(f.N(2, 0), Fz: -20)).Add(new NodalLoad(f.N(6, 0), Fz: -15));
            Check(name, $"fator de colapso com Mpl = {mpl:0.00} kN·m", 1.7, Collapse(f, lc, _ => mpl, f.N(2, 0), 2), 0.002);
        }
    }

    /// <summary>
    /// Problema 8.3 (p. 609; solução p. 614 a 618), λ = 1,7: viga rotulada em A, apoiada em B (6 m), E (12 m) e G
    /// (16 m); AB com 2Mpl e 10λ kN/m; BE com 1,5Mpl, 30λ kN a 8 m e 15λ kN a 10 m; EG com Mpl e 20λ kN a 14 m.
    /// Mpl crítico = 30,0 kN·m (vão BE). O teste confere o fator de colapso 1,7.
    /// </summary>
    [Fact]
    public void Problema_8_3_viga_continua_de_tres_vaos()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 2e-4), (6.0, 12.0, 1.5e-4), (12.0, 16.0, 1e-4) }, 0.1, 2e8);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        foreach (var x in new[] { 6.0, 12.0, 16.0 })
        {
            f.Model.AddSupport(Support.RollerZ(f.N(x, 0)));
        }

        var lc = Uniform(new LoadCase("cargas"), Between(bar, 0, 6), -10)
            .Add(new NodalLoad(f.N(8, 0), Fz: -30)).Add(new NodalLoad(f.N(10, 0), Fz: -15)).Add(new NodalLoad(f.N(14, 0), Fz: -20));
        Check("P8.3", "fator de colapso com Mpl = 30,0 kN·m", 1.7, Collapse(f, lc, Ch8Mpl(30.0), f.N(8, 0), 2), 0.002);
    }

    /// <summary>
    /// Problema 8.4 (p. 609; solução p. 619 a 624), λ = 1,7: viga engastada em A e apoiada em C (6 m), F (12 m) e G
    /// (16 m); AC com 1,5Mpl, 20λ kN a 2 m e 10λ kN/m; CF com 2Mpl, 30λ kN a 8 m e 15λ kN a 10 m; FG com Mpl e
    /// 20λ kN/m. Mpl crítico = 46,67 kN·m (vão FG). O teste confere o fator de colapso 1,7.
    /// </summary>
    [Fact]
    public void Problema_8_4_viga_continua_engastada()
    {
        var (f, bar) = Beam(new[] { (0.0, 6.0, 1.5e-4), (6.0, 12.0, 2e-4), (12.0, 16.0, 1e-4) }, 0.05, 2e8);
        f.Model.AddSupport(Support.Fixed(f.N(0, 0)));
        foreach (var x in new[] { 6.0, 12.0, 16.0 })
        {
            f.Model.AddSupport(Support.RollerZ(f.N(x, 0)));
        }

        var lc = Uniform(Uniform(new LoadCase("cargas"), Between(bar, 0, 6), -10), Between(bar, 12, 16), -20)
            .Add(new NodalLoad(f.N(2, 0), Fz: -20)).Add(new NodalLoad(f.N(8, 0), Fz: -30)).Add(new NodalLoad(f.N(10, 0), Fz: -15));
        Check("P8.4", "fator de colapso com Mpl = 46,67 kN·m", 1.7, Collapse(f, lc, Ch8Mpl(46.67), f.N(14.35, 0), 2), 0.002);
    }

    /// <summary>
    /// Problema 8.5 (p. 609; solução p. 625 a 627), λ = 1,7: viga rotulada em A, apoiada em C (8 m) e E (14 m), com
    /// balanço EF de 2 m; AC com 2Mpl, 20λ kN/m e 30λ kN a 6 m; CE com 1,5Mpl e 30λ kN a 10 m; EF com 1,5Mpl e 15λ kN
    /// na ponta. Mpl crítico = 117,91 kN·m pelo método cinemático (rótula a 3,725 m de A) e 117,94 pelo estático.
    /// O teste confere o fator de colapso 1,7 com o valor cinemático.
    /// </summary>
    [Fact]
    public void Problema_8_5_viga_continua_com_balanco()
    {
        var (f, bar) = Beam(new[] { (0.0, 8.0, 2e-4), (8.0, 14.0, 1.5e-4), (14.0, 16.0, 1.5e-4) }, 0.025, 2e8);
        f.Model.AddSupport(Support.Pinned(f.N(0, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(8, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(14, 0)));
        var lc = Uniform(new LoadCase("cargas"), Between(bar, 0, 8), -20)
            .Add(new NodalLoad(f.N(6, 0), Fz: -30)).Add(new NodalLoad(f.N(10, 0), Fz: -30)).Add(new NodalLoad(f.N(16, 0), Fz: -15));
        Check("P8.5", "fator de colapso com Mpl = 117,91 kN·m", 1.7, Collapse(f, lc, Ch8Mpl(117.91), f.N(3.725, 0), 2), 0.002);
    }

    /// <summary>
    /// Problemas 8.6 e 8.7 (p. 635; solução p. 636 a 643). 8.6 — barra inclinada AB de A(0; 0) rotulado a B(2; 4),
    /// viga BD rotulada em D(7; 4), 60 kN em C(4,5; 4), Mpl uniforme: Mpl = 50,0 kN·m. 8.7 — pilar AB de 5 m engastado
    /// em A, viga BD de 8 m com rolete em D, 10 kN horizontal em B e 40 kN no meio de BD, Mpl uniforme:
    /// Mpl = 70,0 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problemas_8_6_e_8_7_porticos_simples()
    {
        var f6 = new Frame();
        Node a6 = f6.N(0, 0), b6 = f6.N(2, 4), c6 = f6.N(4.5, 4), d6 = f6.N(7, 4);
        Ch8Bars(f6, 0.25, (a6, b6, 1), (b6, c6, 1), (c6, d6, 1));
        f6.Model.AddSupport(Support.Pinned(a6));
        f6.Model.AddSupport(Support.Pinned(d6));
        Check("P8.6", "fator de colapso com Mpl = 50,0 kN·m", 1.0,
            Collapse(f6, new LoadCase("P").Add(new NodalLoad(c6, Fz: -60)), _ => 50.0, c6, 2), 0.002);

        var f7 = new Frame();
        Node a7 = f7.N(0, 0), b7 = f7.N(0, 5), c7 = f7.N(4, 5), d7 = f7.N(8, 5);
        Ch8Bars(f7, 0.25, (a7, b7, 1), (b7, c7, 1), (c7, d7, 1));
        f7.Model.AddSupport(Support.Fixed(a7));
        f7.Model.AddSupport(Support.RollerZ(d7));
        var lc7 = new LoadCase("cargas").Add(new NodalLoad(b7, Fx: 10)).Add(new NodalLoad(c7, Fz: -40));
        Check("P8.7", "fator de colapso com Mpl = 70,0 kN·m", 1.0, Collapse(f7, lc7, _ => 70.0, c7, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.8 (p. 635; solução p. 644 a 647): viga AB de 4 m engastada em A(0; 4) com 12 kN/m, pilar BC de 4 m,
    /// viga CE de 4 m rotulada em E(8; 0) com 36 kN em D(6; 0); Mpl uniforme. Mpl = 60,0 kN·m (viga CDE + deslocamento
    /// lateral). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_8_portico_em_degrau()
    {
        var f = new Frame();
        Node a = f.N(0, 4), b = f.N(4, 4), c = f.N(4, 0), d = f.N(6, 0), e = f.N(8, 0);
        Ch8Bars(f, 0.1, (a, b, 1), (b, c, 1), (c, d, 1), (d, e, 1));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(e));
        var ab = f.Model.Members.Where(m => m.Start.Z > 3.99 && m.End.Z > 3.99);
        var lc = Uniform(new LoadCase("cargas"), ab, -12).Add(new NodalLoad(d, Fz: -36));
        Check("P8.8", "fator de colapso com Mpl = 60,0 kN·m", 1.0, Collapse(f, lc, _ => 60.0, d, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.9 (p. 635; solução p. 648 a 653): pilar AB de 4 m (Mpl) rotulado em A(0; 0), viga BD de 4 m (1,5Mpl)
    /// com 10 kN no meio, pilar DF de 4 m (2Mpl) rotulado em F(4; 8) com 20 kN horizontal para a esquerda em E(4; 6).
    /// Mpl = 16,0 kN·m. O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_9_portico_com_pilar_superior()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(2, 4), d = f.N(4, 4), e = f.N(4, 6), fn = f.N(4, 8);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1.5), (c, d, 1.5), (d, e, 2), (e, fn, 2));
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(fn));
        var lc = new LoadCase("cargas").Add(new NodalLoad(c, Fz: -10)).Add(new NodalLoad(e, Fx: -20));
        Check("P8.9", "fator de colapso com Mpl = 16,0 kN·m", 1.0, Ch8Collapse(f, lc, Ch8Mpl(16.0), e, 0, -5), 0.002);
    }

    /// <summary>
    /// Problema 8.10 (p. 657; solução p. 658 a 662): viga AF com rolete em A(0; 0) e engaste em F(8; 0), pilar BD de
    /// 4 m sobre B(4; 0) rotulado em D(4; 4); 15 kN horizontal em C(4; 2) e 20 kN em E(6; 0); Mpl uniforme.
    /// Mpl = 11,67 kN·m (mecanismo combinado com rotação do nó B). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_10_portico_em_T()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(4, 0), c = f.N(4, 2), d = f.N(4, 4), e = f.N(6, 0), fn = f.N(8, 0);
        Ch8Bars(f, 0.25, (a, b, 1), (b, e, 1), (e, fn, 1), (b, c, 1), (c, d, 1));
        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.Fixed(fn));
        f.Model.AddSupport(Support.Pinned(d));
        var lc = new LoadCase("cargas").Add(new NodalLoad(c, Fx: 15)).Add(new NodalLoad(e, Fz: -20));
        Check("P8.10", "fator de colapso com Mpl = 11,67 kN·m", 1.0, Collapse(f, lc, _ => 70.0 / 6, e, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.11 (p. 657; solução p. 663 a 667): pórtico de dois vãos de 4 m e pilares de 4 m engastados em
    /// A(0; 0), E(4; 0) e H(8; 0); 40 kN em C(2; 4), 50 kN em F(6; 4) e 35 kN horizontal em G(8; 4); Mpl uniforme.
    /// Mpl = 29,1 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_11_portico_de_dois_vaos()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(2, 4), d = f.N(4, 4), e = f.N(4, 0), fn = f.N(6, 4), g = f.N(8, 4), h = f.N(8, 0);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1), (c, d, 1), (d, fn, 1), (fn, g, 1), (e, d, 1), (h, g, 1));
        foreach (var n in new[] { a, e, h })
        {
            f.Model.AddSupport(Support.Fixed(n));
        }

        var lc = new LoadCase("cargas").Add(new NodalLoad(c, Fz: -40)).Add(new NodalLoad(fn, Fz: -50)).Add(new NodalLoad(g, Fx: 35));
        Check("P8.11", "fator de colapso com Mpl = 29,1 kN·m", 1.0, Collapse(f, lc, _ => 29.1, fn, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.12 (p. 657; solução p. 668 a 673): pórtico de dois vãos; pilar AC de 3 m engastado em A(0; 0) com
    /// 10 kN horizontal em B(0; 1,5); viga CE de 4 m com 20 kN em D(2; 3); pilar EF de 3 m rotulado em F(4; 0); viga EH
    /// de 4 m com 25 kN em G(5; 3); pilar HK de 4 m (2Mpl) engastado em K(8; −1) com 10 kN em H(8; 3) e em J(8; 0),
    /// horizontais. Mpl = 13,17 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_12_portico_de_dois_vaos_com_pilares_desiguais()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 1.5), c = f.N(0, 3), d = f.N(2, 3), e = f.N(4, 3), fn = f.N(4, 0), g = f.N(5, 3), h = f.N(8, 3), j = f.N(8, 0), k = f.N(8, -1);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1), (c, d, 1), (d, e, 1), (e, g, 1), (g, h, 1), (fn, e, 1), (k, j, 2), (j, h, 2));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(fn));
        f.Model.AddSupport(Support.Fixed(k));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 10)).Add(new NodalLoad(d, Fz: -20)).Add(new NodalLoad(g, Fz: -25))
            .Add(new NodalLoad(h, Fx: 10)).Add(new NodalLoad(j, Fx: 10));
        Check("P8.12", "fator de colapso com Mpl = 13,17 kN·m", 1.0, Collapse(f, lc, Ch8Mpl(13.17), h, 0), 0.002);
    }

    /// <summary>
    /// Problema 8.13 (p. 658; solução p. 674 a 678): pilares de 4 m rotulados em A(0; 0) e E(6; 0), viga BG de 12 m com
    /// rolete em G(12; 4); 30 kN horizontal em B, 120 kN em C(3; 4) e 85 kN em F(9; 4); Mpl uniforme.
    /// Mpl = 122,5 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_13_portico_com_balanco_sobre_rolete()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(3, 4), d = f.N(6, 4), e = f.N(6, 0), fn = f.N(9, 4), g = f.N(12, 4);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1), (c, d, 1), (d, fn, 1), (fn, g, 1), (e, d, 1));
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(e));
        f.Model.AddSupport(Support.RollerZ(g));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 30)).Add(new NodalLoad(c, Fz: -120)).Add(new NodalLoad(fn, Fz: -85));
        Check("P8.13", "fator de colapso com Mpl = 122,5 kN·m", 1.0, Collapse(f, lc, _ => 122.5, c, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.14 (p. 658; solução p. 679 a 684): pilar AB de 6 m engastado em A(0; −2); viga BD de 8 m (2Mpl) com
    /// 70 kN em C(4; 4); pilar DE de 4 m rotulado em E(8; 0); viga DG de 6 m com 50 kN em F(10; 4); pilar GH de 4 m
    /// rotulado em H(14; 0); 30 kN horizontal em B. Mpl = 46,0 kN·m (mecanismo combinado). O teste confere o colapso
    /// com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_14_portico_de_dois_vaos_com_pilar_mais_alto()
    {
        var f = new Frame();
        Node a = f.N(0, -2), b = f.N(0, 4), c = f.N(4, 4), d = f.N(8, 4), e = f.N(8, 0), fn = f.N(10, 4), g = f.N(14, 4), h = f.N(14, 0);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 2), (c, d, 2), (d, fn, 1), (fn, g, 1), (e, d, 1), (h, g, 1));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(e));
        f.Model.AddSupport(Support.Pinned(h));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 30)).Add(new NodalLoad(c, Fz: -70)).Add(new NodalLoad(fn, Fz: -50));
        Check("P8.14", "fator de colapso com Mpl = 46,0 kN·m", 1.0, Collapse(f, lc, Ch8Mpl(46.0), c, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.15 (p. 658; solução p. 685 a 689): pórtico de dois pavimentos; pilar AB de 10 m (2Mpl) engastado em
    /// A(0; 0); viga BD de 20 m (3Mpl) com 80 kN em C(10; 10); pilar DG (2Mpl) rotulado em G(20; 0) com nó E(20; 6);
    /// viga EF de 12 m (Mpl); pilar FH de 6 m (Mpl) rotulado em H(32; 0); 40 kN em D e 30 kN em F, horizontais para a
    /// esquerda. Mpl = 98,57 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_15_portico_de_dois_pavimentos()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 10), c = f.N(10, 10), d = f.N(20, 10), e = f.N(20, 6), g = f.N(20, 0), fn = f.N(32, 6), h = f.N(32, 0);
        Ch8Bars(f, 0.5, (a, b, 2), (b, c, 3), (c, d, 3), (d, e, 2), (e, g, 2), (e, fn, 1), (fn, h, 1));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(g));
        f.Model.AddSupport(Support.Pinned(h));
        var lc = new LoadCase("cargas").Add(new NodalLoad(c, Fz: -80)).Add(new NodalLoad(d, Fx: -40)).Add(new NodalLoad(fn, Fx: -30));
        Check("P8.15", "fator de colapso com Mpl = 98,57 kN·m", 1.0, Collapse(f, lc, Ch8Mpl(98.57), c, 2), 0.002);
    }

    /// <summary>
    /// Problemas 8.16 e 8.17 (p. 696; solução p. 698 a 705). 8.16 — viga AC engastada em A(0; 7) com 40 kN em B(2; 7),
    /// barra inclinada CD de C(4; 7) a D(7; 4) e pilar DE engastado em E(7; 0), 10 kN horizontal em D; Mpl uniforme:
    /// Mpl = 27,06 kN·m. 8.17 — barra inclinada AB de A(0; 0) engastado a B(3; 3), viga BD (2Mpl) com 40 kN em C(6; 3),
    /// pilar DE rotulado em E(9; −1), 10 kN horizontal em B: Mpl = 27,69 kN·m. O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problemas_8_16_e_8_17_porticos_com_barra_inclinada()
    {
        var f6 = new Frame();
        Node a6 = f6.N(0, 7), b6 = f6.N(2, 7), c6 = f6.N(4, 7), d6 = f6.N(7, 4), e6 = f6.N(7, 0);
        Ch8Bars(f6, 0.25, (a6, b6, 1), (b6, c6, 1), (c6, d6, 1), (d6, e6, 1));
        f6.Model.AddSupport(Support.Fixed(a6));
        f6.Model.AddSupport(Support.Fixed(e6));
        var lc6 = new LoadCase("cargas").Add(new NodalLoad(b6, Fz: -40)).Add(new NodalLoad(d6, Fx: 10));
        Check("P8.16", "fator de colapso com Mpl = 27,06 kN·m", 1.0, Collapse(f6, lc6, _ => 230.0 / 8.5, b6, 2), 0.002);

        var f7 = new Frame();
        Node a7 = f7.N(0, 0), b7 = f7.N(3, 3), c7 = f7.N(6, 3), d7 = f7.N(9, 3), e7 = f7.N(9, -1);
        Ch8Bars(f7, 0.25, (a7, b7, 1), (b7, c7, 2), (c7, d7, 2), (d7, e7, 1));
        f7.Model.AddSupport(Support.Fixed(a7));
        f7.Model.AddSupport(Support.Pinned(e7));
        var lc7 = new LoadCase("cargas").Add(new NodalLoad(b7, Fx: 10)).Add(new NodalLoad(c7, Fz: -40));
        Check("P8.17", "fator de colapso com Mpl = 27,69 kN·m", 1.0, Collapse(f7, lc7, Ch8Mpl(540.0 / 19.5), c7, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.18 (p. 696; solução p. 706 a 709): pilar AB de 8 m engastado em A(0; 0) com 6 kN/m horizontal,
    /// travessa inclinada BD de B(0; 8) a D(16; 12) com 75 kN em C(8; 10), pilar DE de 12 m rotulado em E(16; 0);
    /// Mpl uniforme. Mpl = 169,59 kN·m (mecanismo combinado). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_18_portico_de_uma_agua()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 8), c = f.N(8, 10), d = f.N(16, 12), e = f.N(16, 0);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1), (c, d, 1), (e, d, 1));
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.Pinned(e));
        var ab = f.Model.Members.Where(m => m.Start.X < 1e-9 && m.End.X < 1e-9);
        var lc = Uniform(new LoadCase("cargas"), ab, 6, LoadDirection.GlobalX).Add(new NodalLoad(c, Fz: -75));
        Check("P8.18", "fator de colapso com Mpl = 169,59 kN·m", 1.0, Collapse(f, lc, _ => 792 / 4.67, c, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.19 (p. 697; solução p. 710 a 714): pórtico de duas águas com tirante BF; pilar AB de 2 m sobre rolete
    /// em A(0; 0), águas de B(0; 2) a D(3; 4) e de D a F(6; 2), pilar FG de 4 m (1,5Mpl) engastado em G(6; −2); 30 kN
    /// em C(1,5; 3), D e E(4,5; 3) e 10 kN horizontal para a esquerda em F. Mpl = 18,89 kN·m. O teste confere o
    /// colapso com fator 1 (tirante rotulado nas pontas, sem rótula plástica).
    /// </summary>
    [Fact]
    public void Problema_8_19_portico_de_duas_aguas_com_tirante()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 2), c = f.N(1.5, 3), d = f.N(3, 4), e = f.N(4.5, 3), fn = f.N(6, 2), g = f.N(6, -2);
        Ch8Bars(f, 0.25, (a, b, 1), (b, c, 1), (c, d, 1), (d, e, 1), (e, fn, 1), (g, fn, 1.5));
        f.Truss(b, fn, 1e-2, 2e8);
        f.Model.AddSupport(Support.RollerZ(a));
        f.Model.AddSupport(Support.Fixed(g));
        var lc = new LoadCase("cargas").Add(new NodalLoad(c, Fz: -30)).Add(new NodalLoad(d, Fz: -30)).Add(new NodalLoad(e, Fz: -30)).Add(new NodalLoad(fn, Fx: -10));
        Check("P8.19", "fator de colapso com Mpl = 18,89 kN·m", 1.0, Ch8Collapse(f, lc, Ch8Mpl(18.89), d, 2, -5), 0.002);
    }

    /// <summary>
    /// Problema 8.20 (p. 697; solução p. 715 a 722): pórtico de duas águas rotulado em A(0; 0) e G(8; 0); pilar AB de
    /// 4 m (1,5Mpl), água BD (2Mpl) de B(0; 4) a D(6; 7) com 30 kN em C(3; 5,5), água DF (Mpl) de D a F(8; 4) com
    /// 12 kN em E(7; 5,5), pilar FG (Mpl); 21 kN em D e 10 kN horizontais para a direita em B e F. Mpl = 41,9 kN·m
    /// (mecanismo de duas águas). O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_20_portico_de_duas_aguas_assimetrico()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 4), c = f.N(3, 5.5), d = f.N(6, 7), e = f.N(7, 5.5), fn = f.N(8, 4), g = f.N(8, 0);
        Ch8Bars(f, 0.25, (a, b, 1.5), (b, c, 2), (c, d, 2), (d, e, 1), (e, fn, 1), (g, fn, 1));
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Pinned(g));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: 10)).Add(new NodalLoad(c, Fz: -30)).Add(new NodalLoad(d, Fz: -21))
            .Add(new NodalLoad(e, Fz: -12)).Add(new NodalLoad(fn, Fx: 10));
        Check("P8.20", "fator de colapso com Mpl = 41,9 kN·m", 1.0, Collapse(f, lc, Ch8Mpl(377.5 / 9), c, 2), 0.002);
    }

    /// <summary>
    /// Problema 8.21 (p. 697; solução p. 723 a 729): pórtico de duas águas; pilar AB de 6 m (1,5Mpl) rotulado em
    /// A(0; 0); água BD (1,5Mpl) de B(0; 6) a D(6; 9); água DF (Mpl) até F(12; 6), rotulada no pilar FG (Mpl) de 3 m
    /// engastado em G(12; 3); 15 kN em C(3; 7,5), D e E(9; 7,5) e 10 kN horizontais para a esquerda em B e F.
    /// Mpl = 48,0 kN·m. O teste confere o colapso com fator 1.
    /// </summary>
    [Fact]
    public void Problema_8_21_portico_de_duas_aguas_com_pilar_curto_rotulado()
    {
        var f = new Frame();
        Node a = f.N(0, 0), b = f.N(0, 6), c = f.N(3, 7.5), d = f.N(6, 9), e = f.N(9, 7.5), fn = f.N(12, 6), g = f.N(12, 3);
        Ch8Bars(f, 0.25, (a, b, 1.5), (b, c, 1.5), (c, d, 1.5), (d, e, 1), (g, fn, 1));
        f.Bar(e, fn, Sec(1e-4), Mat(2e8), 13, atEnd: EndConnection.Pinned);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.Fixed(g));
        var lc = new LoadCase("cargas").Add(new NodalLoad(b, Fx: -10)).Add(new NodalLoad(c, Fz: -15)).Add(new NodalLoad(d, Fz: -15))
            .Add(new NodalLoad(e, Fz: -15)).Add(new NodalLoad(fn, Fx: -10));
        Check("P8.21", "fator de colapso com Mpl = 48,0 kN·m", 1.0, Ch8Collapse(f, lc, Ch8Mpl(48.0), b, 0, -5), 0.002);
    }

    // ───────────────────────────── Capítulo 9: problemas de linhas de influência ─────────────────────────────

    /// <summary>
    /// Problema 9.1 (p. 752; solução p. 754 e 755): viga AE de 15 m com rolete em B (3 m) e apoio fixo em D (13 m),
    /// 15 kN fixos em C (6 m) e 10 kN/m com 4 m de comprimento que percorre a viga (pode sair dela). Livro:
    /// VB máx. = 54,5 kN; VB mín. = 8,50 kN; cortante máximo em C = 30,5 kN; momento em C máx. = 98,70 kN·m e mín. =
    /// 3,50 kN·m. O enunciado pede o momento em B, mas a solução calcula o momento em C; o teste segue a solução. O
    /// mínimo do livro põe a faixa de A até 1 m além de B; com a faixa saindo da viga por A (permitido no enunciado),
    /// ela fica só no balanço e o mínimo é 15 × 2,1 − 10 × (3 × 2,1/2) = 0,0 kN·m, menor que o do livro.
    /// </summary>
    [Fact]
    public void Problema_9_1_viga_com_balancos_e_carga_distribuida_movel()
    {
        var (f, bar) = Beam(new[] { (0.0, 15.0, 1.0) }, 0.05);
        Node b = f.N(3, 0), d = f.N(13, 0);
        f.Model.AddSupport(Support.RollerZ(b));
        f.Model.AddSupport(Support.Pinned(d));
        var left = bar.Last(m => m.End.X <= 6 + 1e-9);
        var fixedLoad = LinearStaticAnalysis.Run(f.Model, new LoadCase("15 kN").Add(new NodalLoad(f.N(6, 0), Fz: -15)));
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bar, 0.05, new Func<AnalysisResult, double>[]
        {
            x => x.Reaction(b.Id).Fz,
            x => x.InternalForcesAt(left.Id, left.Length).Vz,
            x => MomentAt(x, bar, 6),
        });
        var patch = Patch(4, 10);
        var vb = lines[0].Extremes(patch, 0.01);
        var vc = lines[1].Extremes(patch, 0.01);
        var mc = lines[2].Extremes(patch, 0.01, true);
        var vbFixed = fixedLoad.Reaction(b.Id).Fz;
        var vcFixed = fixedLoad.InternalForcesAt(left.Id, left.Length).Vz;
        var mcFixed = MomentAt(fixedLoad, bar, 6);
        Check("P9.1", "VB máximo (kN)", 54.5, vbFixed + vb.Max, 0.002);
        Check("P9.1", "VB mínimo (kN)", 8.50, vbFixed + vb.Min, 0.002);
        Check("P9.1", "cortante máximo em C (kN)", 30.5, vcFixed + vc.Max, 0.002);
        Check("P9.1", "MC máximo (kN·m)", 98.70, mcFixed + mc.Max, 0.002);
        Report("P9.1", "MC mínimo, faixa podendo sair por A (kN·m)", 3.50, mcFixed + mc.Min);
        Check("P9.1", "MC mínimo com a faixa só no balanço AB (kN·m)", 0.0, mcFixed + mc.Min, 0, 0.01);
        Check("P9.1", "MC com a faixa de A até 4 m, posição do livro (kN·m)", 3.50,
            mcFixed + Enumerable.Range(0, 400).Sum(i => 10 * 0.01 * lines[2].At(0.01 * (i + 0.5))), 0.002);
    }

    /// <summary>
    /// Problema 9.2 (p. 752; solução p. 756 e 757): biapoiada de 15 m e duas cargas de 12 kN espaçadas de 4 m. Momento
    /// máximo sob a roda C a 8,5 m de A, com a outra a 4,5 m: livro MC = 12 × 1,95 + 12 × 3,68 = 67,56 kN·m (a conta
    /// exata, com 3,683, dá 67,60) e VA nessa posição = 13,60 kN. O livro chama esse VA de máximo, mas é só o valor na
    /// posição do momento máximo: com uma carga sobre A, VA = 12 + 12 × 11/15 = 20,8 kN.
    /// </summary>
    [Fact]
    public void Problema_9_2_biapoiada_com_duas_cargas_moveis()
    {
        var (f, bar) = Beam(new[] { (0.0, 15.0, 1.0) }, 0.05);
        Node a = f.N(0, 0);
        f.Model.AddSupport(Support.Pinned(a));
        f.Model.AddSupport(Support.RollerZ(f.N(15, 0)));
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bar, 0.05, new Func<AnalysisResult, double>[]
        {
            x => x.Reaction(a.Id).Fz,
            x => MomentAt(x, bar, 8.5),
        });
        var train = new Vehicle("2 × 12 kN") { Axles = new[] { (0.0, 12.0), (4.0, 12.0) } };
        var r = LinearStaticAnalysis.Run(f.Model, new LoadCase("trem").Add(new NodalLoad(f.N(4.5, 0), Fz: -12)).Add(new NodalLoad(f.N(8.5, 0), Fz: -12)));
        Check("P9.2", "VA com o trem na posição do momento máximo (kN)", 13.60, r.Reaction(a.Id).Fz, 0.002);
        Check("P9.2", "VA máximo de fato: 12 + 12 × 11/15 (kN)", 20.8, lines[0].Extremes(train, 0.01).Max, 1e-4);
        Report("P9.2", "momento máximo a 8,5 m, valor impresso (kN·m)", 67.56, lines[1].Extremes(train, 0.01, true).Max);
        Check("P9.2", "momento máximo a 8,5 m, conta exata 12 × (1,95 + 3,6833) (kN·m)", 67.60, lines[1].Extremes(train, 0.01, true).Max, 1e-4);
    }

    /// <summary>
    /// Problema 9.3 (p. 753; solução p. 758): balanço AC de 8 m engastado em A com 20 kN/m em AB (3 m), 10 kN/m em BC
    /// (5 m) e 30 kN que percorre o balanço. Livro: VA máx. = 140,0 kN e |MA| máx. = 605,0 kN·m (impresso como kN).
    /// </summary>
    [Fact]
    public void Problema_9_3_balanco_com_carga_movel()
    {
        var (f, bar) = Beam(new[] { (0.0, 8.0, 1.0) }, 0.05);
        Node a = f.N(0, 0);
        f.Model.AddSupport(Support.Fixed(a));
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(Uniform(new LoadCase("fixas"), Between(bar, 0, 3), -20), Between(bar, 3, 8), -10));
        var lines = MovingLoadAnalysis.InfluenceLines(f.Model, bar, 0.05, new Func<AnalysisResult, double>[]
        {
            x => x.Reaction(a.Id).Fz,
            x => -MomentAt(x, bar, 0),
        });
        var point = new Vehicle("30 kN") { Axles = new[] { (0.0, 30.0) } };
        Check("P9.3", "VA máximo (kN)", 140.0, r.Reaction(a.Id).Fz + lines[0].Extremes(point, 0.01).Max, 1e-6);
        Check("P9.3", "|MA| máximo (kN·m)", 605.0, -MomentAt(r, bar, 0) + lines[1].Extremes(point, 0.01, true).Max, 1e-6);
    }

    /// <summary>
    /// Problema 9.4 (p. 753; solução p. 759 a 761): viga ABCD engastada em A, apoiada em B (5 m) e D (11 m), rótula em
    /// C (8 m); 15 kN/m fixos de A até C e 20 kN que percorre a viga. Pela linha de influência de MA (máximo 0,962 a
    /// 2,114 m de A, área 3,125 em AB e −2,25 em BC; −1,5 em C): MA máx. = +32,37 kN·m e mín. = −16,88 kN·m.
    /// </summary>
    [Fact]
    public void Problema_9_4_viga_gerber_engastada()
    {
        var f = new Frame();
        var bar = new List<Member>();
        bar.AddRange(f.Bar(f.N(0, 0), f.N(5, 0), Sec(1), Mat(1), 100));
        bar.AddRange(f.Bar(f.N(5, 0), f.N(8, 0), Sec(1), Mat(1), 60, atEnd: EndConnection.Pinned));
        bar.AddRange(f.Bar(f.N(8, 0), f.N(11, 0), Sec(1), Mat(1), 60));
        Node a = f.N(0, 0);
        f.Model.AddSupport(Support.Fixed(a));
        f.Model.AddSupport(Support.RollerZ(f.N(5, 0)));
        f.Model.AddSupport(Support.RollerZ(f.N(11, 0)));

        // Sinal do livro: MA positivo para a carga em AB (o MA da carga fixa sai +13,125 kN·m).
        var r = LinearStaticAnalysis.Run(f.Model, Uniform(new LoadCase("15 kN/m"), Between(bar, 0, 8), -15));
        var fixedLoad = MomentAt(r, bar, 0);
        var line = MovingLoadAnalysis.InfluenceLine(f.Model, bar, 0.05, x => MomentAt(x, bar, 0));
        var sign = Math.Sign(fixedLoad);
        var moving = line.Extremes(new Vehicle("20 kN") { Axles = new[] { (0.0, 20.0) } }, 0.01, true);
        Check("P9.4", "MA da carga fixa: 15 × (3,125 − 2,25) (kN·m)", 13.125, sign * fixedLoad, 1e-4);
        Check("P9.4", "MA máximo (kN·m)", 32.37, sign * fixedLoad + (sign > 0 ? moving.Max : -moving.Min), 0.002);
        Check("P9.4", "MA mínimo (kN·m)", -16.88, sign * fixedLoad + (sign > 0 ? moving.Min : -moving.Max), 0.002);
    }
}
