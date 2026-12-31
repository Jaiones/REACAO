using Reacao.Editor.Document;

namespace Reacao.Editor.Results;

/// <summary>
/// Resumo de um cálculo para comparar com o anterior do mesmo modelo: massa das barras (kg), maior deslocamento (m, módulo
/// da translação em casos e combinações, nos nós e ao longo das barras pela linha elástica) e maior aproveitamento da
/// verificação, quando ela rodou nesse cálculo. <see cref="Member"/> é 0 quando o máximo está num nó fora das barras.
/// </summary>
public sealed record RunSummary(double Mass, double MaxDisplacement, int Member, int Node, string State, double? MaxUtilization = null)
{
    public static RunSummary? Of(ResultSet set, ModelDocument document, double? maxUtilization = null, CancellationToken cancellationToken = default)
    {
        if (!set.HasResults || set.Model is null)
            return null;
        var mass = Catalogs.Quantities.Quantities.Of(document.Members.Values).Sum(l => l.Mass);
        var loose = LooseToppingNodes.Of(set.Model);
        var best = (U: 0.0, Member: 0, Node: 0, State: "");
        foreach (var s in set.States.Where(s => s.Kind is ResultKind.Case or ResultKind.Combination && s.State is not null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var n in set.Model.Nodes.Where(n => !loose.Contains(n.Id)))
            {
                var d = s.State!.Displacement(n.Id);
                var u = Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy + d.Uz * d.Uz);
                if (u > best.U)
                    best = (u, 0, n.Id, s.Name);
            }

            // Dentro do vão (viga biapoiada: os nós não se movem), na linha elástica já guardada para a deformada.
            foreach (var m in set.Model.Members)
            {
                foreach (var v in ResultSampler.Displacements(s, m.Id, m.Length) ?? [])
                {
                    if (v.Length > best.U)
                        best = (v.Length, m.Id, 0, s.Name);
                }
            }
        }

        return new RunSummary(mass, best.U, best.Member, best.Node, best.State, maxUtilization);
    }
}
