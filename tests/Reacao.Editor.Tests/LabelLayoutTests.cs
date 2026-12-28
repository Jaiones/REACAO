using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

public class LabelLayoutTests
{
    [Fact]
    public void Text_grows_with_the_view_between_the_readable_limits()
    {
        Assert.Equal(LabelLayout.MinSize, LabelLayout.Size(5));
        Assert.Equal(LabelLayout.TextHeight * 35, LabelLayout.Size(35), 9);
        Assert.Equal(LabelLayout.MaxSize, LabelLayout.Size(500));
    }

    [Theory]
    [InlineData(0, 10, 0, true)] // encostado por baixo
    [InlineData(0, 9, 0, false)]
    [InlineData(41, 0, 0, true)]
    [InlineData(24, 0, Math.PI / 2, false)] // de pé, meia altura de 20 alcança 24 − 5 = 19
    [InlineData(26, 0, Math.PI / 2, true)]
    [InlineData(18, 18, Math.PI / 4, false)]
    [InlineData(-22, 22, Math.PI / 4, true)] // inclinado, os retângulos envolventes se cruzam, os textos não
    public void Text_only_goes_where_it_is_free(double x, double y, double angle, bool free)
    {
        var layout = new LabelLayout();
        layout.Block(new Vec2(0, 0), 0, 40, 10);
        Assert.Equal(free, layout.TryPlace(new Vec2(x, y), angle, 40, 10));
        Assert.False(layout.TryPlace(new Vec2(x, y), angle, 40, 10)); // o lugar já é do primeiro
    }
}
