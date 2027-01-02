using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Flexão composta normal e oblíqua de seção retangular (ABNT NBR 6118:2023, 17.2.2 e 8.2.10.1), conferida em conta
/// fechada (compressão centrada, flexão simples com o retângulo equivalente) e por simetria, no roteiro de
/// J. M. Araújo, <i>Curso de Concreto Armado</i>, vol. 3, 4ª ed., Dunas, 2014 (flexão composta e oblíqua).
/// </summary>
public class RectangularColumnSectionTests
{
    private static readonly ConcreteDesignParameters C25 = new(25);
    private const double Phi20 = 3.14159e-4;

    // 20 × 40 cm, 4 φ 20 nos cantos a 4 cm das faces.
    private static RectangularColumnSection Corners() => new(0.20, 0.40,
        [new(-0.06, -0.16, Phi20), new(0.06, -0.16, Phi20), new(-0.06, 0.16, Phi20), new(0.06, 0.16, Phi20)], C25);

    [Fact]
    public void Cracked_stress_in_service_matches_the_closed_solution_of_stage_two()
    {
        // 17.3.3.2, αe = 15, 20 × 50 com 4 φ 20 embaixo e 2 φ 20 em cima: a linha neutra fechada da viga com armadura dupla.
        var (phi, c) = (Math.PI * 0.02 * 0.02 / 4, 0.045);
        ReinforcingBar[] bars = [new(-0.05, -0.25 + c, 2 * phi), new(0.05, -0.25 + c, 2 * phi), new(-0.05, 0.25 - c, phi), new(0.05, 0.25 - c, phi)];
        var section = new RectangularColumnSection(0.20, 0.50, bars, new ConcreteDesignParameters(30), fibers: 200);
        var expected = Reacao.Codes.Concrete.Beams.BeamCracking.SteelStress(0.20, 0.50 - c, 4 * phi, 80, 2 * phi, c);
        var (bar, stress) = section.CrackedStress(0, 80, 0);
        Assert.Equal(expected, stress, expected * 2e-3);
        Assert.True(bar.Y < 0);
        // Com N, o equilíbrio em torno do centro: N·e com a linha neutra a x da borda, resolvida em ∑N = 0.
        double Sum(double x, double k) => k * (0.20 * x * x / 2 + 15 * 2 * phi * (x - c) - 15 * 4 * phi * (0.50 - c - x));
        double Moment(double x, double k) => k * (0.20 * x * x / 2 * (0.25 - x / 3) + 15 * 2 * phi * (x - c) * (0.25 - c) + 15 * 4 * phi * (0.50 - c - x) * (0.25 - c));
        var (lo, hi) = (0.10, 0.45);
        for (var i = 0; i < 60; i++)
            if ((lo + hi) / 2 is var x && Moment(x, 1) / Sum(x, 1) is var e && (e < 0 || e > 80.0 / 100)) lo = x; else hi = (lo + hi) / 2;
        var slope = 100 / Sum(hi, 1);
        Assert.Equal(15 * slope * (0.50 - c - hi), section.CrackedStress(100, 80, 0).Stress, 1500.0);
        Assert.Equal(0, section.CrackedStress(1000, 20, 0).Stress);
    }

    [Fact]
    public void PureCompressionIsConcretePlusSteelAtEpsC2()
    {
        // 0,85·17 857·0,08 + 4·3,1416e-4·(210 GPa·0,002 = 420 MPa) = 1214,3 + 527,8 = 1742,1 kN.
        Assert.Equal(1742.06, Corners().MaxCompression, 0);
        Assert.Equal(-4 * Phi20 * 434_783, Corners().MaxTension, 0);
    }

    [Fact]
    public void SimpleBendingMatchesEquivalentRectangle()
    {
        // Só as duas barras de baixo (d = 36 cm), Nd = 0: x = 2·3,1416e-4·434 783/(0,8·0,2·0,85·17 857) = 11,25 cm
        // (domínio 3); MRd = 273,18·(0,36 − 0,4·0,1125) = 86,0 kN·m. Parábola-retângulo e retângulo diferem menos de 1 %.
        var s = new RectangularColumnSection(0.20, 0.40, [new(-0.06, -0.16, Phi20), new(0.06, -0.16, Phi20)], C25);
        var r = s.Resistance(0, Math.PI / 2)!.Value;
        var asFyd = 2 * Phi20 * 500_000 / 1.15;
        var x = asFyd / (0.8 * 0.20 * 0.85 * 25_000 / 1.4);
        var mRect = asFyd * (0.36 - 0.4 * x);
        Assert.Equal(mRect, r.Mx, mRect * 0.01);
        Assert.Equal(0, r.My, 1e-6);
    }

