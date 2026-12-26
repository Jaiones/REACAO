using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Sorteio de lajes lisas protendidas de um vão com balanços: a soma dos momentos das faixas fecha com a estática (o
// hiperestático dos cabos é zero, porque os pilares são rotulados no topo) e a mesma obra girada, espelhada, com o contorno
// começando noutro canto ou no sentido horário, ou com os cabos puxados da outra ponta sem atrito, dá as mesmas linhas.
// REACAO_SEMENTES e REACAO_PRIMEIRA aumentam a busca fora do CI.
public sealed class PrestressedSlabPropertyTests
{
    private static readonly Material C35 = new("C35", 29e6, 25, 12e6) { Kind = MaterialKind.CastInPlaceConcrete };

    public static TheoryData<int> Seeds()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 3;
        var first = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 0;
        return [.. Enumerable.Range(first, count)];
    }

    private sealed record Cable(bool AlongX, double At, double Force, double Sag, double Area);

    /// <param name="Cut">Canto cortado (m), que troca a malha regular pela de triângulos; 0 = retângulo.</param>
    private sealed record Case(double Ax, double Lx, double Ay, double Ly, double H, double Q, double Losses, bool Bonded, double Mesh, double Cut, Cable[] Cables)
    {
        public double Wx => Lx + 2 * Ax;
        public double Wy => Ly + 2 * Ay;
    }

    private static Case Draw(int seed)
    {
        var r = new Random(seed);
        double Of(double min, double max, double step) => Math.Round(min + step * r.Next((int)Math.Round((max - min) / step) + 1), 3);
        var (ax, ay, lx, ly) = (Of(0.5, 1.5, 0.5), Of(0.5, 1.5, 0.5), Of(6, 9, 1), Of(6, 9, 1));
        var h = Of(0.18, 0.26, 0.02);
        var (inX, inY) = r.Next(3) switch { 0 => (true, false), 1 => (true, true), _ => (true, true) };
        var cables = new List<Cable>();
        foreach (var alongX in new[] { true, false })
        {
            if (alongX ? !inX : !inY)
                continue;
            var width = alongX ? ly + 2 * ay : lx + 2 * ax;
            for (var at = 0.5; at < width; at += 1)
                cables.Add(new(alongX, at, Of(100, 350, 50), Of(0.02, 0.06, 0.01), 1e-4 * Of(1, 3, 0.5)));
        }

        return new(ax, lx, ay, ly, h, Of(2, 8, 1), Of(0, 0.2, 0.05), r.Next(2) == 0, r.Next(2) == 0 ? 0.5 : 0.25, r.Next(3) == 0 ? 0.5 : 0, [.. cables]);
    }

    private sealed record Variant(string Name, (double Xx, double Xy, double Yx, double Yy) T, int Start = 0, bool Clockwise = false, bool Reversed = false);

    private static readonly Variant[] Variants =
    [
        new("como desenhada", (1, 0, 0, 1)),
        new("girada 90°", (0, 1, -1, 0)),
        new("girada 30°", (Math.Cos(Math.PI / 6), 0.5, -0.5, Math.Cos(Math.PI / 6))),
        new("espelhada em x", (-1, 0, 0, 1)),
        new("girada 180°", (-1, 0, 0, -1)),
        new("contorno noutro canto", (1, 0, 0, 1), Start: 1),
        new("contorno horário", (1, 0, 0, 1), Clockwise: true),
        new("cabos da outra ponta", (1, 0, 0, 1), Reversed: true),
    ];

    private static ModelDocument Build(Case c, Variant v)
    {
        // Origem no centro: as faixas comparam por |posição| com sinal da transformação.
        Vector3 P(double x, double y, double z = 0) => (X: x - c.Wx / 2, Y: y - c.Wy / 2) is var p
            ? new(p.X * v.T.Xx + p.Y * v.T.Yx, p.X * v.T.Xy + p.Y * v.T.Yy, z) : default;
        var m = new StructuralModel();
        var id = 1;
        foreach (var x in new[] { c.Ax, c.Ax + c.Lx })
        foreach (var y in new[] { c.Ay, c.Ay + c.Ly })
        {
            var (a, b) = (P(x, y, -3), P(x, y));
            var (foot, head) = (m.AddNode(id++, a.X, a.Y, -3), m.AddNode(id++, b.X, b.Y, 0));
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(id, foot, head, new Section("Ret 40x40", 0.16, 2.13e-3, 2.13e-3, 3.6e-3) { Bounds = new SectionBounds(-0.2, 0.2, -0.2, 0.2) }, C35)
            {
                Design = new MemberDesign { Role = MemberRole.Column },
                ConnectionAtEnd = new EndConnection(My: 0, Mz: 0),
            });
        }

        List<Vector3> outline = c.Cut > 0
            ? [P(0, 0), P(c.Wx, 0), P(c.Wx, c.Wy - c.Cut), P(c.Wx - c.Cut, c.Wy), P(0, c.Wy)]
            : [P(0, 0), P(c.Wx, 0), P(c.Wx, c.Wy), P(0, c.Wy)];
        outline = [.. outline.Skip(v.Start), .. outline.Take(v.Start)];
        var up = v.T.Xx * v.T.Yy - v.T.Xy * v.T.Yx > 0;
        if (up == v.Clockwise)
        {
            outline.Reverse();
            up = !up;
        }

        var sign = v.Clockwise ? -1.0 : 1.0;
        var tendons = c.Cables.Select((k, i) =>
        {
            var length = k.AlongX ? c.Wx : c.Wy;
            var cut = (k.AlongX ? c.Wy : c.Wx) - k.At < c.Cut ? c.Cut - ((k.AlongX ? c.Wy : c.Wx) - k.At) : 0;
            var n = (int)Math.Round(length);
            var s = Enumerable.Range(0, n + 1).Select(j => j * (length - cut) / n).ToList();
            var path = s.Select(t => k.AlongX ? P(t, k.At) : P(k.At, t)).ToList();
            var ecc = s.Select(t => -sign * k.Sag * 4 * (t / s[^1]) * (1 - t / s[^1])).ToList();
            if (v.Reversed)
            {
                path.Reverse();
                ecc.Reverse();
            }

            return new SlabTendon($"C{i}", path, ecc, k.Force, "P") { Area = k.Area, LongTermLosses = c.Losses, Bonded = c.Bonded };
        }).ToList();
        m.SetPlate(new Plate(1, outline, c.H, C35, c.Mesh) 
        {
            Tendons = tendons,
            // Girada, a direção das barras gira junto; nas outras fica nula, e o x é o global mesmo com o contorno começando em y.
            LocalAxisX = v.T.Xy != 0 ? new Vector3(v.T.Xx, v.T.Xy, 0) : null,
        });
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        g.Add(new PlatePressure(1, -c.Q, ShellLoadDirection.GlobalZ));
        var p = m.AddLoadCase(new LoadCase("P"));
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4), (p, 1.2)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("CF", [(g, 1), (p, 1)]) { Kind = CombinationKind.ServiceFrequent });
        m.AddCombination(new LoadCombination("CQP", [(g, 1), (p, 1)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        return ModelBridge.FromModel(m);
    }

    private sealed record Line(string Key, double Value);

    // Linhas no referencial da obra original: direção e faixa voltam pela transformação inversa.
    private static (List<Line> Lines, IReadOnlyList<PrestressedUltimateRow> Ultimate) Check(Case c, Variant v)
    {
        var document = Build(c, v);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        var m = ModelBridge.ToModel(document);
        Assert.Empty(set.Messages.Where(x => x.Text.Contains("cabo", StringComparison.OrdinalIgnoreCase)).Select(x => x.Text));
        string Band(char d, double from, double to)
        {
            // Coordenada transversal: y nas linhas de x e vice-versa.
            var (tx, ty) = d == 'x' ? (v.T.Yx, v.T.Yy) : (v.T.Xx, v.T.Xy);
            var s = Math.Abs(tx) > 1e-9 ? tx : ty;
            var (a, b) = s > 0 ? (from, to) : (-to, -from);
            return $"{d} {a:0.00} a {b:0.00}";
        }

        var ultimate = SlabChecks.PrestressedUltimate(m, set);
        List<Line> lines = [];
        foreach (var r in ultimate)
        {
            var key = $"ELU {Band(r.Direction, r.From, r.To)} {(r.Top ? "sup" : "inf")}";
            lines.AddRange([new($"{key} Md", r.Md), new($"{key} Ap", r.Ap * 1e6), new($"{key} As", r.Result.As * 1e6)]);
        }

        foreach (var r in SlabChecks.Prestressed(m, set))
            lines.Add(new($"tensão {r.Combination} {r.Check.Situation}", r.Check.Utilization * 100));
        foreach (var r in SlabChecks.PrestressedDeflection(m, set))
            lines.Add(new($"flecha {r.Combination}", r.Deflection * 1e4));
        return ([.. lines.OrderBy(l => l.Key, StringComparer.Ordinal)], ultimate);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Strip_moments_add_up_to_statics_and_do_not_depend_on_how_the_slab_was_drawn(int seed)
    {
        var c = Draw(seed);
        var (reference, ultimate) = Check(c, Variants[0]);
        var wrong = new List<string>();

        // Estática: no meio do vão, em cada direção, a soma das faixas é o momento da carga (o cabo não dá hiperestático).
        var w = 1.4 * (25 * c.H + c.Q);
        foreach (var direction in new[] { 'x', 'y' })
        {
            var (a, l, b) = direction == 'x' ? (c.Ax, c.Lx, c.Wy) : (c.Ay, c.Ly, c.Wx);
            var expected = w * b * (l * l / 8 - a * a / 2);
            var rows = ultimate.Where(r => r.Direction == direction && !r.Top).ToList();
            var sum = rows.Sum(r => r.Md);
            if (Math.Abs(sum - expected) > 0.08 * expected)
                wrong.Add($"{direction}: soma das faixas {sum:0.0} kN·m, estática {expected:0.0}");
            // Armadura: seção inteira, com a passiva e os cabos das faixas, resiste ao momento da estática.
            if (rows.Sum(r => r.Width) < 0.98 * (b - c.Cut))
                wrong.Add($"{direction}: faixas somam {rows.Sum(r => r.Width):0.00} m de {b:0.00}");
        }

        // Com a malha de triângulos cada desenho tem a sua malha: só a estática se compara.
        foreach (var v in c.Cut > 0 ? [] : Variants.Skip(1))
        {
            var (lines, _) = Check(c, v);
            if (!lines.Select(x => x.Key).SequenceEqual(reference.Select(x => x.Key)))
            {
                wrong.Add($"{v.Name}: linhas diferentes: {string.Join("; ", lines.Select(x => x.Key).Except(reference.Select(x => x.Key)).Take(3))} | faltam {string.Join("; ", reference.Select(x => x.Key).Except(lines.Select(x => x.Key)).Take(3))}");
                continue;
            }

            foreach (var (a, b) in reference.Zip(lines))
                if (Math.Abs(a.Value - b.Value) > 0.5 + 0.02 * Math.Abs(a.Value))
                    wrong.Add($"{v.Name}: {a.Key} = {b.Value:0.##}, era {a.Value:0.##}");
        }

        Assert.True(wrong.Count == 0, $"semente {seed} (canto {c.Cut}, malha {c.Mesh}, cabos em y: {c.Cables.Any(k => !k.AlongX)}): {string.Join(" || ", wrong.Take(6))}");
    }
}
