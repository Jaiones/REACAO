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
    /// <summary>"Purlin connection", que entra no Reação como a chapa em pé e volta como "Single purlin plate".</summary>
    private static readonly Guid PurlinConnection = new("fc161613-6b09-4300-a2a3-e62899f255f1");

    private readonly List<string> _warnings = [];

    /// <summary>Ligações que esta entrega criou, para gravar as medidas quando o Revit montar as peças.</summary>
    public List<RevitConnection> Created { get; } = [];

    /// <summary>Cartelas que vão como peças de aço soltas, a criar com o Revit parado.</summary>
    public List<RevitConnection> Gussets { get; } = [];

    public List<string> Apply(IReadOnlyList<RevitConnection> connections)
    {
        var hosts = ModelReader.Bars(doc).Where(b => BarNumbers.Of(b) is not null).GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First().Id);
        using var typeCollector = new FilteredElementCollector(doc);
        var types = typeCollector.OfClass(typeof(StructuralConnectionHandlerType)).Cast<StructuralConnectionHandlerType>()
            .Where(t => t.ConnectionGuid != Guid.Empty).GroupBy(t => t.ConnectionGuid).ToDictionary(g => g.Key, g => g.First().Id);
        using var collector = new FilteredElementCollector(doc);
        var handlers = collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>().ToList();
        var existing = handlers
            .Where(c => BarNumbers.Of(c) is not null).GroupBy(c => BarNumbers.Of(c)!.Value).ToDictionary(g => g.Key, g => g.First());

        var pieces = GussetPieces.All(doc);
        foreach (var c in connections)
        {
            if (c.Gusset is not null)
            {
                if (existing.ContainsKey(c.Number))
                    _warnings.Add($"Ligação {c.Number}: a cartela do Revit está no plano errado e atravessa a alma do U. Apague-a e receba de novo.");
                else if (!c.Bars.All(hosts.ContainsKey))
                    _warnings.Add($"Ligação {c.Number} ({c.Type}): falta barra no Revit.");
                else if (!GussetPieces.Exists(doc, pieces, c))
                    Gussets.Add(c);
                continue;
            }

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

            // A que nasceu no Revit e foi ao Reação volta com número: é a mesma, não outra por cima.
            if (handlers.Find(h => BarNumbers.Of(h) is null && (h.GetTypeId() == types.GetValueOrDefault(c.TypeId) || (c.Type == "Single purlin plate" && h.GetTypeId() == types.GetValueOrDefault(PurlinConnection))) && h.GetConnectedElementIds().ToHashSet().SetEquals(bars)
                && (bars.Count > 1 || EndOf(bars[0], ModelReader.Meters(h.GetOrigin())) == EndOf(bars[0], c.Point))) is { } born)
            {
                BarNumbers.Set(born, c.Number);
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
                Created.Add(c);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException e)
            {
                step.RollBack();
                _warnings.Add($"Ligação {c.Number} ({c.Type}): o Revit não aceitou: {e.Message}");
            }
        }

        if (Created.Count > 0)
            _warnings.Add($"{Created.Count} ligação(ões) criada(s). O Revit monta as peças depois de receber, e então elas ganham as medidas do Reação: compare de novo o pacote para ver o resultado.");
        return _warnings;
    }

    /// <summary>Ligações do Reação que estão no projeto sem chapa nem parafuso; só vale depois de o Revit montar as peças, fora da transação que as criou.</summary>
    public static List<string> Empty(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
            .Where(c => BarNumbers.Of(c) is not null && c.GetSubelements().Count == 0).Select(c => $"{BarNumbers.Of(c)} ({c.Name})").ToList();
    }

    /// <summary>Ponta da barra mais perto do nó: 0 no início, 1 no fim.</summary>
    private int EndOf(ElementId bar, RevitPoint point)
    {
        var at = ModelWriter.Feet(point);
        return ModelReader.EndsOf((FamilyInstance)doc.GetElement(bar)) is { } ends && ends.End.DistanceTo(at) < ends.Start.DistanceTo(at) ? 1 : 0;
    }
}
