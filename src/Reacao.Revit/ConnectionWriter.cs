using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Cria as ligações do pacote como ligação padrão do Revit (Structural Connection), com o tipo achado pelo identificador ou
/// criado a partir dele. A que o Reação já criou fica como está, com o que o usuário mudou nela. Precisa de transação aberta.
/// </summary>
internal sealed class ConnectionWriter(Document doc)
{
    private readonly List<string> _warnings = [];

    public List<string> Apply(IReadOnlyList<RevitConnection> connections)
    {
        var hosts = ModelReader.Bars(doc).Where(b => BarNumbers.Of(b) is not null).GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First().Id);
        using var typeCollector = new FilteredElementCollector(doc);
        var types = typeCollector.OfClass(typeof(StructuralConnectionHandlerType)).Cast<StructuralConnectionHandlerType>()
            .Where(t => t.ConnectionGuid != Guid.Empty).GroupBy(t => t.ConnectionGuid).ToDictionary(g => g.Key, g => g.First().Id);
        using var collector = new FilteredElementCollector(doc);
        var existing = collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
            .Where(c => BarNumbers.Of(c) is not null).GroupBy(c => BarNumbers.Of(c)!.Value).ToDictionary(g => g.Key, g => g.First());

        var created = new List<StructuralConnectionHandler>();
        foreach (var c in connections)
        {
            if (existing.TryGetValue(c.Number, out var here))
            {
                if (types.GetValueOrDefault(c.TypeId) != here.GetTypeId())
                    _warnings.Add($"Ligação {c.Number}: no Revit ela é de outro tipo; mantida. Para trocar, apague a do Revit e receba de novo.");
                continue;
            }

            var bars = c.Bars.Where(hosts.ContainsKey).Select(b => hosts[b]).ToList();
            if (c.TypeId == Guid.Empty || bars.Count < c.Bars.Count)
            {
                _warnings.Add($"Ligação {c.Number} ({c.Type}): {(c.TypeId == Guid.Empty ? "o pacote não traz o identificador do tipo" : "falta barra no Revit")}.");
                continue;
            }

            // Uma recusa do Revit não pode desfazer as outras ligações nem as barras.
            using var step = new SubTransaction(doc);
            step.Start();
            try
            {
                if (!types.TryGetValue(c.TypeId, out var type))
                    type = StructuralConnectionHandlerType.Create(doc, c.Type, c.TypeId, c.Type).Id;
                var handler = StructuralConnectionHandler.Create(doc, bars, type);
                if (bars.Count == 1)
                    handler.SingleElementEndIndex = EndOf(bars[0], c.Point);
                BarNumbers.Set(handler, c.Number);
                step.Commit();
                types[c.TypeId] = type;
                created.Add(handler);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                step.RollBack();
                _warnings.Add($"Ligação {c.Number} ({c.Type}): o Revit não aceitou: {e.Message}");
            }
        }

        if (created.Count == 0)
            return _warnings;
        // O Revit monta as chapas ao regenerar e não avisa quando não consegue: a ligação fica no modelo só como símbolo.
        doc.Regenerate();
        var empty = created.Where(IsEmpty).ToList();
        if (empty.Count > 0)
        {
            _warnings.Add($"Ligações que o Revit criou sem chapas nem parafusos, só com o símbolo: {string.Join(", ", empty.Select(c => $"{BarNumbers.Of(c)} ({c.Name})"))}. Confira se as barras servem para esse tipo.");
        }

        if (created.Count > empty.Count)
            _warnings.Add($"{created.Count - empty.Count} ligação(ões) criada(s) com as medidas padrão do Revit: acerte chapas e parafusos pelo memorial do Reação.");
        return _warnings;
    }

    private static bool IsEmpty(StructuralConnectionHandler connection) => connection.GetSubelements().Count == 0;

    /// <summary>Ponta da barra mais perto do nó: 0 no início, 1 no fim.</summary>
    private int EndOf(ElementId bar, RevitPoint point)
    {
        var at = ModelWriter.Feet(point);
        return ModelReader.EndsOf((FamilyInstance)doc.GetElement(bar)) is { } ends && ends.End.DistanceTo(at) < ends.Start.DistanceTo(at) ? 1 : 0;
    }
}
