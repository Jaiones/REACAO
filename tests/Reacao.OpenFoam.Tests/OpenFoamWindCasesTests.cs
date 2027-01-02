using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Casos de vento com o Cp do OpenFOAM (F.5, ADR 0230). Conferência por construção: com Cp igual ao Ce das Tabelas 6
/// e 7 da NBR 6123:2023 em cada pano do prisma da F.4, os casos saem iguais aos do gerador do 5.1c.
/// </summary>
public class OpenFoamWindCasesTests
{
    private static readonly OpenFoamInstallation Installation = new("/usr/lib/openfoam/openfoam2506/etc/bashrc", OpenFoamLine.OpenCfd, "v2506", OpenFoamHost.Native);

    private static StructuralModel Model()
    {
        var m = Nbr6123BenchmarkTests.Prism();
        m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] };
        return m;
    }

    private static OpenFoamWindCases.Direction Run(StructuralModel m, double direction, Func<int, double> cp, bool stable = true)
    {
        var c = OpenFoamCaseBuilder.Build(m, direction, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        var coefficients = c.Panels.Select(p => new PanelPressureCoefficient(p, direction, cp(p), 0.01)).ToList();
        return new(c, new OpenFoamRun(coefficients, stable, stable ? [] : ["Pano 1: Cp ainda variando (0.03 entre as metades das últimas 200 iterações)."]), "/tmp/caso");
    }

    /// <summary>
    /// Com Cp = Ce da tabela, cada pano recebe −q(h)·(Ce − Cpi)·σ, com q(h) = 0,613·Vk(h)² (NBR 6123:2023, 4.2) no topo
    /// e σ o sinal da normal do pano contra a externa, o mesmo do gerador do 5.1c (que usa q pela cota nas paredes).
    /// </summary>
    [Fact]
    public void Cp_equal_to_table_gives_q_top_times_Ce_minus_Cpi()
    {
        var m = Model();
        var ce0 = Nbr6123BenchmarkTests.NormCe(m, 0);
        var ce90 = Nbr6123BenchmarkTests.NormCe(m, 90);
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => ce0[p]), Run(m, 90, p => ce90[p])], [0.2, -0.3]);
        var table = WindCaseGenerator.Generate(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.2, -0.3], [0, 90]);

        Assert.Equal(table.DynamicPressure, g.DynamicPressure, 12);
        Assert.Equal(4, g.Cases.Count);
        foreach (var (mine, theirs) in g.Cases.Zip(table.Cases))
        {
            Assert.Equal((theirs.Direction, theirs.Cpi), (mine.Direction, mine.Cpi));
            Assert.Equal(theirs.Case.WindOrigin, mine.Case.WindOrigin);
            Assert.Equal(LoadNature.Wind, mine.Case.Nature);
            Assert.EndsWith("(OpenFOAM)", mine.Case.Name);
            Assert.Contains("OpenFOAM v2506", mine.Case.Description);
            var ce = mine.Direction == 0 ? ce0 : ce90;
            foreach (var l in theirs.Case.PanelLoads)
            {
                var value = mine.Case.PanelLoads.Single(x => x.Panel == l.Panel).Value;
                var sigma = -Math.Sign(l.Value) * Math.Sign(ce[l.Panel] - mine.Cpi);
                Assert.Equal(-g.DynamicPressure * (ce[l.Panel] - mine.Cpi) * sigma, value, 9);
            }
        }

        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("CARGA_MENOR", StringComparison.Ordinal));
    }

    /// <summary>Pano 7 (barlavento a 0°, Ce = +0,7) com Cp = +0,5: carga menor que a tabela, com aviso (ADR 0230, decisão 4).</summary>
    [Fact]
    public void Warns_when_CFD_load_is_below_the_table()
    {
        var m = Model();
        var ce = Nbr6123BenchmarkTests.NormCe(m, 0);
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 7 ? 0.5 : ce[p])], [0.0]);
        Assert.Single(g.Warnings, w => w.StartsWith("CARGA_MENOR_QUE_A_TABELA: vento 0°, pano 7:", StringComparison.Ordinal));
    }

    /// <summary>
    /// Com a tabela como piso, o pano 7 (barlavento a 0°, Ce = +0,7 da Tabela 6) com Cp = +0,5 recebe a carga do Ce nos
    /// dois Cpi (0,5 &gt; 0,3 com Cpi +0,2; 1,0 &gt; 0,8 com −0,3), igual à do caso com Cp = Ce, e a descrição diz o pano.
    /// Com Cp = +0,9 o túnel dá mais e fica. Pano acima da tabela não entra na lista.
    /// </summary>
    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.9, false)]
    public void Table_floor_keeps_the_larger_load_per_panel(double cp7, bool fromTable)
    {
        var m = Model();
        var ce = Nbr6123BenchmarkTests.NormCe(m, 0);
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 7 ? cp7 : ce[p])], [0.2, -0.3], tableFloor: true);
        var atTable = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => ce[p])], [0.2, -0.3]);
        var tunnelOnly = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 7 ? cp7 : ce[p])], [0.2, -0.3]);
        foreach (var (mine, reference) in g.Cases.Zip(fromTable ? atTable.Cases : tunnelOnly.Cases))
        {
            Assert.Equal(reference.Case.PanelLoads.Select(l => l.Value), mine.Case.PanelLoads.Select(l => l.Value));
            Assert.Equal(fromTable, mine.Case.Description.EndsWith(":2023 no lugar do túnel nos panos: 7.", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("CARGA_MENOR", StringComparison.Ordinal));
        Assert.Equal(fromTable ? 1 : 0, g.Warnings.Count(w => w.StartsWith("CE_DA_TABELA: vento 0°, pano 7:", StringComparison.Ordinal) && w.EndsWith("(Cpi +0.2, -0.3).", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Pano 7 (barlavento a 0°, Ce +0,7) com Cp −0,9: com Cpi +0,2 o túnel dá carga maior (−1,1 contra +0,5) e de sinal
    /// contrário, então o caso principal fica com o túnel e um caso alternativo "(OpenFOAM, tabela)" leva o Ce só nesse
    /// pano. Com Cpi −0,3 a tabela dá mais (+1,0 contra −0,6) e entra no principal, sem alternativo.
    /// </summary>
    [Fact]
    public void Opposite_sign_gets_an_alternative_case_with_the_table()
    {
        var m = Model();
        var ce = Nbr6123BenchmarkTests.NormCe(m, 0);
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 7 ? -0.9 : ce[p])], [0.2, -0.3], tableFloor: true);
        var atTable = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => ce[p])], [0.2, -0.3]);
        Assert.Equal(["Vento 0° Cpi +0.2 (OpenFOAM)", "Vento 0° Cpi +0.2 (OpenFOAM, tabela)", "Vento 0° Cpi -0.3 (OpenFOAM)"], g.Cases.Select(c => c.Case.Name));
        var (main, alt) = (g.Cases[0].Case, g.Cases[1].Case);
        Assert.Equal(main.WindOrigin, alt.WindOrigin);
        foreach (var l in alt.PanelLoads)
            Assert.Equal(l.Panel == 7 ? atTable.Cases[0].Case.PanelLoads.Single(x => x.Panel == 7).Value : main.PanelLoads.Single(x => x.Panel == l.Panel).Value, l.Value, 9);
        Assert.True(Math.Sign(alt.PanelLoads.Single(l => l.Panel == 7).Value) != Math.Sign(main.PanelLoads.Single(l => l.Panel == 7).Value));
        Assert.EndsWith("com o sinal da tabela nos panos: 7.", alt.Description, StringComparison.Ordinal);
        Assert.Single(g.Warnings, w => w.StartsWith("CASO_ALTERNATIVO: vento 0°, Cpi +0.2:", StringComparison.Ordinal));
        // Sem a tabela como piso nada muda: um caso por Cpi.
        Assert.Equal(2, OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 7 ? -0.9 : ce[p])], [0.2, -0.3]).Cases.Count);
    }

    /// <summary>
    /// Pano solto com a tabela como piso: o líquido do túnel (+0,3 no sentido da tabela) perde para Ce − Cpi (+0,6 e
    /// +1,1), e a carga sai no sentido do contorno, qualquer que seja a ordem dos pontos.
    /// </summary>
    [Fact]
    public void Table_floor_on_a_free_panel_follows_the_outline()
    {
        foreach (var reversed in new[] { false, true })
        {
            var m = GalpaoEdgeCaseModels.OpenSide(true);
            m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] };
            if (reversed) m.SetLoadPanel(new LoadPanel(1, m.FindLoadPanel(1)!.Outline.Reverse().ToList()));
            var d = Run(m, 90, p => p == 1 ? (reversed ? -0.3 : 0.3) : 0.0);
            var toOutline = OpenFoamWindCases.AsTable(m, d.Case, 1, 1.0);
            var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [d], [0.2, -0.3], _ => new Dictionary<int, double> { [1] = 0.8 }, tableFloor: true);
            foreach (var w in g.Cases)
                Assert.Equal(-g.DynamicPressure * (0.8 - w.Cpi) * toOutline, w.Case.PanelLoads.Single(l => l.Panel == 1).Value, 9);
        }
    }

    /// <summary>
    /// Sinal trocado também é carga menor: parede de barlavento com sucção (galpão com frestas abertas no túnel deu
    /// Cp −1,28 contra Ce +0,70); em módulo passaria, mas a pressão da tabela some.
    /// </summary>
    [Theory]
    [InlineData(-1.28, 0.70, true)]
    [InlineData(0.30, -0.60, true)]
    [InlineData(0.62, 0.70, true)]
    [InlineData(0.68, 0.70, false)]
    [InlineData(-0.93, -0.80, false)]
    [InlineData(0.02, -0.02, false)]
    public void Opposite_sign_is_below_the_table(double cp, double ce, bool below) =>
        Assert.Equal(below, OpenFoamWindCases.BelowTable(cp, ce));

    /// <summary>
    /// Pano solto: o Cp líquido vem contra a normal do contorno, e o mesmo pano desenhado ao contrário dá o sinal oposto.
    /// Na convenção da tabela os dois têm de dar o mesmo valor (galpão da v1.0: parede com contorno para dentro).
    /// </summary>
    [Fact]
    public void Free_panel_Cp_reads_the_same_whatever_the_outline_order()
    {
        foreach (var reversed in new[] { false, true })
        {
            var m = GalpaoEdgeCaseModels.OpenSide(true);
            m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] };
            if (reversed) m.SetLoadPanel(new LoadPanel(1, m.FindLoadPanel(1)!.Outline.Reverse().ToList()));
            var c = OpenFoamCaseBuilder.Build(m, 90, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
            Assert.Contains(1, c.FreePanels);
            Assert.Equal(0.8, OpenFoamWindCases.AsTable(m, c, 1, reversed ? -0.8 : 0.8), 12);
            Assert.Equal(-0.4, OpenFoamWindCases.AsTable(m, c, 5, -0.4), 12); // cobertura de pano solto fica
        }
    }

    /// <summary>
    /// Rodada sem os vizinhos: cada pano fica com o Cp de maior |Cp − Cpi| no pior Cpi. Com Cpi +0,2 e −0,3, o pano 2
    /// fica com +0,1 (carga 0,4 com Cpi −0,3) e não troca por −0,15 (0,35); o pano 3 troca −0,2 por −0,6.
    /// </summary>
    [Fact]
    public void Run_without_neighbours_keeps_the_larger_load_per_panel()
    {
        var with = new WindTunnelDirection(0, "OpenCfd v2506", 27, new WindTunnelMesh(1, 10, 10, 10, 2),
            [new(1, 0.8, 0.01), new(2, 0.1, 0.01), new(3, -0.2, 0.01)]) { Messages = ["x"] };
        var bare = new OpenFoamRun([new(1, 0, 0.7, 0.02), new(2, 0, -0.15, 0.02), new(3, 0, -0.6, 0.02)], true, ["y"]);
        var d = OpenFoamWindTunnel.WithoutNeighbors(with, bare, [0.2, -0.3]);
        Assert.Equal([0.8, 0.1, -0.6], d.Panels.Select(p => p.Cp));
        Assert.Equal(0.02, d.Panels[2].StandardDeviation);
        Assert.Equal(["x", "Rodada também sem os vizinhos: sem eles a carga foi maior nos panos 3, que ficam com o Cp dessa rodada (o abrigo do vizinho pode sumir).", "Sem os vizinhos: y"], d.Messages);

        // Pano solto (líquido, sem Cpi): vale o maior |Cp|, e o pano 2 troca +0,1 por −0,15.
        Assert.Equal(-0.15, OpenFoamWindTunnel.WithoutNeighbors(with, bare, [0.2, -0.3], [2]).Panels[1].Cp);
    }

    /// <summary>
    /// Pano criado depois da rodada (sem Cp guardado) levava KeyNotFound ou ficaria sem vento: com Ce na tabela, leva o
    /// Ce em todos os Cpi, com aviso, mesmo sem a tabela como piso; sem Ce, a geração para e pede rodar de novo.
    /// </summary>
    [Fact]
    public void Panel_missing_from_the_run_takes_the_table_or_stops()
    {
        var m = Model();
        var ce = Nbr6123BenchmarkTests.NormCe(m, 0);
        var full = Run(m, 0, p => ce[p]);
        var d = full with { Run = full.Run with { Coefficients = full.Run.Coefficients.Where(c => c.Panel != 2).ToList() } };
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [d], [0.2, -0.3]);
        var reference = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [full], [0.2, -0.3]);
        foreach (var (mine, theirs) in g.Cases.Zip(reference.Cases))
        {
            Assert.Equal(theirs.Case.PanelLoads.Single(l => l.Panel == 2).Value, mine.Case.PanelLoads.Single(l => l.Panel == 2).Value, 9);
            Assert.EndsWith(" no lugar do túnel nos panos: 2.", mine.Case.Description, StringComparison.Ordinal);
        }

        Assert.Single(g.Warnings, w => w.StartsWith("PANO_SEM_CP: vento 0°, pano 2 ", StringComparison.Ordinal));
        Assert.DoesNotContain(g.Warnings, w => w.StartsWith("CE_DA_TABELA", StringComparison.Ordinal));
        var e = Assert.Throws<InvalidOperationException>(() =>
            OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [d], [0.2], _ => new Dictionary<int, double>()));
        Assert.Contains("pano 2", e.Message);
    }

    /// <summary>
    /// O Ce da tabela (aviso de carga menor e piso) leva o fv da vizinhança (6.4.4): vizinho paralelo ao vento a 0°, a
    /// 6 m da parede y = 20, aumenta a sucção das paredes laterais e não mexe no oitão de barlavento (pano 7).
    /// </summary>
    [Fact]
    public void Table_Ce_includes_the_neighbour_factor()
    {
        var m = Model();
        var panels = Enumerable.Range(1, 16).ToList();
        var alone = OpenFoamWindCases.TableCe(m, Nbr6123.Edition2023, 0, panels)!;
        m.NeighborBuildings = [new NeighborBuilding([new(0, 26, 0), new(40, 26, 0), new(40, 36, 0), new(0, 36, 0)], 6)];
        var near = OpenFoamWindCases.TableCe(m, Nbr6123.Edition2023, 0, panels)!;
        Assert.Equal(alone[7], near[7], 9);
        Assert.True(near[2] < alone[2] - 0.01, $"{near[2]} contra {alone[2]}");
    }

    /// <summary>
    /// Direção que foi ao túnel: os Cpi vêm da tabela da direção (abertura dominante no oitão de barlavento troca o
    /// +0,2 informado por +0,5), os casos de pressão da tabela saem, e o atrito da tabela entra nos casos do túnel.
    /// </summary>
    [Fact]
    public void Tunnel_direction_keeps_the_table_Cpi_and_friction()
    {
        var m = Model();
        m.Wind = m.Wind! with { Directions = [0, 90], DominantOpening = new WindDominantOpening(7, 2) };
        var table = WindCaseGenerator.Generate(m);
        var cpi = OpenFoamWindCases.CpiAt(table, 0)!;
        Assert.Contains(cpi, c => c > 0.2);
        var ce = Nbr6123BenchmarkTests.NormCe(m, 0);
        var tunnel = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => ce[p])], cpi);
        var g = OpenFoamWindCases.KeepFromTable(tunnel, table, [0.0]);
        Assert.Equal(["Vento 0° Cpi +0.5 (OpenFOAM)", "Vento 0° Cpi -0.3 (OpenFOAM)"], g.Cases.Where(c => c.Direction == 0).Select(c => c.Case.Name));
        Assert.Equal(table.Cases.Where(c => c.Direction == 90).Select(c => c.Case.Name), g.Cases.Where(c => c.Direction == 90).Select(c => c.Case.Name));

        // Galpão de 70 × 15 m (ℓ2/ℓ1 > 4): a 0° o caso de pressão da tabela tem o atrito da 6.1.5 em X global, que o túnel
        // não dá; cada caso do túnel recebe as mesmas cargas.
        var longShed = RidgeShortSideTests.Gable(70, 15);
        longShed.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3], Directions = [0] };
        var longTable = WindCaseGenerator.Generate(longShed);
        var drag = longTable.Cases[0].Case.PanelLoads.Where(l => l.Direction == LoadDirection.GlobalX).Select(l => (l.Panel, l.Value)).ToList();
        Assert.NotEmpty(drag);
        var longTunnel = OpenFoamWindCases.Generate(longShed, Nbr6123.Edition2023, Installation, [Run(longShed, 0, _ => -0.5)], [0.2, -0.3]);
        var kept = OpenFoamWindCases.KeepFromTable(longTunnel, longTable, [0.0]);
        Assert.Equal(2, kept.Cases.Count);
        Assert.All(kept.Cases, c =>
        {
            Assert.Equal(drag, c.Case.PanelLoads.Where(l => l.Direction == LoadDirection.GlobalX).Select(l => (l.Panel, l.Value)));
            Assert.Contains("atrito (6.1.5)", c.Case.Description);
        });
    }

    [Fact]
    public void Refuses_unstable_results()
    {
        var m = Model();
        var e = Assert.Throws<InvalidOperationException>(() =>
            OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, _ => -0.5, stable: false)], [0.0]));
        Assert.Contains("0°: Pano 1", e.Message);
    }

    /// <summary>
    /// Platibanda: o Cp do pano solto já é líquido (frente menos verso) e vira −q·Cp ao longo da normal do contorno,
    /// igual para todo Cpi, como a força de muro do gerador (sem ar interno atrás).
    /// </summary>
    [Fact]
    public void Free_panel_takes_the_net_cp_without_cpi()
    {
        var m = Nbr6123BenchmarkTests.WithParapetOrCanopy(true);
        m.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] };
        var g = OpenFoamWindCases.Generate(m, Nbr6123.Edition2023, Installation, [Run(m, 0, p => p == 9 ? 1.4 : -0.5)], [0.2, -0.3]);
        var q = g.DynamicPressure;
        Assert.All(g.Cases, c => Assert.Equal(-q * 1.4, c.Case.PanelLoads.Single(l => l.Panel == 9).Value, 9));
        Assert.NotEqual(g.Cases[0].Case.PanelLoads.Single(l => l.Panel == 1).Value, g.Cases[1].Case.PanelLoads.Single(l => l.Panel == 1).Value);
    }
}
