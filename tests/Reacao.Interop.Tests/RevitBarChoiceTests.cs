using Reacao.Interop.Revit;
using Xunit;

namespace Reacao.Interop.Tests;

public class RevitBarChoiceTests
{
    [Fact]
    public void Bars_leave_the_middle_only_when_the_measures_meet()
    {
        // Lugar da medida de cada opção: os dois primeiros conjuntos se encontram no meio, o terceiro está longe.
        double[][] places = [[5, 2, 8], [5, 3], [20, 1]];
        var chosen = RevitBarChoice.Pick([3, 2, 2], (_, o) => o, (i, o, j, p) => Math.Abs(places[i][o] - places[j][p]) < 2 ? 10 : 0);
        Assert.Equal(0, chosen[2]);
        Assert.Equal(1, chosen[0] + chosen[1]);
        Assert.True(Math.Abs(places[0][chosen[0]] - places[1][chosen[1]]) >= 2);
    }
}
