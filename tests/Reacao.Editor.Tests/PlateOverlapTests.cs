using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

// Copiar um pavimento sobre outro que já tem laje dobra o peso e as cargas sem nada no desenho: a verificação avisa.
public class PlateOverlapTests
{
    private static readonly Material C30 = new("C30", 26.8e6, 25, 11.2e6);

    private static bool Warned(params Plate[] plates)
    {
        var m = new StructuralModel();
        foreach (var p in plates)
            m.SetPlate(p);
        return AnalysisRunner.Verify(ModelBridge.FromModel(m)).Any(x => x.Code == "LAJES_SOBREPOSTAS" && x.Severity == MessageSeverity.Warning);
    }

    private static Plate Rect(int id, double x0, double y0, double x1, double y1, double z = 3) =>
        new(id, [new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z)], 0.12, C30, 0.5);

    [Fact]
    public void Overlapping_slabs_are_reported_and_neighbours_are_not()
    {
        Assert.True(Warned(Rect(1, 0, 0, 4, 4), Rect(2, 0, 0, 4, 4))); // a mesma laje duas vezes
        Assert.True(Warned(Rect(1, 0, 1, 4, 2), Rect(2, 1, 0, 2, 4))); // em cruz: nenhum vértice dentro da outra
        Assert.False(Warned(Rect(1, 0, 0, 4, 4), Rect(2, 4, 0, 8, 4))); // vizinhas, com o lado em comum
        Assert.False(Warned(Rect(1, 0, 0, 4, 4), Rect(2, 0, 0, 4, 4, z: 6))); // pavimentos diferentes
        var hole = Rect(1, 0, 0, 6, 6) with { Openings = [new Vector3[] { new(1, 1, 3), new(3, 1, 3), new(3, 3, 3), new(1, 3, 3) }] };
        Assert.False(Warned(hole, Rect(2, 1, 1, 3, 3))); // laje que fecha a abertura da outra
    }
}
