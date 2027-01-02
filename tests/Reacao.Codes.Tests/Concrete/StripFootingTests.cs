using Reacao.Codes;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>Sapata corrida sob parede (FoundationDesigner.Strip).</summary>
public class StripFootingTests
{
    // Bastos, "Sapatas de fundação", UNESP/Bauru, out/2023, Exemplos 6 e 7 (p. 67 a 73): parede de 20 cm, N = 200 kN/m, C20, CA-50,
    // largura 190 cm; rígida com h = 60 e d = 55 cm, flexível com h = 50 e d = 45 cm.
    private static StripFooting Bastos(double h) => new(1, 0.20, 10, 1.90, h, 0.04, 20_000, 110);

    private static FoundationLoad[] Loads(double perMeter, double length) => [new("ELS", false, perMeter * length), new("ELU", true, 1.4 * perMeter * length)];

    private static MemberCheck Check(MemberCheckResult r, string id) => r.Checks.Single(c => c.Id == id);

    private static double Value(MemberCheck c, string symbol) => c.Trail.Symbols.Single(s => s.Name == symbol).Value;

    [Fact]
    public void Rigid_strip_tie_matches_Bastos_example_6()
    {
        var c = Check(FoundationDesigner.Strip(Bastos(0.60), Loads(200, 10)), "BIELA_PAREDE");
        Assert.Equal(1.4 * 77.3, Value(c, "Td"), 0.1);
        Assert.Equal(1.4 * 77.3 / 43.48, StrutAndTie.TieSteel(Value(c, "Td")) * 1e4, 0.01); // 2,49 cm²/m
    }

    [Fact]
    public void Flexible_strip_moment_and_shear_match_Bastos_example_7()
    {
        // φ 8 c/14 (3,58 cm²/m), a alternativa do livro.
        var r = FoundationDesigner.Strip(Bastos(0.50) with { Main = new(0.008, 0.14) }, Loads(200, 10));
        Assert.Equal(1.4 * 42.5, Value(Check(r, "FLEXAO_SAPATA"), "Md"), 0.01);
        Assert.Equal(175.9, Value(Check(r, "CORTANTE_SAPATA"), "VRd1"), 0.5);
        // A seção daqui fica a d/2 da face (17.4.1.2.1); o livro toma a da face, 125,3 kN/m.
        Assert.Equal(125.3 - 280 / 1.9 * 0.225, Value(Check(r, "CORTANTE_SAPATA"), "VSd"), 0.1);
    }

    [Fact]
    public void Soil_pressure_has_closed_form_with_moment_across_the_wall()
    {
        // B = 1, L = 4, h = 0,4, sem aterro: W = 40 kN; N = 400 e M = 20 + 10·0,4 = 24 kN·m; σ = 440/4 + 6·24/(4·1²) = 146 kPa.
        var f = new StripFooting(1, 0.2, 4, 1, 0.4, 0.05, 25_000, 200);
        var c = Check(FoundationDesigner.Strip(f, [new("ELS", false, 400, 20, 0, 10), new("ELU", true, 560, 28, 0, 14)]), "SOLO");
        Assert.Equal(146, Value(c, "σmáx"), 1e-6);
        Assert.Equal(0.73, c.Utilization, 1e-9);
    }

    [Fact]
    public void Sizing_finds_the_narrowest_strip_that_passes_and_its_bars()
    {
        // Parede de bloco de casa térrea: 14 cm, 30 kN/m, solo de 100 kPa, 50 cm de aterro.
        var start = new StripFooting(1, 0.14, 15, 1, 0.3, 0.05, 25_000, 100) { FillHeight = 0.5 };
        var loads = Loads(30, 15);
        var f = FoundationDesigner.SizeStrip(start, loads, ConcreteCriteria.Default)!;
        // Com 40 cm o solo passa (86 kPa), mas a aba de 13 cm não deixa os 10 cm de ancoragem.
        Assert.Equal((0.45, 0.20), (f.B, f.H));
        Assert.Equal(CheckStatus.Ok, FoundationDesigner.Strip(f, loads, ConcreteCriteria.Default).Status);
        Assert.All(new[] { f.Main!, f.Distribution! }, b => Assert.InRange(b.Spacing, 0.10, 0.20));
        // Com 90 kN/m, um palmo a menos de largura já não passa no solo.
        var wide = FoundationDesigner.SizeStrip(start, Loads(90, 15), ConcreteCriteria.Default)!;
        Assert.False(Check(FoundationDesigner.Strip(wide with { B = wide.B - 0.05 }, Loads(90, 15)), "SOLO").Ok);
        // 15 m: as de distribuição têm uma emenda; as principais, uma a cada espaçamento.
        var bars = FoundationDesigner.StripSchedule(f);
        Assert.True(bars[1].Length > 14.9);
        Assert.Equal((int)Math.Ceiling(14.9 / f.Main!.Spacing - 1e-6) + 1, bars[0].Quantity);
    }

