using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Prédios em planta H contra o ensaio em túnel de vento de T. A. M. de Carvalho, F. V. M. da Silva, F. Bre,
/// J. M. Gimenez e L. C. Labaki, "Experimental wind pressure database of low-rise and H-shaped buildings", Zenodo,
/// versão 1.0 (2023), DOI 10.5281/zenodo.8257276, licença CC BY 4.0. Ensaio no túnel do LNEC (Lisboa), camada limite
/// suburbana, 20 direções; Cp médio por tomada, com a pressão de referência do ensaio. Três modelos com B = L' + 2·B'
/// de 0,334 m: M1 (L = 0,334, H = 0,334), M2 (L = 0,334, H = 0,083) e M3 (L = 0,835, H = 0,334), reentrância de
/// largura W = 0,134 m e fundo D de 0,086 m (M1, M2) ou 0,251 m (M3). Aqui na escala 1:100, categoria III, malha grossa,
/// Cp referido a q(h) no topo. Os valores abaixo são a média simples das tomadas de cada face, tirada dos arquivos
/// M?_<face>.csv; ângulo do ensaio D0 = vento contra as faces B e F (90° do Reação), D90 = contra a face A (0° do
/// Reação). Critério: a face de barlavento principal e a cobertura a até 0,25 do ensaio. As faces dentro da
/// reentrância diferem mais (até 0,72 no M2 a 0°); resultados da rodada de 26/12/2026 (v2506) em docs/benchmarks.md.
/// Roda só com REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1 (1 a 6 min por direção em 4 núcleos).
/// </summary>
[Trait("Category", "OpenFoamValidacao")]
public class HShapeBuildingTests
{
    /// <summary>Faces na ordem dos panos 1 a 13.</summary>
    internal const string Faces = "BCDEFGHIJKLAM";

    /// <summary>
    /// Planta em H em metros (escala 1:100 do ensaio): panos 1 a 12 são as faces B, C, D, E, F, G, H, I, J, K, L e A, na
    /// ordem do contorno a partir de (0, 0); o pano 13 é a cobertura M, côncava.
    /// </summary>
    internal static StructuralModel HPlan(double height, double length, double notch)
    {
        (double X, double Y)[] o =
        [
            (0, 0), (10.02, 0), (10.02, notch), (23.38, notch), (23.38, 0), (33.4, 0), (33.4, length),
            (23.38, length), (23.38, length - notch), (10.02, length - notch), (10.02, length), (0, length),
        ];
        var m = new StructuralModel();
        for (var i = 0; i < o.Length; i++)
        {
            var (a, b) = (o[i], o[(i + 1) % o.Length]);
            m.SetLoadPanel(new LoadPanel(i + 1, [new(a.X, a.Y, 0), new(b.X, b.Y, 0), new(b.X, b.Y, height), new(a.X, a.Y, height)]));
        }

        m.SetLoadPanel(new LoadPanel(13, o.Select(p => new Vector3(p.X, p.Y, height)).ToArray()));
        return m;
    }

    internal static StructuralModel Model(string name) => name switch
    {
        "M1" => HPlan(33.4, 33.4, 8.59),
        "M2" => HPlan(8.333, 33.4, 8.59),
        _ => HPlan(33.4, 83.5, 25.05),
    };

    /// <summary>Os três modelos fecham sem fresta e viram caso com um patch por face.</summary>
    [Theory]
    [InlineData("M1")]
    [InlineData("M2")]
    [InlineData("M3")]
    public void H_models_build_closed_cases(string name)
    {
        var model = Model(name);
        Assert.Equal(0, OpenFoamCaseBuilder.Gaps(model.LoadPanels.ToList(), close: false).Count);
        var c = OpenFoamCaseBuilder.Build(model, Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse);
        Assert.Equal(Enumerable.Range(1, 13), c.Panels.Order());
    }

    // Média das tomadas por face, na ordem de Faces, para a direção do Reação (0° = ensaio D90, 90° = D0, 45° = D45).
    [Theory]
    [InlineData("M1", 0.0, new[] { -0.66, -0.32, -0.31, -0.14, -0.24, -0.14, -0.24, -0.14, -0.32, -0.32, -0.66, 0.69, -0.52 })]
    [InlineData("M1", 90.0, new[] { 0.55, 0.59, 0.62, 0.59, 0.55, -0.53, -0.34, -0.13, -0.27, -0.13, -0.34, -0.53, -0.57 })]
    [InlineData("M1", 45.0, new[] { 0.48, 0.44, 0.48, 0.55, 0.24, -0.41, -0.63, -0.39, -0.56, -0.42, -0.53, 0.47, -0.59 })]
    [InlineData("M2", 0.0, new[] { -0.48, -0.19, -0.16, 0.12, -0.08, -0.16, -0.08, 0.12, -0.16, -0.19, -0.48, 0.65, -0.40 })]
    [InlineData("M2", 90.0, new[] { 0.70, 0.31, 0.52, 0.31, 0.70, -0.21, -0.18, -0.23, -0.28, -0.23, -0.18, -0.21, -0.42 })]
    [InlineData("M2", 45.0, new[] { 0.53, 0.19, 0.39, 0.58, 0.36, -0.33, -0.30, -0.33, -0.52, -0.43, -0.49, 0.40, -0.49 })]
    [InlineData("M3", 0.0, new[] { -0.67, -0.79, -0.29, -0.62, -0.07, -0.38, -0.07, -0.62, -0.29, -0.79, -0.67, 0.42, -0.52 })]
    [InlineData("M3", 90.0, new[] { 0.70, 0.16, 0.59, 0.16, 0.70, -0.39, -0.03, -0.27, 0.01, -0.27, -0.03, -0.39, -0.17 })]
    public async Task Main_faces_follow_the_wind_tunnel(string name, double direction, double[] test)
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc) || Environment.GetEnvironmentVariable("REACAO_OPENFOAM_VALIDACAO") != "1",
            "Validação longa: precisa de REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1.");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var foamCase = OpenFoamCaseBuilder.Build(Model(name), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, direction, installation.Line, MeshLevel.Coarse);
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-h-" + Guid.NewGuid().ToString("N"));
        try
        {
            var run = await OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
            var cp = run.Coefficients.ToDictionary(k => k.Panel, k => k.Cp);
            // Barlavento principal: A a 0°, B e F a 90°; a 45° o vento pega A e B de lado e só a cobertura entra.
            int[] main = direction switch { 0 => [12, 13], 90 => [1, 5, 13], _ => [13] };
            foreach (var p in main)
                Assert.True(Math.Abs(cp[p] - test[p - 1]) <= 0.25, $"Face {Faces[p - 1]}: Cp {cp[p]:0.00} contra {test[p - 1]:0.00} do ensaio.");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
