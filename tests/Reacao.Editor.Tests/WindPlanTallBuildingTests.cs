using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Reports;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

// Releitura dos PDFs (26/12, prédio de 8 pavimentos): na planta do vento, um rótulo por pavimento empilhava a coluna de
// textos sobre o título, e os rótulos de traços vizinhos se tocavam. Agora a pilha vira uma linha com a faixa de valores e
// os traços vizinhos alternam de linha.
public sealed class WindPlanTallBuildingTests
{
    private static Section S(string d) => (ProfileCatalogs.FindAll(d).FirstOrDefault(p => p.Designation == d) ?? ProfileCatalogs.FindAll(d).First()).ToCoreSection();

    [Fact]
    public void Tall_building_labels_stay_below_the_title_and_apart()
    {
        var d = GeneratorEdits.SteelBuilding(new Vec3(0, 0, 0), [6, 6, 6, 6], [5, 5, 5], Enumerable.Repeat(3.0, 8).ToArray(), S("HP 310 x 110,0"),
            S("W 460 x 60,0"), S("W 360 x 51,0"), S("W 200 x 26,6"), SteelGrades.A572Grade50.ToCoreMaterial(), SupportType.Pinned).Apply(ModelDocument.Empty());
        var model = ModelBridge.ToModel(d with { Wind = new WindSettings { V0 = 40, Cpi = [0.2, -0.3] } });

        var plans = ProjectMemorial.WindFigures(model).Where(f => !f.Contains("corte no plano", StringComparison.Ordinal)).ToList();

        Assert.NotEmpty(plans);
        // pilha das paredes de 8 pavimentos: os panos e, embaixo, Ce (ou a faixa de Ce) e a faixa de Ce·q, com uma cor por sinal
        // (as lajes dos andares são piso interno; antes as paredes de cima viravam platibanda, com Ce variando de 1,14 a 1,18)
        Assert.Contains(plans, svg => Regex.IsMatch(svg, @"fill=""#c0392b"">P\d+…P\d+ \(\d+ panos\):</text><text [^>]*fill=""#c0392b"">\d,\d\d(?:…\d,\d\d)? · \d,\d\d…\d,\d\d<"));
        foreach (var svg in plans)
        {
            var labels = Regex.Matches(svg, "<text x=\"([^\"]*)\" y=\"([^\"]*)\" text-anchor=\"middle\"[^>]*>([^<]*)<")
                .Select(m => (X: double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), Y: double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), Text: m.Groups[3].Value))
                .Where(l => l.Text.StartsWith('P')).ToList();
            Assert.All(labels, l => Assert.True(l.Y > 24, $"rótulo sobre o título: {l.Text}"));
            // nas laterais, a faixa vai na linha de baixo e o texto cabe na margem de 110 px (até uns 20 caracteres)
            Assert.All(Regex.Matches(svg, "text-anchor=\"(?:start|end)\"[^>]*>([^<]*)<").Select(m => m.Groups[1].Value), t => Assert.True(t.Length <= 21, t));
            Assert.DoesNotMatch(@">-[\d,]+…[\d]", svg);
            // largura aproximada de fonte de 10 px: 5,3 px por caractere
            foreach (var row in labels.GroupBy(l => l.Y))
            {
                var spans = row.Select(l => (From: l.X - 2.65 * l.Text.Length, To: l.X + 2.65 * l.Text.Length, l.Text)).OrderBy(s => s.From).ToList();
                for (var i = 1; i < spans.Count; i++)
                    Assert.True(spans[i].From >= spans[i - 1].To, $"'{spans[i - 1].Text}' encosta em '{spans[i].Text}'");
            }
        }
    }
}
