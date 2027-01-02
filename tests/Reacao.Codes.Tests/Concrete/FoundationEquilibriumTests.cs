using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Fundações gravadas sorteadas (giradas e deslocadas em planta) contra a estática feita por fora, em eixos globais:
/// cada carga vira força e momento no ponto do pilar, soma-se no centro da base e confere-se o que a verificação mostra.
/// </summary>
public class FoundationEquilibriumTests
{
    private static readonly int Seeds = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 1000;

    private static void Each(Func<Random, IEnumerable<string>> property)
    {
        var errors = Enumerable.Range(1, Seeds).AsParallel().AsOrdered().SelectMany(seed => property(new Random(seed)).Take(2).Select(e => $"{seed}: {e}")).ToList();
        Assert.True(errors.Count == 0, $"{errors.Count} erros em {Seeds} casos:\n{string.Join("\n", errors.Take(15))}");
    }

    private static double Between(Random r, double a, double b) => a + (b - a) * r.NextDouble();

    private static double Around(Random r, double x) => r.Next(4) == 0 ? 0 : Between(r, -x, x);

    private static double Value(MemberCheckResult r, string check, string symbol) => r.Checks.Single(c => c.Id == check).Trail.Symbols.Single(s => s.Name == symbol).Value;

    private static bool Close(double a, double b, double scale = 1) => a == b || Math.Abs(a - b) <= 1e-6 * Math.Max(Math.Abs(b), scale);

    private static FoundationLoad[] Loads(Random r, double n) =>
        [.. new[] { false, true }.Select(ultimate => new FoundationLoad("C", ultimate, n, Around(r, 0.15 * n), Around(r, 0.15 * n), Around(r, 0.05 * n), Around(r, 0.05 * n)))];

    // Soma das cargas no centro da base: força vertical e os momentos que comprimem os lados +X e +Y globais.
    private static (double N, double Mx, double My) Resultant(Foundation f, IEnumerable<(FoundationLoad Load, double X, double Y)> loads, (double X, double Y) centre)
    {
        var (c, s) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        double n = 0, mx = 0, my = 0;
        foreach (var (l, x, y) in loads)
        {
            var (ma, mb) = (l.Ma + l.Ha * f.H, l.Mb + l.Hb * f.H);
            n += l.N;
            mx += ma * c - mb * s + l.N * (x - centre.X);
            my += ma * s + mb * c + l.N * (y - centre.Y);
        }

        return (n, mx, my);
    }

    private static (double A, double B) ToAxes(Foundation f, double x, double y) =>
        (x * Math.Cos(f.Rotation) + y * Math.Sin(f.Rotation), -x * Math.Sin(f.Rotation) + y * Math.Cos(f.Rotation));

    [Fact]
    public void Bloco_as_reacoes_equilibram_a_carga_e_o_peso() => Each(Cap);

