using Reacao.Connections.Design;

namespace Reacao.App.Tests;

// Nó de tubo em vários planos fora das tabelas 7.9/7.20 da EN 1993-1-8 sai como pendência (ordem do coordenador, 26/12):
// os testes de galeria aceitam esses nós só quando o único passo que reprova é o da pendência; o resto tem de atender.
internal static class MultiplanarPending
{
    public static bool Only(ConnectionCheckResult r) => r.Problem is null && r.Trail is { } t
        && t.All().Any(x => x.Id == BracingDesign.MultiplanarId)
        && t.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).All(x => x.Id == BracingDesign.MultiplanarId);

    /// <summary>Com REACAO_MULTIPLANAR_DUMP, grava a trilha do nó pendente de maior aproveitamento (medidas para a ponte OpenSees).</summary>
    public static void Dump(string name, IEnumerable<ConnectionCheckResult> checks, Reacao.Core.Model.StructuralModel model)
    {
        if (Environment.GetEnvironmentVariable("REACAO_MULTIPLANAR_DUMP") is not { Length: > 0 } dir)
            return;
        // o nó mais cheio (típico do miolo), depois o de maior aproveitamento
        var worst = checks.Where(Only).OrderByDescending(r => model.Members.Count(m => m.Start.Id == r.Connection.Node || m.End.Id == r.Connection.Node)).ThenByDescending(r => r.Trail!.All().Where(x => x.Verdict is not null && x.Id != BracingDesign.MultiplanarId).Select(x => x.Verdict!.Utilization).DefaultIfEmpty().Max()).FirstOrDefault();
        if (worst is not null)
        {
            var node = model.Nodes.First(n => n.Id == worst.Connection.Node);
            var bars = model.Members.Where(m => m.Start == node || m.End == node).Select(m =>
            {
                var o = m.Start == node ? m.End : m.Start;
                var d = new[] { o.X - node.X, o.Y - node.Y, o.Z - node.Z };
                var l = Math.Sqrt(d.Sum(x => x * x));
                return $"barra {m.Id} {m.Design?.Role} {m.Section.Name} {m.Material.Name} dir ({d[0] / l:0.000}; {d[1] / l:0.000}; {d[2] / l:0.000})";
            });
            var steps = worst.Trail!.All().Where(x => x.Steps.Count == 0).Select(x => $"{x.Title}: {x.Comment} [{string.Join(", ", x.Symbols.Select(y => $"{y.Name}={y.Value:0.###} {y.Meaning}"))}]");
            File.WriteAllText(Path.Combine(dir, name + ".txt"), $"nó {node.Id} ({node.X}; {node.Y}; {node.Z}) {worst.Combination}\n" + string.Join("\n", bars) + "\n" + string.Join("\n", steps));
        }
    }
}
