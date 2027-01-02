using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Interop.Tests;

/// <summary>
/// Lançamento inicial de pilares e vigas pelos eixos das paredes (pedido do coordenador, 25/12). Geometria pura, conferida
/// à mão: não há fonte de livro, porque não é cálculo de engenharia (nada é dimensionado).
/// </summary>
public class IfcStructureLayoutTests
{
    [Fact]
    public void Sample_walls_give_their_axes_without_the_door()
    {
        var plan = IfcPlanCut.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc")));
        Assert.NotEmpty(plan.Walls);
        Assert.All(plan.Walls, w => Assert.Equal(0.2, w.Thickness, 6));
        // A parede do térreo tem 4 m de perfil; a porta não encurta o eixo.
        Assert.Contains(plan.Walls, w => Math.Abs(w.Length - 4.0) < 1e-6);
        Assert.All(plan.Walls, w => Assert.Contains(plan.Lines, l => l.Layer == IfcPlan.Layer(w.Storey, IfcPlan.AxesLayer)));
    }

    /// <summary>
    /// Sala 6 × 4 m com parede no meio (paredes de 20 cm que param na face das outras) no térreo, e uma parede reta de 12 m
    /// no último pavimento: pilares nos cantos e no encontro em T, prumada dos pilares de baixo, vão máximo de 5 m, topo no pavimento de cima
    /// ou 3 m acima do último.
    /// </summary>
    [Fact]
    public void Columns_go_on_corners_junctions_and_long_spans()
    {
        var ground = new[] { (0.0, 0.0, 6.0, 0.0), (0, 4, 6, 4), (0, 0.1, 0, 3.9), (6, 0.1, 6, 3.9), (3, 0.1, 3, 3.9) }
            .Select(w => new IfcPlanWall("Térreo", null, w.Item1, w.Item2, w.Item3, w.Item4, 0.2));
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0), new IfcPlanStorey("Pavimento 1", 3)], [], [])
        {
            Walls = [.. ground, new IfcPlanWall("Pavimento 1", null, 0, 0, 12, 0, 0.15)],
        };

        var layout = IfcStructureLayout.Propose(plan);

        var below = layout.Columns.Where(c => c.Storey == "Térreo").Select(c => (Math.Round(c.X, 6), Math.Round(c.Y, 6))).Order().ToList();
        // Os dois últimos descem do pavimento de cima, que não teria nada embaixo deles.
        Assert.Equal([(0, 0), (0, 4), (3, 0), (3, 4), (6, 0), (6, 4), (9, 0), (12, 0)], below);
        // os que descem atravessam o nível de 3 m sem viga chegando: uma barra só, de 0 a 6 m
        Assert.All(layout.Columns.Where(c => c.Storey == "Térreo"), c => Assert.Equal((0.0, c.X > 7 ? 6.0 : 3.0), (c.Bottom, c.Top)));
        Assert.Equal(7, layout.Beams.Count(b => b.Storey == "Térreo"));
        Assert.All(layout.Beams.Where(b => b.Storey == "Térreo"), b => Assert.InRange(double.Hypot(b.X2 - b.X1, b.Y2 - b.Y1), 3.0 - 1e-9, 4.0 + 1e-9));

        var top = layout.Columns.Where(c => c.Storey == "Pavimento 1").OrderBy(c => c.X).ToList();
        // Os pilares de baixo em x = 0, 3 e 6 seguem na prumada; o resto (6 a 12 m) divide em dois vãos de 3 m, com os
        // pilares em 9 e 12 vindo inteiros do térreo.
        Assert.Equal([0, 3, 6], top.Select(c => Math.Round(c.X, 6)));
        Assert.All(top, c => Assert.Equal((3.0, 6.0), (c.Bottom, c.Top)));
        Assert.Equal(4, layout.Beams.Count(b => b.Storey == "Pavimento 1"));
        Assert.Equal(2, layout.Warnings.Count(w => w.Contains("não tem pilar nem viga embaixo: a proposta desce o pilar até o Térreo", StringComparison.Ordinal))); // x = 9 e 12
        Assert.Contains(layout.Columns, c => c.Storey == "Térreo" && Math.Abs(c.X - 12) < 1e-9 && c.Top == 6);

        Assert.Empty(IfcStructureLayout.Propose(plan, storeys: ["Outro"]).Columns);

        // Dois panos de 3 × 4 m no térreo; a parede solta de cima não fecha pano.
        var ground2 = layout.Slabs.Where(x => x.Storey == "Térreo").ToList();
        Assert.Equal(2, ground2.Count);
        Assert.All(ground2, x => Assert.Equal((3.0, 4.0, 3.0), (Math.Round(x.ShortSpan, 6), Math.Round(x.LongSpan, 6), x.Z)));
        Assert.DoesNotContain(layout.Slabs, x => x.Storey == "Pavimento 1");
    }

    /// <summary>
    /// Parede com um desvio de 0,5° no meio, onde chega outra de lado (Esplanades, paredes a 0,1° e 0,7°): o nó sem pilar ia
    /// para o encontro dos eixos e a linha de vigas saía torta, e o detalhamento não a trata como contínua (as barras param no
    /// nó). O nó vai para a reta entre as pontas de fora. Geometria conferida à mão.
    /// </summary>
    [Fact]
    public void Almost_straight_beam_line_through_a_node_comes_out_straight()
    {
        var kink = (X: 4.0, Y: 4 * Math.Tan(0.5 * Math.PI / 180));
        var walls = new[] { (0.0, 0.0, kink.X, kink.Y), (kink.X, kink.Y, 8.0, 0.0), (kink.X, kink.Y, 4.0, 4.0), (0, 0, 0, 4), (8, 0, 8, 4), (0, 4, 8, 4) }
            .Select(w => new IfcPlanWall("Térreo", null, w.Item1, w.Item2, w.Item3, w.Item4, 0.2));
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [.. walls] };

        var layout = IfcStructureLayout.Propose(plan, maxSpan: 9, minColumnSpacing: 10);

        Assert.DoesNotContain(layout.Columns, c => Math.Abs(c.X - 4) < 0.05 && c.Y < 1);
        var line = layout.Beams.Where(b => Math.Max(Math.Abs(b.Y1), Math.Abs(b.Y2)) < 0.1).ToList();
        Assert.Equal(2, line.Count);
        Assert.All(line, b => Assert.Equal(0, b.Y1, 4));
        Assert.All(line, b => Assert.Equal(0, b.Y2, 4));
    }

    /// <summary>
    /// Duas salas encostadas com a parede do meio a 40 cm da ponta da outra (Esplanades: parede de 53 cm com a de 20 cm a 32 cm
    /// do canto): os dois pilares deixavam entre eles um trecho de viga de 40 cm, viga-parede (ℓ/h &lt; 2, NBR 6118, 22.4.1) que
    /// reprova. Viram um só, no encontro em T, e a viga do outro chega nele.
    /// </summary>
    [Fact]
    public void Columns_closer_than_a_short_span_become_one()
    {
        var walls = new[] { (0.0, 0.0, 5.4, 0.0), (0, 0, 0, 4), (0, 4, 5, 4), (5, 0, 5, 4), (5.4, 0, 5.4, -4), (5.4, -4, 0, -4), (0, -4, 0, 0) }
            .Select(w => new IfcPlanWall("Térreo", null, w.Item1, w.Item2, w.Item3, w.Item4, 0.2));
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [.. walls] };

        var layout = IfcStructureLayout.Propose(plan);

        var columns = layout.Columns.Select(c => (c.X, c.Y)).ToList();
        Assert.All(columns, c => Assert.DoesNotContain(columns, o => o != c && double.Hypot(o.X - c.X, o.Y - c.Y) < 0.55));
        Assert.Contains(columns, c => Math.Abs(c.X - 5) < 1e-6 && Math.Abs(c.Y) < 1e-6);
        Assert.DoesNotContain(layout.Beams, b => b.Length < 0.55);
        // a viga da parede de 4 m chega no pilar que ficou
        Assert.Contains(layout.Beams, b => (Math.Abs(b.X1 - 5) < 1e-6 && Math.Abs(b.Y1) < 1e-6 && Math.Abs(b.Y2 + 4) < 1e-6)
            || (Math.Abs(b.X2 - 5) < 1e-6 && Math.Abs(b.Y2) < 1e-6 && Math.Abs(b.Y1 + 4) < 1e-6));
        Assert.Contains(layout.Warnings, w => w.Contains("viraram um só", StringComparison.Ordinal));
    }

    /// <summary>
    /// Prumada: o pavimento de cima repete a sala com as paredes 20 cm deslocadas e tem uma parede a mais no meio do pano.
    /// Os pilares vão para os de baixo; o pilar novo que cai sobre a viga de baixo vira aviso. Pano de 8 × 7 m avisa o vão.
    /// </summary>
    [Fact]
    public void Upper_columns_follow_the_ones_below_and_warn_when_they_land_on_a_beam()
    {
        static IEnumerable<IfcPlanWall> Room(string storey, double dx, double w, double h) =>
            new[] { (0.0, 0.0, w, 0.0), (0, h, w, h), (0, 0.1, 0, h - 0.1), (w, 0.1, w, h - 0.1) }
                .Select(x => new IfcPlanWall(storey, null, x.Item1 + dx, x.Item2, x.Item3 + dx, x.Item4, 0.2));
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0), new IfcPlanStorey("Pavimento 1", 3)], [], [])
        {
            Walls = [.. Room("Térreo", 0, 4, 4), .. Room("Pavimento 1", 0.2, 4, 4), new IfcPlanWall("Pavimento 1", null, 2.2, 0.1, 2.2, 3.9, 0.15)],
        };

        // Com o desbaste padrão (2,5 m), o pilar do meio sai: a viga nova apoia na de cima, sem pilar sobre a viga de baixo.
        var thin = IfcStructureLayout.Propose(plan, maxSpan: 5);
        Assert.DoesNotContain(thin.Columns, c => c.Storey == "Pavimento 1" && Math.Abs(c.X - 2.2) < 1e-6);
        Assert.DoesNotContain(thin.Warnings, w => w.Contains("nasce sobre viga", StringComparison.Ordinal));

        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5, minColumnSpacing: 0);

        var up = layout.Columns.Where(c => c.Storey == "Pavimento 1").Select(c => (Math.Round(c.X, 6), Math.Round(c.Y, 6))).ToHashSet();
        Assert.Superset(new HashSet<(double, double)> { (0, 0), (4, 0), (0, 4), (4, 4) }, up.Where(p => p.Item1 is 0 or 4).ToHashSet());
        Assert.Contains((2.2, 0.0), up);
        Assert.Contains(layout.Warnings, w => w.Contains("(2,2; 0)", StringComparison.Ordinal) && w.Contains("nasce sobre viga", StringComparison.Ordinal));
        Assert.All(layout.Beams.Where(b => b.Storey == "Pavimento 1"), b => Assert.True(b.Length > 0.05));

        var big = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [.. Room("Térreo", 0, 8, 7)] };
        var wide = IfcStructureLayout.Propose(big, maxSpan: 10);
        Assert.Equal(7.0, Math.Round(Assert.Single(wide.Slabs).ShortSpan, 6));
        Assert.Contains(wide.Warnings, w => w.Contains("menor vão de 7 m", StringComparison.Ordinal));
    }

    /// <summary>
    /// Viga embutida: sala de 8 × 4 m com paredes de 2,8 m e uma porta (topo 2,1 m) de x = 3,6 a 4,6 na parede de baixo. A
    /// folga sobre a porta (0,7 m) limita o vão a 2,5 m (função de quem chama): a parede de baixo ganha pilares a cada 2 m, e o
    /// do meio, que cairia na porta, vai para 20 cm do batente mais perto (3,4 m). A parede de cima, sem abertura, fica nos 5 m.
    /// </summary>
    [Fact]
    public void Beams_fit_above_doors_and_extra_columns_avoid_the_openings()
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 8, 0, new IfcPlanOpening(3.6, 4.6, 2.1)), W(0, 4, 8, 4), W(0, 0.1, 0, 3.9), W(8, 0.1, 8, 3.9)],
        };
        double? asked = null;
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5, spanFor: c =>
        {
            if (!double.IsPositiveInfinity(c))
                asked = c;
            return double.IsPositiveInfinity(c) ? c : 2.5;
        });

        Assert.Equal(0.7, asked!.Value, 9);
        double[] Xs(double y) => [.. layout.Columns.Where(c => Math.Abs(c.Y - y) < 1e-6).Select(c => Math.Round(c.X, 6)).Order()];
        Assert.Equal([0, 2, 3.4, 6, 8], Xs(0));
        Assert.Equal([0, 4, 8], Xs(4));
        var bottom = layout.Beams.Where(b => b.Y1 == 0 && b.Y2 == 0).ToList();
        Assert.Equal(0.7, bottom.Single(b => Math.Min(b.X1, b.X2) == 3.4).Clearance, 9);
        Assert.True(double.IsPositiveInfinity(bottom.Single(b => Math.Min(b.X1, b.X2) == 0).Clearance));
    }

    /// <summary>
    /// Parede estrutural pela regra padrão: marcada LoadBearing entra; externa entra a partir de 14 cm (folha de fachada de 10 cm
    /// fica fora); interna entra pela espessura, mas, se o arquivo marca LoadBearing em alguma interna, a desmarcada sai e só a
    /// que não diz nada entra pela espessura.
    /// </summary>
    [Fact]
    public void Structural_walls_by_load_bearing_flag_and_thickness()
    {
        static IfcPlanWall W(double t, bool? lb, bool? ext) => new("Térreo", null, 0, 0, 4, 0, t) { LoadBearing = lb, IsExternal = ext };
        var marked = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [W(0.1, true, false)] };
        var rule = IfcStructureLayout.Structural(marked);
        Assert.True(rule(W(0.1, true, false)));
        Assert.False(rule(W(0.2, false, false)));
        Assert.True(rule(W(0.2, null, null)));
        Assert.False(rule(W(0.1, false, true)));
        Assert.True(rule(W(0.2, false, true)));
        Assert.False(rule(W(0.12, null, null)));

        var unmarked = IfcStructureLayout.Structural(new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [W(0.2, false, false)] });
        Assert.True(unmarked(W(0.2, false, false)));
        Assert.False(unmarked(W(0.1, false, false)));
    }

    /// <summary>
    /// Sala de 12 × 7 m (paredes de 20 cm) com vidro de x = 4 a 6 na fachada de baixo e duas divisórias de 10 cm: x = 6 (de
    /// ponta a ponta) e x = 3 (até a metade). Sem as divisórias o pano teria 7 m de menor vão: a de x = 6, a mais comprida
    /// dentro dele, volta a levar viga e os panos ficam com 6 m; a de x = 3 fica fora, como carga. O vão do vidro vira viga.
    /// </summary>
    [Fact]
    public void Partitions_come_back_only_for_wide_panels_and_facade_gaps_close()
    {
        static IfcPlanWall W(double x1, double y1, double x2, double y2, double t) => new("Térreo", null, x1, y1, x2, y2, t) { Height = 3 };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 4, 0, 0.2), W(6, 0, 12, 0, 0.2), W(0, 7, 12, 7, 0.2), W(0, 0.1, 0, 6.9, 0.2), W(12, 0.1, 12, 6.9, 0.2),
                W(6, 0.1, 6, 6.9, 0.1), W(3, 0.1, 3, 3, 0.1)],
        };

        var layout = IfcStructureLayout.Propose(plan);

        var out_ = Assert.Single(layout.Skipped);
        Assert.Equal(3, out_.X1, 9);
        Assert.Contains(layout.Warnings, w => w.Contains("vedação", StringComparison.Ordinal));
        Assert.Contains(layout.Beams, b => Math.Abs(b.X1 - 6) < 1e-6 && Math.Abs(b.X2 - 6) < 1e-6);
        Assert.Contains(layout.Beams, b => b.Y1 == 0 && b.Y2 == 0 && Math.Min(b.X1, b.X2) <= 4 + 1e-6 && Math.Max(b.X1, b.X2) >= 6 - 1e-6);
        Assert.Equal(2, layout.Slabs.Count);
        Assert.All(layout.Slabs, x => Assert.Equal(6, x.ShortSpan, 6));
    }

    /// <summary>
    /// Duas salas de 4 × 4 m separadas por 1 m (paredes de 20 cm): os cantos de dentro, (4; 0) e (5; 0), ficariam a 1 m um do
    /// outro. Sai um dos dois (e o par de cima, (4; 4) e (5; 4)): vira nó das vigas da sala. O metro entre as salas, na linha
    /// das fachadas, vira viga (vão de 1 m entre pontas de frente uma para a outra).
    /// </summary>
    [Fact]
    public void Columns_closer_than_one_and_a_half_meter_become_one()
    {
        static IEnumerable<IfcPlanWall> Room(double dx) =>
            new[] { (0.0, 0.0, 4.0, 0.0), (0, 4, 4, 4), (0, 0.1, 0, 3.9), (4, 0.1, 4, 3.9) }
                .Select(x => new IfcPlanWall("Térreo", null, x.Item1 + dx, x.Item2, x.Item3 + dx, x.Item4, 0.2) { Height = 3 });
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], []) { Walls = [.. Room(0), .. Room(5)] };

        var layout = IfcStructureLayout.Propose(plan);

        Assert.Equal(6, layout.Columns.Count);
        foreach (var y in new[] { 0.0, 4.0 })
            Assert.Single(layout.Columns, c => c.Y == y && c.X is 4 or 5);
        Assert.Equal(10, layout.Beams.Count);
    }

    /// <summary>
    /// Parede solta de 3 m (y = 0,5, de x = 5 a 8) com a ponta a 1,1 m do canto (4; 0) de uma sala 4 × 4: o pilar da ponta
    /// fica, senão a viga viraria balanço de 3 m. E duas paredes que chegam à de cima da sala, uma de cada lado, a 15 cm uma
    /// da outra (x = 2 e 2,15): os dois encontros viram um só, sem viga de 15 cm.
    /// </summary>
    [Fact]
    public void Long_beam_keeps_its_end_column_and_centimeter_beams_vanish()
    {
        static IfcPlanWall W(double x1, double y1, double x2, double y2) => new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 3 };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 4, 0), W(0, 4, 4, 4), W(0, 0.1, 0, 3.9), W(4, 0.1, 4, 3.9), W(5, 0.5, 8, 0.5), W(2, 4.1, 2, 6), W(2.15, 3.9, 2.15, 2)],
        };

        var layout = IfcStructureLayout.Propose(plan);

        Assert.Contains(layout.Columns, c => Math.Abs(c.X - 5) < 1e-6 && Math.Abs(c.Y - 0.5) < 1e-6);
        Assert.All(layout.Beams, b => Assert.True(b.Length >= 0.3, $"viga de {b.Length} m"));
        Assert.Single(layout.Beams.SelectMany(b => new[] { (b.X1, b.Y1), (b.X2, b.Y2) }).Where(p => p.Item2 == 4 && p.Item1 > 1.9 && p.Item1 < 2.3).Distinct());
    }

    /// <summary>
    /// Salão de 15 × 10 m só com as paredes de fora: o pano não tem parede dentro para virar viga, então entra a grade de
    /// vigas em linhas igualmente espaçadas até 5 m (x = 5 e 10, y = 5), com pilar nos cruzamentos e seis lajes de 5 × 5 m.
    /// </summary>
    [Fact]
    public void Open_hall_gets_a_grid_of_beams_and_columns()
    {
        static IfcPlanWall W(double x1, double y1, double x2, double y2) => new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 3 };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 15, 0), W(0, 10, 15, 10), W(0, 0.1, 0, 9.9), W(15, 0.1, 15, 9.9)],
        };

        var layout = IfcStructureLayout.Propose(plan);

        Assert.Contains(layout.Warnings, w => w.Contains("grade", StringComparison.Ordinal));
        Assert.Contains(layout.Columns, c => Math.Abs(c.X - 5) < 1e-6 && Math.Abs(c.Y - 5) < 1e-6);
        Assert.Contains(layout.Columns, c => Math.Abs(c.X - 10) < 1e-6 && Math.Abs(c.Y - 5) < 1e-6);
        Assert.Equal(6, layout.Slabs.Count);
        Assert.All(layout.Slabs, x => Assert.Equal(5, x.ShortSpan, 6));
    }

    /// <summary>
    /// Salão de 15 × 10 m com divisória de 10 cm em x = 5 e porta nela de y = 4,5 a 5,5: a divisória volta a levar viga (o
    /// pano de 15 × 10 passa de 6 m) e o resto, 10 × 10 m, ganha grade em x = 10 e y = 5. O cruzamento de y = 5 com a
    /// divisória cairia na porta: a linha anda para y = 5,75 (primeiro passo de 25 cm que sai do batente com 10 cm de folga).
    /// </summary>
    [Fact]
    public void Grid_lines_step_out_of_doors()
    {
        static IfcPlanWall W(double x1, double y1, double x2, double y2, double t = 0.2) => new("Térreo", null, x1, y1, x2, y2, t) { Height = 3 };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 15, 0), W(0, 10, 15, 10), W(0, 0.1, 0, 9.9), W(15, 0.1, 15, 9.9),
                W(5, 0.1, 5, 9.9, 0.1) with { Openings = [new IfcPlanOpening(4.4, 5.4, 2.1)] }],
        };

        var layout = IfcStructureLayout.Propose(plan);

        Assert.Contains(layout.Warnings, w => w.Contains("grade", StringComparison.Ordinal));
        Assert.DoesNotContain(layout.Columns, c => Math.Abs(c.X - 5) < 0.2 && c.Y > 4.4 && c.Y < 5.6);
        Assert.Contains(layout.Columns, c => Math.Abs(c.X - 10) < 1e-6 && Math.Abs(c.Y - 5.75) < 1e-6);
    }

    /// <summary>
    /// Mesmo salão do teste da porta, com a divisória em x = 5 de vidro pelo tipo ("Storefront") e sem aberturas: ela não leva
    /// viga (vidro nunca é estrutural), e a grade do pano de 15 × 10 m não põe pilar sobre ela calado: a linha mais perto
    /// (x = 5) sai do vidro.
    /// </summary>
    [Fact]
    public void Grid_keeps_columns_off_glass_walls()
    {
        static IfcPlanWall W(double x1, double y1, double x2, double y2, double t = 0.2) => new("Térreo", null, x1, y1, x2, y2, t) { Height = 3 };
        var glass = W(5, 0.1, 5, 9.9, 0.2) with { TypeName = "Storefront" };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 15, 0), W(0, 10, 15, 10), W(0, 0.1, 0, 9.9), W(15, 0.1, 15, 9.9), glass],
        };

        Assert.False(IfcStructureLayout.Structural(plan)(glass));
        var layout = IfcStructureLayout.Propose(plan);

        Assert.DoesNotContain(layout.Beams, b => Math.Abs(b.X1 - 5) < 0.01 && Math.Abs(b.X2 - 5) < 0.01);
        Assert.DoesNotContain(layout.Columns, c => Math.Abs(c.X - 5) < 0.2 && c.Y > 0.5 && c.Y < 9.5);
    }

    /// <summary>
    /// Encontro em T dentro da porta (no Duplex, o pilar do encontro ocupava 10 a 20 cm da porta): sala de 8 × 4 m com parede
    /// interna em x = 4 e porta de 3,7 a 4,7 na parede de baixo. O pilar do encontro sai; a viga de baixo ganha um pilar a
    /// 20 cm do batente mais perto (3,5), já que o vão de 4,5 m do outro lado cabe, e a viga da parede interna apoia nela.
    /// Nenhum trecho de viga fica sem pilar.
    /// </summary>
    [Fact]
    public void Column_at_a_wall_junction_inside_a_door_moves_to_the_jambs()
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 8, 0, new IfcPlanOpening(3.7, 4.7, 2.1)), W(0, 4, 8, 4), W(0, 0.1, 0, 3.9), W(8, 0.1, 8, 3.9), W(4, 0.1, 4, 3.9)],
        };
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5);

        double[] Xs(double y) => [.. layout.Columns.Where(c => Math.Abs(c.Y - y) < 1e-6).Select(c => Math.Round(c.X, 6)).Order()];
        Assert.Equal([0, 3.5, 8], Xs(0));
        Assert.Contains(layout.Beams, b => b.X1 == 4 && b.X2 == 4 && (b.Y1 == 0 || b.Y2 == 0)); // a viga interna chega à de baixo
        Assert.Contains(layout.Warnings, w => w.StartsWith("1 pilar(es) do Térreo saíram de porta ou janela", StringComparison.Ordinal));
        AllBeamsReachAColumn(layout);
    }

    /// <summary>Mesma sala com vão limite de 4 m: o vão de 4,5 m do outro lado não cabe, e o pilar vai aos dois batentes.</summary>
    [Fact]
    public void Column_goes_to_both_jambs_when_one_side_would_be_too_long()
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 8, 0, new IfcPlanOpening(3.7, 4.7, 2.1)), W(0, 4, 8, 4), W(0, 0.1, 0, 3.9), W(8, 0.1, 8, 3.9), W(4, 0.1, 4, 3.9)],
        };
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 4);

        Assert.Equal([0, 3.5, 4.9, 8], layout.Columns.Where(c => Math.Abs(c.Y) < 1e-6).Select(c => Math.Round(c.X, 6)).Order());
        AllBeamsReachAColumn(layout);
    }

    /// <summary>
    /// Porta encostada no canto (de 5 cm a 1 m da parede de baixo): o pilar do canto não tem para onde ir. A proposta não o
    /// tira calada: ele sai na lista dos pilares em porta ou janela, por prumada, para o usuário decidir.
    /// </summary>
    [Fact]
    public void Corner_column_in_a_door_is_listed_for_the_user()
    {
        IfcPlanWall W(string storey, double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new(storey, null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        IfcPlanWall[] Floor(string s) => [W(s, 0, 0, 8, 0, new IfcPlanOpening(0.05, 1.0, 2.1)), W(s, 0, 4, 8, 4), W(s, 0, 0.1, 0, 3.9), W(s, 8, 0.1, 8, 3.9)];
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0), new IfcPlanStorey("Superior", 3)], [], []) { Walls = [.. Floor("Térreo"), .. Floor("Superior")] };
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5);

        Assert.Equal([("Térreo", 0.0, 0.0), ("Superior", 0.0, 0.0)], layout.InOpenings.Select(p => (p.Storey, Math.Round(p.X, 6), Math.Round(p.Y, 6))));
        Assert.Contains(layout.Warnings, w => w.StartsWith("2 pilar(es) em 1 prumada(s) ficaram dentro ou rente a porta ou janela", StringComparison.Ordinal)
            && w.EndsWith("(0; 0) do Térreo ao Superior.", StringComparison.Ordinal));
    }

    /// <summary>Com a meia largura do pilar dada (30 cm, pilar de 60 cm ao longo da parede), o pilar vai a 30 cm do batente.</summary>
    [Fact]
    public void Column_keeps_its_own_half_width_from_the_jamb()
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 8, 0, new IfcPlanOpening(3.7, 4.7, 2.1)), W(0, 4, 8, 4), W(0, 0.1, 0, 3.9), W(8, 0.1, 8, 3.9), W(4, 0.1, 4, 3.9)],
        };
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5, jambHalf: (storey, x, y) => storey == "Térreo" ? 0.3 : 0.2);

        Assert.Equal([0, 3.4, 8], layout.Columns.Where(c => Math.Abs(c.Y) < 1e-6).Select(c => Math.Round(c.X, 6)).Order());
        AllBeamsReachAColumn(layout);
    }

    /// <summary>
    /// Porta (3,0 a 3,9) e janela (4,0 a 5,0) com montante de 10 cm entre elas: o pilar do meio do vão da parede de 8 m (vão
    /// limitado a 2,5 m) não cabe no montante nem cai num vão para fugir do outro; vai para 20 cm antes da porta ou depois da
    /// janela.
    /// </summary>
    [Fact]
    public void Extra_column_skips_a_door_and_window_side_by_side()
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2, params IfcPlanOpening[] o) =>
            new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 2.8, Openings = o };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 8, 0, new IfcPlanOpening(3.0, 3.9, 2.1), new IfcPlanOpening(4.0, 5.0, 2.1)), W(0, 4, 8, 4), W(0, 0.1, 0, 3.9), W(8, 0.1, 8, 3.9)],
        };
        var layout = IfcStructureLayout.Propose(plan, maxSpan: 5, spanFor: c => double.IsPositiveInfinity(c) ? c : 2.5);

        Assert.DoesNotContain(layout.Columns, c => Math.Abs(c.Y) < 1e-6 && c.X > 2.8 + 1e-6 && c.X < 5.2 - 1e-6);
        AllBeamsReachAColumn(layout);
    }

    // Cada trecho de vigas ligadas tem ao menos um pilar (nenhuma viga solta depois de o pilar mudar de lugar).
    private static void AllBeamsReachAColumn(IfcStructureLayout layout)
    {
        bool Same((double X, double Y) a, (double X, double Y) b) => double.Hypot(a.X - b.X, a.Y - b.Y) < 1e-6;
        var left = layout.Beams.ToList();
        while (left.Count > 0)
        {
            var part = new List<IfcProposedBeam> { left[0] };
            left.RemoveAt(0);
            for (var grew = true; grew;)
            {
                var next = left.Where(b => part.Any(p => Same((p.X1, p.Y1), (b.X1, b.Y1)) || Same((p.X1, p.Y1), (b.X2, b.Y2))
                    || Same((p.X2, p.Y2), (b.X1, b.Y1)) || Same((p.X2, p.Y2), (b.X2, b.Y2)))).ToList();
                grew = next.Count > 0;
                part.AddRange(next);
                left.RemoveAll(next.Contains);
            }

            Assert.Contains(layout.Columns, c => part.Any(b => Same((c.X, c.Y), (b.X1, b.Y1)) || Same((c.X, c.Y), (b.X2, b.Y2))));
        }
    }
}
