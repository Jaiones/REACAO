using Xunit;
using Reacao.Core.Model;
using Reacao.Editor.Session;

namespace Reacao.Editor.Tests;

/// <summary>Aviso ao abrir projeto com a viga alavanca ao longo da própria divisa (PR 1839). Geometria conferida à mão:
/// divisa em x = 0, excentricidade +x; o pilar ao lado na mesma divisa (0; 3,5) faz 90° com ela, o de dentro (4; 0) faz 0°.</summary>
public class SidewaysLeverFixTests
{
    [Theory]
    [InlineData(3, true)]   // vizinho na própria divisa
    [InlineData(2, false)]  // pilar para dentro da planta
    public void Avisa_so_a_alavanca_que_corre_ao_longo_da_divisa(int lever, bool warns)
    {
        var model = new StructuralModel { SavedFixLevel = null }; // gravado antes do nível (formato < 50)
        model.AddNode(1, 0, 0, 0);
        model.AddNode(2, 4, 0, 0);
        model.AddNode(3, 0, 3.5, 0);
        model.Foundations = [new Foundation(1, FoundationKind.EdgeFooting, [new(1, 0.2, 0.4)], 1.6, 0.9, 0.5, 0.04, 25_000) { OffsetX = 0.35, LeverNode = lever }];
        var fix = SafetyFixes.All.Single(f => f.Pr == 1839);
        Assert.Equal(warns, fix.Applies(model));
        Assert.Equal(warns, SafetyFixes.Missing(67, model).Any(f => f.Pr == 1839));
    }
}
