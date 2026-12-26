using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

// Bases sem ligação gravada (Ligações, PR #1182): o memorial mostra a base que o gerador faria, verificada, como pendência,
// junto da linha que só dizia "placas de base e chumbadores não foram verificados".
public sealed class PreliminaryBaseMemorialTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Supports_without_connection_get_a_preliminary_base_marked_as_pending()
    {
        _s.Vm.Session.OpenJson(Examples.Read("galpao-20x18.reacao"));
        _s.Vm.RunAnalysisNow();
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        Assert.Empty(model.Connections);

        var doc = ProjectMemorial.Build(model, _s.Vm.LastResults!, ApostilaLevel.Technical);

        var bases = doc.Elements.Where(e => e.Name.StartsWith("Base pré-dimensionada", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(bases);
        Assert.All(bases, b => Assert.Contains(b.Notes, n => n.Id == PendingChecks.PreliminaryBaseNote));
        Assert.All(bases.Where(b => b.Status == CheckStatus.Ok), b => Assert.True(b.Pending)); // atende, mas só com a base gravada
        Assert.Equal(model.Supports.Count, bases.Count); // uma por apoio
        Assert.Contains(doc.Outside, l => l.Contains("base(s) de barra de aço no apoio sem ligação", StringComparison.Ordinal)); // como na tela
        Assert.Empty(model.Connections); // o modelo não muda
    }
}
