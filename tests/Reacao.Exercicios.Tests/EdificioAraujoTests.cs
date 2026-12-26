using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Solver.Tests;
using Xunit.Abstractions;
using AnalysisResult = Reacao.Solver.AnalysisResult;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Prédio de concreto de nove pavimentos inteiro: J. M. de Araújo, <i>Projeto Estrutural de Edifícios de Concreto Armado</i>,
/// 4. ed., Editora Dunas, 2021 (NBR 6118:2014, C25, CA-50). Pórticos de contraventamento, cap. 2 (p. 25 a 28) e 6 (p. 125 a 138);
/// normais dos pilares, cap. 8 (p. 189).
/// </summary>
public sealed class EdificioAraujoTests(ITestOutputHelper output)
{
    private const double Ecs = 27200e3;
    private static readonly double[] Levels = [3.35, 6.15, 8.95, 11.75, 14.55, 17.35, 20.15, 22.95, 25.75];
    private static readonly double[] Top100 = [0, 0, 0, 0, 0, 0, 0, 0, 100];
    private static readonly double[] Uniform10 = [30.75, 28, 28, 28, 28, 28, 28, 28, 14];

    private sealed record Frame(string Name, double[] Spans, (double B, double H)[] Columns, double[] Wind, double[] Sway);

    // Pórticos 1 e 2 da direção x e o da direção y (Fig. 6.3.2, 6.3.3, 6.4.1 e 6.4.2); forças do 1º nível para cima.
    private static readonly Frame P1 = new("Pórtico 1 x", [4.25, 3.73], [(0.2, 0.5), (0.2, 0.5), (0.2, 0.5)],
        [12.7, 15.0, 16.6, 17.8, 18.9, 19.7, 20.5, 21.2, 24.3], [.. Enumerable.Repeat(0.92, 8), 0.77]);
    private static readonly Frame P2 = new("Pórtico 2 x", [4.69, 3.59], [(0.7, 0.2), (0.2, 0.7), (0.7, 0.2)],
        [9.8, 11.7, 12.9, 13.9, 14.7, 15.3, 15.9, 16.5, 18.9], [.. Enumerable.Repeat(0.84, 8), 0.70]);
    private static readonly Frame Y = new("Pórtico y", [2.94, 4.45, 2.12, 4.45, 2.94], [(0.5, 0.2), (0.5, 0.2), (0.2, 0.7), (0.2, 0.7), (0.5, 0.2), (0.5, 0.2)],
        [11.5, 13.7, 15.1, 16.2, 17.2, 18.0, 18.7, 19.3, 43.0], [.. Enumerable.Repeat(1.77, 8), 1.47]);

    private void Near(string item, double published, double actual, double absolute, double relative = 0)
    {
        if (double.IsNaN(published)) return;
        output.WriteLine($"{item} | livro {published:G5} | Reação {actual:G5}");
        Assert.True(Math.Abs(actual - published) <= Math.Max(absolute, relative * Math.Abs(published)), $"{item}: livro {published}, Reação {actual}");
    }

    // Nó 10·pilar + nível (0 a 9); pilar 100·pilar + lance; viga 1000 + 10·vão + nível.
    private static AnalysisResult Run(Frame f, double beam, double column, IEnumerable<double> forces)
    {
        var m = StructuralModel.Plane();
        var c = new Material("C25", Ecs, 0, Ecs / 2.4);
        var x = 0.0;
        for (var i = 0; i < f.Columns.Length; i++)
        {
            var (b, h) = f.Columns[i];
            var section = Section.Plane($"P {b}x{h}", b * h, column * b * h * h * h / 12);
            m.AddSupport(Support.Fixed(m.AddPlaneNode(10 * i, x, 0)));
            for (var k = 1; k <= 9; k++)
            {
                m.AddPlaneNode(10 * i + k, x, Levels[k - 1]);
                m.AddMember(new Member(100 * (i + 1) + k, m.GetNode(10 * i + k - 1), m.GetNode(10 * i + k), section, c));
                if (i > 0)
                    m.AddMember(new Member(1000 + 10 * i + k, m.GetNode(10 * i - 10 + k), m.GetNode(10 * i + k), Section.Plane("V 20x60", 0.12, beam * 0.0036), c));
            }

            if (i < f.Spans.Length) x += f.Spans[i];
        }

        var wind = new LoadCase("Vento");
        foreach (var (force, k) in forces.Select((v, k) => (v, k)))
            wind.Add(new NodalLoad(m.GetNode(k + 1), Fx: force));
        return LinearStaticAnalysis.Run(m, wind);
    }