    [Fact]
    public void Pulled_or_lifted_strip_never_passes_silently()
    {
        var f = new StripFooting(1, 0.2, 4, 1, 0.4, 0.05, 25_000, 200);
        Assert.NotEqual(CheckStatus.Ok, FoundationDesigner.Strip(f, [new("ELS", false, 50), new("ELU", true, 70), new("ELU vento", true, -10)]).Status);
        Assert.NotEqual(CheckStatus.Ok, FoundationDesigner.Strip(f, []).Status);
    }

    // Parede de divisa: 20 cm, N = 50 kN/m de serviço, sapata de 60 cm, e = 0,20 m.
    private static StripFooting Edge(StripTie? tie, double h = 0.30) => new(1, 0.20, 12, 0.60, h, 0.04, 25_000, 200) { Edge = StripEdge.Left, Tie = tie };

    [Fact]
    public void Edge_wall_without_ties_loads_the_soil_off_center()
    {
        // W = 25·0,6·0,3 = 4,5 kN/m; e = 50·0,20/54,5 = 0,1835 m; contato 3·(0,30 − 0,1835) = 0,3495 m; σ = 2·54,5/0,3495 = 311,9 kPa.
        var r = FoundationDesigner.Strip(Edge(null), Loads(50, 12));
        Assert.Equal(311.9, Value(Check(r, "SOLO"), "σmáx"), 0.1);
        Assert.Contains(r.Checks, c => c.Id == "AREA_COMPRIMIDA" && !c.Ok || c.Id == "SOLO" && !c.Ok);
        // A mesma sapata com o momento da parede puxando de volta N·e fica centrada.
        var held = FoundationDesigner.Strip(Edge(null), [.. Loads(50, 12).Select(l => l with { Ma = -l.N * 0.20 })]);
        Assert.Equal(54.5 / 0.6, Value(Check(held, "SOLO"), "σmáx"), 1e-6);
        Assert.Equal(Value(Check(r, "SOLO"), "σmáx"), Value(Check(FoundationDesigner.Strip(Edge(null) with { Edge = StripEdge.Right }, Loads(50, 12)), "SOLO"), "σmáx"), 1e-9);
    }

    [Fact]
    public void Edge_wall_with_ties_has_the_statics_of_the_edge_footing_with_lever_beam()
    {
        // s = 3 m, ℓ = 3,2 m: ΔN = 50·0,20/(3,2 − 0,2) = 3,333 kN/m. Peso: 4,5 + 25·0,15·0,4·(3,2 + 0,1 − 0,6)/2/3 = 5,175 kN/m.
        var r = FoundationDesigner.Strip(Edge(new(3, 3.2, 0.15, 0.40)), Loads(50, 12));
        Assert.Equal((50 + 10 / 3.0 + 5.175) / 0.6, Value(Check(r, "SOLO"), "σmáx"), 1e-6);
        var t = Check(r, "TORCAO_SAPATA");
        Assert.Equal(1.4 * 50 * 0.20 * 1.5, Value(t, "TSd"), 1e-6);
        Assert.Equal(1.4 * 10 / 3.0 * 1.5, Value(t, "VSd"), 1e-6);
        var beam = Check(r, "VIGA_ALAVANCA_SECAO");
        var v = AssociatedFootings.LeverForces(1.4 * 150, 0, 3.2, 0.60, 0.20, 0);
        Assert.Equal(v.Moment, Value(beam, "Md"), 1e-6);
        Assert.Equal(1.4 * 10, Value(beam, "Vd,vão"), 1e-6);
        Assert.NotEqual(CheckStatus.Ok, r.Status); // sem as barras das travessas
    }

    [Fact]
    public void Edge_strip_of_a_house_wall_is_sized_with_its_ties()
    {
        var start = new StripFooting(1, 0.14, 12, 1, 0.3, 0.04, 25_000, 150) { FillHeight = 0.4, Edge = StripEdge.Left, Tie = new(3, 3, 0.14, 0.30) };
        var loads = Loads(30, 12);
        var f = FoundationDesigner.SizeStrip(start, loads, ConcreteCriteria.Default)!;
        Assert.NotNull(f);
        Assert.Equal(CheckStatus.Ok, FoundationDesigner.Strip(f, loads, ConcreteCriteria.Default).Status);
        var marks = FoundationDesigner.StripSchedule(f);
        Assert.True(marks.Count >= 6);
        Assert.Contains(FoundationDesigner.Strip(f, loads, ConcreteCriteria.Default).Notes, PendingChecks.IsPending); // a fundação interna
        // 5 travessas em 12 m.
        Assert.Contains(marks, m => m.Mark == "SC1.3" && m.Quantity == 5 * f.Tie!.Bars![0].Count);
        // Cobrimento de 5 cm: as barras não cabem em 14 cm, e a travessa alarga.
        var wider = FoundationDesigner.SizeStrip(start with { Cover = 0.05, SoilPressure = 120 }, loads, ConcreteCriteria.Default)!;
        Assert.InRange(wider.Tie!.Width, 0.15, 0.30);
        // Só com o solo, a mesma parede pede mais que o dobro do concreto.
        var alone = FoundationDesigner.SizeStrip(start with { Tie = null }, loads, ConcreteCriteria.Default)!;
        Assert.True(alone.B * alone.H > 2 * f.B * f.H);
    }
}