    [Fact]
    public void EnvelopeIsSymmetricAndUtilizationScales()
    {
        var s = Corners();
        var up = s.Resistance(800, Math.PI / 2)!.Value;
        var down = s.Resistance(800, -Math.PI / 2)!.Value;
        Assert.Equal(up.Mx, -down.Mx, 1e-3);
        Assert.True(up.Mx > 0);

        // Solicitação pela metade de um ponto da envoltória a 30°: aproveitamento perto de 0,5.
        var p = s.Resistance(800, Math.PI / 6)!.Value;
        Assert.Equal(0.5, s.Utilization(800, p.Mx / 2, p.My / 2), 2);
        Assert.Equal(800 / s.MaxCompression, s.Utilization(800, 0, 0), 9);
        Assert.Equal(double.PositiveInfinity, s.Utilization(2000, 10, 0));
    }

    [Theory]
    [InlineData(0.20, 0.40, false)]
    [InlineData(0.15, 1.20, false)] // parede: os vértices ficam longe da direção da face comprimida
    [InlineData(0.30, 0.30, true)] // armadura só embaixo: envoltória sem simetria
    public void UtilizationReadsTheSameEdgeAsTheFullEnvelope(double b, double h, bool oneSide)
    {
        var (x, y) = (b / 2 - 0.04, h / 2 - 0.04);
        ReinforcingBar[] bars = oneSide ? [new(-x, -y, Phi20), new(x, -y, Phi20)] : [new(-x, -y, Phi20), new(x, -y, Phi20), new(-x, y, Phi20), new(x, y, Phi20)];
        var s = new RectangularColumnSection(b, h, bars, C25);
        foreach (var directions in new[] { 8, 72 })
        {
            foreach (var share in new[] { -0.6, 0, 0.3, 0.8, 0.97 })
            {
                var nd = share >= 0 ? share * s.MaxCompression : -share * s.MaxTension;
                // Referência: a envoltória inteira, com o maior alcance entre todas as arestas.
                var points = Enumerable.Range(0, directions).Select(i => s.Resistance(nd, 2 * Math.PI * i / directions)).OfType<(double Mx, double My)>().ToList();
                for (var k = 0; k < 24; k++)
                {
                    var (ex, ey) = (Math.Sin(0.1 + k * Math.PI / 12), Math.Cos(0.1 + k * Math.PI / 12));
                    var reach = points.Zip(points.Skip(1).Append(points[0])).Select(e => Reach(e.First, e.Second, ex, ey)).Max();
                    var expected = reach > 0 ? 5 / reach : double.PositiveInfinity;
                    Assert.Equal(expected, s.Utilization(nd, 5 * ex, 5 * ey, directions), Math.Min(1, expected) * 1e-6);
                }
            }
        }
    }

    // A triagem das combinações não pode deixar de fora a pior: quando ela garante "abaixo de u", a conta inteira também dá abaixo.
    // E precisa servir para alguma coisa: na metade do aproveitamento, longe das pontas, ela garante.
    [Theory]
    [InlineData(0.20, 0.40, false, 25)]
    [InlineData(0.15, 1.20, false, 25)]
    [InlineData(0.30, 0.30, true, 40)]
    [InlineData(0.25, 0.50, true, 80)] // parábola de expoente menor que 2 e εcu menor
    public void ScreeningNeverHidesTheWorstCombination(double b, double h, bool oneSide, double fck)
    {
        var (x, y) = (b / 2 - 0.04, h / 2 - 0.04);
        ReinforcingBar[] bars = oneSide ? [new(-x, -y, Phi20), new(x, -y, 2 * Phi20)] : [new(-x, -y, Phi20), new(x, -y, Phi20), new(-x, y, Phi20), new(x, y, Phi20)];
        var s = new RectangularColumnSection(b, h, bars, new ConcreteDesignParameters(fck));
        var (low, high) = (s.MaxTension, s.MaxCompression);
        var kept = 0;
        for (var i = 1; i < 60; i++)
            for (var k = 0; k < 16; k++)
            {
                var nd = low + (high - low) * (i + 0.37) / 61;
                var (mx, my) = (5 * Math.Sin(0.2 + k * Math.PI / 8), 5 * Math.Cos(0.2 + k * Math.PI / 8));
                var u = s.Utilization(nd, mx, my);
                Assert.False(s.Below(nd, mx, my, u), $"N = {nd:0.0}, direção {k}");
                if (s.Below(nd, mx, my, 2 * u)) kept++;
            }

        Assert.True(kept > 59 * 16 * 0.8, $"garantiu {kept} de {59 * 16}");
    }

    // Distância da origem à aresta p–q na direção (ex, ey), ou zero se a semirreta não a corta.
    private static double Reach((double Mx, double My) p, (double Mx, double My) q, double ex, double ey)
    {
        var (sp, sq) = (ey * p.Mx - ex * p.My, ey * q.Mx - ex * q.My);
        if (sp * sq > 0 || sp == sq) return 0;
        var t = sp / (sp - sq);
        return Math.Max(0, ex * (p.Mx + t * (q.Mx - p.Mx)) + ey * (p.My + t * (q.My - p.My)));
    }