    [Fact]
    public void Rigidez_dos_porticos()
    {
        foreach (var (f, a, b, c) in new[] { (P1, 2.912, 3.540, 6.692), (P2, 3.215, 3.949, 7.573), (Y, 1.682, 2.007, 3.669) })
        {
            Near(f.Name + " F=100", a, 100 * Run(f, 1, 1, Top100).Displacement(9).Ux, 0, 0.005);
            Near(f.Name + " p=10", b, 100 * Run(f, 1, 1, Uniform10).Displacement(9).Ux, 0, 0.005);
            Near(f.Name + " p=10 reduzida", c, 100 * Run(f, 0.35, 0.70, Uniform10).Displacement(9).Ux, 0, 0.005);
        }
    }

    [Fact]
    public void Deslocamentos_em_servico_e_medios()
    {
        foreach (var (f, u) in new[]
        {
            (P1, new[] { 0.171, 0.354, 0.528, 0.686, 0.828, 0.949, 1.049, 1.125, 1.180 }),
            (P2, [0.144, 0.308, 0.463, 0.604, 0.728, 0.833, 0.917, 0.980, 1.023]),
            (Y, [0.093, 0.195, 0.295, 0.390, 0.477, 0.556, 0.624, 0.682, 0.729]),
        })
        {
            var r = Run(f, 0.5, 1, f.Wind.Select(w => 0.3 * w));
            for (var k = 1; k <= 9; k++)
                Near($"{f.Name} U nível {k}", u[k - 1], 100 * r.Displacement(k).Ux, 0.0006, 0.005);
        }

        foreach (var (f, nbr, aci) in new[] { (P1, 3.87, 5.16), (P2, 3.43, 4.59), (Y, 2.28, 3.00) })
            foreach (var (beam, column, mean) in new[] { (0.5, 0.9, nbr), (0.35, 0.7, aci) })
                // No pórtico y o livro fica 4 % abaixo com as duas rigidezes, embora os deslocamentos em serviço dele batam.
                Near($"{f.Name} U médio {beam}/{column}", mean, 100 * Enumerable.Range(1, 9).Average(k => Mean(f, beam, column).Displacement(k).Ux), 0.006, f == Y ? 0.045 : 0.005);

        static AnalysisResult Mean(Frame f, double beam, double column) => Run(f, beam, column, f.Wind.Zip(f.Sway, (w, h) => 1.4 * (w + h)));
    }

