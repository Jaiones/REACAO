using Reacao.App.Services;
using Xunit;

namespace Reacao.App.Tests;

// As linhas das figuras (barras da vista do modelo, deformada, eixos dos diagramas, seta do vento) usam x1/y1/x2/y2: o PDF
// lia só nomes sem dígito e as desenhava todas no canto, com comprimento zero.
public sealed class MemorialPdfLineTests
{
    [Fact]
    public void Line_coordinates_with_digits_in_the_name_are_read()
    {
        var a = MemorialPdf.SvgAttributes("<line x1=\"10\" y1=\"20.5\" x2=\"30\" y2=\"40\" stroke=\"#1f4e9a\" stroke-width=\"1.2\"/>");

        Assert.Equal("10", a["x1"]);
        Assert.Equal("20.5", a["y1"]);
        Assert.Equal("30", a["x2"]);
        Assert.Equal("40", a["y2"]);
        Assert.Equal("1.2", a["stroke-width"]);
    }
}
