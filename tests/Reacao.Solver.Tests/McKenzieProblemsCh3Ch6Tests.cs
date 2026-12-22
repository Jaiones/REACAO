using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas propostos (com solução no livro) de McKENZIE, <i>Examples in Structural Analysis</i>, 2ª ed., 2014,
/// capítulos 3 (treliças) e 6 (flambagem). Cada teste cita o problema e a página do livro. As geometrias dos
/// problemas espaciais (3.11 a 3.16) saem das tabelas de coeficientes de tração das soluções. Os valores exatos
/// citados nos comentários foram conferidos por uma montagem independente da matriz de rigidez (Python/numpy).
/// </summary>
public partial class McKenzieExamplesTests
{
    /// <summary>Treliça plana montada por nomes de nós (uma letra) e de barras (duas letras).</summary>
    private sealed record Ch3Model(Frame F, Dictionary<char, Node> Nodes, Dictionary<string, Member> Bars)
    {
        public Node this[char name] => Nodes[name];
    }

    /// <summary>
    /// Monta a treliça plana: <paramref name="members"/> lista as barras separadas por espaço ("AB BC ..."), cada
    /// uma com a área de <paramref name="area"/> (padrão 10⁻³ m²) e o módulo <paramref name="e"/>.
    /// </summary>
    private static Ch3Model Ch3Plane(
        (char Name, double X, double Z)[] nodes, string members, Func<string, double>? area = null, double e = 2e8, double alpha = 0)
    {
        var f = new Frame();
        var map = nodes.ToDictionary(n => n.Name, n => f.N(n.X, n.Z));
        var bars = members.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(
            name => name,
            name => f.Bar(map[name[0]], map[name[1]], Section.Plane("barra", area?.Invoke(name) ?? 1e-3, 1), Mat(e, alpha), 1, MemberBehavior.Truss)[0]);
        return new Ch3Model(f, map, bars);
    }

    private static double Ch3Force(AnalysisResult r, Member m) => r.InternalForcesAt(m.Id, 0).N;

    /// <summary>Confere as forças nas barras contra o livro (kN, tração positiva).</summary>
    private void Ch3CheckForces(string problem, AnalysisResult r, Dictionary<string, Member> bars, double tolerance, params (string Bar, double Book)[] expected)
    {
        foreach (var (bar, book) in expected)
        {
            Check(problem, $"F_{bar} (kN)", book, Ch3Force(r, bars[bar]), tolerance, 1e-6);
        }
    }

    // ───────────────────── 3.3.1: método das seções e equilíbrio dos nós ─────────────────────

