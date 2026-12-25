using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>Sem rodar junto com os outros testes: o documento e o cálculo guardados são um só para o processo inteiro.</summary>
[CollectionDefinition(nameof(AnalysisCacheTests), DisableParallelization = true)]
public sealed class AnalysisCacheCollection;

[Collection(nameof(AnalysisCacheTests))]
public sealed class AnalysisCacheTests
{
    /// <summary>
    /// As leituras seguidas do mesmo arquivo reaproveitam o documento e o cálculo; gravado o arquivo de novo, a leitura
    /// seguinte calcula outra vez. Com o dobro da carga, o aproveitamento dobra (M = q·L²/8 e V = q·L/2; Martha, Análise
    /// de Estruturas, 2. ed., 2017, cap. 3).
    /// </summary>
    [Fact]
    public void Leituras_seguidas_reaproveitam_o_calculo_ate_o_arquivo_mudar()
    {
        var path = DesignToolsTests.Save(DesignToolsTests.Beam());
        try
        {
            var (first, _) = ReadTools.Open(path);
            Assert.Same(first, ReadTools.Open(path).Document);
            Assert.Same(AssistantReports.Analyze(first), AssistantReports.Analyze(first));
            var before = DesignTools.Checks(path, barra: 1).Barras.Single();

            ModelFile.Save(DesignToolsTests.Beam(2 * DesignToolsTests.Q), path);
            Assert.NotSame(first, ReadTools.Open(path).Document);
            var after = DesignTools.Checks(path, barra: 1).Barras.Single();
            Assert.Equal(2 * before.Aproveitamento!.Value, after.Aproveitamento!.Value, 6); // viga sem força normal: tudo linear em q
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }
}
