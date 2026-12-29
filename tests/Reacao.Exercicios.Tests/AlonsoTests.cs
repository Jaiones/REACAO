using System.Globalization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Core.Model;
using Reacao.Solver.Tests;
using Xunit.Abstractions;

namespace Reacao.Exercicios.Tests;

/// <summary>
/// Exercícios resolvidos de U. R. Alonso, <i>Dimensionamento de fundações profundas</i>, Edgard Blücher, 1989 (NBR 6118 e
/// 6122 da época): seção circular de estaca, estaqueamentos, estacas com tirantes e estacas com carga horizontal no topo.
/// </summary>
public sealed class AlonsoTests(ITestOutputHelper output)
{
    private void Near(string item, double book, double actual, double relative = 0.02, double absolute = 0)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"@{item}|{book:0.####}|{actual:0.####}"));
        Assert.True(Math.Abs(actual - book) <= Math.Max(absolute, relative * Math.Abs(book)), $"{item}: livro {book}, Reação {actual}");
    }

    private static RectangularColumnSection Pile(double diameter, double ring, int bars, double area, double fck) =>
        RectangularColumnSection.Circular(diameter, [.. Enumerable.Range(0, bars).Select(i => new ReinforcingBar(
            ring * Math.Cos(2 * Math.PI * i / bars), ring * Math.Sin(2 * Math.PI * i / bars), area / bars))], new ConcreteDesignParameters(fck));

    /// <summary>Cap. 1, ex. 7 (p. 27): pares N e M da estaca Ø 60 cheia com 16 Ø 10, fck 25, valores de serviço (γf = 1,4).</summary>
    [Fact]
    public void Estaca_circular_a_flexao_composta()
    {
        var pile = Pile(0.60, 0.275, 16, 12.8e-4, 25);
        double M(double n)
        {
            var r = pile.Resistance(1.4 * n, 0)!.Value;
            return Math.Sqrt(r.Mx * r.Mx + r.My * r.My) / 1.4;
        }

        foreach (var (n, m) in new[] { (-229.0, 44.0), (-102, 72), (141, 126), (284, 156), (492, 185), (715, 215), (1031, 243), (1285, 252) })
            Near($"Ex. 1.7, N {n}: M (kN·m)", m, M(n), 0.04);
        // Com mais compressão o livro integra em poucas faixas e passa do valor (259, 257, 247 e 222): aqui, a soma em 20 mil faixas.
        foreach (var (n, m) in new[] { (1446.0, 247.98), (1653, 242.13), (1894, 229.62), (2259, 199.90) })
            Near($"Ex. 1.7, N {n}: M (kN·m)", m, M(n), 0.005);
    }

    // Bloco rígido: barras de rigidez enorme do centro à cabeça de cada estaca; estacas birrotuladas até a ponta fixa.
    private static Reacao.Solver.AnalysisResult Cap(IReadOnlyList<(Vector3 Head, Vector3 Down, double Stiffness)> piles, NodalLoadAtCentre load, bool guided = false)
    {
        const double length = 10, e = 1e6;
        var steel = new Material("Estaca", e, 0, e / 2.4);
        var model = new StructuralModel();
        var centre = model.AddNode(100, 0, 0, 0);
        for (var i = 0; i < piles.Count; i++)
        {
            var (h, d, s) = piles[i];
            var head = model.AddNode(i + 1, h.X, h.Y, h.Z);
            var tip = model.AddNode(i + 21, h.X + length * d.X, h.Y + length * d.Y, h.Z + length * d.Z);
            model.AddMember(new Member(i + 1, head, tip, new Section("Estaca", s * length / e, 1e-3, 1e-3, 1e-3), steel, MemberBehavior.Truss));
            model.AddMember(new Member(i + 21, centre, head, new Section("Bloco", 1e3, 1e3, 1e3, 1e3), steel));
            model.AddSupport(Support.Pinned(tip));
        }

        if (guided) model.AddSupport(new Support(centre, [true, true, false, false, false, true]));
        var lc = model.AddLoadCase(new LoadCase("Carga").Add(new NodalLoad(centre, load.Fx, load.Fy, load.Fz, load.Mx, load.My, load.Mz)));
        return LinearStaticAnalysis.Run(model, lc);
    }

    private readonly record struct NodalLoadAtCentre(double Fx = 0, double Fy = 0, double Fz = 0, double Mx = 0, double My = 0, double Mz = 0);

    /// <summary>Cap. 2, ex. 2 (p. 41 a 44): sete estacas, quatro inclinadas, pelo método de Schiel.</summary>
    [Fact]
    public void Estaqueamento_com_estacas_inclinadas()
    {
        // Eixos do livro: x para baixo, y e z na planta. Aqui X = y, Y = −z e Z = −x, que mantém a mão direita.
        (double Y, double Z, double Alpha, double Omega)[] book =
            [(1, 0, 10, 30), (0.5, -1.5, 0, 0), (0.5, 1.5, 14, 270), (0, 0, 0, 0), (-0.5, -1.5, 14, 90), (-0.5, 1.5, 10, 180), (-1, 0, 0, 0)];
        double Rad(double deg) => deg * Math.PI / 180;
        var piles = book.Select(p => (new Vector3(p.Y, -p.Z, -0.9),
            new Vector3(Math.Sin(Rad(p.Alpha)) * Math.Cos(Rad(p.Omega)), -Math.Sin(Rad(p.Alpha)) * Math.Sin(Rad(p.Omega)), -Math.Cos(Rad(p.Alpha))), 1e5)).ToList();
        var r = Cap(piles, new(Fx: 10, Fy: 30, Fz: -3500, Mx: -15, My: -20));
        double[] n = [423, 599, 622, 531, 346, 309, 709];
        for (var i = 0; i < n.Length; i++)
            Near($"Ex. 2.2: N{i + 1} (kN)", n[i], -r.InternalForcesAt(i + 1, 1).N, 0.005);
    }

    /// <summary>
    /// Cap. 2, ex. 6 (p. 51 e 52): quatro estacas de concreto e duas metálicas mais longas, 2.000 kN e 300 kN·m.
    /// </summary>
    [Fact]
    public void Estacas_de_rigidez_diferente()
    {
        // O momento do livro gira em torno do eixo com Σs·x² = 2,13: estacas a ±0,40 e ±0,70 m.
        var down = new Vector3(0, 0, -1);
        var piles = new[] { (-0.4, 0.5, 1.8), (0.4, 0.5, 1.8), (-0.4, -0.5, 1.8), (0.4, -0.5, 1.8), (-0.7, 0, 1), (0.7, 0, 1.0) }
            .Select(p => (new Vector3(p.Item1, p.Item2, 0), down, p.Item3 * 84e3)).ToList();
        // Estacas verticais birrotuladas não têm rigidez horizontal: o centro do bloco fica travado na horizontal e no giro em z.
        var r = Cap(piles, new(Fz: -2000, My: 300), guided: true);
        foreach (var (i, n) in new[] { (1, 290.0), (2, 493), (5, 119), (6, 316) })
            Near($"Ex. 2.6: estaca {i} (kN)", n, -r.InternalForcesAt(i, 1).N, 0.02);
    }

    // Estaca vertical no plano XZ, do topo para baixo, com k (kN/m²) linear por trecho; a ponta só tem apoio vertical, ou molas.
    private static (Reacao.Solver.AnalysisResult Result, double Step) Lateral(double length, double ei, Func<double, double> k, double h, double m, double above = 0, bool fixedHead = false, double[]? tip = null)
    {
        const int pieces = 20;
        var model = StructuralModel.Plane();
        var mat = new Material("Estaca", ei);
        var sec = Section.Plane("Estaca", 100, 1);
        var top = model.AddPlaneNode(1, 0, above);
        var ground = above > 0 ? model.AddPlaneNode(2, 0, 0) : top;
        if (above > 0) model.AddMember(new Member(100, top, ground, sec, mat));
        var last = ground;
        for (var i = 1; i <= pieces; i++)
        {
            var next = model.AddPlaneNode(i + 2, 0, -length * i / pieces);
            model.AddMember(new Member(i, last, next, sec, mat)
            {
                Foundation = new ElasticFoundation(Kz: k(length * (i - 1) / pieces), KzEnd: k(length * i / pieces)),
            });
            last = next;
        }

        model.AddSupport(tip is null ? Support.RollerZ(last) : new Support(last, new bool[6], tip));
        if (fixedHead) model.AddSupport(new Support(top, [false, false, false, false, true, false]));
        var lc = model.AddLoadCase(new LoadCase("H").Add(new NodalLoad(top, Fx: h, My: m)));
        return (LinearStaticAnalysis.Run(model, lc), length / pieces);
    }

    private static double MaxMoment((Reacao.Solver.AnalysisResult Result, double Step) r) =>
        Enumerable.Range(1, 20).SelectMany(i => Enumerable.Range(0, 11).Select(j => Math.Abs(r.Result.InternalForcesAt(i, r.Step * j / 10).My))).Max();

    /// <summary>Cap. 4, ex. 1 a 4 (p. 95 a 99): estaca Ø 50, 21 GPa, em areia fofa submersa, em argila média e com 1,50 m fora do solo.</summary>
    [Fact]
    public void Estaca_com_carga_horizontal()
    {
        const double ei = 21e6 * 0.00307;
        var sand = Lateral(18, ei, z => 1500 * z, 70, 0);
        Near("Ex. 4.1: y do topo (cm)", 2.5, 100 * Math.Abs(sand.Result.Displacement(1).Ux), 0.03);
        Near("Ex. 4.1: Mmáx (kN·m)", 117, MaxMoment(sand), 0.03);
        var clay = Lateral(18, ei, _ => 800, 70, 0);
        Near("Ex. 4.2: y do topo (cm)", 4.1, 100 * Math.Abs(clay.Result.Displacement(1).Ux), 0.03);
        Near("Ex. 4.2: Mmáx (kN·m)", 96, MaxMoment(clay));
        var both = Lateral(18, ei, _ => 800, 70, 10);
        Near("Ex. 4.3: y do topo (cm)", 4.3, 100 * Math.Abs(both.Result.Displacement(1).Ux), 0.03);
        Near("Ex. 4.3: Mmáx (kN·m)", 102, MaxMoment(both), 0.03);
        // nh tirado do T = 1,85 m com que o livro faz as contas.
        var nh = ei / Math.Pow(1.85, 5);
        var free = Lateral(12, ei, z => nh * z, 100, 0, above: 1.5);
        Near("Ex. 4.4, topo livre: y no solo (cm)", 3.7, 100 * Math.Abs(free.Result.Displacement(2).Ux), 0.03);
        Near("Ex. 4.4, topo livre: y no topo (cm)", 6.3, 100 * Math.Abs(free.Result.Displacement(1).Ux), 0.03);
        Near("Ex. 4.4, topo livre: M em z = T (kN·m)", 262, MaxMoment(free), 0.03);
        var held = Lateral(12, ei, z => nh * z, 100, 0, above: 1.5, fixedHead: true);
        // O livro imprime 236: a conta dele, (555,5 + 485,6 + 112,5)/4,7375, dá 243,5.
        Near("Ex. 4.4, topo engastado: M no topo (kN·m)", 243.5, Math.Abs(held.Result.InternalForcesAt(100, 0).My), 0.03);
        // Com o momento certo, as mesmas fórmulas dão 1,59 e 1,92 cm (o livro imprime 1,7 e 2,1).
        Near("Ex. 4.4, topo engastado: y no solo (cm)", 1.59, 100 * Math.Abs(held.Result.Displacement(2).Ux), 0.03);
        Near("Ex. 4.4, topo engastado: y no topo (cm)", 1.92, 100 * Math.Abs(held.Result.Displacement(1).Ux), 0.03);
    }

    /// <summary>
    /// Cap. 4, ex. 5 (p. 99 a 101): tubulão curto Ø 1,20 com base de 2,20 e 8 m, 433 kN no topo, pelo método russo (corpo
    /// rígido): solo lateral nh = 12,5 MN/m³ e base com 120 MN/m³, que gira com kv·Ab·Db²/16.
    /// </summary>
    [Fact]
    public void Tubulao_curto_pelo_metodo_russo()
    {
        const double area = 3.8, kv = 120e3;
        var r = Lateral(8, 1e9, z => 12_500 * z, 433, 0, tip: [0, 0, kv * area, 0, kv * area * 2.2 * 2.2 / 16, 0]);
        Near("Ex. 4.5: y do topo (mm)", 8.98, 1000 * Math.Abs(r.Result.Displacement(1).Ux));
        Near("Ex. 4.5: giro (10⁻³ rad)", 1.48, 1000 * Math.Abs(r.Result.Displacement(1).Ry));
        Near("Ex. 4.5: Mmáx (kN·m)", 943, MaxMoment(r));
    }
}
