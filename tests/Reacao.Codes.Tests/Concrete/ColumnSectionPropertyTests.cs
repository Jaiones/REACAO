using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Pilares de concreto sorteados: a flexo-compressão oblíqua contra uma integração independente (domínios de 17.2.2 da NBR
/// 6118:2023, planos de deformação montados pelos três pivôs) e o pilar girado de 90° com os momentos trocados.
/// </summary>
public class ColumnSectionPropertyTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 30;

    private static (double B, double H, List<ReinforcingBar> Bars, double Fck) Draw(Random r)
    {
        double Cm(double min, double max) => Math.Round(min + (max - min) * r.NextDouble(), 2);
        var (b, h) = (Cm(0.19, 0.8), Cm(0.19, 0.8));
        var (x, y) = (b / 2 - 0.045, h / 2 - 0.045);
        List<ReinforcingBar> bars = [new(-x, -y, 1), new(x, -y, 1), new(x, y, 1), new(-x, y, 1)];
        var (nx, ny) = (r.Next(4), r.Next(4));
        for (var i = 1; i <= nx; i++)
            bars.AddRange([new(-x + 2 * x * i / (nx + 1), -y, 1), new(-x + 2 * x * i / (nx + 1), y, 1)]);
        for (var i = 1; i <= ny; i++)
            bars.AddRange([new(-x, -y + 2 * y * i / (ny + 1), 1), new(x, -y + 2 * y * i / (ny + 1), 1)]);
        var area = b * h * (0.004 + 0.036 * r.NextDouble()) / bars.Count;
        return (b, h, bars.Select(k => k with { Area = area }).ToList(), r.Next(4) switch { 0 => 25, 1 => 40, 2 => 50, _ => 5 * r.Next(11, 19) });
    }

    // Plano de deformação no ELU pela posição s da linha: pivô A (10 ‰ na barra), B (εcu na borda), C (εc2 no ponto fixo).
    private static (double N, double Mx, double My) Independent(double b, double h, List<ReinforcingBar> bars, double fck, double theta, double x)
    {
        var fcd = 1000 * fck / 1.4;
        var (ec2, ecu, n) = fck <= 50 ? (2e-3, 3.5e-3, 2.0)
            : (2e-3 + 0.085e-3 * Math.Pow(fck - 50, 0.53), 2.6e-3 + 35e-3 * Math.Pow((90 - fck) / 100, 4), 1.4 + 23.4 * Math.Pow((90 - fck) / 100, 4));
        var peak = 0.85 * (fck <= 40 ? 1 : Math.Cbrt(40 / fck)) * fcd;
        var (c, s) = (Math.Cos(theta), Math.Sin(theta));
        var far = b / 2 * Math.Abs(c) + h / 2 * Math.Abs(s);
        var deep = bars.Max(k => far - (k.X * c + k.Y * s));
        // Curvatura que cada pivô permite; vale a menor.
        var k1 = ecu / x;
        var k2 = deep > x ? 0.010 / (deep - x) : double.PositiveInfinity;
        var pivot = (1 - ec2 / ecu) * 2 * far;
        var k3 = x > 2 * far ? ec2 / (x - pivot) : double.PositiveInfinity;
        var curvature = Math.Min(k1, Math.Min(k2, k3));
        double Strain(double px, double py) => curvature * (px * c + py * s - (far - x));

        const int cells = 160;
        var (dx, dy) = (b / cells, h / cells);
        double sn = 0, mx = 0, my = 0;
        for (var i = 0; i < cells; i++)
            for (var j = 0; j < cells; j++)
            {
                var (px, py) = (-b / 2 + (i + 0.5) * dx, -h / 2 + (j + 0.5) * dy);
                var e = Strain(px, py);
                if (e <= 0) continue;
                var f = peak * (e >= ec2 ? 1 : 1 - Math.Pow(1 - e / ec2, n)) * dx * dy;
                (sn, mx, my) = (sn + f, mx + f * py, my + f * px);
            }

        foreach (var k in bars)
        {
            var f = Math.Clamp(210e6 * Strain(k.X, k.Y), -500_000 / 1.15, 500_000 / 1.15) * k.Area;
            (sn, mx, my) = (sn + f, mx + f * k.Y, my + f * k.X);
        }

        return (sn, mx, my);
    }

    [Fact]
    public void The_envelope_matches_an_independent_integration()
    {
        var failures = new List<string>();
        for (var seed = 1; seed <= Seeds; seed++)
        {
            var r = new Random(seed);
            var (b, h, bars, fck) = Draw(r);
            var section = new RectangularColumnSection(b, h, bars, new ConcreteDesignParameters(fck));
            for (var i = 0; i < 6; i++)
            {
                var (theta, x) = (2 * Math.PI * r.NextDouble(), Math.Max(b, h) * Math.Exp(-2 + 3 * r.NextDouble()));
                var (n, mx, my) = Independent(b, h, bars, fck, theta, x);
                if (Math.Sqrt(mx * mx + my * my) < 0.02 * section.MaxCompression * Math.Min(b, h))
                    continue; // perto da compressão ou da tração centrada o raio não tem comprimento para comparar
                var u = section.Utilization(n, mx, my);
                if (!(u is >= 0.995 and <= 1.03)) // o polígono de 72 direções fica por dentro da curva
                    failures.Add($"semente {seed}.{i}: {b} x {h}, C{fck}, {bars.Count} barras, N {n:F0}, M ({mx:F1}; {my:F1}): {u:F4}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(15)));
    }

    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static MemberCheckResult Column(double b, double h, double length, double fck, SectionForces[] stations)
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, length);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(b, h).ToCoreSection(), Reacao.Catalogs.Materials.Concrete.FromFck(fck).ToCoreMaterial())
        { Design = new MemberDesign { Role = MemberRole.Column } });
        return Assert.Single(new ConcreteMemberDesigner().Check(m, new Forces(stations)));
    }

    [Fact]
    public void Turning_the_column_ninety_degrees_changes_nothing()
    {
        var failures = new List<string>();
        for (var seed = 1; seed <= Seeds; seed++)
        {
            var r = new Random(seed);
            double Cm(double min, double max) => Math.Round(min + (max - min) * r.NextDouble(), 2);
            var (b, h) = (Cm(0.19, 0.5), Cm(0.19, 1.2));
            var length = Math.Round((10 + 78 * r.NextDouble()) * Math.Min(b, h) / Math.Sqrt(12), 2); // λ até 88: acima, só o método lento
            var fck = 5.0 * r.Next(5, 11);
            var n = -b * h * fck * 1000 / 1.4 * (r.NextDouble() - 0.1);
            double M(double side) => Math.Round(Math.Abs(n) * side * 0.25 * (2 * r.NextDouble() - 1), 1);
            var (y0, y1, z0, z1) = (M(h), M(h), M(b), M(b));
            var (vy, vz) = ((z1 - z0) / length, (y1 - y0) / length);
            var one = Column(b, h, length, fck, [new(0, n, vy, vz, 0, y0, z0), new(length, n, vy, vz, 0, y1, z1)]);
            foreach (var (name, other) in new[]
            {
                ("girado 90°", Column(h, b, length, fck, [new(0, n, vz, vy, 0, z0, y0), new(length, n, vz, vy, 0, z1, y1)])),
                ("momentos com o sinal trocado", Column(b, h, length, fck, [new(0, n, -vy, vz, 0, y0, -z0), new(length, n, -vy, vz, 0, y1, -z1)])),
                ("de cabeça para baixo", Column(b, h, length, fck, [new(0, n, vy, vz, 0, y1, z1), new(length, n, vy, vz, 0, y0, z0)])),
            })
            {
                var (a, c) = (one.Checks.Select(k => k.Utilization).OrderBy(u => u).ToList(), other.Checks.Select(k => k.Utilization).OrderBy(u => u).ToList());
                if (one.Status != other.Status || a.Count != c.Count || a.Zip(c).Any(p => Math.Abs(p.First - p.Second) > 1e-6 * Math.Max(1, p.First)))
                    failures.Add($"semente {seed}, {b} x {h}, L {length}, C{fck}, N {n:F0}, {name}: {string.Join(" ", a.Select(u => u.ToString("F4")))} contra {string.Join(" ", c.Select(u => u.ToString("F4")))}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(15)));
    }
}
