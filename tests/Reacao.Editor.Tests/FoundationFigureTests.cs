using System.Text.RegularExpressions;
using System.Xml.Linq;
using Reacao.Core.Model;
using Reacao.Editor.Reports;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Figura da fundação no memorial (planta e corte). Medidas da própria fundação, em escala: a planta
/// de uma sapata 2,60 × 1,30 m sai com a mesma razão 2:1 entre os lados.
/// </summary>
public sealed class FoundationFigureTests
{
    private static readonly Func<int, (double X, double Y)?> AtOrigin = _ => (0, 0);

    [Fact]
    public void Footing_plan_is_to_scale_and_section_names_the_heights()
    {
        var f = new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.4, 0.2)], 2.6, 1.3, 0.8, 0.05, 25);

        var svg = FoundationFigure.Svg(f, AtOrigin);

        var doc = XDocument.Parse(svg);
        XNamespace ns = "http://www.w3.org/2000/svg";
        var plan = doc.Descendants(ns + "rect").First();
        Assert.Equal(2.0, double.Parse(plan.Attribute("width")!.Value, System.Globalization.CultureInfo.InvariantCulture)
                          / double.Parse(plan.Attribute("height")!.Value, System.Globalization.CultureInfo.InvariantCulture), 3);
        var texts = doc.Descendants(ns + "text").Select(t => t.Value).ToList();
        Assert.Contains("Planta: a = 2,60 m × b = 1,30 m", texts);
        Assert.Contains("Corte na direção a: a = 2,60 m, h = 0,80 m", texts);
        // Só o que o PDF desenha (rect, polygon, line, circle, text).
        Assert.All(doc.Descendants().Skip(1), e => Assert.Contains(e.Name.LocalName, new[] { "rect", "polygon", "line", "circle", "text" }));
    }

    [Fact]
    public void Sloped_footing_section_is_a_polygon_with_h0_and_pile_cap_shows_piles()
    {
        var sloped = new Foundation(2, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 2.0, 2.0, 0.6, 0.05, 25) { EdgeHeight = 0.25 };
        var cap = new Foundation(3, FoundationKind.PileCap, [new FoundationColumn(1, 0.3, 0.3)], 1.9, 0.7, 0.7, 0.05, 25)
            { Piles = [new FoundationPile(-0.6, 0), new FoundationPile(0.6, 0)] };

        var s1 = FoundationFigure.Svg(sloped, AtOrigin);
        var s2 = FoundationFigure.Svg(cap, AtOrigin);

        Assert.Contains("<polygon", s1, StringComparison.Ordinal);
        Assert.Contains("h0 = 0,25 m", s1, StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(s2, "<circle"));
    }
}
