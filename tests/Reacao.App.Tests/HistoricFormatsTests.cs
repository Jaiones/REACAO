using System.IO.Compression;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Exemplos do próprio repositório gravados em cada formato antigo (1 a 43, tirados do histórico do git, e o mezanino
/// com ligações no 18): o arquivo abre, gravar e reabrir dá o mesmo texto, e a análise do arquivo antigo e a do
/// arquivo regravado dão os mesmos deslocamentos em todos os casos e combinações.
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
        using var zip = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "Historico", "exemplos-formatos-1-43.zip"));
        var formats = new SortedSet<int>();
        var fails = new List<string>();
        foreach (var entry in zip.Entries)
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
        }
        Assert.Empty(fails);
        Assert.Equal(Enumerable.Range(1, 43), formats);
    }
}
