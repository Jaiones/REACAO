using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Ligações do modelo no pacote do Revit, como ligação padrão dele (ADR 0180, 10.1d; tabela de <see cref="RevitConnections"/>).</summary>
public static class RevitJoints
{
    /// <summary>O pacote com as ligações que têm tipo no Revit; as outras ficam de fora, com o motivo no aviso.</summary>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        var (connections, warnings) = (new List<RevitConnection>(), new List<string>());
        foreach (var spec in model.Connections.Select(c => RevitConnections.Map(model, c)))
        {
            // Dois trechos da mesma peça são um elemento só no Revit.
            var bars = spec.Members.Select(m => RevitExchange.ElementOf(package, model, m)).Distinct().ToList();
            if (spec.RevitType is null || bars.Count == 0)
            {
                warnings.Add($"Ligação {spec.Connection} não vai para o Revit: {spec.Missing ?? "sem barras"}.");
                continue;
            }

            if (bars.Count != RevitConnections.BarsOf(spec.RevitType) && !(spec.RevitType == "Side rail connection bolts" && bars.Count > 2))
            {
                warnings.Add($"Ligação {spec.Connection} não vai para o Revit: {spec.RevitType} liga {RevitConnections.BarsOf(spec.RevitType)} elemento(s) dele, e aqui são {bars.Count}.");
                continue;
            }

            var node = model.GetNode(spec.Node);
            connections.Add(new RevitConnection(spec.Connection, spec.RevitType, bars, new RevitPoint(node.X, node.Y, node.Z), spec.Values, spec.Texts)
            {
                TypeId = RevitConnections.Guids[spec.RevitType],
            });
        }

        return package with { Connections = connections, Warnings = [.. package.Warnings, .. warnings] };
    }
}