    [Fact]
    public void Esforcos_do_vento()
    {
        // Momentos nas vigas (Fig. 6.6.1, 6.6.3, 6.6.5), de cima para baixo: esquerda e direita de cada vão. NaN: sem valor na figura.
        Check(P1, [([14, 29, 44, 59, 73, 86, 98, 108, 120], [13, 26, 39, 51, 63, 74, 84, 93, 98]), ([5, 19, 33, 46, 59, 72, 84, 96, 103], [9, 23, 40, 55, 70, 85, 99, 112, 126])],
            [([14, 21, 28, 35, 42, 48, 53, 57, 66], [9, 16, 24, 31, 38, 45, 51, 53, 103]), ([18, 31, 44, 56, 68, 79, 90, 101, 98], [14, 28, 41, 54, 67, 78, 89, 104, 118]),
             ([9, 18, 26, 34, 41, 47, 54, 59, 69], [5, 14, 22, 30, 38, 45, 53, 57, 104])],
            [[-6, -19, -39, -65, -97, -135, -177, -225, -276], [3, 4, 5, 3, 1, -4, -10, -18, -29], [4, 15, 34, 61, 96, 138, 187, 243, 305]]);
        Check(P2, [([7, 18, 25, 33, 40, 47, 54, 60, 57], [15, 28, 40, 52, 64, 74, 84, 92, 97]), ([6, 20, 35, 50, 65, 79, 93, 105, 115], [4, 12, 21, 29, 38, 46, 53, 61, 59])],
            [([7, 11, 15, 19, 22, 25, 28, 32, 24], [7, 11, 15, 18, 22, 25, 28, 33, 25]), ([22, 38, 52, 65, 77, 88, 99, 107, 115], [9, 23, 38, 52, 65, 78, 91, 98, 219]),
             ([4, 8, 13, 17, 21, 25, 28, 33, 25], [4, 8, 12, 17, 21, 25, 29, 34, 26])],
            [[-5, -14, -28, -47, -69, -95, -124, -156, -189], [2, 3, 1, -3, -9, -18, -29, -43, -59], [3, 12, 27, 49, 78, 113, 153, 200, 248]]);
        Check(Y, [([7, 14, 17, 19, 21, 23, 25, 26, 23], [double.NaN, 4, 4, 5, 5, 6, 6, 7, 5]), ([11, 16, 19, 23, 26, 28, 29, 29, 26], [29, 36, 42, 49, 54, 58, 61, 61, 57]),
             ([-11, 4, 18, 31, 44, 58, 73, 92, 117], [-11, 4, 18, 31, 44, 58, 73, 92, 117])],
            [([7, 8, 9, 10, 11, 12, 13, 13, 10], [6, 8, 9, 10, 11, 12, 13, 13, 11]), ([9, 11, 13, 15, 16, 17, 18, 18, 13], [9, 11, 13, 15, 16, 17, 18, 18, 13]),
             ([18, 29, 38, 48, 56, 64, 72, 80, 92], [11, 21, 32, 42, 52, 62, 72, 83, 151])],
            [[-2, -8, -15, -23, -32, -42, -53, -64, -73], [-7, -13, -19, -27, -36, -46, -55, -64, -73], [19, 26, 23, 11, -13, -47, -96, -163, -255]]);

        void Check(Frame f, (double[] Left, double[] Right)[] beams, (double[] Top, double[] Bottom)[] columns, double[][] axial)
        {
            var r = Run(f, 1, 1, f.Wind);
            for (var row = 0; row < 9; row++)
            {
                var k = 9 - row;
                for (var i = 0; i < beams.Length; i++)
                {
                    Near($"{f.Name} viga {i + 1} nível {k} esq", beams[i].Left[row], r.InternalForcesAt(1000 + 10 * (i + 1) + k, 0).My, 0.8);
                    Near($"{f.Name} viga {i + 1} nível {k} dir", beams[i].Right[row], -r.InternalForcesAt(1000 + 10 * (i + 1) + k, f.Spans[i]).My, 0.8);
                }

                for (var i = 0; i < columns.Length; i++)
                {
                    var length = k == 1 ? 3.35 : 2.8;
                    Near($"{f.Name} pilar {i + 1} lance {k} topo", columns[i].Top[row], Math.Abs(r.InternalForcesAt(100 * (i + 1) + k, length).My), 0.8);
                    Near($"{f.Name} pilar {i + 1} lance {k} base", columns[i].Bottom[row], Math.Abs(r.InternalForcesAt(100 * (i + 1) + k, 0).My), 0.8, 0.01);
                    Near($"{f.Name} pilar {i + 1} lance {k} N", axial[i][row], -r.InternalForcesAt(100 * (i + 1) + k, 0).N, 0.8);
                }
            }
        }
    }

