using Xunit;
using System.Globalization;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Geração do caso do OpenFOAM (F.2, ADR 0230) sobre o galpão de 40 × 20 m dos testes do 5.1c: beiral a 6 m, cumeeira a
/// 8 m, V0 = 30 m/s, S1 = 1, categoria III, S3 grupo 3 (1,00), NBR 6123:2023.
/// </summary>
public class OpenFoamCaseTests
{
    internal static StructuralModel Shed()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        return model;
    }

    internal static OpenFoamCase Build(double direction, OpenFoamLine line = OpenFoamLine.OpenCfd, MeshLevel level = MeshLevel.Medium) =>
        OpenFoamCaseBuilder.Build(Shed(), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, direction, line, level);

    /// <summary>
    /// Perfil de entrada = Vk(z) = V0·S1·S2(z)·S3 da NBR 6123:2023 (4.2, 5.3.3, Tabelas 1 e 2). No topo do galpão:
    /// S2 = 0,94·0,98·(8/10)^0,105 = 0,89987, Vk = 26,996 m/s (mesma conta à mão dos testes do 5.1c). Abaixo de 5 m vale
    /// o S2 de 5 m (Tabela 3).
    /// </summary>
    [Fact]
    public void Inlet_profile_is_the_NBR_6123_characteristic_speed()
    {
        var c = Build(0);
        Assert.Equal(26.996, c.Inlet.ReferenceSpeed, 2);
        var code = Nbr6123.Edition2023;
        for (var i = 0; i < c.Inlet.Heights.Count; i++)
        {
            var z = c.Inlet.Heights[i];
            var s2 = code.S2(TerrainCategory.III, BuildingClass.B, Math.Max(z, 1e-3)).Value;
            Assert.Equal(30 * s2, c.Inlet.Speeds[i], 9);
        }

        Assert.All(c.Inlet.Heights.Zip(c.Inlet.Speeds).Where(p => p.First <= 5), p => Assert.Equal(c.Inlet.Speeds[0], p.Second, 12));
        var file = c.Files["constant/boundaryData/inlet/0/U"];
        Assert.Contains($"({c.Inlet.Speeds[^1].ToString("0.#########", CultureInfo.InvariantCulture)} 0 0)", file);
    }

    /// <summary>
    /// Turbulência da entrada por Richards e Hoxey (1993): categoria III com z0 = 0,3 m e u* = κ·Vk(h)/ln((h + z0)/z0)
    /// = 0,41·26,996/ln(8,3/0,3) = 3,3336 m/s; k = u*²/√Cμ = u*²/0,3 e ω(z) = u*/(κ·√Cμ·(z + z0)), de ε = u*³/(κ(z + z0))
    /// e ω = ε/(Cμ·k).
    /// </summary>
    [Fact]
    public void Inlet_turbulence_by_Richards_and_Hoxey()
    {
        var p = Build(0).Inlet;
        var u = 0.41 * p.ReferenceSpeed / Math.Log(8.3 / 0.3);
        Assert.Equal(3.3336, u, 4);
        Assert.Equal(u, p.FrictionVelocity, 12);
        Assert.Equal(u * u / 0.3, p.TurbulentKineticEnergy, 12);
        Assert.Equal(u / (0.41 * 0.3 * 10.3), p.SpecificDissipation(10), 12);
    }

    /// <summary>
    /// Domínio pelas diretrizes COST 732 (Franke et al., 2007) e AIJ (Tominaga et al., 2008): 10H a montante (o dobro do mínimo), 15H a
    /// jusante, topo a 6H (5H acima da edificação) e laterais de 5H, alargadas até a obstrução ficar em 3%.
    /// </summary>
    [Fact]
    public void Domain_follows_COST_732_and_AIJ()
    {
        var d = Build(90).Domain; // vento em +Y: frente de 40 m, profundidade de 20 m
        const double h = 8;
        Assert.Equal(-10 - 10 * h, d.XMin, 9);
        Assert.Equal(10 + 15 * h, d.XMax, 9);
        Assert.Equal(6 * h, d.ZTop, 9);
        // W = 40 m: 5H = 40 m daria 40·8/(120·48) = 5,6%; a lateral cresce até (40/0,18 − 40)/2 = 91,11 m.
        Assert.Equal(0.03, d.Blockage, 9);
        Assert.Equal(-20 - (40 / 0.18 - 40) / 2, d.YMin, 9);
        // Frente de 20 m: com 5H daria 20·8/(100·48) = 3,3%, e também alarga até 3%.
        Assert.Equal(0.03, Build(0).Domain.Blockage, 9);
        Assert.Equal(h / 6, d.CellSize, 12);
        Assert.Equal(h / 4, Build(0, level: MeshLevel.Coarse).Domain.CellSize, 12);
    }

    /// <summary>Vento a 90° gira o modelo de −90°: a parede y = 0 (pano 1) fica a barlavento, de frente para −x.</summary>
    [Fact]
    public void Geometry_is_rotated_so_wind_blows_along_plus_x()
    {
        var c = Build(90);
        Assert.Equal(new Vector3(20, 10, 0), c.Origin);
        var stl = c.Files["constant/triSurface/edificacao.stl"];
        Assert.Equal(6, stl.Split('\n').Count(l => l.StartsWith("solid pano_")));
        var pano1 = stl[stl.IndexOf("solid pano_1", StringComparison.Ordinal)..stl.IndexOf("endsolid pano_1", StringComparison.Ordinal)];
        var xs = pano1.Split('\n').Where(l => l.TrimStart().StartsWith("vertex")).Select(l => double.Parse(l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture));
        Assert.All(xs, x => Assert.Equal(-10, x, 9));
        Assert.Contains("pano_6 { name pano_6; }", c.Files["system/snappyHexMeshDict"]);
    }

    /// <summary>
    /// Campos gravados a cada 100 iterações, só o último guardado: uma rodada que cai no meio (contêiner reiniciado, 26/12,
    /// malha média na iteração 223 de 800) retoma da última gravação em vez de recomeçar.
    /// </summary>
    [Fact]
    public void Fields_are_written_every_100_iterations()
    {
        var medium = Build(0).Files["system/controlDict"]; // 800 iterações
        Assert.Contains("endTime 800;", medium);
        Assert.Contains("writeInterval 100;", medium);
        Assert.Contains("purgeWrite 1;", medium);
        var short60 = OpenFoamCaseBuilder.Build(Shed(), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse, iterations: 60);
        Assert.Contains("writeInterval 60;", short60.Files["system/controlDict"]);
        Assert.Equal([100, 60, 70, 97, 101], new[] { 4000, 120, 350, 97, 101 }.Select(OpenFoamCaseBuilder.WriteInterval)); // a última também gravada
    }

    /// <summary>As duas linhas diferem no solver, no ponto interno do snappyHexMesh e nos nomes dos arquivos físicos.</summary>
    [Fact]
    public void Dialects_of_the_two_lines()
    {
        var esi = Build(0, OpenFoamLine.OpenCfd);
        var org = Build(0, OpenFoamLine.Foundation);
        Assert.Contains("application simpleFoam;", esi.Files["system/controlDict"]);
        Assert.Contains("solver incompressibleFluid;", org.Files["system/controlDict"]);
        Assert.Contains("locationInMesh", esi.Files["system/snappyHexMeshDict"]);
        Assert.Contains("insidePoint", org.Files["system/snappyHexMeshDict"]);
        Assert.Contains("esteira { mode inside; levels ((1e15 1)); }", esi.Files["system/snappyHexMeshDict"]);
        Assert.Contains("esteira { mode inside; level 1; }", org.Files["system/snappyHexMeshDict"]);
        Assert.True(esi.Files.ContainsKey("constant/turbulenceProperties"));
        Assert.True(org.Files.ContainsKey("constant/momentumTransport"));
        Assert.Equal("foamRun", org.Solver);
    }

    [Fact]
    public void Case_from_model_wind_settings_and_writing()
    {
        var model = Shed();
        model.Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2] };
        var c = OpenFoamCaseBuilder.Build(model, 0, OpenFoamLine.OpenCfd);
        Assert.Equal(26.996, c.Inlet.ReferenceSpeed, 2);
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-" + Guid.NewGuid().ToString("N"));
        try
        {
            c.WriteTo(dir);
            Assert.True(File.Exists(Path.Combine(dir, "system", "blockMeshDict")));
            Assert.True(File.Exists(Path.Combine(dir, "constant", "boundaryData", "inlet", "0", "U")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// Cobertura em L (40 × 20 menos o canto 20 × 10, área 600 m²), começando num vértice de onde o leque
    /// sairia do pano. Os triângulos somam a área do L sem sobrepor e todos apontam para cima.
    /// </summary>
    [Fact]
    public void Concave_panel_is_triangulated_inside_its_outline()
    {
        var l = new List<Vector3> { new(20, 20, 6), new(0, 20, 6), new(0, 0, 6), new(40, 0, 6), new(40, 10, 6), new(20, 10, 6) };
        var tris = OpenFoamCaseBuilder.Triangles(l);
        Assert.Equal(4, tris.Count);
        var up = tris.Select(t => Vector3.Cross(l[t.B] - l[t.A], l[t.C] - l[t.A]).Z / 2).ToList();
        Assert.All(up, a => Assert.True(a > 0));
        Assert.Equal(600, up.Sum(), 9);
    }

    /// <summary>
    /// Pano solto: a casca fechada (prisma, L, telhado múltiplo com shed) não tem nenhum; platibanda e marquise têm ar
    /// dos dois lados e viram chapa na malha, com frente e verso lidos à parte e as bordas fora do Cp.
    /// </summary>
    [Fact]
    public void Panels_with_air_on_both_sides_become_plates()
    {
        Assert.Empty(OpenFoamCaseBuilder.FreePanels(Nbr6123BenchmarkTests.Prism().LoadPanels.ToList()));
        Assert.Empty(OpenFoamCaseBuilder.FreePanels(Nbr6123BenchmarkTests.LPlan().LoadPanels.ToList()));
        Assert.Empty(OpenFoamCaseBuilder.FreePanels(Nbr6123BenchmarkTests.MultiSpan(true).LoadPanels.ToList()));
        var parapet = Nbr6123BenchmarkTests.WithParapetOrCanopy(true);
        Assert.Equal([6, 7, 8, 9], OpenFoamCaseBuilder.FreePanels(parapet.LoadPanels.ToList()).Order());
        Assert.Equal([6], OpenFoamCaseBuilder.FreePanels(Nbr6123BenchmarkTests.WithParapetOrCanopy(false).LoadPanels.ToList()));

        var c = OpenFoamCaseBuilder.Build(parapet, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        Assert.Equal([6, 7, 8, 9], c.FreePanels);
        Assert.Contains("solid pano_6_verso", c.Files["constant/triSurface/edificacao.stl"]);
        Assert.Contains("pano_6_borda { name pano_6_borda; }", c.Files["system/snappyHexMeshDict"]);
        Assert.Contains("pano_6_verso { type surfaceFieldValue;", c.Files["system/controlDict"]);
        Assert.DoesNotContain("pano_6_borda { type", c.Files["system/controlDict"]);
        Assert.Contains(c.Warnings, w => w.StartsWith("Panos soltos", StringComparison.Ordinal));
    }

    /// <summary>
    /// Vizinho do arquivo (formato 41) a montante do prisma vira bloco fechado no STL, sem Cp; o que sai do domínio fica de
    /// fora com aviso.
    /// </summary>
    [Fact]
    public void Neighbor_buildings_become_obstacles_without_cp()
    {
        var m = Nbr6123BenchmarkTests.Prism();
        m.NeighborBuildings = [new NeighborBuilding([new(-26, 0, 0), new(-6, 0, 0), new(-6, 20, 0), new(-26, 20, 0)], 6),
                               new NeighborBuilding([new(-900, 0, 0), new(-880, 0, 0), new(-880, 20, 0), new(-900, 20, 0)], 6)];
        var c = OpenFoamCaseBuilder.Build(m, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        var stl = c.Files["constant/triSurface/edificacao.stl"];
        Assert.Contains("solid vizinho_1", stl);
        Assert.DoesNotContain("vizinho_2", stl);
        Assert.Contains("vizinho_1 { name vizinho_1; }", c.Files["system/snappyHexMeshDict"]);
        Assert.DoesNotContain("vizinho_1 {", c.Files["system/controlDict"]);
        Assert.Contains(c.Warnings, w => w == "Edificações vizinhas: 1 bloco(s) no túnel, como obstáculo, sem Cp.");
        Assert.Contains(c.Warnings, w => w.Contains("1 bloco(s) fora do domínio"));
        // A base no chão desce uma célula (6/4 = 1,5 m) para não coincidir com a face do chão.
        Assert.Contains(stl.Split('\n'), l => l.StartsWith("      vertex", StringComparison.Ordinal) && l.EndsWith(" -1.5", StringComparison.Ordinal));
    }
}
