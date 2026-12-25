using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Core.Validation;

public static partial class ModelValidator
{
    private static void PileGroupIssues(StructuralModel model, List<ModelIssue> issues)
    {
        void Error(PileGroup g, string text) => issues.Add(Issue(IssueSeverity.Error, "GRUPO_DE_ESTACAS_INVALIDO", "GRUPO_DE_ESTACAS_INVALIDO",
            $"Grupo de estacas {g.Id}: {text}", ("grupo", g.Id), ("motivo", text)));

        var grouped = new HashSet<int>();
        foreach (var g in model.PileGroups)
        {
            if (g.Validate() is { Count: > 0 } errors)
            {
                Error(g, errors[0][(errors[0].IndexOf(": ", StringComparison.Ordinal) + 2)..]);
                continue;
            }

            if (g.Nodes.FirstOrDefault(id => !grouped.Add(id), -1) is var twice and >= 0)
            {
                Error(g, $"o nó {twice} já está em outro grupo.");
                continue;
            }

            var supports = g.Nodes.Select(id => model.FindNode(id) is null ? null : model.GetSupport(id)).ToList();
            var bad = supports.FindIndex(s => s is null || s.Fixes[2] || !(s.Springs[2] > 0) || s.Axes is not null);
            if (bad >= 0)
            {
                Error(g, $"o nó {g.Nodes[bad]} precisa de apoio nos eixos globais com mola vertical, que é a rigidez de uma estaca isolada.");
                continue;
            }

            var k = supports[0]!.Springs[2];
            if (supports.Any(s => Math.Abs(s!.Springs[2] - k) > 1e-6 * k))
                Error(g, "as estacas do grupo precisam ter a mesma mola vertical.");
            else if (g.Stiffness(supports.Select(s => s!.Node).ToList(), k) is null)
                Error(g, "há estacas perto demais para o método de interação.");
        }

        // Molas verticais sob laje ou casca: podem ser estacas, e o grupo muda a reação de cada uma.
        var slab = model.Shells.SelectMany(s => s.Nodes).Select(n => n.Id).ToHashSet();
        var loose = model.Supports.Where(s => !s.Fixes[2] && s.Springs[2] > 0 && !grouped.Contains(s.Node.Id)
            && (slab.Contains(s.Node.Id) || model.Plates.Any(p => p.Kind != PlateKind.Wall && OnPlate(p, s.Node)))).ToList();
        if (loose.Count >= 2)
            issues.Add(Issue(IssueSeverity.Warning, "ESTACAS_SEM_GRUPO", "ESTACAS_SEM_GRUPO",
                $"{loose.Count} apoios com mola vertical sob laje ou casca são calculados como molas independentes. Se forem estacas, o efeito de grupo não está considerado, e a estaca mais carregada pode sair menor do que é: crie um grupo de estacas com esses apoios.",
                ("quantidade", loose.Count)));
    }

    /// <summary>Nó no plano da placa e dentro da caixa do contorno (basta para um aviso).</summary>
    private static bool OnPlate(Plate plate, Node n)
    {
        const double t = 1e-6;
        var o = plate.Outline;
        return Math.Abs(Vector3.Dot(new Vector3(n.X, n.Y, n.Z) - o[0], PlaneGeometry.Normal(o))) <= t
            && n.X >= o.Min(p => p.X) - t && n.X <= o.Max(p => p.X) + t && n.Y >= o.Min(p => p.Y) - t && n.Y <= o.Max(p => p.Y) + t;
    }
}
