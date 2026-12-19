using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Formato 15 (ADR 0059) no editor: vento, origem dos casos e pisos da redução atravessam o documento.</summary>
public sealed class WindFileTests
{
    [Fact]
    public void Wind_and_floors_cross_the_document_and_a_duplicated_case_is_the_users()
    {
        var m = new StructuralModel();
        m.AddLoadCase(new LoadCase("Vento 0°") { WindOrigin = new WindCaseOrigin(0, -0.3) });
        m.Wind = new WindSettings { V0 = 35, Cpi = [-0.3] };
        m.LoadReductionFloors = [new LoadReductionFloor(3, "escritorio", true)];

        var d = ModelBridge.FromModel(m);
        Assert.Equal(m.Wind, d.Wind);
        Assert.Equal(new WindCaseOrigin(0, -0.3), d.LoadCases[0].WindOrigin);
        var back = ModelBridge.ToModel(d);
        Assert.Equal(ModelFile.ToJson(m), ModelFile.ToJson(back));

        d = LoadEdits.Duplicate(d.LoadCases[0].Key, "Vento 0° (cópia)").Apply(d);
        Assert.Null(d.LoadCases[1].WindOrigin);
    }
}
