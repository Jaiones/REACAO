using Reacao.Codes.Concrete;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Barras da escada no corte longitudinal. Contas à mão.</summary>
public sealed class StairDetailTests
{
    /// <summary>16 espelhos de 17,5 cm e pisos de 28 cm (4,2 m), com patamares de 1,2 m embaixo e 0,8 m em cima; h = 22 cm.</summary>
    private static readonly StairRun Run = new(1, new(0, 0, 0), new(0, 6.2, 2.8), 1.2, 16, 0.22) { StartLanding = 1.2, EndLanding = 0.8, BarDiameter = 0.0125 };

    [Fact]
    public void Memorial_lists_the_bars_of_each_stair()
    {
        var m = new StructuralModel { Stairs = [Run] };
        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
        var chapter = ProjectMemorial.Build(m, set, ApostilaLevel.Technical).ToHtml();
        var bars = StairDetail.Of(StairChecks.Check(Run))!.Bars;
        Assert.Contains("Barras (18.2.3", chapter, StringComparison.Ordinal);
        Assert.All(bars, b => Assert.Contains($"<td>{b.Mark}</td>", chapter, StringComparison.Ordinal));
    }

    [Fact]
    public void Bars_cross_at_the_upper_landing_and_cover_the_required_steel()
    {
        var check = StairChecks.Check(Run);
        var d = StairDetail.Of(check)!;
        Assert.Equal(["N1", "N2", "N3", "N4", "N5"], d.Bars.Select(b => b.Mark));
        Assert.All(d.Bars.Take(2), b => Assert.True(b.PerMeter >= check.Flight!.Main.As));
        Assert.True(d.Bars[4].PerMeter >= check.Flight!.Distribution);
        Assert.InRange(d.Bars[4].Spacing, 0.05, 0.33); // NBR 6118:2023, 20.1

        // N1: patamar de baixo, dobra, reta até junto à face de cima do patamar (2,8 − 0,03), sem dobrar no canto reentrante.
        var n1 = d.Bars[0].Path;
        Assert.Equal((0.03, -0.19), (n1[0].X, Math.Round(n1[0].Z, 9)));
        Assert.Equal(0.625, (n1[2].Z - n1[1].Z) / (n1[2].X - n1[1].X), 9); // 17,5 / 28
        Assert.Equal(2.77, n1[2].Z, 9);
        // N2: embaixo do patamar de cima e reta até a face de cima do lance.
        var n2 = d.Bars[1].Path;
        Assert.Equal((6.17, 2.61), (Math.Round(n2[0].X, 9), Math.Round(n2[0].Z, 9)));
        Assert.Equal(n2[0].Z, n2[1].Z);
        Assert.True(n2[1].X < n1[2].X); // as duas se cruzam

        // Nenhuma barra sai do concreto.
        foreach (var p in d.Bars.SelectMany(b => b.Path).Concat(d.Distribution))
            Assert.True(Inside(d.Outline, p), $"({p.X:0.000}; {p.Z:0.000})");
        // 0,22 × (1,2 + 0,8 + 4,2 / cos α) + 15 triângulos de 0,28 × 0,175 / 2, mais os cantos: por volta de 1,9 m² no corte.
        Assert.InRange(d.Volume, 1.2 * 1.70, 1.2 * 2.00);
        Assert.InRange(d.SteelMass / d.Volume, 40, 130); // kg/m³
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1.2, 0)]
    [InlineData(0, 1.2)]
    [InlineData(0, 0.3)]
    public void Every_landing_arrangement_keeps_the_bars_inside(double below, double above)
    {
        var s = Run with { End = new(0, 4.2 + below + above, 2.8), StartLanding = below, EndLanding = above };
        var d = StairDetail.Of(StairChecks.Check(s))!;
        Assert.Equal(above > 0 ? 5 : 4, d.Bars.Count);
        foreach (var b in d.Bars)
            foreach (var p in b.Path)
                Assert.True(Inside(d.Outline, p), $"{b.Mark} ({p.X:0.000}; {p.Z:0.000})");
    }

    /// <summary>Escada de 4,52 m entre duas vigas de 40 cm de altura, com o topo na cota dela.</summary>
    private static (StructuralModel Model, StairDetail Detail) OnBeams(string section, double below = 1.2, double above = 0.8)
    {
        var s = new StairRun(1, new(2, 0, 0), new(2, 2.52 + below + above, 1.75), 1.2, 10, 0.18) { StartLanding = below, EndLanding = above, BarDiameter = 0.010 };
        var d = ModelDocument.Empty();
        foreach (var (y, z) in new[] { (0.0, 0.0), (s.End.Y, 1.75) })
            d = new AddMemberOp(0, y, z, 5, y, z, section, "C25", Funcao: "viga", Insercao: "topo").ToEdit(d).Apply(d);
        d = StairEdits.Set(s, StairEdits.DeadCase, StairEdits.LiveCase).Apply(d);
        return (ModelBridge.ToModel(d), StairDetail.Of(StairChecks.Check(s), d.Members.Values, d.Plates.Values)!);
    }

    /// <summary>
    /// φ 10 em C25: fbd = 2,25·0,7·0,3·25^(2/3)/1,4 = 2,885 MPa e ℓb = 0,0025·434,8/2,885 = 37,7 cm. Viga de 20: cabem 20 − 3 = 17 cm e a
    /// barra vai reta com ℓb,mín = 0,3·37,7 = 11,3 cm. O gancho também pede o ℓb,mín (9.4.2.5), sem a
    /// dispensa de 18.3.2.4.1: na viga de 15 cabem 12 cm e na de 12 só 9 cm.
    /// </summary>
    [Theory]
    [InlineData("Ret 20x40", 1.2, 0.8, false, 0.113, 0.17, true)]
    [InlineData("Ret 15x40", 0.6, 0.6, true, 0.113, 0.12, true)]
    [InlineData("Ret 12x40", 1.2, 0.8, true, 0.113, 0.09, false)]
    public void Main_bar_is_anchored_from_the_inner_face_of_the_beam(string section, double below, double above, bool hook, double need, double room, bool ok)
    {
        var d = OnBeams(section, below, above).Detail;
        Assert.Equal([false, true], d.Anchorages.Select(a => a.End).Order());
        Assert.All(d.Anchorages, a =>
        {
            Assert.Equal(hook, a.Hook);
            Assert.Equal(need, a.Need, 3);
            Assert.Equal(room, a.Room, 9);
        });
        Assert.Equal(ok, d.Anchored);
        Assert.Equal(ok ? 0 : 2, d.Notes.Count(n => n.Contains("NÃO ANCORA", StringComparison.Ordinal)));
    }

    /// <summary>A espera sai da viga de baixo e a principal começa depois da face; ℓ0t = 2·ℓb·As,calc/As,ef com o aço em uso na ponta da emenda.</summary>
    [Fact]
    public void Starter_laps_the_main_bar_with_the_steel_in_use_at_its_end()
    {
        var d = OnBeams("Ret 20x40").Detail;
        var starter = Assert.Single(d.Bars, b => b.Starter);
        Assert.Equal((d.Bars[0].Count, d.Bars[0].Spacing, d.Bars[0].Diameter), (starter.Count, starter.Spacing, starter.Diameter));
        Assert.Equal(0.13, d.Bars[0].Path[0].X, 9); // face em 0,10 + 0,03
        Assert.Equal(-0.07, starter.Path[0].X, 9);  // 3 cm antes da face de fora
        var lap = starter.Length - 0.20;
        var flight = StairChecks.Check(d.Stair).Flight!;
        var used = Math.Min(d.Stair.Reactions(1.4, 1.4).Start * (0.13 + lap + 1.5 * 0.15), flight.Md) / (0.9 * 0.15 * 500_000 / 1.15) / d.Bars[0].PerMeter;
        Assert.Equal(2 * 0.3767 * used, lap, 3);
        Assert.InRange(lap, 0.6 * 0.3767, 2 * 0.3767);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1.2, 0)]
    [InlineData(0, 1.2)]
    public void Bars_stay_in_the_stair_or_in_the_beams(double below, double above)
    {
        foreach (var section in new[] { "Ret 20x40", "Ret 12x40" })
        {
            var d = OnBeams(section, below, above).Detail;
            Assert.Equal(section == "Ret 20x40", d.Anchored);
            foreach (var b in d.Bars)
                foreach (var p in b.Path)
                    Assert.True(Inside(d.Outline, p) || d.Beams.Any(v => p.X > v.X0 && p.X < v.X1 && p.Z < v.Top && p.Z > v.Bottom), $"{section} {b.Mark} ({p.X:0.000}; {p.Z:0.000})");
        }
    }

    [Fact]
    public void Quantities_count_the_stair_apart()
    {
        var (model, detail) = OnBeams("Ret 20x40");
        var q = Assert.Single(StairDetail.Quantities(model));
        Assert.Equal((detail.Volume, detail.SteelMass), (q.Volume, q.SteelMass));
        // Fundo por volta de 1,2 + 0,8 + 2,52/cos α (3,02) = 5,0 m; com os espelhos (1,75 m) em 1,2 m de largura, mais as duas laterais.
        Assert.InRange(q.Formwork, 1.2 * (4.95 + 1.75) + 2 * detail.Volume / 1.2, 1.2 * (5.10 + 1.75) + 2 * detail.Volume / 1.2);
        var all = new ConcreteQuantities([]) { Stairs = [q] };
        Assert.Equal(q.SteelMass, all.SteelMass, 9);
        Assert.Equal("Escadas", Assert.Single(all.Rates).Kind);
        Assert.Contains("escada;1;", ConcreteQuantitiesCsv.Write(all), StringComparison.Ordinal);
    }

    private static bool Inside(IReadOnlyList<(double X, double Z)> o, (double X, double Z) p)
    {
        var inside = false;
        for (int i = 0, j = o.Count - 1; i < o.Count; j = i++)
            if (o[i].Z > p.Z != o[j].Z > p.Z && p.X < (o[j].X - o[i].X) * (p.Z - o[i].Z) / (o[j].Z - o[i].Z) + o[i].X)
                inside = !inside;
        return inside;
    }
}
