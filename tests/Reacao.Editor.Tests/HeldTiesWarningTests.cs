using Reacao.Codes.Memorial;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpão gerado em 2ª ordem: as correntes de terça frouxas que a P-Delta mantém ligadas dão ao modelo um travamento que
/// a obra precisa ter. O aviso vai para as pendências do memorial e do resumo, não fica só numa nota do resultado.
/// </summary>
public sealed class HeldTiesWarningTests
{
    // Com 2 trechos por barra na 2ª ordem, a ELU 01 deste galpão acusa a flambagem da terça da cumeeira entre as
    // correntes (com 1 trecho a P-δ da terça escapava); a ELS 02 segue ligando as correntes frouxas.
    [Fact]
    public void Correntes_mantidas_na_2a_ordem_viram_pendencia()
    {
        // Sem os pares de X que o gerador registra (#970): com eles a P-Delta já trata o X como par e não precisa segurar
        // as correntes; aqui vale o caso do X lançado à mão, sem par.
        var doc = ShedSweepTests.Shed(25, 6, 5, 8, 0.10, 0.6) with { BracingPairs = [] };
        var set = AnalysisRunner.Run(doc, 0, TestContext.Current.CancellationToken, secondOrder: true);
        var held = Assert.Single(set.Messages, m => m.Code == "PDELTA_TIRANTES_MANTIDOS" && m.Text.StartsWith("ELS 02", StringComparison.Ordinal));
        Assert.Equal(MessageSeverity.Warning, held.Severity);
        Assert.Contains("confira", held.Text, StringComparison.Ordinal);

        var memorial = ProjectMemorial.Build(ModelBridge.ToModel(doc), set, ApostilaLevel.Technical);
        Assert.Contains(memorial.Outside, line => line.Contains("ficaram ligadas na 2ª ordem", StringComparison.Ordinal));
    }
}
