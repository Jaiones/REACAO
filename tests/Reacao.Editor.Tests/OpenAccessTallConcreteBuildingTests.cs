using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Prédio de concreto de 16 pavimentos com vento e pórtico plano com efeito P-Delta, de dois trabalhos de acesso aberto.
/// Diferenças aceitas e a causa de cada uma: seção "Segunda rodada de projetos de acesso aberto" de docs/validacao.md.
/// </summary>
public sealed class OpenAccessTallConcreteBuildingTests
{
    private static readonly ConcreteDesignParameters C30 = new(30);

    // ---------- E. S. Trajano, projeto de graduação, UFRJ, 2009: 18 x 30 m, 45 m, C30, SAP2000 e CYPECAD ----------

    [Theory]
    // Lajes (tabelas 31 e 32): b = 1 m, h = 10 cm, d = 8 cm. Md (kN·m/m) e As (cm²/m).
    [InlineData(1, 0.10, 0.08, 8.60, 2.57)]
    [InlineData(1, 0.10, 0.08, 5.48, 1.61)]
    [InlineData(1, 0.10, 0.08, 8.96, 2.68)]
    [InlineData(1, 0.10, 0.08, 19.60, 6.21)]
    [InlineData(1, 0.10, 0.08, 20.46, 6.52)]
    [InlineData(1, 0.10, 0.08, 15.06, 4.65)]
    // Vigas (tabelas 33 e 34): 20 x 60 e 20 x 50. Md (kN·m) e As (cm²).
    [InlineData(0.20, 0.60, 0.575, 144.43, 6.17)]
    [InlineData(0.20, 0.60, 0.575, 78.12, 3.23)]
    [InlineData(0.20, 0.60, 0.575, 109.06, 4.58)]
    [InlineData(0.20, 0.60, 0.575, 81.02, 3.36)]
    [InlineData(0.20, 0.50, 0.475, 69.19, 3.50)]
    [InlineData(0.20, 0.50, 0.475, 31.69, 1.57)]
    public void Flexao_de_lajes_e_vigas(double b, double h, double d, double md, double expected) =>
        Assert.Equal(expected, 1e4 * RectangularBeamFlexure.Design(b, h, d, h - d, md, C30).As, 0.05);

    [Fact]
    public void Cortante_da_viga_V6()
    {
        var r = BeamShear.ModelI(0.20, 0.575, 125.27, C30);
        Assert.Equal(585.51, r.VRd2, 0.6);
        Assert.Equal(99.92, r.Vc, 0.1);
        // Pela força, 1,13 cm²/m: governa a mínima, 2,31.
        Assert.Equal(2.31, 1e4 * r.AswPerSMin, 0.02);
        Assert.Equal(r.AswPerSMin, r.AswPerS, 1e-9);
    }

    [Theory]
    // Pilares (tabela 47), lados em m, Nd (kN), Mxd e Myd (kN·m): As do ábaco da fonte e do CYPECAD (cm²) e a do Reação, com
    // as barras divididas nas duas faces maiores e d' = 4 cm. Reação e CYPECAD concordam onde o ábaco foi mal lido (P6).
    [InlineData(0.40, 0.20, 1239.3, 48.83, 21.1, 14.98, 15.02, 15.0)]
    [InlineData(0.65, 0.30, 3363, 80.71, 2.5, 12.49, 10.46, 12.9)]
    [InlineData(0.65, 0.30, 3339.2, 80.14, 3.57, 13.46, 16.92, 12.2)]
    [InlineData(0.65, 0.30, 3218, 77.23, 3.64, 10.57, 14.46, 8.9)]
    [InlineData(0.65, 0.40, 5735.4, 154.86, 36.2, 43.57, 46.42, 46.5)]
    [InlineData(0.65, 0.40, 5850.6, 157.97, 0, 30.75, 49.1, 49.4)]
    [InlineData(0.65, 0.40, 5885, 158.9, 7.54, 47.41, 58.92, 50.3)]
    public void Pilares_em_flexao_obliqua(double b, double h, double nd, double weak, double strong, double chart, double cypecad, double expected)
    {
        double low = 0, high = 100;
        while (high - low > 0.01)
        {
            var area = (low + high) / 2;
            if (Column(area).Utilization(nd, weak, strong) > 1)
                low = area;
            else
                high = area;
        }

        Assert.Equal(expected, high, 0.1);
        Assert.True(Math.Min(Math.Abs(high - chart), Math.Abs(high - cypecad)) < 3, $"{high:0.0} contra {chart} e {cypecad}");

        RectangularColumnSection Column(double cm2) => new(b, h, [.. Enumerable.Range(0, 10).Select(i =>
            new ReinforcingBar((i / 2 - 2) * (b - 0.08) / 4, (i % 2 == 0 ? 1 : -1) * (h / 2 - 0.04), cm2 * 1e-5))], C30);
    }

