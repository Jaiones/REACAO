using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Tanks;
using Reacao.Codes.Concrete.Walls;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Muros de arrimo, escadas e reservatórios sorteados contra a estática feita por fora, somando fatias finas: nenhuma
/// fórmula fechada do programa entra aqui. As seções que o programa recusa (armadura de compressão) ficam de fora.
/// </summary>
public class WallStairTankPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 300;

    private static readonly ConcreteDesignParameters C30 = new(30);

    private static void Each(Func<Random, IEnumerable<string>> property)
    {
        var errors = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().SelectMany(seed => property(new Random(seed)).Take(2).Select(e => $"{seed}: {e}")).ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} erros em {Seeds} casos:\n{string.Join("\n", errors.Take(15))}");
    }

    private static double Between(Random r, double a, double b) => a + (b - a) * r.NextDouble();

    private static bool Close(double a, double b, double tolerance) => a == b || Math.Abs(a - b) <= tolerance * Math.Max(1, Math.Abs(b));

    private static T? Try<T>(Func<T> f) where T : class
    {
        try
        {
            return f();
        }
        catch (ArgumentException e) when (e.Message.Contains("aumente a espessura", StringComparison.Ordinal))
        {
            return null;
        }
    }

    /// <summary>
    /// Pressão na base com o solo que só empurra: a reta σ = p + s·x, cortada em zero, que equilibra a força e o momento em
    /// torno da ponta, achada por bisseção na posição da linha neutra. Devolve as fatias (x, σ).
    /// </summary>
    private static (double X, double Sigma)[]? Soil(double width, double n, double arm)
    {
        if (arm <= 1e-3 * width || arm >= width * (1 - 1e-3))
            return null;
        const int slices = 4000;
        var xs = Enumerable.Range(0, slices).Select(i => (i + 0.5) * width / slices).ToArray();
        // Forma da pressão pela inclinação t de −∞ a +∞ (tangente de um ângulo) em torno do ponto da resultante.
        double[] Shape(double angle, out double centre)
        {
            var (c, s) = (Math.Cos(angle), Math.Sin(angle));
            var raw = xs.Select(x => Math.Max(0, c + s * (x / width - 0.5) * 2)).ToArray();
            var sum = raw.Sum();
            centre = raw.Zip(xs, (p, x) => p * x).Sum() / sum;
            return raw.Select(p => p * n / (sum * width / slices)).ToArray();
        }

        // Centro da pressão cresce com o ângulo; perto de ±(π/2 + π/4) só sobra uma borda.
        var (lo, hi) = (-0.75 * Math.PI + 1e-6, 0.75 * Math.PI - 1e-6);
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            var sum = Shape(mid, out var centre);
            if (centre < arm)
                lo = mid;
            else
                hi = mid;
        }

        return xs.Zip(Shape((lo + hi) / 2, out _), (x, p) => (x, p)).ToArray();
    }

    [Fact]
    public void Muros_sorteados_fecham_o_equilibrio()
    {
        Each(r => Wall(r));

        static IEnumerable<string> Wall(Random r)
        {
            var h = Between(r, 1.5, 5);
            var g = new RetainingWallGeometry(h, Between(r, 0.10, 0.16) * h, r.Next(5) == 0 ? 0 : Between(r, 0.05, 0.5) * h, r.Next(8) == 0 ? 0 : Between(r, 0.1, 0.8) * h, Between(r, 0.10, 0.16) * h);
            var soil = new RetainingSoil(Between(r, 16, 20), Between(r, 25, 40), Between(r, 0.3, 0.6), 200, r.Next(3) == 0 ? 0 : Between(r, 2, 25));
            if (Try(() => RetainingWall.Check(g, soil, C30)) is not { } w)
                yield break;

            // Empuxo de Rankine em fatias, da superfície até o fundo da base.
            const int slices = 4000;
            var sin = Math.Sin(soil.FrictionAngle * Math.PI / 180);
            var ka = (1 - sin) / (1 + sin);
            (double Force, double Moment) Thrust(double depth)
            {
                double force = 0, moment = 0;
                for (var i = 0; i < slices; i++)
                {
                    var z = (i + 0.5) * depth / slices;
                    var p = ka * (soil.UnitWeight * z + soil.Surcharge) * depth / slices;
                    (force, moment) = (force + p, moment + p * (depth - z));
                }

                return (force, moment);
            }

            var (push, turn) = Thrust(g.TotalHeight);
            var weights = new[]
            {
                (N: 25 * g.Stem * g.Height, X: g.Toe + g.Stem / 2), (N: 25 * g.Width * g.BaseThickness, X: g.Width / 2),
                (N: soil.UnitWeight * g.Height * g.Heel, X: g.Width - g.Heel / 2),
            };
            var (v, mr) = (weights.Sum(x => x.N), weights.Sum(x => x.N * x.X));
            if (!Close(w.Overturning, mr / turn, 1e-5) || !Close(w.Sliding, soil.BaseFriction * v / push, 1e-5))
                yield return $"estabilidade {w.Overturning:0.###} e {w.Sliding:0.###}, por fora {mr / turn:0.###} e {soil.BaseFriction * v / push:0.###}";

            var (stemV, stemM) = Thrust(g.Height);
            if (!Close(w.StemVd, 1.4 * stemV, 1e-4) || !Close(w.StemMd, 1.4 * stemM, 1e-4))
                yield return $"fuste {w.StemMd:0.##}, por fora {1.4 * stemM:0.##}";

            // Pressão de serviço, com e sem a sobrecarga sobre o talão.
            var over = soil.Surcharge * g.Heel;
            foreach (var q in new[] { 0, 1 })
            {
                var n = v + q * over;
                if (Soil(g.Width, n, (mr + q * over * (g.Width - g.Heel / 2) - turn) / n) is { } p && w.MaxPressure < p.Max(x => x.Sigma) * 0.995)
                    yield return $"pressão {w.MaxPressure:0.#} menor que a do equilíbrio {p.Max(x => x.Sigma):0.#} (sobrecarga {q})";
            }

            // No ELU, a ponta e o talão cobrem o equilíbrio com o peso majorado ou favorável.
            var reached = (Toe: 0.0, Heel: 0.0, ToeV: 0.0, HeelV: 0.0);
            foreach (var weight in new[] { 1, 1.4 })
            foreach (var q in new[] { 0, 1.4 })
            {
                var n = weight * v + q * over;
                if (Soil(g.Width, n, (weight * mr + q * over * (g.Width - g.Heel / 2) - 1.4 * turn) / n) is not { } p)
                    yield break; // tomba com o empuxo majorado: não há equilíbrio com que comparar
                var dx = g.Width / p.Length;
                double toe = 0, toeV = 0, heel = 0, heelV = 0;
                foreach (var (x, sigma) in p)
                {
                    if (x < g.Toe)
                    {
                        var up = (sigma - weight * 25 * g.BaseThickness) * dx;
                        (toe, toeV) = (toe + up * (g.Toe - x), toeV + up);
                    }
                    else if (x > g.Toe + g.Stem)
                    {
                        var down = (weight * (25 * g.BaseThickness + soil.UnitWeight * g.Height) + q * soil.Surcharge - sigma) * dx;
                        (heel, heelV) = (heel + down * (x - g.Toe - g.Stem), heelV + down);
                    }
                }

                reached = (Math.Max(reached.Toe, Math.Abs(toe)), Math.Max(reached.Heel, Math.Abs(heel)), Math.Max(reached.ToeV, Math.Abs(toeV)), Math.Max(reached.HeelV, Math.Abs(heelV)));
            }

            if (!Close(Math.Abs(w.ToeMd), reached.Toe, 0.02) || !Close(Math.Abs(w.HeelMd), reached.Heel, 0.02))
                yield return $"ponta {w.ToeMd:0.##} e talão {w.HeelMd:0.##}, por fora {reached.Toe:0.##} e {reached.Heel:0.##}";
            if (!Close(w.ToeVd, reached.ToeV, 0.02) || !Close(w.HeelVd, reached.HeelV, 0.02))
                yield return $"cortante da ponta {w.ToeVd:0.##} e do talão {w.HeelVd:0.##}, por fora {reached.ToeV:0.##} e {reached.HeelV:0.##}";
        }
    }

    [Fact]
    public void Escadas_sorteadas_fecham_o_equilibrio()
    {
        Each(r => Flight(r));

        static IEnumerable<string> Flight(Random r)
        {
            var segments = Enumerable.Range(0, r.Next(1, 5)).Select(_ => r.Next(2) == 0 ? StairSegment.Landing(Between(r, 0.4, 2)) : new StairSegment(Between(r, 0.6, 2.5), Between(r, 0.15, 0.19), Between(r, 0.25, 0.32))).ToList();
            var (h, finish, live) = (Between(r, 0.10, 0.20), Between(r, 0, 1.5), Between(r, 2, 5));
            if (Try(() => Stair.Design(segments, h, finish, live, C30)) is not { } f)
                yield break;

            // Viga biapoiada em fatias: peso da laje pelo comprimento inclinado e dos degraus pela área dos triângulos.
            const int slices = 2000;
            var span = segments.Sum(s => s.Length);
            var loads = new List<(double X, double P)>();
            var start = 0.0;
            foreach (var s in segments)
            {
                var slope = s.IsLanding ? 0 : s.Riser / s.Tread;
                var w = 25 * h * Math.Sqrt(1 + slope * slope) + 25 * slope * s.Tread / 2 + finish + live;
                for (var i = 0; i < slices; i++)
                    loads.Add((start + (i + 0.5) * s.Length / slices, w * s.Length / slices));
                start += s.Length;
            }

            var rb = loads.Sum(l => l.P * l.X) / span;
            var ra = loads.Sum(l => l.P) - rb;
            double shear = ra, moment = 0, most = 0, at = 0;
            foreach (var (x, p) in loads)
            {
                (moment, at) = (moment + shear * (x - at), x);
                (most, shear) = (Math.Max(most, moment), shear - p);
            }

            if (!Close(f.Md, 1.4 * most, 2e-3) || !Close(f.Vd, 1.4 * Math.Max(ra, rb), 1e-4))
                yield return $"M {f.Md:0.###} e V {f.Vd:0.###}, por fora {1.4 * most:0.###} e {1.4 * Math.Max(ra, rb):0.###}";

            // Subir ou descer a escada dá o mesmo.
            var other = Stair.Design(segments.AsEnumerable().Reverse().ToList(), h, finish, live, C30);
            if (!Close(other.Md, f.Md, 1e-9) || !Close(other.Main.As, f.Main.As, 1e-9))
                yield return $"escada ao contrário: M {f.Md:0.###} → {other.Md:0.###}";

            double Deflection(IReadOnlyList<StairSegment> all) => Stair.Service(all, h, finish, live, C30, 26e6, f.Main.As, 0.01).Deflection;
            if (!Close(Deflection(segments.AsEnumerable().Reverse().ToList()) * 1000, Deflection(segments) * 1000, 1e-9))
                yield return "a flecha mudou ao inverter a escada";
        }
    }

    [Fact]
    public void Paredes_e_placas_de_reservatorio_sorteadas()
    {
        Each(r => Tank(r));

        static IEnumerable<string> Tank(Random r)
        {
            // Parede em fatias: com a tampa, a reação do topo anula o deslocamento ali (trabalho virtual do balanço).
            const int slices = 4000;
            var height = Between(r, 1, 6);
            foreach (var support in Enum.GetValues<TankWallSupport>())
            {
                double virtualLoad = 0, virtualUnit = 0;
                var dz = height / slices;
                double Water(double z) => 10 * z * z * z / 6; // momento da água a z do topo, pela resultante 10·z²/2 a z/3
                for (var i = 0; i < slices; i++)
                {
                    var z = (i + 0.5) * dz;
                    (virtualLoad, virtualUnit) = (virtualLoad + Water(z) * z * dz, virtualUnit + z * z * dz);
                }

                var top = support == TankWallSupport.Propped ? virtualLoad / virtualUnit : 0;
                var f = WaterTankWall.Forces(height, support);
                var most = Enumerable.Range(0, slices).Max(i => top * i * dz - Water(i * dz));
                if (!Close(f.BaseMoment, Water(height) - top * height, 1e-4) || !Close(f.BaseShear, 5 * height * height - top, 1e-4) || !Close(f.SpanMoment, most, 1e-4))
                    yield return $"{support}: {f}, por fora {Water(height) - top * height:0.###}, {most:0.###} e {5 * height * height - top:0.###}";
            }

            // Placa: a armadura das duas faces resiste ao momento em qualquer direção (NBR 6118, 14.7) e troca de face com o sinal.
            double M() => Between(r, -20, 20);
            var service = (Mx: M(), My: M(), Mxy: M());
            var ultimate = (Mx: 1.2 * service.Mx, My: 1.2 * service.My, Mxy: 1.2 * service.Mxy);
            var (t, phi) = (Between(r, 0.18, 0.35), 0.0125);
            var d = t - 0.04;
            if (Try(() => WaterTankPlate.Steel(service, ultimate, t, d, phi, C30)) is not { } plate)
                yield break;
            double Resists(double steel, double depth)
            {
                var force = steel * 500e3 / 1.15;
                return force * (depth - force / (2 * 0.85 * 30e3 / 1.4));
            }

            foreach (var (face, sign) in new[] { (plate.Bottom, 1), (plate.Top, -1) })
            {
                for (var k = 0; k < 36; k++)
                {
                    var (c, s) = (Math.Cos(k * Math.PI / 36), Math.Sin(k * Math.PI / 36));
                    var acting = sign * (ultimate.Mx * c * c + ultimate.My * s * s + 2 * ultimate.Mxy * s * c);
                    var resisting = Resists(face.AsX, d) * c * c + Resists(face.AsY, d - phi) * s * s;
                    if (acting > resisting * 1.001 + 1e-6)
                    {
                        yield return $"a {k * 5}° a face {(sign > 0 ? "de baixo" : "de cima")} resiste {resisting:0.##} e atua {acting:0.##}";
                        break;
                    }
                }
            }

            var turned = WaterTankPlate.Steel((-service.Mx, -service.My, service.Mxy), (-ultimate.Mx, -ultimate.My, ultimate.Mxy), t, d, phi, C30);
            if (!Close(turned.Top.AsX * 1e4, plate.Bottom.AsX * 1e4, 1e-9) || !Close(turned.Bottom.AsY * 1e4, plate.Top.AsY * 1e4, 1e-9))
                yield return "virar a placa não trocou as faces";
        }
    }
}
