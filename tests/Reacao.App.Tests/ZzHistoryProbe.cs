using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

public sealed class ZzHistoryProbe(ITestOutputHelper o)
{
    internal static string Print(ResultSet r)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var s in r.States.Where(s => s.State is not null))
        {
            sb.Append(s.Name).Append('|');
            foreach (var n in r.Model!.Nodes.OrderBy(n => n.Id))
            {
                var d = s.State!.Displacement(n.Id);
                sb.Append($"{n.Id}:{d.Ux:E6},{d.Uy:E6},{d.Uz:E6};");
            }
        }
        return sb.ToString();
    }

    [Fact]
    public void Probe()
    {
        var dir = Environment.GetEnvironmentVariable("REACAO_HIST");
        if (dir is null) return;
        foreach (var f in Directory.GetFiles(dir).Order())
        {
            var json = File.ReadAllText(f);
            var fmt = System.Text.RegularExpressions.Regex.Match(json, "\"format\": *(\\d+)").Groups[1].Value;
            try
            {
                var m1 = ModelFile.FromJson(json);
                var saved = ModelFile.ToJson(m1);
                var m2 = ModelFile.FromJson(saved);
                var again = ModelFile.ToJson(m2);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var r1 = AnalysisRunner.Run(ModelBridge.FromModel(m1), 1);
                var r2 = AnalysisRunner.Run(ModelBridge.FromModel(m2), 1);
                var p1 = Print(r1); var p2 = Print(r2);
                o.WriteLine($"{fmt,3} {Path.GetFileName(f)}: gravar estável={saved == again} estados={r1.States.Count} erros={string.Join(",", r1.Messages.Where(x => x.Severity == MessageSeverity.Error).Select(x => x.Code).Distinct())} mesmo resultado={p1 == p2} {sw.ElapsedMilliseconds} ms");
            }
            catch (Exception e) { o.WriteLine($"{fmt,3} {Path.GetFileName(f)}: ERRO {e.GetType().Name}: {e.Message}"); }
        }
    }
}