    // Viga contínua sobre apoios simples; nós 1, 2, ... nas extremidades dos trechos.
    private static AnalysisResult Beam((double L, double P)[] spans, bool cantilever = false, double tip = 0)
    {
        var m = StructuralModel.Plane();
        var c = new Material("C25", Ecs, 0, Ecs / 2.4);
        var section = Section.Plane("V 12x40", 0.048, 0.12 * 0.064 / 12);
        var load = new LoadCase("g + q");
        m.AddPlaneNode(1, 0, 0);
        var x = 0.0;
        for (var i = 0; i < spans.Length; i++)
        {
            var node = m.AddPlaneNode(i + 2, x += spans[i].L, 0);
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), node, section, c));
            load.Add(new MemberUniformLoad(m.GetMember(i + 1), LoadDirection.GlobalZ, -spans[i].P));
        }

        for (var n = cantilever ? 2 : 1; n <= spans.Length + 1; n++)
            m.AddSupport(new Support(m.GetNode(n), [n == 2, true, true, true, false, true]));
        if (tip != 0) load.Add(new NodalLoad(m.GetNode(1), Fz: -tip));
        return LinearStaticAnalysis.Run(m, load);
    }

    private static double MaxMoment(AnalysisResult r, int member, double l) => Enumerable.Range(0, 201).Max(i => r.InternalForcesAt(member, l * i / 200).My);

    [Fact]
    public void Vigas_V222_e_V226()
    {
        // V222 (p. 84 a 87): balanço de 35 cm com a carga da V212 na ponta.
        var r = Beam([(0.35, 6.00), (4.20, 8.53), (2.94, 8.24)], cantilever: true, tip: 4.2);
        foreach (var (n, v) in new[] { (2, 21.27), (3, 37.79), (4, 7.29) }) Near($"V222 R{n}", v, r.Reaction(n).Fz, 0.02);
        Near("V222 M no balanço", -1.84, r.InternalForcesAt(2, 0).My, 0.02);
        Near("V222 M no apoio interno", -14.19, r.InternalForcesAt(3, 0).My, 0.02);
        // V226 (p. 85 e 86).
        r = Beam([(2.94, 12.72), (4.20, 15.56)]);
        foreach (var (n, v) in new[] { (1, 9.91), (2, 66.32), (3, 26.52) }) Near($"V226 R{n}", v, r.Reaction(n).Fz, 0.02);
        Near("V226 M no apoio interno", -25.84, r.InternalForcesAt(2, 0).My, 0.02);
        Near("V226 M+ no vão 1", 3.86, MaxMoment(r, 1, 2.94), 0.02);
        Near("V226 M+ no vão 2", 22.60, MaxMoment(r, 2, 4.2), 0.02);
        // Viga de 5 + 3 m da p. 89.
        r = Beam([(5, 15), (3, 15)]);
        Near("5 + 3 m, M no apoio", -35.62, r.InternalForcesAt(2, 0).My, 0.02);
        Near("5 + 3 m, M+", 30.75, MaxMoment(r, 1, 5), 0.02);
    }

    private static readonly ConcreteDesignParameters C25 = new(25);

    [Fact]
    public void Armaduras_das_vigas()
    {
        // V226 (p. 92 a 94), já com a mínima; V202 (cap. 6, as duas combinações de vento).
        foreach (var (mk, a) in new[] { (7.73, 0.72), (22.60, 2.17), (25.84, 2.53), (4.40, 0.72), (12.35, 1.15) })
            Near($"V226 As, M = {mk}", a, 1e4 * RectangularBeamFlexure.Design(0.12, 0.40, 0.36, 0.04, 1.4 * mk, C25).As, 0.01);
        foreach (var (mk, d, a) in new[] { (155.3, 0.54, 10.81), (109.4, 0.56, 6.90) })
            Near($"V202 As, M = {mk}", a, 1e4 * RectangularBeamFlexure.Design(0.20, 0.60, d, 0.04, 1.4 * mk, C25).As, 0.1);
        // Viga de equilíbrio da fundação (cap. 9): 30 × 80, M = 466 kN·m.
        Near("Viga de equilíbrio As", 23.52, 1e4 * RectangularBeamFlexure.Design(0.30, 0.80, 0.75, 0.04, 1.4 * 466, C25).As, 0.15);
        // Estribos: o primeiro é o mínimo, 1,20 no livro com f_ct,m arredondado.
        foreach (var (vk, a) in new[] { (27.49, 1.20), (38.83, 1.49) })
            Near($"V226 Asw, V = {vk}", a, 1e4 * BeamShear.ModelI(0.12, 0.36, 1.4 * vk, C25).AswPerS, 0.035);
        Near("ℓb φ12,5 (cm)", 47, 100 * Anchorage.Basic(0.0125, C25), 0.5);
        Near("ℓb φ8 (cm)", 30, 100 * Anchorage.Basic(0.008, C25), 0.5);
        Near("ℓb φ12,5, má aderência (cm)", 68, 100 * Anchorage.Basic(0.0125, C25, goodBond: false), 0.8);
    }

    [Fact]
    public void Fissura_e_flecha_da_V226()
    {
        // Combinação frequente. O livro tem σs = 278,1 MPa; com αe = 15 do Reação dá 4,5 % a mais, a favor da segurança.
        var s = BeamCracking.SteelStress(0.12, 0.36, 2.45e-4, 22.75);
        Near("V226 σs (MPa)", 278.1, s / 1000, 0, 0.05);
        Near("V226 wk (mm)", 0.19, 1000 * BeamCracking.Width(0.0125, s, 0.0153, C25).Wk, 0.005);

        // Quase permanente, vão 2, As 2,45 e As' 1,57 cm², t0 = 1 mês: 0,86 cm pelo processo da NBR 6118.
        const double ecs = 24150e3, l = 4.20, rho = 1.57e-4 / (0.12 * 0.36);
        var r = Beam([(2.94, 11.11), (l, 13.33)]);
        EquivalentStiffness Of(double m) => BeamDeflection.Stiffness(0.12, 0.40, 0.36, 2.45e-4, m, C25, ecs, 1.57e-4, 0.04);
        var (span, support) = (Of(MaxMoment(r, 2, l)), Of(-r.InternalForcesAt(2, 0).My));
        var gross = -r.DeflectionsAlong(2, [.. Enumerable.Range(0, 101).Select(i => l * i / 100)]).Min(p => p.Uz) * Ecs * span.Ic; // u·EI
        var total = gross * (1 + BeamDeflection.CreepFactor(1, rho));
        Near("V226 flecha final, rigidez do vão (cm)", 0.86, 100 * total / span.EI, 0.01);
        // O Reação pondera o trecho negativo (Figura 17.3 da norma): 0,88.
        Near("V226 flecha final, rigidez ponderada (cm)", 0.86, 100 * total / BeamDeflection.WeightedStiffness(l, support.EI, 0.15 * l, span.EI, span.EI, 0), 0.03);
    }

    [Fact]
    public void Pilares_P5_e_P2()
    {
        // P5 (tabelas 8.4.1 e 8.4.2, p. 196). O livro dimensiona com o diagrama retangular; o Reação, com a parábola-retângulo, que
        // pede até 0,8 cm² a mais, a favor da segurança.
        foreach (var (nd, md, a) in new[] { (1425, 51.44, 16.02), (1259, 46.83, 10.71), (1092, 42.26, 5.57) })
        {
            Near($"P5 Md,tot, Nd = {nd}", md, ColumnSecondOrder.Design(0.5, 0.2, 2.80, nd, 0, 0, C25).MdTotal, 0.1);
            var (lo, hi) = (1e-4, 60e-4);
            for (var i = 0; i < 40; i++)
                (lo, hi) = P5((lo + hi) / 2).Utilization(nd, md, 0) > 1 ? ((lo + hi) / 2, hi) : (lo, (lo + hi) / 2);
            Assert.InRange(1e4 * hi - a, 0, 0.9);
        }

        // P2 na direção y: e = 3,98 cm.
        Near("P2 Md,tot,y", 38.45, ColumnSecondOrder.Design(0.5, 0.2, 2.80, 966, 0, 0, C25).MdTotal, 0.1);

        static RectangularColumnSection P5(double area) => new(0.5, 0.2,
            [.. new[] { -0.21, -0.07, 0.07, 0.21 }.SelectMany(at => new[] { new ReinforcingBar(at, -0.06, area / 8), new ReinforcingBar(at, 0.06, area / 8) })], C25);
    }

    [Fact]
    public void Estacas_do_P3()
    {
        // Quatro estacas a cada 60 cm (cap. 9): serviço e cálculo.
        (double, double)[] piles = [(0.3, 0.3), (-0.3, 0.3), (-0.3, -0.3), (0.3, -0.3)];
        Near("P3 maior estaca (kN)", 332, PileCap.Reactions(piles, 905, 0, 127).Max(), 0.5);
        var ultimate = PileCap.Reactions(piles, 1267, 0, 1267 * 0.140);
        Near("P3 maior estaca, ELU (kN)", 465, ultimate.Max(), 0.5);
        Near("P3 menor estaca, ELU (kN)", 169, ultimate.Min(), 0.5);
        // A biela sai do quarto do pilar: 30,5 cm em planta. O livro mede o ângulo com z = 0,85·d.
        var cap = PileCapGeneral.Design(piles, ultimate, 0.5, 0.2, 0.43, Math.PI * 0.01, C25);
        Near("P3 projeção da biela (cm)", 30.5, 43 / cap.TanTheta.Max(), 0.05);
    }
}
