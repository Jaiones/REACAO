using Reacao.Connections.Design;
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

    /// <summary>
    /// Ligações do Revit que o modelo ainda não tem, como modelo pronto do Reação do mesmo tipo: as medidas são as iniciais pelos
    /// perfis, porque as do Revit não vêm no pacote. A que já existe no nó fica como está.
    /// </summary>
    public static (IReadOnlyList<SteelConnection> New, IReadOnlyList<string> Warnings) Read(RevitPackage package, StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        var (added, warnings) = (new List<SteelConnection>(), new List<string>());
        var next = model.Connections.Select(c => c.Id).Concat(package.Connections.Select(c => c.Number)).DefaultIfEmpty(0).Max() + 1;
        foreach (var c in package.Connections)
        {
            var type = RevitConnections.Guids.FirstOrDefault(g => g.Value == c.TypeId).Key ?? c.Type;
            if (c.Number > 0 && model.Connections.FirstOrDefault(x => x.Id == c.Number) is { } here)
            {
                if (RevitConnections.Map(model, here).RevitType != type)
                    warnings.Add($"Ligação {c.Number}: no Revit ela é \"{type}\"; mantida a do Reação.");
                continue;
            }

            // Um elemento do Revit pode ser uma peça de vários trechos: vale o que chega ao nó, o de cima ou da frente se são dois.
            var pieces = c.Bars.Select(b => model.Members.Where(m => RevitExchange.ElementOf(package, model, m.Id) == b).ToList()).ToList();
            var node = pieces.SelectMany(p => p).SelectMany(m => new[] { m.Start, m.End }).Distinct()
                .Where(n => pieces.All(p => p.Exists(m => m.Start.Id == n.Id || m.End.Id == n.Id))).MinBy(n => c.Point.DistanceTo(new RevitPoint(n.X, n.Y, n.Z)));
            if (node is null)
            {
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: elas não se encontram num nó do modelo; não entrou.");
                continue;
            }

            var members = pieces.ConvertAll(p => p.Where(m => m.Start.Id == node.Id || m.End.Id == node.Id).MaxBy(m => m.Id)!);
            if (model.Connections.Concat(added).Any(x => x.Node == node.Id && x.SupportedMember == members[^1].Id))
                continue;
            var id = c.Number > 0 ? c.Number : next++;
            if (Candidates(model, id, node.Id, members).FirstOrDefault(x => RevitConnections.Map(model, x).RevitType == type) is { } made)
                added.Add(made);
            else
                warnings.Add($"Ligação \"{type}\" do Revit nas barras {string.Join(", ", c.Bars)}: o Reação não tem modelo pronto dela para essas barras; não entrou.");
        }

        if (added.Count > 0)
            warnings.Add($"{added.Count} ligação(ões) do Revit entraram com as medidas iniciais do Reação: confira chapas e parafusos em Ligações.");
        return (added, warnings);
    }

    /// <summary>Modelos prontos para as barras no nó. O apoio é a primeira no catálogo do Revit; se não servir, a outra ordem.</summary>
    private static IEnumerable<SteelConnection> Candidates(StructuralModel model, int id, int node, List<Member> members)
    {
        if (members.Count == 1)
            return [ConnectionDefaults.ColumnBase(model, id, node, members[0].Id)];
        if (members.Count != 2)
            return [];
        return new[] { (members[0], members[1]), (members[1], members[0]) }.SelectMany(p =>
        {
            var (support, beam) = (p.Item1.Id, p.Item2.Id);
            var face = ConnectionGenerator.FaceAt(p.Item1, p.Item2, node);
            return ConnectionLibrary.Options(model, id, node, support, beam, face).Where(o => o.Fits).Select(o => o.Connection).OfType<SteelConnection>()
                .Concat(ClassicTemplates.Options(model, id, node, support, beam, face).Select(o => o.Connection))
                .Append(ConnectionDefaults.Splice(model, id, node, support, beam));
        });
    }
}
