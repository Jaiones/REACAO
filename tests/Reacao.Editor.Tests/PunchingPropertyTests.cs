using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

// Sorteio de lajes sem vigas: a mesma obra girada, espelhada, com o pilar girado na barra ou lançado de cima para baixo dá a
// mesma armadura e a mesma punção, e a borda livre junto do pilar conta mesmo com o nó para dentro da laje.
// REACAO_SEMENTES e REACAO_PRIMEIRA aumentam a busca fora do CI.
public sealed class PunchingPropertyTests
{
    private static readonly Material C30 = new("C30", 26_838_405, 25, 26_838_405 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    public static TheoryData<int> Seeds()
    {
        var count = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 3;
        var first = int.TryParse(Environment.GetEnvironmentVariable("REACAO_PRIMEIRA"), out var f) ? f : 1;
        return [.. Enumerable.Range(first, count)];
    }

    private sealed record Column(double X, double Y, double Cx, double Cy, double Fx, double Fy);

    private sealed record Case(double Lx, double Ly, double H, double Q, Column[] Columns, (double X0, double Y0, double X1, double Y1)? Opening);

    private static Case Draw(int seed)
    {
        var r = new Random(seed);
        double Cm(double min, double max) => Math.Round(min + (max - min) * r.NextDouble(), 2);
        var (lx, ly) = (Cm(5, 8), Cm(5, 8));
        double Inset() => r.Next(2) == 0 ? 0 : Cm(0.1, 0.3);
        Column At(double x, double y) => new(x, y, Cm(0.2, 0.7), Cm(0.2, 0.7), Cm(-10, 10), Cm(-10, 10));
        var (cx, cy) = (Math.Round(lx / 2, 2), Math.Round(ly / 2, 2));
        Column[] columns = [At(Inset(), Inset()), At(lx, Inset()), At(lx, ly), At(Inset(), ly), At(cx, 0), At(0, cy), At(cx, cy)];
        return new(lx, ly, Cm(0.16, 0.25), Cm(4, 9), columns, r.Next(2) == 0 ? null : (cx + 0.5, cy + 0.2, cx + 0.9, cy + 0.8));
    }

    // Matriz da planta (giro ou espelho), pilar com as medidas trocadas por giro da barra e lançado de cima para baixo.
    private static StructuralModel Build(Case c, (double Xx, double Xy, double Yx, double Yy) t, double angle, bool rolled, bool down)
    {
        Vector3 P(double x, double y, double z = 0) => new(x * t.Xx + y * t.Yx, x * t.Xy + y * t.Yy, z);
        List<Vector3> Rect(double x0, double y0, double x1, double y1) => [P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1)];
        var m = new StructuralModel();
        m.SetPlate(new Plate(1, Rect(0, 0, c.Lx, c.Ly), c.H, C30, 0.5)
        {
            LocalAxisX = P(1, 0),
            Openings = c.Opening is { } o ? [Rect(o.X0, o.Y0, o.X1, o.Y1)] : [],
        });
        var q = new LoadCase("Q");
        q.Add(new PlatePressure(1, t.Xx * t.Yy - t.Xy * t.Yx > 0 ? -c.Q : c.Q));
        var id = 0;
        foreach (var k in c.Columns)
        {
            id++;
            var (top, foot) = (P(k.X, k.Y), P(k.X, k.Y, -3));
            var (a, b) = (m.AddNode(id, top.X, top.Y, 0), m.AddNode(100 + id, foot.X, foot.Y, -3));
            m.AddSupport(new Support(b, [true, true, true, true, true, true]));
            // Com giro zero o y local da barra vertical é o Y global: a largura (y) recebe Cy. Girada 90°, recebe Cx.
            var (w, h) = rolled ? (k.Cx, k.Cy) : (k.Cy, k.Cx);
            var section = new Section($"{w}x{h}", w * h, w * h * h * h / 12, h * w * w * w / 12, 0.2 * Math.Pow(Math.Min(w, h), 3) * Math.Max(w, h))
            { Bounds = new SectionBounds(-w / 2, w / 2, -h / 2, h / 2) };
            // Descendo, o eixo x da barra aponta para baixo e o mesmo giro na planta troca de sinal.
            var roll = (angle + (rolled ? Math.PI / 2 : 0)) * (down ? -1 : 1);
            m.AddMember(new Member(id, down ? a : b, down ? b : a, section, C30) { RollAngle = roll, Design = new MemberDesign { Role = MemberRole.Column } });
            var f = P(k.Fx, k.Fy);
            q.Add(new NodalLoad(a, f.X, f.Y, 0));
        }

        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        return m;
    }

