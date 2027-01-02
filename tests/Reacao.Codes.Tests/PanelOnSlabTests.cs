using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Solver;

namespace Reacao.Codes.Tests;

/// <summary>
/// Pano de carga sobre laje sem barra nenhuma no plano (telhado liso, achado no prédio de concreto de 8 pavimentos):
/// a carga vai para os elementos da laje e não fica fora do cálculo. Laje de 6 × 4 m apoiada nos quatro cantos;
/// por equilíbrio, a soma das reações é a resultante q·A do pano.
/// </summary>
public class PanelOnSlabTests
{
    private static readonly IReadOnlyList<Vector3> Rectangle = new[]
    {
        new Vector3(0, 0, 3), new Vector3(6, 0, 3), new Vector3(6, 4, 3), new Vector3(0, 4, 3),
    };

    private static AnalysisModel Build(LoadPanel panel, PanelLoad load)
    {
        var concrete = new Material("C30", 30e6, 0, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete };
        var model = new StructuralModel();
        for (var i = 0; i < 4; i++)
        {
            var n = model.AddNode(i + 1, Rectangle[i].X, Rectangle[i].Y, Rectangle[i].Z);
            model.AddSupport(i == 0 ? Support.Fixed(n) : Support.Pinned(n));
        }

        model.SetPlate(new Plate(1, Rectangle, 0.12, concrete, 0.5));
        model.SetLoadPanel(panel);
        model.AddLoadCase(new LoadCase("V").Add(load));
        return AnalysisModel.Build(model);
    }

    [Fact]
    public void Panel_without_members_loads_the_slab_in_its_plane()
    {
        // Gravidade em Z global: 2 kN/m² · 24 m² = 48 kN para baixo.
        var gravity = Build(new LoadPanel(1, Rectangle), new PanelLoad(1, -2));
        Assert.Empty(gravity.LostLoads);
        var r = LinearStaticAnalysis.Run(gravity.Model, gravity.Model.LoadCases[0]);
        Assert.Equal(48, r.Equilibrium.Reactions.Fz, 6);

        // Sucção na normal do pano (contorno no sentido horário visto de cima: normal para baixo), 1 kN/m²: o pano
        // puxa a laje para baixo, 24 kN, qualquer que seja a normal dos elementos da malha.
        var clockwise = Rectangle.Reverse().ToList();
        var suction = Build(new LoadPanel(1, clockwise), new PanelLoad(1, 1, LoadDirection.LocalZ));
        Assert.Empty(suction.LostLoads);
        r = LinearStaticAnalysis.Run(suction.Model, suction.Model.LoadCases[0]);
        Assert.Equal(24, r.Equilibrium.Reactions.Fz, 6);
    }

    /// <summary>Só a parte do pano sobre a laje é carregada; o resto continua avisado como fora do cálculo.</summary>
    [Fact]
    public void Part_of_the_panel_beyond_the_slab_is_still_reported()
    {
        var wider = new[] { new Vector3(0, 0, 3), new Vector3(9, 0, 3), new Vector3(9, 4, 3), new Vector3(0, 4, 3) };
        var model = Build(new LoadPanel(1, wider), new PanelLoad(1, -2));
        var lost = Assert.Single(model.LostLoads);
        Assert.Contains("24 kN", lost);
        var r = LinearStaticAnalysis.Run(model.Model, model.Model.LoadCases[0]);
        Assert.Equal(48, r.Equilibrium.Reactions.Fz, 6);
    }

    /// <summary>
    /// Pano com faixas do vento (formato 65): 2 m de borda a −3 kN/m² e 4 m a −1,5 kN/m², média (2·3 + 4·1,5)/6 = 2. Os elementos da
    /// borda levam a pressão da faixa deles e a força total continua 2·24 = 48 kN.
    /// </summary>
    [Fact]
    public void Wind_bands_reach_the_slab_elements()
    {
        var load = new PanelLoad(1, -2)
        {
            Bands = new PanelLoadBands(new Vector3(1, 0, 0), [new PanelLoadBand(0, -3), new PanelLoadBand(2, -1.5)], -2),
        };
        var model = Build(new LoadPanel(1, Rectangle), load);
        Assert.Empty(model.LostLoads);
        var pressures = model.Model.LoadCases[0].ShellPressures.ToList();
        double CenterX(ShellPressure p) => p.Shell.Nodes.Average(n => n.X);
        var edge = pressures.Where(p => CenterX(p) < 1.5).Select(p => p.Value).ToList();
        var far = pressures.Where(p => CenterX(p) > 2.5).Select(p => p.Value).ToList();
        Assert.NotEmpty(edge);
        Assert.All(edge, v => Assert.Equal(edge[0], v, 9));
        Assert.Equal(2.0, edge[0] / far[0], 6);
        var r = LinearStaticAnalysis.Run(model.Model, model.Model.LoadCases[0]);
        Assert.Equal(48, r.Equilibrium.Reactions.Fz, 6);
    }

    /// <summary>
    /// Pano pequeno dentro da laje (base de uma caixa d'água de 1,3 × 1,3 m, malha de 0,5 m): os elementos com centro dentro
    /// do pano somam outra área (1,0 m² ou 2,25 m²), e a força mudava com a malha. Vale a resultante q·A do pano:
    /// 10 kN/m² · 1,69 m² = 16,9 kN, e nada fica fora do cálculo.
    /// </summary>
    [Fact]
    public void Small_panel_inside_the_slab_keeps_its_resultant()
    {
        var footprint = new[] { new Vector3(2.1, 1.1, 3), new Vector3(3.4, 1.1, 3), new Vector3(3.4, 2.4, 3), new Vector3(2.1, 2.4, 3) };
        var model = Build(new LoadPanel(1, footprint), new PanelLoad(1, -10));
        Assert.Empty(model.LostLoads);
        var r = LinearStaticAnalysis.Run(model.Model, model.Model.LoadCases[0]);
        Assert.Equal(16.9, r.Equilibrium.Reactions.Fz, 6);
    }
}
