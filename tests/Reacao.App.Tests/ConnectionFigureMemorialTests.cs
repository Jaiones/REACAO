using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.App.Tests;

// Figura da ligação no memorial (ConnectionFigure.Svg, da frente Ligações): mesmo pórtico do ConnectionResultsTests, a
// ligação entra no quadro e, nas verificações por extenso, com a figura SVG antes da trilha.
public sealed class ConnectionFigureMemorialTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public void Connection_goes_to_the_memorial_with_its_figure()
    {
        var model = ModelFile.FromJson(ConnectionsModuleTests.Frame());
        model.AddSupport(new Support(model.GetNode(3), [true, true, true, true, true, true]));
        model.AddSupport(new Support(model.GetNode(2), [true, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(model.GetMember(2), LoadDirection.GlobalZ, -20));
        model.AddLoadCase(q);
        model.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(model));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Members = [2, 1] };
        Assert.True(_s.Vm.Registry.Run("model.connections"));
        _s.Vm.Connections!.CreateCommand.Execute(null);
        _s.Vm.RunAnalysisNow();

        var doc = ProjectMemorial.Build(ModelBridge.ToModel(_s.Vm.Session.Document), _s.Vm.LastResults, ApostilaLevel.Technical);
        var connection = Assert.Single(doc.Elements, e => e.Group == ProjectMemorial.ConnectionGroup && e.Name.StartsWith("Ligação", StringComparison.Ordinal)); // as bases pré-dimensionadas ficam de fora
        Assert.StartsWith("<svg", connection.Figure, StringComparison.Ordinal);
        Assert.Contains("<figure class=\"fig\"><svg", doc.ToHtml(), StringComparison.Ordinal);
    }
}