    [Theory]
    [InlineData(0.05)] // domínio 2, quase tudo tracionado
    [InlineData(0.25)] // domínio 3
    [InlineData(0.90)] // domínio 5
    public void ConcreteBlocksSumLikeFibreByFibre(double x)
    {
        // A integração em blocos contra a definição: tensão da parábola-retângulo (8.2.10.1) em cada uma das 40 × 40 fibras.
        const double theta = 1.1, b = 0.20, h = 0.40, fyd = 500_000 / 1.15;
        ReinforcingBar[] bars = [new(-0.06, -0.16, Phi20), new(0.06, 0.16, Phi20)];
        var (n, mx, my) = new RectangularColumnSection(b, h, bars, C25).Resultant(theta, x);
        var (ux, uy) = (Math.Cos(theta), Math.Sin(theta));
        var half = ux * b / 2 + uy * h / 2;
        var d = half + 0.06 * ux + 0.16 * uy;
        var k = C25.EpsCu / x;
        if (d > x) k = Math.Min(k, 0.010 / (d - x));
        if (x > 2 * half) k = Math.Min(k, C25.EpsC2 / (x - (1 - C25.EpsC2 / C25.EpsCu) * 2 * half));
        double Strain(double px, double py) => k * (px * ux + py * uy - half + x);
        double sn = 0, sx = 0, sy = 0;
        void Add(double f, double px, double py) => (sn, sx, sy) = (sn + f, sx + f * py, sy + f * px);
        for (var i = 0; i < 40; i++)
            for (var j = 0; j < 40; j++)
            {
                var (px, py) = (-b / 2 + (i + 0.5) * b / 40, -h / 2 + (j + 0.5) * h / 40);
                Add(C25.Stress(Math.Min(Strain(px, py), C25.EpsCu)) * b * h / 1600, px, py);
            }

        foreach (var r in bars)
            Add(Math.Clamp(210e6 * Strain(r.X, r.Y), -fyd, fyd) * r.Area, r.X, r.Y);
        Assert.Equal(sn, n, 1e-8);
        Assert.Equal(sx, mx, 1e-8);
        Assert.Equal(sy, my, 1e-8);
    }

    // Conta à mão: só a barra trabalha, em fyd, e o momento é a força dela vezes a distância ao centro.
    [Fact]
    public void Section_at_its_exact_tension_capacity_keeps_the_moment_of_the_bar_alone()
    {
        var section = new RectangularColumnSection(0.2, 0.4, [new(0, -0.1, 8e-4)], new ConcreteDesignParameters(25));
        var moment = section.Resistance(section.MaxTension, Math.PI / 2);
        Assert.Equal(8e-4 * 500_000 / 1.15 * 0.1, moment!.Value.Mx, 6);
        Assert.Equal(0, moment.Value.My, 6);
    }

    // Ida e volta: escolhida a linha neutra, a deformação da barra mais tracionada é a da reta; os esforços dessa posição
    // devolvem a mesma tensão. Com x = h/2 (30 × 60, d = 0,55): εs = 3,5 ‰·(0,55 − 0,30)/0,30 passa de fyd/Es, escoa.
    [Theory]
    [InlineData(0.30, 0.45)]
    [InlineData(0.30, 0.50)]
    [InlineData(0.30, 0.30)]
    [InlineData(1.0, 0.45)]
    public void Steel_tension_comes_back_from_the_forces_of_a_known_neutral_axis(double turn, double x)
    {
        ReinforcingBar[] bars = [new(-0.10, -0.25, 3e-4), new(0.10, -0.25, 3e-4), new(-0.10, 0.25, 3e-4), new(0.10, 0.25, 3e-4)];
        var section = new RectangularColumnSection(0.30, 0.60, bars, C25);
        var theta = turn * Math.PI / 2;
        var (n, mx, my) = section.Resultant(theta, x);
        var (ux, uy) = (Math.Cos(theta), Math.Sin(theta));
        var half = Math.Abs(ux) * 0.15 + Math.Abs(uy) * 0.30;
        var d = half - bars.Min(r => r.X * ux + r.Y * uy);
        var k = Math.Min(C25.EpsCu / x, d > x ? 0.010 / (d - x) : double.MaxValue);
        if (x > 2 * half) k = Math.Min(k, C25.EpsC2 / (x - (1 - C25.EpsC2 / C25.EpsCu) * 2 * half));
        Assert.Equal(Math.Clamp(210e6 * k * (d - x) / (500_000 / 1.15), 0, 1), section.SteelTension(n, mx, my), 2);
    }

    [Fact]
    public void Steel_tension_is_zero_inside_the_core_and_exact_in_pure_tension()
    {
        ReinforcingBar[] bars = [new(-0.10, -0.25, 3e-4), new(0.10, -0.25, 3e-4), new(-0.10, 0.25, 3e-4), new(0.10, 0.25, 3e-4)];
        var section = new RectangularColumnSection(0.30, 0.60, bars, C25);
        Assert.Equal(0, section.SteelTension(1000, 1000 * 0.60 / 6 * 0.99, 0)); // núcleo central: e < h/6
        Assert.Equal(200 / (12e-4 * 500_000 / 1.15), section.SteelTension(-200, 0, 0), 3);
        Assert.Equal(1, section.SteelTension(0, 5000, 0)); // passa da resistência
    }
}
