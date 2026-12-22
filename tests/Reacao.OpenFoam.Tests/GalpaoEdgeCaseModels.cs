using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Formas de galpão em que a NBR 6123:2023 ou a aproximação do gerador podem ficar contra a segurança: lanternim,
/// cobertura isolada (com e sem obstrução embaixo) e galpão com um lado aberto. Resultados do túnel em docs/benchmarks.md.
/// </summary>
public class GalpaoEdgeCaseModels
{
    private const double Tan10 = 0.17632698070846498;

    /// <summary>
    /// Galpão 40 × 20 m, duas águas a θ = 10° com cumeeira ao longo de X, beiral a 6 m e lanternim de 4 m de largura
    /// (8 ≤ y ≤ 12) com faces verticais de 1,5 m. Panos: 1 e 2 paredes de beiral y = 0 e y = 20; 3 e 4 oitões x = 0 e
    /// x = 40; 5 e 6 águas do telhado (y ≤ 8 e y ≥ 12); 7 e 8 faces do lanternim (y = 8 e y = 12); 9 e 10 águas do lanternim.
    /// </summary>
    internal static StructuralModel Lantern()
    {
        const double eave = 6, lift = 1.5;
        var (z8, top) = (eave + 8 * Tan10, eave + 8 * Tan10 + lift);
        var apex = top + 2 * Tan10;
        (double Y, double Z)[] profile = [(0, eave), (8, z8), (8, top), (10, apex), (12, top), (12, z8), (20, eave)];
        var m = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, eave), P(0, 0, eave)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, eave), P(40, 20, eave), P(40, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(3, [P(0, 20, 0), P(0, 0, 0), .. profile.Select(t => P(0, t.Y, t.Z))]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), .. profile.Reverse().Select(t => P(40, t.Y, t.Z))]));
        void Strip(int id, (double Y, double Z) a, (double Y, double Z) b) => m.SetLoadPanel(new LoadPanel(id, [P(0, a.Y, a.Z), P(40, a.Y, a.Z), P(40, b.Y, b.Z), P(0, b.Y, b.Z)]));
        Strip(5, profile[0], profile[1]);
        Strip(6, profile[5], profile[6]);
        Strip(7, profile[1], profile[2]);
        Strip(8, profile[4], profile[5]);
        Strip(9, profile[2], profile[3]);
        Strip(10, profile[3], profile[4]);
        return m;
    }

    /// <summary>
    /// Cobertura isolada de 20 m ao longo de X por 10 m em Y, beiral a 5 m, com um nó no chão (o pilar). Duas águas:
    /// cumeeira em y = 5, θ = 10°, panos 1 (y ≤ 5) e 2; uma água: sobe de y = 0 a y = 10, pano 1. Com obstrução: bloco
    /// fechado de 20 × 4 × 3,5 m embaixo, junto a y = 10 (panos 20 a 24, sem carga de vento conferida).
    /// </summary>
    internal static StructuralModel Canopy(bool gable, bool obstructed)
    {
        const double eave = 5;
        var m = new StructuralModel();
        m.AddNode(1, 10, 5, 0);
        Vector3 P(double x, double y, double z) => new(x, y, z);
        if (gable)
        {
            var ridge = eave + 5 * Tan10;
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, eave), P(20, 0, eave), P(20, 5, ridge), P(0, 5, ridge)]));
            m.SetLoadPanel(new LoadPanel(2, [P(0, 5, ridge), P(20, 5, ridge), P(20, 10, eave), P(0, 10, eave)]));
        }
        else
            m.SetLoadPanel(new LoadPanel(1, [P(0, 0, eave), P(20, 0, eave), P(20, 10, eave + 10 * Tan10), P(0, 10, eave + 10 * Tan10)]));
        if (obstructed)
        {
            const double h = 3.5;
            m.SetLoadPanel(new LoadPanel(20, [P(0, 6, 0), P(20, 6, 0), P(20, 6, h), P(0, 6, h)]));
            m.SetLoadPanel(new LoadPanel(21, [P(0, 10, 0), P(0, 10, h), P(20, 10, h), P(20, 10, 0)]));
            m.SetLoadPanel(new LoadPanel(22, [P(0, 6, 0), P(0, 6, h), P(0, 10, h), P(0, 10, 0)]));
            m.SetLoadPanel(new LoadPanel(23, [P(20, 6, 0), P(20, 10, 0), P(20, 10, h), P(20, 6, h)]));
            m.SetLoadPanel(new LoadPanel(24, [P(0, 6, h), P(20, 6, h), P(20, 10, h), P(0, 10, h)]));
        }

        return m;
    }

    /// <summary>
    /// Prisma 40 × 20 × 6 m de cobertura plana: panos 1 e 2 paredes y = 0 e y = 20, 3 e 4 oitões x = 0 e x = 40, 5 a
    /// cobertura. Com <paramref name="open"/>, o oitão x = 0 fica de fora (lado aberto) e o túnel vê ar dos dois lados.
    /// </summary>
    internal static StructuralModel OpenSide(bool open)
    {
        Vector3 P(double x, double y, double z) => new(x, y, z);
        var m = new StructuralModel();
        m.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        if (!open) m.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 20, 6), P(0, 20, 0)]));
        m.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 20, 6), P(0, 20, 6)]));
        return m;
    }

    [Fact]
    public void Generator_reads_each_shape()
    {
        var code = Nbr6123.Edition2023;
        var lantern = WindCaseGenerator.Generate(Lantern(), code, 30, 1, TerrainCategory.III, null, 3, [0.0], [0.0, 90.0]);
        Assert.Contains(lantern.Warnings, w => w.StartsWith("Lanternim: 2 face"));
        foreach (var gable in new[] { true, false })
        {
            var canopy = WindCaseGenerator.Generate(Canopy(gable, false), code, 30, 1, TerrainCategory.III, null, 3, [0.0], [90.0, 270.0]);
            Assert.Contains(canopy.Warnings, w => w.StartsWith("Cobertura isolada (7.2"));
            Assert.NotEmpty(canopy.Cases);
        }

        var opened = WindCaseGenerator.Generate(OpenSide(false), code, 30, 1, TerrainCategory.III, null, 3, [0.0], [0.0], opening: new WindDominantOpening(3, 6));
        Assert.Contains(opened.Warnings, w => w.Contains("abertura dominante no pano 3 a barlavento"));
        Assert.Empty(OpenFoamCaseBuilder.FreePanels(OpenSide(false).LoadPanels.ToList()));
        Assert.Equal(new[] { 1, 2, 4, 5 }, OpenFoamCaseBuilder.FreePanels(OpenSide(true).LoadPanels.ToList()).Order());
        Assert.Equal(new[] { 1, 2 }, OpenFoamCaseBuilder.FreePanels(Canopy(true, true).LoadPanels.ToList()).Order());
    }
}