    [Fact]
    public void Cargas_nos_pilares_e_momentos_da_laje()
    {
        // Cascas de 1 m e barras no mesmo plano, E = 26 072 MPa, vigas com rigidez à torção quase nula, como na fonte.
        const int floors = 15;
        var m = new StructuralModel();
        var c = new Material("C30", 26072e3, 0, 26072e3 / 2.4);
        var (nodes, members, shells) = (0, 0, 0);
        var grid = new Node[floors + 1, 19, 31];
        Node At(int f, int x, int y) => grid[f, x, y] ??= m.AddNode(++nodes, x, y, 3.0 * f);
        LoadCase own = m.AddLoadCase(new LoadCase("PP")), dead = m.AddLoadCase(new LoadCase("PR")), live = m.AddLoadCase(new LoadCase("SC")), wind = m.AddLoadCase(new LoadCase("VX"));

        var l12 = new List<ShellElement>(); // painel de canto de 6 x 6 m do 1º nível
        for (var f = 1; f <= floors; f++)
        {
            for (var x = 0; x < 18; x++)
                for (var y = 0; y < 30; y++)
                {
                    if (x >= 12 && y is >= 12 and < 18)
                        continue; // escada e elevadores
                    var s = m.AddShell(new ShellElement(++shells, At(f, x, y), At(f, x + 1, y), At(f, x + 1, y + 1), At(f, x, y + 1), 0.10, c));
                    own.Add(new ShellPressure(s, -2.5));
                    dead.Add(new ShellPressure(s, -1.5));
                    live.Add(new ShellPressure(s, -2));
                    if (f == 1 && x < 6 && y < 6)
                        l12.Add(s);
                }

            (int X0, int Y0, int X1, int Y1, double H)[] beams = [(0, 30, 18, 30, .5), (0, 0, 18, 0, .5), (0, 0, 0, 30, .5), (18, 0, 18, 30, .5),
                (0, 24, 18, 24, .6), (0, 6, 18, 6, .6), (0, 18, 12, 18, .6), (15, 18, 18, 18, .6), (0, 12, 12, 12, .6), (15, 12, 18, 12, .6),
                (6, 0, 6, 30, .6), (12, 0, 12, 30, .6), (15, 12, 15, 18, .6), (12, 15, 15, 15, .6)];
            foreach (var (x0, y0, x1, y1, h) in beams)
                for (int x = x0, y = y0; x != x1 || y != y1; x += Math.Sign(x1 - x0), y += Math.Sign(y1 - y0))
                {
                    var section = new Section($"V 20x{h}", 0.2 * h, 0.2 * h * h * h / 12, h * 0.008 / 12, 1e-9);
                    var beam = m.AddMember(new Member(++members, At(f, x, y), At(f, x + Math.Sign(x1 - x0), y + Math.Sign(y1 - y0)), section, c));
                    own.Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -25 * 0.2 * h));
                }
        }

        (int X, int Y, double Bx, double By)[] columns = [
            (0, 30, .2, .4), (18, 30, .2, .4), (0, 0, .2, .4), (18, 0, .2, .4), (6, 30, .65, .3), (12, 30, .65, .3), (6, 0, .65, .3), (12, 0, .65, .3),
            (0, 24, .3, .65), (0, 18, .3, .65), (0, 12, .3, .65), (0, 6, .3, .65), (18, 24, .3, .65), (18, 18, .3, .65), (18, 12, .3, .65), (18, 6, .3, .65),
            (6, 24, .65, .4), (12, 24, .65, .4), (6, 18, .65, .4), (6, 12, .65, .4), (6, 6, .65, .4), (12, 6, .65, .4)];
        foreach (var (x, y, bx, by) in columns)
        {
            var section = new Section($"P {bx}x{by}", bx * by, bx * by * by * by / 12, by * bx * bx * bx / 12, 0.2 * bx * by * Math.Min(bx, by) * Math.Min(bx, by));
            for (var f = 0; f < floors; f++)
                own.Add(new MemberUniformLoad(m.AddMember(new Member(++members, At(f, x, y), At(f + 1, x, y), section, c) { RollAngle = Math.PI / 2 }),
                    LoadDirection.GlobalZ, -25 * bx * by));
            m.AddSupport(Support.Fixed(At(0, x, y)));
        }

        foreach (var y in new[] { 12, 18 }) // paredes da caixa de escada e elevadores, 20 cm
        {
            var wall = new Dictionary<(int, int), Node>();
            Node W(int x, int z) => z % 3 == 0 ? At(z / 3, x, y) : wall.TryGetValue((x, z), out var n) ? n : wall[(x, z)] = m.AddNode(++nodes, x, y, z);
            for (var x = 12; x <= 15; x++)
                m.AddSupport(Support.Fixed(W(x, 0)));
            for (var z = 0; z < 3 * floors; z++)
                for (var x = 12; x < 15; x++)
                    foreach (var n in m.AddShell(new ShellElement(++shells, W(x, z), W(x + 1, z), W(x + 1, z + 1), W(x, z + 1), 0.20, c)).Nodes)
                        own.Add(new NodalLoad(n, Fz: -25 * 0.20 / 4));
        }

        // Vento em X, força de cada pavimento (kN) repartida na borda de 30 m.
        double[] storey = [68.32, 45.55, 45.55, 50.75, 50.75, 56.23, 63.48, 63.48, 63.48, 63.48, 69.59, 69.59, 69.59, 75.99, 37.99];
        for (var f = 1; f <= floors; f++)
            for (var y = 0; y <= 30; y++)
                wind.Add(new NodalLoad(At(f, 0, y), Fx: storey[f - 1] / (y is 0 or 30 ? 60 : 30)));

        m.AddCombination(new LoadCombination("ELU", [(own, 1.4), (dead, 1.4), (live, 1.4)]));
        var r = new[] { own, dead, live, wind }.Select(k => LinearStaticAnalysis.Run(m, k)).ToArray();

        // Maior Nd dos pilares nas combinações últimas (sem vento, vento secundário e vento principal), SAP2000 da fonte.
        double[][] combinations = [[1.4, 1.4, 1.4, 0], [1.4, 1.4, 1.4, 0.84], [1.4, 1.4, 0.98, 1.4]];
        foreach (var (x, y, sap) in new[] { (0, 30, 1392.35), (6, 30, 3429.40), (12, 30, 3393.44), (18, 30, 1333.49), (0, 24, 3456.92), (6, 24, 6064.06),
            (12, 24, 5825.56), (18, 24, 3191.71), (0, 18, 3355.04), (6, 18, 5827.36), (18, 18, 1923.53) })
            Assert.Equal(1, combinations.Max(g => g.Zip(r, (v, a) => v * a.Reaction(At(0, x, y).Id).Fz).Sum()) / sap, 0.065);

        // Laje L12: no vão, o maior centro de casca; no apoio, o momento levado do centro à linha da viga pela cortante (Qx·h/2).
        (double Span, double Support)[] expected = [(2.95, -5.30), (1.76, -3.29), (2.35, -4.39)];
        for (var k = 0; k < 3; k++)
        {
            Assert.Equal(1, l12.Max(s => r[k].Shell(s.Id).Mx) / expected[k].Span, 0.02);
            Assert.Equal(1, l12.Min(s => r[k].Shell(s.Id).Mx - Math.Abs(r[k].Shell(s.Id).Qx) / 2) / expected[k].Support, 0.06);
        }
    }

    // ---------- A. M. Cunha, monografia de especialização, UFMG, 2017: pórtico de quatro níveis e dois vãos de 4 m ----------

    // Pilares 20 x 20, pés-direitos de 2,8 m, horizontais de 5, 8, 8 e 4 tf de baixo para cima (kN = tf na conta).
    private static readonly double[] Horizontal = [5, 8, 8, 4];
    private static readonly double[] FirstOrder = [0.045827, 0.082478, 0.104449, 0.111729];

    [Theory]
    [InlineData(40, 1.09)]
    [InlineData(60, 1.14)]
    [InlineData(80, 1.19)]
    public void Gama_z_do_portico_de_quatro_niveis(double perLevel, double expected) =>
        Assert.Equal(expected, GlobalStability.GammaZ([.. FirstOrder.Select((u, i) => new StoreyData(2.8 * (i + 1), perLevel, Horizontal[i], u))]).GammaZ, 0.005);

    [Fact]
    public void P_Delta_do_portico_de_quatro_niveis()
    {
        // As vigas da fonte não giram: os deslocamentos publicados são os de pilares biengastados, V·h³/(3·12·EI), nos quatro
        // níveis. O EI, que ela não informa, sai do primeiro. A vertical é 20, 40 e 20 tf por nível.
        const double h = 2.8, inertia = 0.2 * 0.008 / 12;
        var ei = 25 * h * h * h / (36 * FirstOrder[0]);
        var m = StructuralModel.Plane();
        var c = new Material("C", ei / inertia, 0, ei / inertia / 2.4);
        var (column, beam) = (Section.Plane("P", 100, inertia), Section.Plane("V", 100, 1e4 * inertia));
        var k = m.AddLoadCase(new LoadCase("Total"));
        var n = new Node[3, 5];
        for (var i = 0; i < 3; i++)
            for (var z = 0; z < 5; z++)
            {
                n[i, z] = m.AddPlaneNode(5 * i + z + 1, 4 * i, h * z);
                if (z == 0)
                {
                    m.AddSupport(Support.Fixed(n[i, z]));
                    continue;
                }

                m.AddMember(new Member(10 * i + z, n[i, z - 1], n[i, z], column, c));
                if (i > 0)
                    m.AddMember(new Member(100 * i + z, n[i - 1, z], n[i, z], beam, c));
                k.Add(new NodalLoad(n[i, z], Fx: i == 0 ? Horizontal[z - 1] : 0, Fz: i == 1 ? -40 : -20));
            }

        var (first, second) = (LinearStaticAnalysis.Run(m, k), PDeltaAnalysis.Run(m, k));
        double[] published = [0.057961, 0.101417, 0.125938, 0.133611];
        double storeyOnly = 0, exact = 0;
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(1, first.Displacement(n[0, i + 1].Id).Ux / FirstOrder[i], 0.002);

            // A fonte itera só com a carga no andar deslocado (P-Δ): V / (12·ΣEI/h³ − ΣP/h). O Reação soma a curvatura do
            // pilar (P-δ), exata pela função de estabilidade: V·h/P·(tan v/v − 1), v = h/2·√(P/EI). Dá 5 % a mais no 1º andar.
            var (shear, load) = (Horizontal[i..].Sum(), 80.0 * (4 - i));
            storeyOnly += shear / (36 * ei / (h * h * h) - load / h);
            Assert.Equal(1, storeyOnly / published[i], 0.002);
            var stiffness = new[] { load / 4, load / 2, load / 4 }.Sum(p =>
            {
                var v = h / 2 * Math.Sqrt(p / ei);
                return p / h / (Math.Tan(v) / v - 1);
            });
            exact += shear / stiffness;
            Assert.Equal(1, second.Displacement(n[0, i + 1].Id).Ux / exact, 0.002);
        }
    }
}