    private static (IReadOnlyList<PunchingRow> Rows, SlabFlexureRow Slab) Check(StructuralModel m)
    {
        // Pelo documento, como na tela: a laje desenhada no sentido horário (a espelhada) entra virada para cima.
        var document = ModelBridge.FromModel(m);
        m = ModelBridge.ToModel(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        Assert.NotNull(set.States.Single(s => s.Name == "ELU").State);
        return (SlabChecks.PunchingChecks(m, set), Assert.Single(SlabChecks.Flexure(m, set)));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void The_same_slab_turned_or_mirrored_gives_the_same_steel_and_punching(int seed)
    {
        var c = Draw(seed);
        var (rows, slab) = Check(Build(c, (1, 0, 0, 1), 0, false, false));
        Assert.Equal(c.Columns.Length, rows.Count);
        Assert.All(rows, x => Assert.Null(x.Error));
        Assert.All(rows.Take(4), x => Assert.Equal(PunchingPosition.Corner, x.Position));
        Assert.All(rows.Skip(4).Take(2), x => Assert.Equal(PunchingPosition.Edge, x.Position));
        Assert.Equal(PunchingPosition.Interior, rows[6].Position);

        var (cos, sin) = (Math.Cos(0.6), Math.Sin(0.6));
        foreach (var (name, model) in new (string, StructuralModel)[]
        {
            ("pilar girado na barra", Build(c, (1, 0, 0, 1), 0, true, false)),
            ("pilar lançado para baixo", Build(c, (1, 0, 0, 1), 0, false, true)),
            ("obra girada 90°", Build(c, (0, 1, -1, 0), Math.PI / 2, false, false)),
            ("obra girada 0,6 rad", Build(c, (cos, sin, -sin, cos), 0.6, true, true)),
            ("obra espelhada", Build(c, (-1, 0, 0, 1), 0, false, false)),
        })
        {
            var (other, plate) = Check(model);
            void Same(string what, double a, double b) =>
                Assert.True(Math.Abs(a - b) <= 2e-3 * Math.Max(Math.Abs(a), 1e-9), $"semente {seed}, {name}, {what}: {a} contra {b}");
            Same("As inferior x", slab.AsBottomX, plate.AsBottomX);
            Same("As inferior y", slab.AsBottomY, plate.AsBottomY);
            Same("As superior x", slab.AsTopX, plate.AsTopX);
            Same("As superior y", slab.AsTopY, plate.AsTopY);
            foreach (var (a, b) in rows.Zip(other))
            {
                Assert.Equal(a.Position, b.Position);
                Assert.Equal(a.Case, b.Case);
                Same($"pilar {a.Column} força", a.Fsd, b.Fsd);
                Same($"pilar {a.Column} τSd", a.Result.TauSdC1, b.Result.TauSdC1);
                Same($"pilar {a.Column} aproveitamento", a.Utilization, b.Utilization);
            }
        }
    }

    // Pilar de borda retangular, conferido pela conta da norma chamada à mão: C1 é o lado perpendicular à borda livre.
    [Theory]
    [InlineData(5)] // borda y = 0
    [InlineData(6)] // borda x = 0
    public void An_edge_column_uses_the_side_across_the_free_edge(int column)
    {
        var c = new Case(6, 5, 0.2, 6, [new(0, 0, .3, .3, 0, 0), new(6, 0, .3, .3, 0, 0), new(6, 5, .3, .3, 0, 0), new(0, 5, .3, .3, 0, 0),
            new(3, 0, 0.25, 0.7, 0, 0), new(0, 2.5, 0.25, 0.7, 0, 0)], null);
        var row = Check(Build(c, (1, 0, 0, 1), 0, false, false)).Rows.Single(r => r.Column == column);
        var d = 0.2 - ConcreteCriteria.Default.NominalCover(ConcreteKind.Reinforced, CoverElement.Slab) - 0.005;
        // Msd1 da linha é no plano da largura (Y global) e Msd2 no da altura (X global).
        var expected = column == 5
            ? Punching.Edge(0.7, 0.25, d, d - 0.01, 0.001, 0.001, row.Fsd, new ConcreteDesignParameters(30), row.Msd1, row.Msd2)
            : Punching.Edge(0.25, 0.7, d, d - 0.01, 0.001, 0.001, row.Fsd, new ConcreteDesignParameters(30), row.Msd2, row.Msd1);
        Assert.Equal(expected.TauSdC1, row.Result.TauSdC1, 6);
    }
}
