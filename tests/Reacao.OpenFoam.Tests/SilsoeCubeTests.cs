using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Xunit;

namespace Reacao.OpenFoam.Tests;

/// <summary>
/// Cubo de Silsoe (6 m) contra o ensaio em escala real publicado em H. L. Gough, J. F. Barlow, Z. Luo, M.-F. King,
/// C. H. Halios e A. S. I. Grimmond, "Evaluating single-sided natural ventilation models against full-scale
/// idealised measurements: Impact of wind direction and turbulence", Journal of Wind Engineering and Industrial
/// Aerodynamics 191 (2019), seção 4.3 (acesso aberto, CC BY 4.0): na face de barlavento, com o vento normal a ela
/// (θref = 0 ± 5°), Cp médio de 0,85 na linha central, com q na altura do cubo; terreno aberto com z0 de 0,006 a
/// 0,01 m. Aqui: categoria I (z0 = 0,005 m), malha média, face de barlavento dividida em 3 × 3 panos de 2 m; o pano
/// central (pano 5) representa o meio da linha central. Critério: não ficar abaixo do ensaio por mais de 0,05 (lado
/// contra a segurança) e não passar dele por mais de 0,2, a dispersão entre estudos na face de barlavento citada na
/// mesma seção. A rodada de 22/12/2026 (v2506) deu +1,02; resultados em docs/benchmarks.md. Roda só com
/// REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1 (cerca de 6 min em 4 núcleos).
/// </summary>
[Trait("Category", "OpenFoamValidacao")]
public class SilsoeCubeTests
{
    /// <summary>Panos 1 a 9: face x = 0 em grade 3 × 3 (y, depois z); 10 a 13: x = 6, y = 0, y = 6 e cobertura.</summary>
    internal static StructuralModel Cube()
    {
        var m = new StructuralModel();
        var id = 0;
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 3; i++)
            {
                double y0 = 2 * i, z0 = 2 * j;
                m.SetLoadPanel(new LoadPanel(++id, [new(0, y0, z0), new(0, y0, z0 + 2), new(0, y0 + 2, z0 + 2), new(0, y0 + 2, z0)]));
            }

        m.SetLoadPanel(new LoadPanel(++id, [new(6, 0, 0), new(6, 6, 0), new(6, 6, 6), new(6, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(++id, [new(0, 0, 0), new(6, 0, 0), new(6, 0, 6), new(0, 0, 6)]));
        m.SetLoadPanel(new LoadPanel(++id, [new(0, 6, 0), new(0, 6, 6), new(6, 6, 6), new(6, 6, 0)]));
        m.SetLoadPanel(new LoadPanel(++id, [new(0, 0, 6), new(6, 0, 6), new(6, 6, 6), new(0, 6, 6)]));
        return m;
    }

    [Fact]
    public async Task Windward_centre_matches_full_scale()
    {
        var bashrc = Environment.GetEnvironmentVariable("REACAO_OPENFOAM");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(bashrc) || Environment.GetEnvironmentVariable("REACAO_OPENFOAM_VALIDACAO") != "1",
            "Validação longa: precisa de REACAO_OPENFOAM e REACAO_OPENFOAM_VALIDACAO=1.");
        var installation = OpenFoamLocator.Locate(bashrc)!;
        var foamCase = OpenFoamCaseBuilder.Build(Cube(), Nbr6123.Edition2023, 30, 1, TerrainCategory.I, null, 3, 0, installation.Line, MeshLevel.Medium);
        var dir = Path.Combine(Path.GetTempPath(), "reacao-of-silsoe-" + Guid.NewGuid().ToString("N"));
        try
        {
            var run = await OpenFoamRunner.RunAsync(installation, foamCase, dir, TimeSpan.FromHours(1), TestContext.Current.CancellationToken);
            var centre = run.Coefficients.Single(k => k.Panel == 5).Cp;
            Assert.True(centre >= 0.85 - 0.05 && centre <= 0.85 + 0.2, $"Cp no centro da face de barlavento {centre:0.00}, ensaio 0,85.");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
