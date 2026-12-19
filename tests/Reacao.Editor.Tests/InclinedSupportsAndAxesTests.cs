using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

// 5.4d: apoio inclinado e eixos inclinados pela tela. Só rotação de eixos (geometria), sem cálculo de engenharia.
public class InclinedSupportsAndAxesTests
{
    [Fact]
    public void Support_angle_is_set_read_back_kept_when_the_type_changes_and_cleared_with_zero()
    {
        var d = ModelBridge.FromModel(SampleModels.Frame());
        d = DrawEdits.SetSupportAngle([1], 30).Apply(d);
        Assert.Equal(30, DrawEdits.SupportAngle(d.Supports[1])!.Value, 9);
        Assert.Equal(0, DrawEdits.SupportAngle(d.Supports[4])!.Value);

        d = DrawEdits.SetSupports([1], SupportType.Pinned).Apply(d);
        Assert.Equal(30, DrawEdits.SupportAngle(d.Supports[1])!.Value, 9); // trocar o tipo não desfaz a inclinação
        Assert.False(d.Supports[1].Fixes[3]);

        // Vai e volta pelo arquivo.
        var back = Reacao.Core.IO.ModelFile.FromJson(Reacao.Core.IO.ModelFile.ToJson(ModelBridge.ToModel(d)));
        Assert.Equal(30, DrawEdits.SupportAngle(back.Supports.Single(s => s.Node.Id == 1))!.Value, 9);

        d = DrawEdits.SetSupportAngle([1], 0).Apply(d);
        Assert.Null(d.Supports[1].Axes);
    }

    [Fact]
    public void Axes_rotate_about_the_pivot_keeping_names_and_z_range()
    {
        var axes = new[] { new GridAxis("1", 2, -1, 2, 5) { MinZ = 0, MaxZ = 9 } };
        var r = ReferenceGenerator.Rotate(axes, 90, 2, 0).Single();
        // (2, −1) → (3, 0) e (2, 5) → (−3, 0): o eixo vertical vira horizontal.
        Assert.Equal(3, r.StartX, 9);
        Assert.Equal(0, r.StartY, 9);
        Assert.Equal(-3, r.EndX, 9);
        Assert.Equal(0, r.EndY, 9);
        Assert.Equal(("1", 0.0, 9.0), (r.Name, r.MinZ!.Value, r.MaxZ!.Value));
        Assert.Same(axes, ReferenceGenerator.Rotate(axes, 0, 0, 0));
    }
}
