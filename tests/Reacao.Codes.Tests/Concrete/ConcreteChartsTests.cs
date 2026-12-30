using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.Codes.Tests.Concrete;

// Curvas da tela do concreto contra soluções fechadas: As da viga biapoiada pelo equilíbrio da seção retangular (NBR 6118:2023,
// 17.2.2; Carvalho e Figueiredo Filho, Cálculo e detalhamento de estruturas usuais de concreto armado, cap. 4) sob M = q·x·(L − x)/2
// decalado de aℓ (18.3.2.3), e a envoltória do pilar pelos limites de normal pura e pelo próprio aproveitamento.
public class ConcreteChartsTests
{
    private sealed class Forces(SectionForces[] stations) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("ELU", true)];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) => stations;
    }

    private static StructuralModel Model(double b, double h, double length, MemberRole role)
    {
        var m = new StructuralModel();
        var column = role == MemberRole.Column;
        m.AddMember(new Member(1, m.AddNode(1, 0, 0, 0), m.AddNode(2, column ? 0 : length, 0, column ? length : 0),
            new RectangleSection(b, h).ToCoreSection(), Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial()) { Design = new MemberDesign { Role = role } });
        return m;
    }

    [Fact]
    public void Beam_need_follows_the_shifted_parabola_and_the_bars_cover_it()
    {
        const double q = 40, l = 6;
        double M(double x) => q * x * (l - x) / 2;
        var forces = new Forces([.. Enumerable.Range(0, 121).Select(i => l * i / 120).Select(x => new SectionForces(x, 0, 0, q * (l / 2 - x), 0, M(x), 0))]);
        var model = Model(0.20, 0.50, l, MemberRole.Beam);
        var chart = ConcreteMemberDesigner.SteelAlong(model, 1, forces)!;
        var detail = ConcreteMemberDesigner.DetailBeam(model, 1, forces)!;

        var (fcd, fyd) = (30_000 / 1.4, 500_000 / 1.15);
        var d = 0.50 - detail.Cover - detail.Stirrups.Diameter - detail.Bottom.Diameter / 2;
        double As(double md)
        {
            var x = 1.25 * d * (1 - Math.Sqrt(1 - md / (0.425 * 0.20 * d * d * fcd)));
            return md / (fyd * (d - 0.4 * x));
        }

        Assert.Equal(201, chart.Points.Count);
        foreach (var p in chart.Points)
        {
            var at = p.X < l / 2 ? Math.Min(l / 2, p.X + detail.Result.Shift) : Math.Max(l / 2, p.X - detail.Result.Shift);
            Assert.Equal(As(M(at)), p.NeedBottom, As(M(l / 2)) * 1e-3); // estações a cada 5 cm: corda da parábola
            Assert.True(p.HaveBottom >= p.NeedBottom, $"x = {p.X}");
        }

        // No meio do vão todas as barras estão ancoradas.
        Assert.Equal(detail.Bottom.Area, chart.Points[100].HaveBottom, 1e-9);
    }

    // Combinações de N de 100 a 900 kN com momentos em todas as direções.
    private sealed class ManyForces : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [.. Enumerable.Range(0, 60).Select(i => new DesignCombination($"ELU {i}", true))];
        public IReadOnlyList<SectionForces> Stations(int memberId, string combination)
        {
            var i = int.Parse(combination[4..], System.Globalization.CultureInfo.InvariantCulture);
            var (n, my, mz) = (-100 - 800 * (i * 37 % 60) / 59.0, 40 * Math.Cos(i), 15 * Math.Sin(i));
            return [new(0, n, 0, 0, 0, my, mz), new(3, n, 0, 0, 0, -my / 2, -mz / 2)];
        }
    }

    [Fact]
    public void Only_the_combinations_that_may_govern_give_the_same_worst_as_all_of_them()
    {
        var (model, forces) = (Model(0.20, 0.40, 3, MemberRole.Column), new ManyForces());
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        var all = ConcreteMemberDesigner.InteractionOf(model, 1, detail)!.Points;
        var few = ConcreteMemberDesigner.InteractionOf(model, 1, detail, worstOnly: true)!.Points;

        Assert.Equal(all[0], few[0]);
        Assert.Equal(all.Where(p => p.Combination == all[0].Combination), few.Where(p => p.Combination == all[0].Combination));
        Assert.True(few.Count < all.Count / 2, $"{few.Count} de {all.Count}");
    }

    [Fact]
    public void Column_points_are_inside_the_contour_exactly_when_the_utilization_is_below_one()
    {
        var model = Model(0.20, 0.40, 3, MemberRole.Column);
        var forces = new Forces([new(0, -600, 0, 0, 0, 45, 12), new(3, -600, 0, 0, 0, -40, -10)]);
        var detail = ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        var found = ConcreteMemberDesigner.InteractionOf(model, 1, detail)!;

        Assert.NotEmpty(found.Points);
        Assert.Contains(found.Points, p => p.Minimum);
        Assert.Equal(found.Points.Max(p => p.Utilization), found.Points[0].Utilization);
        foreach (var p in found.Points)
        {
            Assert.Equal(600, p.Nd, 1e-6);
            Assert.True(p.Utilization <= 1);
            Assert.True(Inside(found.Contour(p.Nd), p.My, p.Mz));
            // Levado além da resistência, o mesmo ponto sai do contorno.
            Assert.False(Inside(found.Contour(p.Nd), 1.02 * p.My / p.Utilization, 1.02 * p.Mz / p.Utilization));
        }

        // Tração pura: só o aço, As·fyd.
        var cut = found.AxialCut(45, 12);
        Assert.Equal(-detail.Bars.Area * 500_000 / 1.15, cut[0].N, 1e-3);
        Assert.Equal((0, 0), (cut[0].M, cut[^1].M));
    }

    private static bool Inside(IReadOnlyList<(double My, double Mz)> polygon, double y, double z)
    {
        var inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            if (polygon[i].Mz > z != polygon[j].Mz > z
                && y < (polygon[j].My - polygon[i].My) * (z - polygon[i].Mz) / (polygon[j].Mz - polygon[i].Mz) + polygon[i].My)
                inside = !inside;
        return inside;
    }
}
