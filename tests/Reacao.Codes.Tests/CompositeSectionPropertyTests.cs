using Reacao.Codes.Nbr;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Codes.Tests;

/// <summary>
/// Vigas e pilares mistos com medidas sorteadas (sementes fixas) contra a mesma seção cortada em lâminas: momento plástico
/// positivo e negativo da viga (NBR 8800:2024, L.6.3.1.1.1 e L.6.4.1.3), inércia homogeneizada (L.5.2.2.1) e momento plástico
/// do tubo preenchido e do I revestido (M.5.5). As lâminas não usam as fórmulas da norma, só as hipóteses dela.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta o número de seções (o CI usa o padrão).</remarks>
public sealed class CompositeSectionPropertyTests(ITestOutputHelper output)
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 25;
    private static readonly SteelGrade Grade = new(345e3, 450e3);

    /// <summary>Lâmina: posição (m), área (m²), tensão tracionada e comprimida (kN/m²).</summary>
    private readonly record struct Strip(double Y, double Area, double Tension, double Compression);

    /// <summary>Lâminas de um retângulo entre y0 e y1.</summary>
    private static IEnumerable<Strip> Cut(double y0, double y1, double width, double tension, double compression, int count = 400) =>
        Enumerable.Range(0, count).Select(i => new Strip(y0 + (i + 0.5) * (y1 - y0) / count, width * (y1 - y0) / count, tension, compression));

    /// <summary>Momento com a parte de cima comprimida e resultante nula: a lâmina da linha neutra entra repartida.</summary>
    private static double Plastic(IEnumerable<Strip> strips)
    {
        var all = strips.OrderByDescending(s => s.Y).ToList();
        var n = -all.Sum(s => s.Area * s.Tension);
        var m = -all.Sum(s => s.Area * s.Tension * s.Y); // tudo tracionado; vira compressão de cima para baixo
        foreach (var s in all)
        {
            var step = s.Area * (s.Tension + s.Compression);
            var part = Math.Min(1, -n / step);
            (n, m) = (n + part * step, m + part * step * s.Y);
            if (part < 1)
                break;
        }

        return m;
    }

    private static ISection I(Random r)
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var (d, tf, tw) = (U(0.2, 0.9), U(0.008, 0.032), U(0.006, 0.016));
        tw = Math.Max(tw, (d - 2 * tf) / 80);
        var bf = Math.Min(U(0.3, 0.8) * d, 16 * tf);
        var h = d - 2 * tf;
        var ix = (bf * d * d * d - (bf - tw) * h * h * h) / 12;
        var iy = (2 * tf * bf * bf * bf + h * tw * tw * tw) / 12;
        return new ISection(d, bf, tf, tw, h, 2 * bf * tf + h * tw, ix, iy, (2 * bf * tf * tf * tf + h * tw * tw * tw) / 3, 2 * ix / d, bf * tf * (d - tf) + tw * h * h / 4, true);
    }

    private static IEnumerable<Strip> Steel(ISection s, double f, double at = 0) =>
        Cut(at, at + s.Tf, s.Bf, f, f).Concat(Cut(at + s.Tf, at + s.D - s.Tf, s.Tw, f, f, 4000)).Concat(Cut(at + s.D - s.Tf, at + s.D, s.Bf, f, f));

    private void Each(Func<Random, IEnumerable<(string What, double Code, double Strips)>> run, double tolerance)
    {
        var bad = new List<string>();
        for (var seed = 0; seed < Seeds; seed++)
            foreach (var (what, code, strips) in run(new Random(seed)))
                if (!(Math.Abs(code - strips) <= tolerance * Math.Abs(strips)))
                    bad.Add($"semente {seed} {what}: {code:0.#####} e nas lâminas {strips:0.#####} ({code / strips:0.###})");
        foreach (var b in bad.Take(40))
            output.WriteLine(b);
        Assert.True(bad.Count == 0, $"{bad.Count}: {string.Join("\n", bad.Take(20))}");
    }

    [Fact]
    public void Viga_mista_momento_positivo_e_inercia() => Each(r =>
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var s = I(r);
        var (tc, hf, fck) = (U(0.06, 0.2), r.Next(2) == 0 ? 0 : U(0.04, 0.075), U(20e3, 70e3));
        var slab = new CompositeSlab(tc, fck, U(21e6, 40e6), hf, hf == 0 ? SlabKind.Solid : SlabKind.DeckPerpendicular);
        var beam = new CompositeBeam(s, Grade, slab, U(4, 16), U(0.5, 3), U(0.5, 3), new StudConnector(0.019, 415e3), r.Next(5, 80), true);
        var x = Nbr8800CompositeBeam.Resistance(beam);
        var (fyd, fcd) = (Grade.Fy / Nbr8800.GammaA1, 0.85 * slab.EtaC * fck / Nbr8800.GammaC);
        // Interação parcial: a laje leva só ΣQ_Rd, na parte de cima dela.
        var a = Math.Min(tc, x.ConnectorForce / (fcd * x.EffectiveWidth));
        var top = s.D + hf + tc;
        var results = new List<(string, double, double)>();
        if (x.Case != 'e')
        {
            var slabForce = Math.Min(a * fcd * x.EffectiveWidth, s.Area * fyd);
            // Com a força da laje fixa, o perfil fecha o equilíbrio sozinho.
            var depth = slabForce / (fcd * x.EffectiveWidth);
            var all = Steel(s, fyd).Append(new Strip(top - depth / 2, slabForce / 1e6, 0, 1e6));
            results.Add(($"M+ caso {x.Case}", x.Resistance, Plastic(all)));
        }

        // Inércia homogeneizada sem concreto tracionado, interação completa.
        double Inertia(double alpha)
        {
            var steel = Cut(0, s.Tf, s.Bf, 0, 0).Concat(Cut(s.Tf, s.D - s.Tf, s.Tw, 0, 0)).Concat(Cut(s.D - s.Tf, s.D, s.Bf, 0, 0)).ToList();
            var concrete = Cut(s.D + hf, top, x.EffectiveWidth / alpha, 0, 0, 4000).ToList();
            var axis = s.D;
            for (var i = 0; i < 200; i++)
            {
                var on = steel.Concat(concrete.Where(c => c.Y > axis)).ToList();
                axis = 0.5 * axis + 0.5 * on.Sum(c => c.Area * c.Y) / on.Sum(c => c.Area);
            }

            return steel.Concat(concrete.Where(c => c.Y > axis)).Sum(c => c.Area * (c.Y - axis) * (c.Y - axis));
        }

        var share = Math.Sqrt(x.Interaction);
        results.Add(("I curta", x.EffectiveInertia, s.Ix + share * (Inertia(Grade.E / slab.Ec) - s.Ix)));
        results.Add(("I longa", x.EffectiveInertiaLongTerm, s.Ix + share * (Inertia(3 * Grade.E / slab.Ec) - s.Ix)));
        return results;
    }, 0.004);

    [Fact]
    public void Viga_mista_momento_negativo() => Each(r =>
    {
        var s = I(r);
        var (area, height) = (s.Area * (0.03 + 0.4 * r.NextDouble()), 0.05 + 0.1 * r.NextDouble());
        var (fyd, fsd) = (Grade.Fy / Nbr8800.GammaA1, 500e3 / Nbr8800.GammaS);
        var m = Nbr8800CompositeBeam.NegativeMoment(s, Grade, area, 500e3, height, 1e9);
        // De cabeça para baixo: a mesa inferior comprimida fica em cima e a armadura, sempre tracionada, embaixo.
        var strips = Steel(s, fyd).Append(new Strip(-height, area, fsd, 0));
        return [("M-", m.Value, Plastic(strips))];
    }, 0.004);

    [Fact]
    public void Tubo_preenchido() => Each(r =>
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var circular = r.Next(2) == 0;
        var (h, t, fck) = (U(0.1, 0.5), U(0.004, 0.016), U(20e3, 50e3));
        var b = circular ? h : U(0.5, 1) * h;
        // Lâminas: corda externa menos a interna; cantos vivos no retangular.
        double Outer(double y, bool x) => circular ? 2 * Math.Sqrt(Math.Max(0, h * h / 4 - y * y)) : x ? b : h;
        double Inner(double y, bool x)
        {
            if (circular)
                return 2 * Math.Sqrt(Math.Max(0, (h / 2 - t) * (h / 2 - t) - y * y));
            return Math.Abs(y) < (x ? h : b) / 2 - t ? (x ? b : h) - 2 * t : 0;
        }

        var results = new List<(string, double, double)>();
        const int count = 20000;
        double Sum(bool x, Func<double, double, double, double> f)
        {
            var depth = x ? h : b;
            return Enumerable.Range(0, count).Sum(i => -depth / 2 + (i + 0.5) * depth / count is var y ? f(y, Outer(y, x) * depth / count, Inner(y, x) * depth / count) : 0);
        }

        var c = new FilledTube(circular, h, b, t, 1e-9, Sum(true, (_, o, i) => o - i), Sum(true, (y, o, i) => (o - i) * y * y), Sum(false, (y, o, i) => (o - i) * y * y),
            Sum(true, (y, o, i) => (o - i) * Math.Abs(y)), Sum(false, (y, o, i) => (o - i) * Math.Abs(y)), fck, 25e6);
        var (fyd, fcd) = (Grade.Fy / Nbr8800.GammaA1, Nbr8800CompositeColumn.Alpha(c) * fck / Nbr8800.GammaC);
        foreach (var x in new[] { true, false })
        {
            var depth = x ? h : b;
            var strips = Enumerable.Range(0, count).SelectMany(i =>
            {
                var y = -depth / 2 + (i + 0.5) * depth / count;
                var (o, n) = (Outer(y, x) * depth / count, Inner(y, x) * depth / count);
                return new[] { new Strip(y, o - n, fyd, fyd), new Strip(y, n, 0, fcd) };
            }).Where(s => s.Area > 0);
            results.Add(($"tubo {(circular ? "circular" : "retangular")} eixo {(x ? "x" : "y")}", Nbr8800CompositeColumn.PlasticMoment(c, Grade, x), Plastic(strips)));
        }

        return results;
    }, 0.01);

    [Fact]
    public void Perfil_revestido() => Each(r =>
    {
        double U(double a, double b) => a + (b - a) * r.NextDouble();
        var s = I(r);
        var (hc, bc, fck) = (s.D + U(0.08, 0.2), s.Bf + U(0.08, 0.2), U(20e3, 50e3));
        var (bx, by, area) = (bc / 2 - 0.045, hc / 2 - 0.045, Math.PI * Math.Pow(Math.Round(U(0.010, 0.025), 3), 2) / 4);
        var bars = new List<RebarBar> { new(bx, by, area), new(-bx, by, area), new(bx, -by, area), new(-bx, -by, area) };
        if (r.Next(2) == 0)
            bars.AddRange([new(bx, 0.05, area), new(-bx, 0.05, area), new(bx, -0.05, area), new(-bx, -0.05, area)]);
        var h = s.D - 2 * s.Tf;
        var c = new EncasedI(s.D, s.Bf, s.Tf, s.Tw, s.Area, s.Ix, s.Iy, s.Zx, s.Bf * s.Bf * s.Tf / 2 + h * s.Tw * s.Tw / 4, hc, bc, bars, fck, 25e6, 500e3, 210e6);
        var (fyd, fsd, fcd) = (Grade.Fy / Nbr8800.GammaA1, 500e3 / Nbr8800.GammaS, 0.85 * Math.Min(1, Math.Cbrt(40e3 / fck)) * fck / Nbr8800.GammaC);
        var results = new List<(string, double, double)>();
        foreach (var x in new[] { true, false })
        {
            var (depth, width) = x ? (hc, bc) : (bc, hc);
            double Metal(double y) => x ? Math.Abs(y) > s.D / 2 ? 0 : Math.Abs(y) > s.D / 2 - s.Tf ? s.Bf : s.Tw
                : Math.Abs(y) > s.Bf / 2 ? 0 : Math.Abs(y) > s.Tw / 2 ? 2 * s.Tf : s.D;
            const int count = 20000;
            var strips = Enumerable.Range(0, count).SelectMany(i =>
            {
                var y = -depth / 2 + (i + 0.5) * depth / count;
                var metal = Metal(y);
                return new[] { new Strip(y, metal * depth / count, fyd, fyd), new Strip(y, (width - metal) * depth / count, 0, fcd) };
            }).Where(p => p.Area > 0)
                // A barra toma o lugar do concreto: comprimida, vale f_sd menos o concreto que ela desloca.
                .Concat(bars.Select(b => new Strip(x ? b.Y : b.X, b.Area, fsd, fsd - fcd)));
            results.Add(($"revestido eixo {(x ? "x" : "y")}", Nbr8800CompositeColumn.PlasticMoment(c, Grade, x), Plastic(strips)));
        }

        return results;
    }, 0.01);
}
