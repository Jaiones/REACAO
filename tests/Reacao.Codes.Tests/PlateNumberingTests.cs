using Reacao.Core.Model;
using Reacao.Core.Preprocessing;

namespace Reacao.Codes.Tests;

/// <summary>
/// Numeração estável dos elementos das placas no modelo de análise: cada placa n fica com os números
/// n·100 000 + 1 em diante, então mudar a malha de uma placa não renumera a outra, e o mesmo modelo dá os mesmos
/// números a cada cálculo.
/// </summary>
public class PlateNumberingTests
{
    private static readonly Material Concrete = new("C30", 30e6, 0, 12.5e6) { Kind = MaterialKind.CastInPlaceConcrete };

    private static IReadOnlyList<Vector3> Square(double x0) =>
        new[] { new Vector3(x0, 0, 0), new Vector3(x0 + 4, 0, 0), new Vector3(x0 + 4, 4, 0), new Vector3(x0, 4, 0) };

    [Fact]
    public void ShellNumbersDoNotDependOnOtherPlates()
    {
        var model = new StructuralModel();
        model.SetPlate(new Plate(1, Square(0), 0.12, Concrete, 1.0));
        model.SetPlate(new Plate(2, Square(10), 0.12, Concrete, 1.0));
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(2, -5));
        var first = AnalysisModel.Build(model);
        Assert.Equal(Enumerable.Range(100_001, 16), first.PlateShells[1]);
        Assert.Equal(Enumerable.Range(200_001, 16), first.PlateShells[2]);
        Assert.Equal(16, first.Model.LoadCases[0].ShellPressures.Count);
        Assert.Equal(first.PlateShells[2], AnalysisModel.Build(model).PlateShells[2]);

        model.SetPlate(new Plate(1, Square(0), 0.12, Concrete, 0.5));
        var finer = AnalysisModel.Build(model);
        Assert.Equal(64, finer.PlateShells[1].Count);
        Assert.Equal(first.PlateShells[2], finer.PlateShells[2]);
        Assert.Equal(
            first.PlateShells[2].Select(id => first.Model.GetShell(id).Area),
            finer.PlateShells[2].Select(id => finer.Model.GetShell(id).Area));
    }
}
