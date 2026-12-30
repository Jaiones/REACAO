using Reacao.Core.Diagnostics;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Vigas na linha de um contraventamento com as duas pontas no mesmo diafragma rígido: o diafragma iguala o deslocamento
/// das pontas no plano, a normal sai nula e a força que a viga recolhe do piso e entrega à diagonal não aparece nem na
/// barra nem na ligação (Tamboli, 3. ed., cap. 7, forças de transferência).
/// </summary>
internal static class HiddenCollectors
{
    public static IEnumerable<ResultMessage> Check(StructuralModel model)
    {
        if (model.Diaphragms.Count == 0)
            yield break;
        var braces = model.Members.Where(m => model.EffectiveDesign(m).Role is MemberRole.Brace or MemberRole.Tie
            || m.Behavior == MemberBehavior.Truss || m.AxialLimit == AxialLimit.TensionOnly).ToList();
        foreach (var d in model.Diaphragms)
        {
            var nodes = d.Nodes.Select(n => n.Id).ToHashSet();
            // Linha em planta de cada diagonal vertical que chega ao piso: ponto e direção horizontal unitária.
            var lines = new List<(double X, double Y, double Ux, double Uy)>();
            foreach (var m in braces.Where(m => nodes.Contains(m.Start.Id) != nodes.Contains(m.End.Id)))
            {
                var (dx, dy) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y);
                if (Math.Sqrt(dx * dx + dy * dy) is var h && h > 0.05 * m.Length)
                    lines.Add((m.Start.X, m.Start.Y, dx / h, dy / h));
            }

            var hidden = lines.Count == 0 ? [] : model.Members.Where(m => nodes.Contains(m.Start.Id) && nodes.Contains(m.End.Id)
                && lines.Any(l => On(l, m.Start) && On(l, m.End))).Select(m => m.Id).Order().ToList();
            if (hidden.Count > 0)
                yield return new ResultMessage(MessageSeverity.Warning, "COLETOR_NO_DIAFRAGMA",
                    $"Diafragma \"{d.Name}\": as vigas na linha do contraventamento ({string.Join(", ", hidden.Take(10))}{(hidden.Count > 10 ? "…" : "")}) saem sem força normal, porque o diafragma rígido prende as duas pontas. "
                    + "Elas recolhem a força horizontal do piso e a entregam às diagonais: confira a viga e as ligações dela com essa força (no máximo, a diferença entre as componentes horizontais das diagonais de baixo e de cima do piso).",
                    [.. hidden.Select(EntityRef.Member)]);
        }
    }

    private static bool On((double X, double Y, double Ux, double Uy) line, Node n) =>
        Math.Abs((n.X - line.X) * line.Uy - (n.Y - line.Y) * line.Ux) < 0.01;
}
