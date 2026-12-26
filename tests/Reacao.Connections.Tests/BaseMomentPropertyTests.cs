using Reacao.Connections.Design;
using Xunit;

namespace Reacao.Connections.Tests;

/// <summary>
/// Bases de tubo e de cantoneira com momento nas duas direções, sorteadas, contra a estática feita por fora.
/// <list type="bullet">
/// <item>Chumbadores: com a força que a verificação dá ao mais tracionado tem de existir equilíbrio, isto é, forças de 0 até
/// ela nos quatro e uma compressão dentro do contorno do perfil que fecham N, M_y e M_z.</item>
/// <item>Concreto e solda: a maior tensão da seção, somada em pedaços, vezes a área.</item>
/// </list>
/// </summary>
public class BaseMomentPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 300;

    private static double Between(Random r, double a, double b) => a + (b - a) * r.NextDouble();

    [Fact]
    public void Momento_nas_duas_direcoes_fecha_o_equilibrio()
    {
        var errors = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().SelectMany(seed => Run(new Random(seed)).Select(e => $"{seed}: {e}")).ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} erros em {Seeds} casos:\n{string.Join("\n", errors.Take(15))}");
    }

    /// <summary>Base de perfil I (NBR 8800:2024, 6.7): contato e chumbadores da resposta fecham N e M em torno do eixo da placa.</summary>
    [Fact]
    public void Base_de_perfil_I_fecha_o_equilibrio()
    {
        var steel = new Reacao.Codes.Nbr.SteelGrade(250e3, 400e3);
        var cases = new HashSet<string>();
        var errors = Enumerable.Range(1, Seeds).SelectMany(seed =>
        {
            var r = new Random(seed);
            var (d, a1) = (Between(r, 0.15, 0.6), Between(r, 0.05, 0.1));
            var b = new Reacao.Codes.Nbr.ColumnBase(d, Between(r, 0.1, 0.3), 0.008, 1, 2 * r.Next(2, 5), 0.025, a1, Between(r, 0.08, 0.3), d / 2 + a1, 0.025, steel, steel, 25e3, 1);
            var (n, m) = (Between(r, -300, 800), Between(r, 0, 200));
            Reacao.Codes.Nbr.ColumnBaseResult x;
            try
            {
                x = Reacao.Codes.Nbr.Nbr8800ColumnBase.Check(b, n, m);
            }
            catch (ArgumentException)
            {
                return []; // a 6.7.2.2 manda alterar a ligação
            }

            lock (cases)
                cases.Add(x.Case);
            // Contato numa faixa encostada na borda comprimida; os chumbadores do lado oposto a a do eixo (nos dois lados em T2).
            var pulled = x.AnchorTension * b.Anchors / 2;
            var contact = x.Case == "T2" ? 0 : n + pulled;
            var strip = contact > 0 ? contact / (x.BearingStress * b.Ly) : 0;
            var moment = x.Case == "T2" ? (2 * pulled + n) * b.AnchorArm : contact * (b.Lx - strip) / 2 + pulled * b.AnchorArm;
            return Math.Abs(moment - m) > 1e-6 * Math.Max(1, m) || strip > b.Lx * (1 + 1e-9) ? new[] { $"{seed}: caso {x.Case}, N {n:0.#} e M {m:0.#}, por fora M {moment:0.#}" } : [];
        }).ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} erros em {Seeds} casos:\n{string.Join("\n", errors.Take(15))}");
        Assert.Superset(new HashSet<string> { "C2", "C3", "T2", "T3" }, cases);
    }

    private static IEnumerable<string> Run(Random r)
    {
        var kind = r.Next(3);
        var (h, b, t) = (Between(r, 0.08, 0.3), Between(r, 0.08, 0.3), Between(r, 0.004, 0.012));
        if (kind != 1)
            b = h;
        // Fibras do perfil (z, y, área) com o centroide na origem.
        var fibres = new List<(double Z, double Y, double A)>();
        const int cuts = 200;
        void Plate(double z0, double y0, double z1, double y1)
        {
            var da = Math.Sqrt((z1 - z0) * (z1 - z0) + (y1 - y0) * (y1 - y0)) * t / cuts;
            for (var i = 0; i < cuts; i++)
                fibres.Add((z0 + (z1 - z0) * (i + 0.5) / cuts, y0 + (y1 - y0) * (i + 0.5) / cuts, da));
        }

        if (kind == 0)
            for (var i = 0; i < 4 * cuts; i++)
                fibres.Add((h / 2 * Math.Cos(i * Math.PI / 2 / cuts), h / 2 * Math.Sin(i * Math.PI / 2 / cuts), Math.PI * h * t / 4 / cuts));
        else if (kind == 1)
        {
            Plate(-h / 2, -b / 2, h / 2, -b / 2);
            Plate(-h / 2, b / 2, h / 2, b / 2);
            Plate(-h / 2, -b / 2, -h / 2, b / 2);
            Plate(h / 2, -b / 2, h / 2, b / 2);
        }
        else
        {
            Plate(t / 2, t / 2, h, t / 2);
            Plate(t / 2, t / 2, t / 2, b);
        }

        var area = fibres.Sum(f => f.A);
        var (cz, cy) = (fibres.Sum(f => f.A * f.Z) / area, fibres.Sum(f => f.A * f.Y) / area);
        // Os quatro sentidos possíveis da cantoneira na placa; o tubo é simétrico.
        var (sz, sy) = kind == 2 ? (r.Next(2) * 2 - 1, r.Next(2) * 2 - 1) : (1, 1);
        fibres = fibres.Select(f => (sz * (f.Z - cz), sy * (f.Y - cy), f.A)).ToList();

        var s = new BraceSection(kind == 0 ? BraceShape.CircularTube : kind == 1 ? BraceShape.RectangularTube : BraceShape.Angle, area, h, t, kind == 2 ? cy : 0, b);
        var edge = Between(r, 0.035, 0.06);
        var side = kind == 2 ? 2 * (Math.Max(h, b) + edge) : 0;
        var l = new TubeBaseLayout(kind == 2 ? side : h + 2 * edge + Between(r, 0.06, 0.2), kind == 2 ? side : b + 2 * edge + Between(r, 0.06, 0.2), 0.025, 0.019, edge, 0.006, 25e3);
        var n = r.Next(5) == 0 ? 0 : Between(r, -500, 200);
        var (my, mz) = (r.Next(4) == 0 ? 0 : Between(r, -40, 40), r.Next(4) == 0 ? 0 : Between(r, -40, 40));
        var e = kind == 2 ? AngleBaseDesign.Equivalent(s, l, n, my, mz) : TubeBaseDesign.Equivalent(s, l, n, my, mz);
        var tag = $"{s.Shape} {h:0.000} x {b:0.000} x {t:0.0000}, placa {l.Length:0.000} x {l.Width:0.000}, N {n:0.#}, M {my:0.##} e {mz:0.##}";

        // Tensão σ = N/A + p·z + q·y, com ∫σ·z = M_y e ∫σ·y = M_z.
        var (izz, iyy, izy) = (fibres.Sum(f => f.A * f.Z * f.Z), fibres.Sum(f => f.A * f.Y * f.Y), fibres.Sum(f => f.A * f.Z * f.Y));
        var det = izz * iyy - izy * izy;
        var (p, q) = ((my * iyy - mz * izy) / det, (mz * izz - my * izy) / det);
        var stress = fibres.Select(f => n / area + p * f.Z + q * f.Y).ToList();
        var (compression, weld) = (Math.Max(0, -stress.Min() * area), Math.Max(0, stress.Max() * area));
        // A linha média do tubo é a parede fina da fórmula; na cantoneira a fibra de fora fica além dela.
        if (e.Compression < compression * 0.99 - 0.1 || e.Weld < weld * 0.99 - 0.1)
            yield return $"{tag}: concreto {e.Compression:0.#} e solda {e.Weld:0.#}, por fora {compression:0.#} e {weld:0.#}";

        // Equilíbrio possível: forças de 0 à máxima nos chumbadores e compressões nos vértices do contorno do perfil.
        var (az, ay) = (l.Length / 2 - edge, l.Width / 2 - edge);
        var limit = e.Anchors / 4 * 1.001 + 0.01;
        var hull = kind == 0
            ? Enumerable.Range(0, 24).Select(i => (Z: h / 2 * Math.Cos(i * Math.PI / 12), Y: h / 2 * Math.Sin(i * Math.PI / 12)))
            : kind == 1 ? [(h / 2, b / 2), (h / 2, -b / 2), (-h / 2, b / 2), (-h / 2, -b / 2)]
            : new[] { (0.0, 0.0), (h, 0), (h, t), (t, b), (0, b) }.Select(x => (Z: sz * (x.Item1 - cz), Y: sy * (x.Item2 - cy)));
        var forces = new (double Z, double Y, int Sign)[] { (az, ay, 1), (az, -ay, 1), (-az, ay, 1), (-az, -ay, 1) }.Concat(hull.Select(x => (x.Z, x.Y, Sign: -1))).ToArray();
        var closes = Balances(forces, limit, n, my, mz);

        if (!closes)
            yield return $"{tag}: com {e.Anchors / 4:0.#} kN no chumbador mais tracionado não há equilíbrio";
    }

    /// <summary>
    /// Σ f = N, Σ f·z = M_y e Σ f·y = M_z com 0 ≤ chumbador ≤ limite e compressão ≥ 0: se há solução, há uma com no máximo
    /// três forças fora dos limites (solução básica), e basta experimentar os trios.
    /// </summary>
    private static bool Balances((double Z, double Y, int Sign)[] forces, double limit, double n, double my, double mz)
    {
        const int anchors = 4;
        for (var full = 0; full < 1 << anchors; full++)
        {
            var (n0, y0, z0) = (n, my, mz);
            for (var i = 0; i < anchors; i++)
                if ((full >> i & 1) == 1)
                    (n0, y0, z0) = (n0 - limit, y0 - limit * forces[i].Z, z0 - limit * forces[i].Y);
            for (var i = 0; i < forces.Length; i++)
            for (var j = i + 1; j < forces.Length; j++)
            for (var k = j + 1; k < forces.Length; k++)
            {
                var (p, q, r) = (forces[i], forces[j], forces[k]);
                if (new[] { i, j, k }.Any(x => x < anchors && (full >> x & 1) == 1))
                    continue;
                var det = (q.Z - p.Z) * (r.Y - p.Y) - (r.Z - p.Z) * (q.Y - p.Y);
                if (Math.Abs(det) < 1e-9)
                    continue;
                // Força em cada ponto pelas coordenadas de área: soma n0 e momentos y0, z0.
                var fq = ((y0 - n0 * p.Z) * (r.Y - p.Y) - (r.Z - p.Z) * (z0 - n0 * p.Y)) / det;
                var fr = ((q.Z - p.Z) * (z0 - n0 * p.Y) - (y0 - n0 * p.Z) * (q.Y - p.Y)) / det;
                bool Fits(double f, int sign) => f * sign >= -1e-6 && (sign < 0 || f <= limit + 1e-6);
                if (Fits(n0 - fq - fr, p.Sign) && Fits(fq, q.Sign) && Fits(fr, r.Sign))
                    return true;
            }
        }

        return false;
    }
}