    /// <summary>
    /// Problema 3.1 (p. 69): treliça de triângulos equiláteros, banzo de baixo A–G–F–E (vãos de 6 m), banzo de cima
    /// B, C, D, A fixo e E rolete, 30 kN em G e 45 kN em F. Livro: VA = 35,0; VE = 40,0; HA = 0; F_BC = −40,42;
    /// F_CG = −5,77; F_FG = +43,31 kN.
    /// </summary>
    [Fact]
    public void Problema_3_1_trelica_de_triangulos_equilateros()
    {
        var h = 3 * Math.Tan(Math.PI / 3);
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('G', 6, 0), ('F', 12, 0), ('E', 18, 0), ('B', 3, h), ('C', 9, h), ('D', 15, h) },
            "AB BG AG BC CG CF GF CD DF DE FE");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['E']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['G'], Fz: -30)).Add(new NodalLoad(t['F'], Fz: -45)));
        Check("3.1", "VA (kN)", 35.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Check("3.1", "VE (kN)", 40.0, r.Reaction(t['E'].Id).Fz, 1e-6);
        Check("3.1", "HA (kN)", 0, r.Reaction(t['A'].Id).Fx, 0, 1e-6);
        Ch3CheckForces("3.1", r, t.Bars, 0.002, ("BC", -40.42), ("CG", -5.77), ("GF", 43.31));
    }

    /// <summary>
    /// Problema 3.2 (p. 70): treliça retangular de 6 m de altura, banzo de baixo A–H–G–F (6; 6; 4,5 m), A fixo e G
    /// rolete; 20, 40, 30 e 10 kN para baixo em B, C, D e E e 15 kN horizontal em E. Livro: VG = 71,25; HA = −15,0;
    /// VA = 28,75; F_CD = −8,75; F_DH = +44,2; F_GH = −7,5; F_DG = −71,25; F_FG = −7,5 kN.
    /// </summary>
    [Fact]
    public void Problema_3_2_trelica_com_balanco()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('H', 6, 0), ('G', 12, 0), ('F', 16.5, 0), ('B', 0, 6), ('C', 6, 6), ('D', 12, 6), ('E', 16.5, 6) },
            "AB BC CD DE AH HG GF BH CH DH DG DF EF");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['G']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fz: -20)).Add(new NodalLoad(t['C'], Fz: -40))
            .Add(new NodalLoad(t['D'], Fz: -30)).Add(new NodalLoad(t['E'], Fx: 15, Fz: -10));
        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.2", "VG (kN)", 71.25, r.Reaction(t['G'].Id).Fz, 1e-6);
        Check("3.2", "HA (kN)", -15.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.2", "VA (kN)", 28.75, r.Reaction(t['A'].Id).Fz, 1e-6);
        Ch3CheckForces("3.2", r, t.Bars, 0.002, ("CD", -8.75), ("DH", 44.2), ("HG", -7.5), ("DG", -71.25), ("GF", -7.5));
    }

    /// <summary>
    /// Problema 3.3 (p. 72): treliça de 12 m em seis painéis de 2 m, 3 m de altura com nós intermediários a 1,5 m
    /// (O, P, Q, R, S, T), A fixo e I rolete; 30 kN nos nós extremos e 60 kN nos cinco internos do banzo de cima.
    /// Livro: VA = VI = 180,0; F_LM = F_KL = +160,0; F_DE = −160,0; F_LQ = F_LR = +25,0; F_EQ = −25,0; F_EL = −30,0 kN.
    /// </summary>
    [Fact]
    public void Problema_3_3_trelica_com_nos_a_meia_altura()
    {
        var t = Ch3Plane(new[]
            {
                ('B', 0.0, 3.0), ('C', 2, 3), ('D', 4, 3), ('E', 6, 3), ('F', 8, 3), ('G', 10, 3), ('H', 12, 3),
                ('O', 0, 1.5), ('P', 2, 1.5), ('Q', 4, 1.5), ('R', 8, 1.5), ('S', 10, 1.5), ('T', 12, 1.5),
                ('A', 0, 0), ('N', 2, 0), ('M', 4, 0), ('L', 6, 0), ('K', 8, 0), ('J', 10, 0), ('I', 12, 0),
            },
            "BC CD DE EF FG GH AN NM ML LK KJ JI BO OA CP PN DQ QM FR RK GS SJ HT TI OC ON PD PM QE QL RE RL SF SK TG TJ EL");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['I']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fz: -30)).Add(new NodalLoad(t['H'], Fz: -30));
        foreach (var n in "CDEFG")
        {
            lc.Add(new NodalLoad(t[n], Fz: -60));
        }

        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.3", "VA (kN)", 180.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Check("3.3", "VI (kN)", 180.0, r.Reaction(t['I'].Id).Fz, 1e-6);
        Ch3CheckForces("3.3", r, t.Bars, 1e-6, ("ML", 160.0), ("DE", -160.0), ("QL", 25.0), ("QE", -25.0), ("LK", 160.0), ("RL", 25.0), ("EL", -30.0));
    }

    /// <summary>
    /// Problema 3.4 (p. 74): treliça de 27 m (nove painéis de 3 m, 3 m de altura) com três apoios verticais, A (fixo),
    /// I e N (N 1,5 m abaixo do banzo, no meio do painel O–M, ligado a O e M), 75 kN em Q e P. Livro: VN = 125,14;
    /// VA = 45,76; VI = −20,9; F_MN = −88,68; F_EO = +46,75; F_DE = −41,80 kN. O livro arredonda 1/6 para 0,167 e
    /// 1/√2 para 0,707; a conta exata dá VN = 125,0; VA = 45,833; VI = −20,833; F_MN = −88,388; F_EO = +46,585 e
    /// F_DE = +41,667 kN. O sinal de F_DE no livro é erro de impressão: a própria solução classifica a barra como
    /// tirante e a soma da linha dá +41,8 (a montagem independente também dá tração).
    /// </summary>
    [Fact]
    public void Problema_3_4_trelica_com_apoio_intermediario_rebaixado()
    {
        var t = Ch3Plane(new[]
            {
                ('A', 0.0, 0.0), ('B', 3, 3), ('C', 6, 3), ('D', 9, 3), ('E', 13.5, 3), ('F', 18, 3), ('G', 21, 3), ('H', 24, 3),
                ('R', 3, 0), ('Q', 6, 0), ('P', 9, 0), ('O', 12, 0), ('M', 15, 0), ('L', 18, 0), ('K', 21, 0), ('J', 24, 0),
                ('I', 27, 0), ('N', 13.5, -1.5),
            },
            "AR RQ QP PO ML LK KJ JI BC CD DE EF FG GH AB HI BR CQ DP FL GK HJ BQ QD DO OE EM MF FK KH ON NM");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['N']));
        t.F.Model.AddSupport(Support.RollerZ(t['I']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['Q'], Fz: -75)).Add(new NodalLoad(t['P'], Fz: -75)));
        Check("3.4", "VN (kN)", 125.14, r.Reaction(t['N'].Id).Fz, 0.005);
        Check("3.4", "VA (kN)", 45.76, r.Reaction(t['A'].Id).Fz, 0.005);
        Check("3.4", "VI (kN)", -20.9, r.Reaction(t['I'].Id).Fz, 0.005);
        Ch3CheckForces("3.4", r, t.Bars, 0.005, ("NM", -88.68), ("OE", 46.75));
        Report("3.4", "F_DE (kN), valor impresso com sinal trocado", -41.80, Ch3Force(r, t.Bars["DE"]));
        Check("3.4", "F_DE (kN), módulo do livro (tirante)", 41.80, Ch3Force(r, t.Bars["DE"]), 0.005);
        Check("3.4", "VN (kN), conta exata", 125.0, r.Reaction(t['N'].Id).Fz, 1e-6);
        Check("3.4", "F_DE (kN), conta exata", 125.0 / 3, Ch3Force(r, t.Bars["DE"]), 1e-6);
    }

    /// <summary>
    /// Problema 3.5 (p. 76): duas barras, A(0; 0) e B(0; 3) fixos, C(4; 0), 12 kN para baixo em C. Livro:
    /// HB = −16,0; HA = +16,0; VA = 0; VB = +12,0; F_AC = −16,0; F_BC = +20,0 kN.
    /// </summary>
    [Fact]
    public void Problema_3_5_duas_barras()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('B', 0, 3), ('C', 4, 0) }, "AC BC");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.Pinned(t['B']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['C'], Fz: -12)));
        Check("3.5", "HB (kN)", -16.0, r.Reaction(t['B'].Id).Fx, 1e-6);
        Check("3.5", "HA (kN)", 16.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.5", "VA (kN)", 0, r.Reaction(t['A'].Id).Fz, 0, 1e-6);
        Check("3.5", "VB (kN)", 12.0, r.Reaction(t['B'].Id).Fz, 1e-6);
        Ch3CheckForces("3.5", r, t.Bars, 1e-6, ("AC", -16.0), ("BC", 20.0));
    }

    /// <summary>
    /// Problema 3.6 (p. 77): triângulo A(0; 0) fixo, C(6; 0) rolete, B(4; 3); em B, 5 kN horizontal e 15 kN para
    /// baixo. Livro: VC = 12,5; HA = −5,0; VA = 2,5; F_AB = −4,17; F_AC = +8,34; F_BC = −15,03 kN (exatos: −25/6,
    /// +25/3 e −12,5/sen β = −15,023).
    /// </summary>
    [Fact]
    public void Problema_3_6_triangulo()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('C', 6, 0), ('B', 4, 3) }, "AB BC AC");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['C']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['B'], Fx: 5, Fz: -15)));
        Check("3.6", "VC (kN)", 12.5, r.Reaction(t['C'].Id).Fz, 1e-6);
        Check("3.6", "HA (kN)", -5.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.6", "VA (kN)", 2.5, r.Reaction(t['A'].Id).Fz, 1e-6);
        Ch3CheckForces("3.6", r, t.Bars, 0.002, ("AB", -4.17), ("AC", 8.34), ("BC", -15.03));
    }

    /// <summary>
    /// Problema 3.7 (p. 79): triângulo A(0; 0) fixo, C(8; 0) rolete, B(4; 5), montante BD com D(4; 0), 20 kN para
    /// baixo em D. Livro: VA = VC = 10,0; F_AB = F_BC = −12,8; F_AD = F_CD = +8,0; F_BD = +20,0 kN.
    /// </summary>
    [Fact]
    public void Problema_3_7_triangulo_com_montante()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('D', 4, 0), ('C', 8, 0), ('B', 4, 5) }, "AB BC AD DC BD");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['C']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['D'], Fz: -20)));
        Check("3.7", "VA (kN)", 10.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Check("3.7", "VC (kN)", 10.0, r.Reaction(t['C'].Id).Fz, 1e-6);
        Ch3CheckForces("3.7", r, t.Bars, 0.002, ("AB", -12.8), ("BC", -12.8), ("AD", 8.0), ("DC", 8.0), ("BD", 20.0));
    }

    /// <summary>
    /// Problema 3.8 (p. 81): dois painéis quadrados de 5 m (A, F, E embaixo; B, C, D em cima), A fixo e E rolete;
    /// 12 kN horizontal e 25 kN para baixo em B, 50 kN em C e 25 kN em D. Livro: VE = 56,0; HA = −12,0; VA = 44,0;
    /// F_AF = +12,0; F_AB = −44,0; F_BF = +26,87; F_BC = F_CD = −31,0; F_CF = −50,0; F_DF = +43,85; F_DE = −56,0;
    /// F_EF = 0.
    /// </summary>
    [Fact]
    public void Problema_3_8_dois_paineis()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('F', 5, 0), ('E', 10, 0), ('B', 0, 5), ('C', 5, 5), ('D', 10, 5) }, "AB AF BF BC CF CD DF DE EF");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['E']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fx: 12, Fz: -25)).Add(new NodalLoad(t['C'], Fz: -50)).Add(new NodalLoad(t['D'], Fz: -25));
        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.8", "VE (kN)", 56.0, r.Reaction(t['E'].Id).Fz, 1e-6);
        Check("3.8", "HA (kN)", -12.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.8", "VA (kN)", 44.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Ch3CheckForces("3.8", r, t.Bars, 0.002,
            ("AF", 12.0), ("AB", -44.0), ("BF", 26.87), ("BC", -31.0), ("CD", -31.0), ("CF", -50.0), ("DF", 43.85), ("DE", -56.0), ("EF", 0));
    }

    /// <summary>
    /// Problema 3.9 (p. 84): treliça trapezoidal A(0; 0) fixo, E(10; 0) rolete, B(2,5; 5), C(5; 5), D(7,5; 5) e nó
    /// interno F(5; 2,5); 10 kN horizontal em B e 15 kN para baixo em C. Livro: VE = 12,5; HA = −10,0; VA = 2,5;
    /// F_AF = +16,78; F_AB = −11,19; F_BF = +14,15; F_BC = F_CD = −25,0; F_CF = −15,0; F_DF = +23,57;
    /// F_DE = −18,64; F_EF = +9,32 kN.
    /// </summary>
    [Fact]
    public void Problema_3_9_trelica_trapezoidal()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('E', 10, 0), ('B', 2.5, 5), ('C', 5, 5), ('D', 7.5, 5), ('F', 5, 2.5) }, "AB BC CD DE AF BF CF DF EF");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['E']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['B'], Fx: 10)).Add(new NodalLoad(t['C'], Fz: -15)));
        Check("3.9", "VE (kN)", 12.5, r.Reaction(t['E'].Id).Fz, 1e-6);
        Check("3.9", "HA (kN)", -10.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.9", "VA (kN)", 2.5, r.Reaction(t['A'].Id).Fz, 1e-6);
        Ch3CheckForces("3.9", r, t.Bars, 0.002,
            ("AF", 16.78), ("AB", -11.19), ("BF", 14.15), ("BC", -25.0), ("CD", -25.0), ("CF", -15.0), ("DF", 23.57), ("DE", -18.64), ("EF", 9.32));
    }

    /// <summary>
    /// Problema 3.10 (p. 88): treliça em balanço presa à parede em A(0; 0) e B(0; 3) (ambos fixos), C(3; 3), G(3; 0),
    /// F(6; 0), E(12; 0) e D no banzo inclinado CE, no pé da perpendicular baixada de F (D = (6,6; 1,8)). Em C e E,
    /// 12 kN para baixo e 4 kN perpendiculares a CE; em D, 24 kN e 8 kN. Livro: VA = 63,18; HA = +150,75;
    /// HB = −145,69; F_BC = +145,69; F_AC = −89,36; F_AG = F_FG = −87,57; F_CG = 0; F_CD = +57,50; F_CF = +41,34;
    /// F_DF = −30,8; F_EF = −48,61; F_DE = +49,9 kN (o livro usa senos e cossenos com três casas; exatos:
    /// F_CF = 41,280; F_EF = −48,649).
    /// </summary>
    [Fact]
    public void Problema_3_10_trelica_em_balanco_com_cargas_inclinadas()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('G', 3, 0), ('F', 6, 0), ('E', 12, 0), ('B', 0, 3), ('C', 3, 3), ('D', 6.6, 1.8) },
            "BC AC AG GF FE CG CF CD DE DF");
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.Pinned(t['B']));
        var s = Math.Sqrt(90);
        NodalLoad Load(char n, double vertical, double normal) => new(t[n], Fx: -3 * normal / s, Fz: -vertical - 9 * normal / s);
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(Load('C', 12, 4)).Add(Load('D', 24, 8)).Add(Load('E', 12, 4)));
        Check("3.10", "VA (kN)", 63.18, r.Reaction(t['A'].Id).Fz, 0.002);
        Check("3.10", "VB (kN)", 0, r.Reaction(t['B'].Id).Fz, 0, 1e-6);
        Check("3.10", "HA (kN)", 150.75, r.Reaction(t['A'].Id).Fx, 0.002);
        Check("3.10", "HB (kN)", -145.69, r.Reaction(t['B'].Id).Fx, 0.002);
        Ch3CheckForces("3.10", r, t.Bars, 0.005,
            ("BC", 145.69), ("AC", -89.36), ("AG", -87.57), ("GF", -87.57), ("CG", 0), ("CD", 57.50), ("CF", 41.34), ("DF", -30.8), ("FE", -48.61), ("DE", 49.9));
    }

    // ───────────────────── 3.4.3: coeficientes de tração (treliças espaciais) ─────────────────────

    /// <summary>Treliça espacial com os apoios A, B e C fixos em translação.</summary>
    private static (StructuralModel Model, Dictionary<char, Node> Nodes, Dictionary<string, Member> Bars) Ch3Space(
        (char Name, double X, double Y, double Z)[] nodes, string members)
    {
        var model = new StructuralModel();
        var section = new Section("barra", 1e-3, 1, 1, 1);
        var id = 0;
        var map = nodes.ToDictionary(n => n.Name, n => model.AddNode(++id, n.X, n.Y, n.Z));
        var bars = members.Split(' ').ToDictionary(
            name => name,
            name => model.AddMember(new Member(++id, map[name[0]], map[name[1]], section, Mat(2e8), MemberBehavior.Truss)));
        foreach (var n in "ABC")
        {
            model.AddSupport(Support.Fixed(map[n]));
        }

        return (model, map, bars);
    }

    private void Ch3CheckReaction(string problem, AnalysisResult r, Node n, string name, double tolerance, double absolute, double x, double y, double z)
    {
        var reaction = r.Reaction(n.Id);
        Check(problem, $"{name}x (kN)", x, reaction.Fx, tolerance, absolute);
        Check(problem, $"{name}y (kN)", y, reaction.Fy, tolerance, absolute);
        Check(problem, $"{name}z (kN)", z, reaction.Fz, tolerance, absolute);
    }

    /// <summary>
    /// Problema 3.11 (p. 101): tripé com D a 6 m de altura sobre o centro de um triângulo equilátero de 4 m de lado
    /// (A, B, C no chão), 15 kN em X e 40 kN para baixo em D. Livro: F_AD = +9,84; F_BD = −38,38; F_CD = −14,27 kN;
    /// reações A (−3,06; −1,76; −9,18), B (−11,94; +6,87; +35,82), C (0; −5,11; +13,32) kN. O livro usa
    /// 2·tg 30° = 1,16 (exato 1,1547) e 2,31 (exato 2,3094); a conta exata dá F_AD = 9,822; F_BD = −38,396;
    /// F_CD = −14,287; Cy = −5,132 kN.
    /// </summary>
    [Fact]
    public void Problema_3_11_tripe()
    {
        var t30 = Math.Tan(Math.PI / 6);
        var (model, n, bars) = Ch3Space(new[] { ('D', 0.0, 0.0, 6.0), ('A', -2, -2 * t30, 0), ('B', 2, -2 * t30, 0), ('C', 0, 4 * t30, 0) }, "AD BD CD");
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n['D'], Fx: 15, Fz: -40)));
        Ch3CheckForces("3.11", r, bars, 0.005, ("AD", 9.84), ("BD", -38.38), ("CD", -14.27));
        Ch3CheckReaction("3.11", r, n['A'], "A", 0.005, 0, -3.06, -1.76, -9.18);
        Ch3CheckReaction("3.11", r, n['B'], "B", 0.005, 0, -11.94, 6.87, 35.82);
        Check("3.11", "Cx (kN)", 0, r.Reaction(n['C'].Id).Fx, 0, 1e-6);
        Check("3.11", "Cz (kN)", 13.32, r.Reaction(n['C'].Id).Fz, 0.005);
        Report("3.11", "Cy (kN), valor impresso", -5.11, r.Reaction(n['C'].Id).Fy);
        Check("3.11", "Cy (kN), conta exata (−40/6 · 2,3094/6 · 2)", -5.13200, r.Reaction(n['C'].Id).Fy, 1e-4);
    }

    /// <summary>
    /// Problema 3.12 (p. 103): três barras concorrentes em D; em relação a D, A = (−8; −8; −4), B = (−2; 4; −4),
    /// C = (3; 0; −4) m, com o eixo Z do livro para baixo e 70 kN em +Z. Livro: F_AD = F_BD = +30,0; F_CD = +50,0 kN;
    /// reações A (−20; −20; −10), B (−10; +20; −20), C (+30; 0; −40) kN.
    /// </summary>
    [Fact]
    public void Problema_3_12_tres_barras_concorrentes()
    {
        var (model, n, bars) = Ch3Space(new[] { ('D', 0.0, 0.0, 0.0), ('A', -8, -8, -4), ('B', -2, 4, -4), ('C', 3, 0, -4) }, "AD BD CD");
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n['D'], Fz: 70)));
        Ch3CheckForces("3.12", r, bars, 1e-6, ("AD", 30.0), ("BD", 30.0), ("CD", 50.0));
        Ch3CheckReaction("3.12", r, n['A'], "A", 1e-6, 1e-6, -20, -20, -10);
        Ch3CheckReaction("3.12", r, n['B'], "B", 1e-6, 1e-6, -10, 20, -20);
        Ch3CheckReaction("3.12", r, n['C'], "C", 1e-6, 1e-6, 30, 0, -40);
    }

    /// <summary>
    /// Problema 3.13 (p. 105): A(0; 0; 0), B(0; 10; 0), C(5; 5; 0) apoiados, D(5; 5; 5), E(15; 5; 8), 200 kN para
    /// baixo em E. Livro: F_AD = F_BD = +346,4 (a tabela imprime 346,6 para BD); F_CD = −280,0; F_CE = −512,2;
    /// F_DE = +417,6 kN; reações A (−200; −200; −200), B (−200; +200; −200), C (+400; 0; +600) kN. O nó E só tem
    /// as barras CE e DE, no plano y = 5: o livro deixa a equação de E em y vazia; aqui um apoio em y no nó E
    /// tira o mecanismo e a reação dele dá zero.
    /// </summary>
    [Fact]
    public void Problema_3_13_trelica_espacial_em_balanco()
    {
        var (model, n, bars) = Ch3Space(new[] { ('A', 0.0, 0.0, 0.0), ('B', 0, 10, 0), ('C', 5, 5, 0), ('D', 5, 5, 5), ('E', 15, 5, 8) }, "AD BD CD CE DE");
        model.AddSupport(new Support(n['E'], new[] { false, true, false, false, false, false }));
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n['E'], Fz: -200)));
        Ch3CheckForces("3.13", r, bars, 0.002, ("AD", 346.4), ("BD", 346.4), ("CD", -280.0), ("CE", -512.2), ("DE", 417.6));
        Ch3CheckReaction("3.13", r, n['A'], "A", 1e-6, 1e-6, -200, -200, -200);
        Ch3CheckReaction("3.13", r, n['B'], "B", 1e-6, 1e-6, -200, 200, -200);
        Ch3CheckReaction("3.13", r, n['C'], "C", 1e-6, 1e-6, 400, 0, 600);
        Check("3.13", "Ey, apoio auxiliar (kN)", 0, r.Reaction(n['E'].Id).Fy, 0, 1e-6);
    }

    /// <summary>
    /// Problema 3.14 (p. 107): A(0; 1; 4), B(0; −1; 1), C(0; 2; 0) apoiados, D(3; 0; 3), E(3; 2; 3); em D, 40 kN em −Y
    /// e 30 kN para baixo. Livro: F_AD = +33,20; F_AE = +6,03; F_BD = −37,40; F_BE = −34,14; F_CE = +23,17;
    /// F_DE = +20,0 kN; reações A (−35,5; +8,2; +11,8), B (+51,8; +31,8; +34,6), C (−16,4; 0; −16,4) kN. O livro
    /// multiplica o coeficiente arredondado pelo comprimento arredondado; exatos: t_AE = 20/11, F_AD = 10·√11 = 33,166.
    /// </summary>
    [Fact]
    public void Problema_3_14_trelica_espacial_de_dois_nos()
    {
        var (model, n, bars) = Ch3Space(new[] { ('A', 0.0, 1.0, 4.0), ('B', 0, -1, 1), ('C', 0, 2, 0), ('D', 3, 0, 3), ('E', 3, 2, 3) }, "AD AE BD BE CE DE");
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n['D'], Fy: -40, Fz: -30)));
        Ch3CheckForces("3.14", r, bars, 0.002, ("AD", 33.20), ("AE", 6.03), ("BD", -37.40), ("BE", -34.14), ("CE", 23.17), ("DE", 20.0));
        Ch3CheckReaction("3.14", r, n['A'], "A", 0.005, 0, -35.5, 8.2, 11.8);
        Ch3CheckReaction("3.14", r, n['B'], "B", 0.005, 0, 51.8, 31.8, 34.6);
        Ch3CheckReaction("3.14", r, n['C'], "C", 0.005, 1e-6, -16.4, 0, -16.4);
        Check("3.14", "F_AD (kN), conta exata", 10 * Math.Sqrt(11), Ch3Force(r, bars["AD"]), 1e-6);
    }

    /// <summary>
    /// Problema 3.15 (p. 109): B(0; 0; 0), C(4; 0; 0), A(2; −6; 0) apoiados, D(0; 0; 4), E(4; 0; 4); em D, 3 kN em Y e
    /// 5 kN para baixo; em E, 2 kN em X, 3 kN em Y e 5 kN para baixo. Livro: F_AD = F_AE = +3,74; F_BD = −7,0;
    /// F_BE = +2,83; F_CE = −9,0; F_DE = −1,0 kN; reações A (0; −6,0; −4,0), B (−2,0; 0; +5,0), C (0; 0; +9,0) kN.
    /// </summary>
    [Fact]
    public void Problema_3_15_trelica_espacial_com_cargas_em_tres_direcoes()
    {
        var (model, n, bars) = Ch3Space(new[] { ('B', 0.0, 0.0, 0.0), ('C', 4, 0, 0), ('A', 2, -6, 0), ('D', 0, 0, 4), ('E', 4, 0, 4) }, "AD AE BD BE CE DE");
        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n['D'], Fy: 3, Fz: -5)).Add(new NodalLoad(n['E'], Fx: 2, Fy: 3, Fz: -5)));
        Ch3CheckForces("3.15", r, bars, 0.002, ("AD", 3.74), ("AE", 3.74), ("BD", -7.0), ("BE", 2.83), ("CE", -9.0), ("DE", -1.0));
        Ch3CheckReaction("3.15", r, n['A'], "A", 1e-6, 1e-6, 0, -6, -4);
        Ch3CheckReaction("3.15", r, n['B'], "B", 1e-6, 1e-6, -2, 0, 5);
        Ch3CheckReaction("3.15", r, n['C'], "C", 1e-6, 1e-6, 0, 0, 9);
    }

    /// <summary>
    /// Problema 3.16 (p. 111): A(0; 0; 0), B(1; √15; 0), C(−1; √15; 0) apoiados, D(0; 0; 2), E(1; √15; 2),
    /// F(−1; √15; 2) (o livro escreve √15 = 3,87); 20 kN para baixo em D, E e F e 8 kN em Y em D. Livro:
    /// F_AD = −20,0; F_AE = F_AF = +4,61; F_BE = F_CF = −22,06; F_CE = F_EF = 0; F_DE = F_DF = −4,13 kN; reações
    /// A (0; −8,0; +15,9), B (0; 0; +22,1), C (0; 0; +22,0) kN. Exatos: F_DE = −8/√15 = −2,066·2 = −4,131;
    /// Bz = Cz = 22,066 (o 22,0 impresso para C é arredondamento).
    /// </summary>
    [Fact]
    public void Problema_3_16_trelica_espacial_de_tres_nos()
    {
        var s = Math.Sqrt(15);
        var (model, n, bars) = Ch3Space(new[] { ('A', 0.0, 0.0, 0.0), ('B', 1, s, 0), ('C', -1, s, 0), ('D', 0, 0, 2), ('E', 1, s, 2), ('F', -1, s, 2) },
            "AD AE AF BE CE CF DE DF EF");
        var lc = new LoadCase("P").Add(new NodalLoad(n['D'], Fy: 8, Fz: -20)).Add(new NodalLoad(n['E'], Fz: -20)).Add(new NodalLoad(n['F'], Fz: -20));
        var r = LinearStaticAnalysis.Run(model, lc);
        Ch3CheckForces("3.16", r, bars, 0.002,
            ("AD", -20.0), ("AE", 4.61), ("AF", 4.61), ("BE", -22.06), ("CF", -22.06), ("CE", 0), ("EF", 0), ("DE", -4.13), ("DF", -4.13));
        Ch3CheckReaction("3.16", r, n['A'], "A", 0.005, 1e-6, 0, -8, 15.9);
        Ch3CheckReaction("3.16", r, n['B'], "B", 0.005, 1e-6, 0, 0, 22.1);
        Report("3.16", "Cz (kN), valor impresso", 22.0, r.Reaction(n['C'].Id).Fz);
        Check("3.16", "Cz (kN), conta exata (20 + 8/√15)", 20 + 8 / s, r.Reaction(n['C'].Id).Fz, 1e-6);
    }

    // ───────────────────── 3.5.5: deslocamentos pela carga unitária ─────────────────────

    /// <summary>
    /// Problema 3.17 (p. 123): A(0; 0) fixo, E(4; 0) rolete, D(8; 0) em balanço, B(0; 3), C(4; 3); área 1500 mm²,
    /// E = 205 kN/mm²; em B, 12 kN horizontal e 50 kN para baixo; 50 kN em C e 100 kN em D. Livro: δV,D = 19,13 mm
    /// (para baixo), δH,D = −3,46 mm, resultante 19,44 mm. Exatos: 19,119; −3,469 e 19,431 mm.
    /// </summary>
    [Fact]
    public void Problema_3_17_deslocamento_resultante()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('E', 4, 0), ('D', 8, 0), ('B', 0, 3), ('C', 4, 3) }, "AB BC AC AE CE ED CD", _ => 1500e-6, 205e6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['E']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fx: 12, Fz: -50)).Add(new NodalLoad(t['C'], Fz: -50)).Add(new NodalLoad(t['D'], Fz: -100));
        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        var d = r.Displacement(t['D'].Id);
        Check("3.17", "δV,D (mm)", 19.13, -d.Uz * 1000, 0.005);
        Check("3.17", "δH,D (mm)", -3.46, d.Ux * 1000, 0.005);
        Check("3.17", "resultante em D (mm)", 19.44, Math.Sqrt(d.Ux * d.Ux + d.Uz * d.Uz) * 1000, 0.005);
        Check("3.17", "VE (kN)", 259.0, r.Reaction(t['E'].Id).Fz, 1e-6);
        Check("3.17", "F_AC (kN)", 181.7, Ch3Force(r, t.Bars["AC"]), 0.002);
    }

    /// <summary>
    /// Problema 3.18 (p. 126): banzo de baixo A–F–E–D (vãos de 4 m), B(4; 4), C(8; 4), A fixo e D rolete; AB, BC e CD
    /// com 500 mm² e as outras com 250 mm²; BE 3,0 mm curta; 25 kN em F e em E. Livro: δV,F = 10,33 mm (para baixo)
    /// e δH,B = 5,63 mm. Exatos: 10,352 e 5,642 mm. A falta de ajuste de BE não dá esforço (treliça isostática).
    /// </summary>
    [Fact]
    public void Problema_3_18_deslocamentos_com_falta_de_ajuste()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('F', 4, 0), ('E', 8, 0), ('D', 12, 0), ('B', 4, 4), ('C', 8, 4) },
            "AB BC CD AF FE ED BF CE BE", bar => bar is "AB" or "BC" or "CD" ? 500e-6 : 250e-6, 205e6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['D']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['F'], Fz: -25)).Add(new NodalLoad(t['E'], Fz: -25)).Add(new MemberElongation(t.Bars["BE"], -0.003));
        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.18", "δV,F (mm)", 10.33, -r.Displacement(t['F'].Id).Uz * 1000, 0.005);
        Check("3.18", "δH,B (mm)", 5.63, r.Displacement(t['B'].Id).Ux * 1000, 0.005);
        Ch3CheckForces("3.18", r, t.Bars, 0.002, ("AB", -35.36), ("BC", -25.0), ("BF", 25.0), ("BE", 0));
    }

    /// <summary>
    /// Problema 3.19 (p. 129): torre com A(0; 0) e G(7,5·tg 30°; 0) fixos, B, C, D na vertical a 2,5; 5,0 e 7,5 m e
    /// E, F na perna inclinada de 30° D–G; barras horizontais CE e BF e diagonais CF e BG; área 1200 mm²; em D,
    /// 5 kN para a esquerda e 30 kN para baixo. Livro: VG = −8,66; VA = +38,66; HG = 5,0 kN; F_AB = F_BC = F_CD =
    /// −38,66; F_DE = F_EF = F_FG = +10,0 kN; δH,D = 2,73 mm (para a esquerda). O livro soma os termos da tabela
    /// com duas casas; a conta exata dá 2,7456 mm (0,57% acima), conferida pela montagem independente.
    /// </summary>
    [Fact]
    public void Problema_3_19_deslocamento_horizontal_de_torre()
    {
        var t30 = Math.Tan(Math.PI / 6);
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('B', 0, 2.5), ('C', 0, 5), ('D', 0, 7.5), ('E', 2.5 * t30, 5), ('F', 5 * t30, 2.5), ('G', 7.5 * t30, 0) },
            "AB BC CD DE EF FG CE CF BF BG", _ => 1200e-6, 205e6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.Pinned(t['G']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['D'], Fx: -5, Fz: -30)));
        Check("3.19", "VG (kN)", -8.66, r.Reaction(t['G'].Id).Fz, 0.002);
        Check("3.19", "VA (kN)", 38.66, r.Reaction(t['A'].Id).Fz, 0.002);
        Check("3.19", "HG (kN)", 5.0, r.Reaction(t['G'].Id).Fx, 1e-6);
        Ch3CheckForces("3.19", r, t.Bars, 0.002, ("AB", -38.66), ("CD", -38.66), ("DE", 10.0), ("FG", 10.0));
        Report("3.19", "δH,D (mm), valor impresso", 2.73, -r.Displacement(t['D'].Id).Ux * 1000);
        Check("3.19", "δH,D (mm), conta exata", 2.74560, -r.Displacement(t['D'].Id).Ux * 1000, 1e-4);
    }

    /// <summary>
    /// Problema 3.20 (p. 132): A(0; 0) fixo, B(0; 3,5), G(3,5; 3,5), F(7; 3,5) rolete, C(3,5; 7), D(7; 7), E(10,5; 7);
    /// AG, BG, CF, CG, FG e EF com 400 mm² e as outras com 100 mm²; todas resfriadas de 20 °C (α = 12·10⁻⁶/°C);
    /// 2 kN para a esquerda em C e 10 kN para baixo em E. Livro: VF = 13,0; HA = +2,0; VA = −3,0 kN; δH,F = −4,45 mm.
    /// Exato: −4,435 mm.
    /// </summary>
    [Fact]
    public void Problema_3_20_deslocamento_com_temperatura()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('B', 0, 3.5), ('G', 3.5, 3.5), ('F', 7, 3.5), ('C', 3.5, 7), ('D', 7, 7), ('E', 10.5, 7) },
            "AB AG BG BC CG CD CF DF DE EF FG", bar => bar is "AG" or "BG" or "CF" or "CG" or "FG" or "EF" ? 400e-6 : 100e-6, 205e6, 12e-6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['F']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['C'], Fx: -2)).Add(new NodalLoad(t['E'], Fz: -10));
        foreach (var bar in t.Bars.Values)
        {
            lc.Add(new MemberTemperatureLoad(bar, -20));
        }

        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.20", "VF (kN)", 13.0, r.Reaction(t['F'].Id).Fz, 1e-6);
        Check("3.20", "HA (kN)", 2.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Check("3.20", "VA (kN)", -3.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Ch3CheckForces("3.20", r, t.Bars, 0.002, ("AG", -2.83), ("BC", 7.07), ("CF", -4.24), ("FG", -7.0), ("EF", -14.14));
        Check("3.20", "δH,F (mm)", -4.45, r.Displacement(t['F'].Id).Ux * 1000, 0.005);
    }

    // ───────────────────── 3.6.3: treliças hiperestáticas (uma redundante) ─────────────────────

    /// <summary>
    /// Problema 3.21 (p. 141): banzo de baixo A–H–G–F–E (vãos de 3 m), B, C, D a 3 m; A fixo, G e E roletes; AH, GH,
    /// EF e FG com 200 mm² e as outras com 500 mm²; 50, 100 e 50 kN em B, C e D, 15 kN para a esquerda em D e
    /// recalque de 12 mm em G. Livro: VG = 107,76; VA = 49,87; VE = 42,37; HA = 15,0; F_AB = −70,40; F_AH = F_GH =
    /// +34,79; F_BC = F_CD = −49,53; F_BG = −0,30; F_CG = −100,0; F_DE = −59,82; F_DG = −10,88; F_EF = F_FG = +42,29 kN.
    /// O livro usa u = 0,71 e soma δ com duas casas; a conta exata dá VG = 108,040 kN (0,26% acima), e o erro de
    /// ±0,28 kN na redundante chega às diagonais vezes 0,71: por isso BG e DG (barras de força pequena) são
    /// conferidas com folga absoluta de 0,15 kN (exatos: −0,382 e −10,989 kN).
    /// </summary>
    [Fact]
    public void Problema_3_21_trelica_com_recalque()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('H', 3, 0), ('G', 6, 0), ('F', 9, 0), ('E', 12, 0), ('B', 3, 3), ('C', 6, 3), ('D', 9, 3) },
            "AB AH BH BG BC CD CG DG DF DE EF FG GH", bar => bar is "AH" or "GH" or "EF" or "FG" ? 200e-6 : 500e-6, 205e6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['G']));
        t.F.Model.AddSupport(Support.RollerZ(t['E']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fz: -50)).Add(new NodalLoad(t['C'], Fz: -100)).Add(new NodalLoad(t['D'], Fx: -15, Fz: -50))
            .Add(new SupportDisplacement(t['G'], Uz: -0.012));
        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Check("3.21", "VG (kN)", 107.76, r.Reaction(t['G'].Id).Fz, 0.005);
        Check("3.21", "VA (kN)", 49.87, r.Reaction(t['A'].Id).Fz, 0.005);
        Check("3.21", "VE (kN)", 42.37, r.Reaction(t['E'].Id).Fz, 0.005);
        Check("3.21", "HA (kN)", 15.0, r.Reaction(t['A'].Id).Fx, 1e-6);
        Ch3CheckForces("3.21", r, t.Bars, 0.005,
            ("AB", -70.40), ("AH", 34.79), ("GH", 34.79), ("BC", -49.53), ("CD", -49.53), ("CG", -100.0), ("DE", -59.82), ("EF", 42.29), ("FG", 42.29), ("BH", 0), ("DF", 0));
        Check("3.21", "F_BG (kN)", -0.30, Ch3Force(r, t.Bars["BG"]), 0, 0.15);
        Check("3.21", "F_DG (kN)", -10.88, Ch3Force(r, t.Bars["DG"]), 0, 0.15);
        Check("3.21", "VG (kN), conta exata", 108.0401, r.Reaction(t['G'].Id).Fz, 1e-5);
    }

    /// <summary>
    /// Problema 3.22 (p. 145): A(0; 0) fixo, D(12; 0) rolete, B(3; 2), C(9; 2), F(3; −1), E(9; −1), diagonais cruzadas
    /// BE e CF no painel central; área 180 mm²; 40 kN para baixo em F. Livro: F_CF = +12,65 (redundante);
    /// F_AB = −36,06; F_AF = +31,60; F_BC = −21,31; F_BE = −9,69; F_BF = +24,35; F_CD = −12,06; F_CE = +1,00;
    /// F_DE = +10,57; F_EF = +18,69 kN; VA = 30,0; VD = 10,0 kN. CE (exato 1,006) é conferida com folga de 0,01 kN.
    /// </summary>
    [Fact]
    public void Problema_3_22_trelica_com_diagonais_cruzadas()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('F', 3, -1), ('E', 9, -1), ('D', 12, 0), ('B', 3, 2), ('C', 9, 2) },
            "AB AF BF BC BE CF CE CD DE EF", _ => 180e-6, 205e6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.RollerZ(t['D']));
        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['F'], Fz: -40)));
        Check("3.22", "VA (kN)", 30.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Check("3.22", "VD (kN)", 10.0, r.Reaction(t['D'].Id).Fz, 1e-6);
        Ch3CheckForces("3.22", r, t.Bars, 0.005,
            ("CF", 12.65), ("AB", -36.06), ("AF", 31.60), ("BC", -21.31), ("BE", -9.69), ("BF", 24.35), ("CD", -12.06), ("DE", 10.57), ("EF", 18.69));
        Check("3.22", "F_CE (kN)", 1.00, Ch3Force(r, t.Bars["CE"]), 0, 0.01);
    }

    /// <summary>
    /// Problema 3.23 (p. 149): A(0; 0) e C(6; 0) fixos, B(3; 1), D(3; 0,5); BD com 100 mm² e as outras com 300 mm²;
    /// AD 1,5 mm longa; todas aquecidas de 10 °C; 30 kN para baixo em B. Livro: F_BD = −11,17; F_AB = F_BC = −29,80;
    /// F_AD = F_CD = −33,97 kN; VA = VC = 15,0; HA = +61,76; HC = −61,76 kN.
    /// </summary>
    [Fact]
    public void Problema_3_23_falta_de_ajuste_e_temperatura()
    {
        var t = Ch3Plane(new[] { ('A', 0.0, 0.0), ('C', 6, 0), ('B', 3, 1), ('D', 3, 0.5) }, "AB BC BD AD CD", bar => bar == "BD" ? 100e-6 : 300e-6, 205e6, 12e-6);
        t.F.Model.AddSupport(Support.Pinned(t['A']));
        t.F.Model.AddSupport(Support.Pinned(t['C']));
        var lc = new LoadCase("P").Add(new NodalLoad(t['B'], Fz: -30)).Add(new MemberElongation(t.Bars["AD"], 0.0015));
        foreach (var bar in t.Bars.Values)
        {
            lc.Add(new MemberTemperatureLoad(bar, 10));
        }

        var r = LinearStaticAnalysis.Run(t.F.Model, lc);
        Ch3CheckForces("3.23", r, t.Bars, 0.005, ("BD", -11.17), ("AB", -29.80), ("BC", -29.80), ("AD", -33.97), ("CD", -33.97));
        Check("3.23", "VA (kN)", 15.0, r.Reaction(t['A'].Id).Fz, 1e-6);
        Check("3.23", "VC (kN)", 15.0, r.Reaction(t['C'].Id).Fz, 1e-6);
        Check("3.23", "HA (kN)", 61.76, r.Reaction(t['A'].Id).Fx, 0.005);
        Check("3.23", "HC (kN)", -61.76, r.Reaction(t['C'].Id).Fx, 0.005);
    }

    /// <summary>
    /// Problema 3.24 (p. 153): três barras de 2,0 m concorrentes em B(0; 0): BC vertical até C(0; 2) e BA, BD a 45°
    /// para baixo; A, C e D fixos; área 150 mm²; BD 2,0 mm curta; 25 kN horizontal em B. Livro: F_AB = +25,34;
    /// F_BC = +10,87; F_BD = −9,99 kN; VA = HA = −17,99; VC = +10,98; VD = +7,01; HD = −7,01 kN. O livro calcula as
    /// reações com u = 0,71 e 1,42 no lugar de 1/√2 e √2: VC = −25 + 1,42·25,34 = 10,98 contra 10,87 da sua própria
    /// tabela de barras (VC é a força em BC). Exatos: F_AB = 25,365; VC = 10,872; VD = −HD = 7,064; VA = HA = −17,936.
    /// </summary>
    [Fact]
    public void Problema_3_24_tres_barras_com_falta_de_ajuste()
    {
        var c = Math.Sqrt(2);
        var t = Ch3Plane(new[] { ('B', 0.0, 0.0), ('C', 0, 2), ('A', -c, -c), ('D', c, -c) }, "AB BC BD", _ => 150e-6, 205e6);
        foreach (var n in "ACD")
        {
            t.F.Model.AddSupport(Support.Pinned(t[n]));
        }

        var r = LinearStaticAnalysis.Run(t.F.Model, new LoadCase("P").Add(new NodalLoad(t['B'], Fx: 25)).Add(new MemberElongation(t.Bars["BD"], -0.002)));
        var fab = Ch3Force(r, t.Bars["AB"]);
        Ch3CheckForces("3.24", r, t.Bars, 0.005, ("AB", 25.34), ("BC", 10.87), ("BD", -9.99));
        Check("3.24", "VA (kN)", -17.99, r.Reaction(t['A'].Id).Fz, 0.005);
        Check("3.24", "HA (kN)", -17.99, r.Reaction(t['A'].Id).Fx, 0.005);
        Report("3.24", "VC (kN), valor impresso", 10.98, r.Reaction(t['C'].Id).Fz);
        Report("3.24", "VD (kN), valor impresso", 7.01, r.Reaction(t['D'].Id).Fz);
        Check("3.24", "VC (kN), −25 + √2·F_AB", -25 + c * fab, r.Reaction(t['C'].Id).Fz, 1e-6);
        Check("3.24", "VD (kN), 25 − F_AB/√2", 25 - fab / c, r.Reaction(t['D'].Id).Fz, 1e-6);
        Check("3.24", "HD (kN), −25 + F_AB/√2", -25 + fab / c, r.Reaction(t['D'].Id).Fx, 1e-6);
        Check("3.24", "F_AB (kN), conta exata", 25.3652, fab, 1e-4);
    }

    // ───────────────────── Capítulo 6: flambagem ─────────────────────

    /// <summary>
    /// Problema 6.5 (p. 513): pilar treliçado de 6,0 m, dois tubos 150×100×10 (A = 4490 mm²) com eixos a h0 = 300 mm,
    /// diagonais 40×8 mm em zigue-zague nos dois planos (a = 600 mm entre nós de um mesmo banzo, d = 424,26 mm),
    /// E = 210 kN/mm², extremidades rotuladas. Livro (EN 1993-1-1, 6.4.2.1): I_eff = 0,5·h0²·A = 202,05·10⁶ mm⁴ e
    /// N_cr = π²·E·I_eff/L² = 11632,56 kN; rigidez ao cortante das diagonais S_v = 47518,94 kN. O resto do problema
    /// (esforço no banzo com imperfeição e curva de flambagem) é dimensionamento e fica de fora.
    /// Modelo: banzos e diagonais como barras de treliça (duas diagonais por nó no plano, área 2×320 mm²), placas de
    /// extremidade rígidas com a rótula no centro, carga de 1000 kN. Com diagonais de rigidez praticamente infinita
    /// (×1000), a carga crítica tende ao N_cr do livro: a treliça discreta de dez painéis dá 11677,7 kN (+0,39%,
    /// conferido por montagem independente da matriz geométrica em numpy). Com as diagonais reais, a carga cai pela
    /// deformação por cortante para 9387,4 kN, contra 1/(1/N_cr + 1/S_v) = 9344,9 kN da fórmula contínua (+0,45%).
    /// </summary>
    [Fact]
    public void Problema_6_5_pilar_trelicado_carga_critica()
    {
        double Critical(double lacingFactor)
        {
            var f = new Frame();
            const double e = 210e6, chord = 4490e-6, lacing = 2 * 320e-6, h0 = 0.3;
            var left = Enumerable.Range(0, 11).Select(i => f.N(-h0 / 2, 0.6 * i)).ToList();
            var right = new List<Node> { f.N(h0 / 2, 0) };
            right.AddRange(Enumerable.Range(0, 10).Select(i => f.N(h0 / 2, 0.3 + 0.6 * i)));
            right.Add(f.N(h0 / 2, 6));
            foreach (var side in new[] { left, right })
            {
                for (var i = 0; i + 1 < side.Count; i++)
                {
                    f.Truss(side[i], side[i + 1], chord, e);
                }
            }

            for (var i = 0; i < 10; i++)
            {
                f.Truss(left[i], right[i + 1], lacing * lacingFactor, e);
                f.Truss(right[i + 1], left[i + 1], lacing * lacingFactor, e);
            }

            var plate = Section.Plane("placa", 1, 1);
            Node bottom = f.N(0, 0), top = f.N(0, 6);
            foreach (var (end, z) in new[] { (bottom, 0.0), (top, 6.0) })
            {
                f.Bar(f.N(-h0 / 2, z), end, plate, Mat(e));
                f.Bar(end, f.N(h0 / 2, z), plate, Mat(e));
            }

            f.Model.AddSupport(Support.Pinned(bottom));
            f.Model.AddSupport(Fix(top, ux: true));
            var result = BucklingAnalysis.Run(f.Model, new LoadCase("N").Add(new NodalLoad(top, Fz: -1000)));
            return result.Modes[0].Factor * 1000;
        }

        var rigid = Critical(1000);
        Check("6.5", "N_cr (kN), diagonais rígidas", 11632.56, rigid, 0.005);
        Check("6.5", "N_cr (kN), diagonais rígidas, treliça discreta (numpy)", 11677.68, rigid, 2e-4);
        var real = Critical(1);
        var euler = Math.PI * Math.PI * 210e6 * 0.5 * 0.09 * 4490e-6 / 36;
        Check("6.5", "N_cr,M,V (kN), 1/(1/N_cr + 1/S_v) com S_v do livro", 1 / (1 / euler + 1 / 47518.94), real, 0.005);
        Check("6.5", "N_cr,M,V (kN), treliça discreta (numpy)", 9387.45, real, 2e-4);
    }
}
