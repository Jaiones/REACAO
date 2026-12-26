using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Ligação com modo de falha que a verificação não cobre (ConnectionCheckResult.Pending, #1371: cone dos chumbadores
// tracionados sem a fundação no modelo): sai "atende com pendência" no memorial, nunca "atende" (coordenador, 26/12).
public sealed class ConnectionPendingMemorialTests
{
    [Fact]
    public void Pulled_base_with_cone_pending_is_ok_with_pending_in_the_memorial()
    {
        var model = ModelFile.FromJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")));
        var set = AnalysisRunner.Run(ModelBridge.FromModel(model), 1, TestContext.Current.CancellationToken);
        var doc = ProjectMemorial.Build(model, set, ApostilaLevel.Technical);

        var bases = doc.Elements.Where(e => e.Group == ProjectMemorial.ConnectionGroup).ToList();
        Assert.NotEmpty(bases);
        var pending = bases.Where(e => e.Notes.Any(n => n.Id == PendingChecks.ConnectionPendingNote)).ToList();
        Assert.NotEmpty(pending); // vento levanta o galpão: chumbadores tracionados
        Assert.All(pending.Where(e => e.Status == CheckStatus.Ok), e => Assert.True(e.Pending));
        Assert.All(pending, e => Assert.Contains(e.Notes, n => n.Message.Contains("cone", StringComparison.Ordinal)));
    }
}