    private static IEnumerable<string> Cap(Random r)
    {
        var count = r.Next(2, 9);
        var (radius, start, regular) = (Between(r, 0.5, 1.2), Between(r, 0, 2 * Math.PI), r.Next(3) == 0);
        FoundationPile[] piles = [.. Enumerable.Range(0, count).Select(i => regular
            ? new FoundationPile(radius * Math.Cos(start + 2 * Math.PI * i / count), radius * Math.Sin(start + 2 * Math.PI * i / count))
            : new FoundationPile(Between(r, -1.5, 1.5), Between(r, -1.5, 1.5)))];
        var (ap, bp) = (Between(r, 0.2, 0.8), Between(r, 0.2, 0.8));
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, ap, bp)], 3.5, 3.5, Between(r, 0.6, 1.2), 0.05, 30_000)
        {
            Piles = piles, PileDiameter = 0.3, PileCapacity = 1000, Rotation = Between(r, -3, 3), FillHeight = 0,
            OffsetX = regular ? 0 : Around(r, 0.2), OffsetY = regular ? 0 : Around(r, 0.2),
        };
        var loads = Loads(r, Between(r, 300, 2000));
        var result = FoundationDesigner.Check(f, _ => loads, _ => (3, 4));

        var weight = 25 * 3.5 * 3.5 * f.H;
        var (ca, cb) = (piles.Average(p => p.X), piles.Average(p => p.Y));
        var (oa, ob) = ToAxes(f, f.OffsetX, f.OffsetY);
        // Momento da carga em torno do centroide das estacas, nos eixos a e b; o peso está no centroide.
        double[]? Reactions(FoundationLoad l, double w)
        {
            var (ma, mb) = (l.Ma + l.Ha * f.H - l.N * (ca + oa), l.Mb + l.Hb * f.H - l.N * (cb + ob));
            if (count == 2)
            {
                // Isostático: alavanca entre as duas estacas; momento fora da linha não tem quem resista.
                var (dx, dy) = (piles[1].X - piles[0].X, piles[1].Y - piles[0].Y);
                var length = Math.Sqrt(dx * dx + dy * dy);
                if (Math.Abs(mb * dx - ma * dy) / length > 1e-3 * (l.N + w))
                    return null;
                var second = (l.N + w) / 2 + (ma * dx + mb * dy) / (length * length);
                return [l.N + w - second, second];
            }

            // Mínimos quadrados com o bloco como plano: gradiente conjugado sobre as três incógnitas, sem usar o centroide.
            double[] x = [0, 0, 0], g = [l.N + w, ma + (l.N + w) * ca, mb + (l.N + w) * cb], p = [.. g];
            for (var it = 0; it < 60; it++)
            {
                var hp = new double[3];
                foreach (var q in piles)
                {
                    var v = p[0] + p[1] * q.X + p[2] * q.Y;
                    (hp[0], hp[1], hp[2]) = (hp[0] + v, hp[1] + v * q.X, hp[2] + v * q.Y);
                }

                var (gg, php) = (g.Sum(v => v * v), p.Zip(hp, (a, b) => a * b).Sum());
                if (gg < 1e-22 * l.N * l.N)
                    break;
                var t = gg / php;
                for (var i = 0; i < 3; i++)
                    (x[i], g[i]) = (x[i] + t * p[i], g[i] - t * hp[i]);
                var beta = g.Sum(v => v * v) / gg;
                p = [.. p.Zip(g, (a, b) => b + beta * a)];
            }

            return [.. piles.Select(q => x[0] + x[1] * q.X + x[2] * q.Y)];
        }

        var service = Reactions(loads[0], weight);
        var u = result.Checks.Single(c => c.Id == "ESTACAS").Utilization;
        var expected = service is null || service.Min() < 0 ? double.PositiveInfinity : service.Max() / 1000;
        if (!Close(u, expected) && !(service is not null && Math.Abs(service.Min()) < 1e-6 * loads[0].N))
            yield return $"{count} estacas{(regular ? " em polígono" : "")}: estacas {u:0.0000}, por fora {expected:0.0000}";

        // Tirantes: no plano que passa pelo centro do pilar, As·fyd·d ≥ ΣR·(distância − um quarto do pilar), dos dois lados.
        var ultimate = Reactions(loads[1], 0);
        var column = result.Checks.FirstOrDefault(c => c.Id == "BIELA_PILAR");
        if (ultimate is null || ultimate.Min() < 0 || column is null || !double.IsFinite(column.Utilization))
            yield break;
        double Symbol(string name) => column.Trail.Symbols.FirstOrDefault(s => s.Name == name)?.Value ?? double.NaN;
        var d = f.H - f.Cover - 0.01;
        double Needed(double ux, double uy, double quarter) => new[] { 1, -1 }.Max(side => piles.Zip(ultimate, (p, rk) => (S: side * ((p.X + oa) * ux + (p.Y + ob) * uy), R: rk))
            .Where(p => p.S > 0).Sum(p => p.R * (p.S - quarter))) / d;
        if (double.IsFinite(Symbol("As,x")))
        {
            foreach (var (name, need) in new[] { ("As,x", Needed(1, 0, ap / 4)), ("As,y", Needed(0, 1, bp / 4)) })
                if (Symbol(name) / 1e4 * 500_000 / 1.15 < need * (1 - 1e-9) - 1e-9)
                    yield return $"{count} estacas: {name} resiste {Symbol(name) / 1e4 * 500_000 / 1.15:0.0} de {need:0.0} kN";
        }
        else if (count == 2)
        {
            var (ux, uy) = (Math.Cos(start), Math.Sin(start));
            var need = Needed(ux, uy, Math.Min(ap / 4 / Math.Abs(ux), bp / 4 / Math.Abs(uy)));
            if (Symbol("FSd") < need * (1 - 1e-9))
                yield return $"2 estacas, pilar {ap:0.00} x {bp:0.00}: tirante {Symbol("FSd"):0.0} de {need:0.0} kN";
        }
    }

    [Fact]
    public void Bloco_de_quatro_estacas_com_pilar_retangular_fecha_o_tirante_nas_duas_direcoes() => Each(r =>
    {
        var (half, ap, bp, h, n) = (Between(r, 0.4, 0.9), Between(r, 0.2, 1), Between(r, 0.2, 1), Between(r, 0.6, 1.2), Between(r, 300, 3000));
        var f = new Foundation(1, FoundationKind.PileCap, [new(1, ap, bp)], 3, 3, h, 0.05, 30_000)
        { Piles = [new(half, half), new(-half, half), new(-half, -half), new(half, -half)], PileDiameter = 0.3, PileCapacity = 1000 };
        var result = FoundationDesigner.Check(f, _ => [new("C", true, n)], _ => (0, 0));
        if (result.Checks.All(c => c.Id != "BIELA_PILAR"))
            return [];
        // Metade da carga em cada lado, com o resultado do pilar a um quarto do lado dele; a estaca com o eixo sob o pilar leva a carga direto.
        var direct = half < ap / 2 && half < bp / 2;
        return new[] { (Name: "As,x", Side: ap), (Name: "As,y", Side: bp) }.SelectMany(t =>
        {
            var tie = Value(result, "BIELA_PILAR", t.Name) * 50 / 1.15;
            var need = direct ? 0 : n / 2 * (half - t.Side / 4) / (h - 0.06);
            return tie < need * (1 - 1e-9) ? new[] { $"pilar {ap:0.00} x {bp:0.00}, {t.Name}: {tie:0.0} de {need:0.0} kN" } : [];
        }).ToArray();
    });

    [Fact]
    public void Associada_a_tensao_vem_da_resultante_dos_dois_pilares() => Each(r =>
    {
        var (a, b, rotation, span) = (Between(r, 3, 6), Between(r, 1.2, 2.5), Between(r, -3, 3), Between(r, 1.5, 3));
        // Os pilares seguem a direção a ou −a, com um desvio pequeno.
        var direction = rotation + (r.Next(2) == 0 ? 0 : Math.PI) + Around(r, 0.05);
        (double X, double Y) p1 = (Between(r, -5, 5), Between(r, -5, 5));
        var p2 = (X: p1.X + span * Math.Cos(direction), Y: p1.Y + span * Math.Sin(direction));
        var f = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.3, 0.3), new(2, 0.4, 0.3)], a, b, 0.7, 0.05, 30_000)
        {
            Rotation = rotation, SoilPressure = 300, FillHeight = 0,
            OffsetX = span / 2 * Math.Cos(direction) + Around(r, 0.15), OffsetY = span / 2 * Math.Sin(direction) + Around(r, 0.15),
        };
        var (l1, l2) = (Loads(r, Between(r, 100, 900)), Loads(r, Between(r, 100, 900)));
        var result = FoundationDesigner.Check(f, n => n == 1 ? l1 : l2, n => n == 1 ? p1 : p2);

        var (n, mx, my) = Resultant(f, [(l1[0], p1.X, p1.Y), (l2[0], p2.X, p2.Y)], (p1.X + f.OffsetX, p1.Y + f.OffsetY));
        var (ma, mb) = ToAxes(f, mx, my);
        var errors = new List<string>();
        var expected = (SpreadFooting.SoilPressureBiaxial(n + 25 * a * b * f.H, ma, mb, a, b)?.Max ?? double.PositiveInfinity) / 300;
        var u = result.Checks.Single(c => c.Id == "SOLO").Utilization;
        if (!Close(u, expected))
            errors.Add($"solo {u:0.0000}, por fora {expected:0.0000}");

        // Viga invertida no ELU: o equilíbrio nas seções junto aos pilares, com a pressão ao longo de a integrada por fora.
        var beam = result.Checks.Single(c => c.Id == "VIGA_ASSOCIADA");
        var md = beam.Trail.Symbols.Single(s => s.Name == "Md+").Value;
        var (nd, mxd, myd) = Resultant(f, [(l1[1], p1.X, p1.Y), (l2[1], p2.X, p2.Y)], (p1.X + f.OffsetX, p1.Y + f.OffsetY));
        var e = ToAxes(f, mxd, myd).A / nd;
        if (double.IsFinite(md) && Math.Abs(e) < a / 6)
            foreach (var p in new[] { p1, p2 })
            {
                var s = ToAxes(f, p.X - p1.X - f.OffsetX, p.Y - p1.Y - f.OffsetY).A;
                var side = Math.Sign(s);
                var overhang = a / 2 - side * s;
                double Pressure(double x) => nd / a * (1 + 12 * e * x / (a * a));
                // Balanço da ponta até o eixo do pilar: trapézio.
                var (q0, q1) = (Pressure(s), Pressure(side * a / 2));
                var m = overhang * overhang * (q0 + 2 * q1) / 6;
                if (md < m * (1 - 1e-3))
                    errors.Add($"Md+ {md:0.0} abaixo do balanço {m:0.0} kN·m");
            }

        return errors;
    });

    [Fact]
    public void Divisa_a_tensao_vem_da_alavanca_e_do_momento_transversal() => Each(r =>
    {
        var (a, b, rotation, span) = (Between(r, 1, 2), Between(r, 1.2, 2.5), Between(r, -3, 3), Between(r, 3.5, 6));
        var (ap, bp, gap) = (Between(r, 0.2, 0.5), Between(r, 0.2, 0.5), r.Next(2) == 0 ? 0 : 0.05);
        var e = a / 2 - ap / 2 - gap;
        var across = Around(r, 0.1);
        var (c, s) = (Math.Cos(rotation), Math.Sin(rotation));
        var f = new Foundation(1, FoundationKind.EdgeFooting, [new(1, ap, bp)], a, b, 0.6, 0.05, 30_000)
        {
            Rotation = rotation, SoilPressure = 300, FillHeight = 0, LeverNode = 2,
            OffsetX = e * c - across * s, OffsetY = e * s + across * c,
        };
        var loads = Loads(r, Between(r, 100, 700));
        var result = FoundationDesigner.Check(f, _ => loads, n => n == 1 ? (0, 0) : (span * c, span * s));

        // Momentos em torno do pilar interno: R1·(ℓ − e) = N·ℓ + |M|; o que a viga puxa passa pela linha dos pilares.
        var l = loads[0];
        var r1 = (l.N * span + Math.Abs(l.Ma + l.Ha * f.H)) / (span - e);
        var m = l.Mb + l.Hb * f.H - r1 * across;
        var expected = (SpreadFooting.SoilPressureBiaxial(r1 + 25 * a * b * f.H, 0, m, a, b)?.Max ?? double.PositiveInfinity) / 300;
        var u = result.Checks.Single(k => k.Id == "SOLO").Utilization;
        return Close(u, expected) ? [] : [$"solo {u:0.0000}, por fora {expected:0.0000}"];
    });
}
