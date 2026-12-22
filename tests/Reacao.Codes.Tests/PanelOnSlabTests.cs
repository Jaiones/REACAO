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
}
