using System.IO.Compression;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Exemplos do próprio repositório gravados em cada formato antigo (1 a 44, tirados do histórico do git, e o mezanino
/// com ligações no 18): o arquivo abre, gravar e reabrir dá o mesmo texto, e a análise do arquivo antigo e a do
/// arquivo regravado dão os mesmos deslocamentos em todos os casos e combinações. O galpão 20 × 18 m dá, em todos os
/// formatos, as reações verticais esperadas: a sobrecarga de 0,25 kN/m² em 20 × 18 m = 90 kN, e o peso próprio e o
/// vento a 0° iguais aos do arquivo do formato 1.
/// </summary>
public sealed class HistoricFormatsTests
{
    private static string Displacements(ResultSet r)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in r.States.Where(s => s.State is not null))
        {
            sb.Append(s.Name).Append('|');
            foreach (var n in r.Model!.Nodes.OrderBy(n => n.Id))
            {
                var d = s.State!.Displacement(n.Id);
                sb.Append($"{n.Id}:{d.Ux:E6},{d.Uy:E6},{d.Uz:E6},{d.Rx:E6},{d.Ry:E6},{d.Rz:E6};");
            }
        }
        return sb.ToString();
    }

    [Fact]
    public void Every_old_format_opens_saves_and_analyzes_with_the_same_result()
    {
        using var zip = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "Historico", "exemplos-formatos-1-70.zip"));
        var formats = new SortedSet<int>();
        var fails = new List<string>();
        (double G, double V0)? first = null;
        foreach (var entry in zip.Entries.OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            using var reader = new StreamReader(entry.Open());
            var json = reader.ReadToEnd();
            formats.Add(int.Parse(entry.Name[8..10]));
            var old = ModelFile.FromJson(json);
            var saved = ModelFile.ToJson(old);
            var reopened = ModelFile.FromJson(saved);
            if (ModelFile.ToJson(reopened) != saved)
                fails.Add($"{entry.Name}: regravar muda o arquivo");
            var before = AnalysisRunner.Run(ModelBridge.FromModel(old), 1, TestContext.Current.CancellationToken);
            var after = AnalysisRunner.Run(ModelBridge.FromModel(reopened), 1, TestContext.Current.CancellationToken);
            if (!before.HasResults || before.HasErrors)
                fails.Add($"{entry.Name}: a análise não roda ({string.Join(", ", before.Messages.Select(m => m.Code))})");
            if (Displacements(before) != Displacements(after))
                fails.Add($"{entry.Name}: resultado diferente depois de gravar");
            if (entry.Name.Contains("galpao-20x18", StringComparison.Ordinal))
            {
                double Vertical(string prefix) => before.States.Where(x => x.Name.StartsWith(prefix, StringComparison.Ordinal) && x.State is not null)
                    .Select(x => before.Model!.Supports.Sum(sp => x.State!.Reaction(sp.Node.Id).Fz)).Single();
                var (g, q, v0) = (Vertical("G "), Vertical("Q "), Vertical("V0 "));
                first ??= (g, v0);
                if (Math.Abs(q - 0.25 * 20 * 18) > 1e-6 || Math.Abs(g - first.Value.G) > 1e-6 || Math.Abs(v0 - first.Value.V0) > 1e-6)
                    fails.Add($"{entry.Name}: reações G = {g:F3}, Q = {q:F3}, V0 = {v0:F3} kN, esperado G = {first.Value.G:F3}, Q = 90, V0 = {first.Value.V0:F3}");
            }
        }
        Assert.Empty(fails);
        Assert.Equal(Enumerable.Range(1, 68).Append(70), formats);
    }
}
