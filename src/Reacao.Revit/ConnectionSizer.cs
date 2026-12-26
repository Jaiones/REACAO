using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Steel;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Grava as medidas do Reação nas ligações padrão do Revit. A API do Revit não abre os parâmetros delas; quem abre é a do
/// Advance Steel que vem com o Revit (pasta AddIns\SteelConnections). Ela não está no NuGet, por isso a chamada é por nome.
/// O Revit monta as peças sozinho, com o programa parado, depois da transação que cria a ligação: só então há o que mudar.
/// </summary>
internal static class ConnectionSizer
{
    /// <summary>Tempo dado ao Revit para montar as peças. Só conta enquanto nenhuma nova aparece.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static (Document Doc, List<string> Lines)? _last;

    /// <summary>O que aconteceu com as medidas da última entrega neste projeto.</summary>
    public static IReadOnlyList<string> Report(Document doc) => _last is { } last && last.Doc.IsValidObject && last.Doc.Equals(doc) ? last.Lines : [];

    /// <summary>Espera as peças das ligações e grava as medidas nelas.</summary>
    public static void Watch(Document doc, IReadOnlyList<RevitConnection> connections)
    {
        var pending = connections.Where(c => RevitConnectionSizes.Of(c).Count > 0).ToDictionary(c => c.Number);
        if (connections.Count == 0)
            return;

        var report = new List<string>();
        _last = (doc, report);
        if (connections.Where(c => !pending.ContainsKey(c.Number)).Select(c => $"{c.Number} ({c.Type})").ToList() is { Count: > 0 } without)
            report.Add($"Ligações com as medidas padrão do Revit, a acertar pelo memorial: {string.Join(", ", without)}.");
        if (pending.Count == 0)
            return;

        report.Add($"Medidas do Reação ainda por gravar em {pending.Count} ligação(ões): espere o Revit montar as peças.");
        var waiting = report.Count - 1;
        var (sized, last) = (0, DateTime.UtcNow);
        var app = new UIApplication(doc.Application);
        app.Idling += Tick;

        void Tick(object? sender, IdlingEventArgs e)
        {
            if (!doc.IsValidObject)
            {
                app.Idling -= Tick;
                return;
            }

            try
            {
                using var collector = new FilteredElementCollector(doc);
                var ready = collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
                    .Where(h => BarNumbers.Of(h) is { } n && pending.ContainsKey(n) && h.GetSubelements().Count > 0).ToList();
                foreach (var handler in ready)
                {
                    pending.Remove(BarNumbers.Of(handler)!.Value, out var c);
                    if (Write(doc, handler, c!) is { } problem)
                        report.Add($"Ligação {c!.Number} ({c.Type}): {problem}");
                    else
                        sized++;
                }

                if (ready.Count > 0)
                    last = DateTime.UtcNow;
                if (pending.Count > 0 && DateTime.UtcNow - last < Patience)
                    return;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException x)
            {
                report.Add($"As medidas do Reação pararam no meio: {x.Message}");
            }

            app.Idling -= Tick;
            report[waiting] = $"{sized} ligação(ões) com as medidas do Reação. Os aços das chapas, dos parafusos e dos chumbadores aparecem com os do catálogo do Revit: valem os do memorial.";
            report.AddRange(connections.Select(RevitConnectionSizes.Difference).OfType<string>().Distinct());
        }
    }

    /// <summary>Grava as medidas numa ligação com peças; devolve o problema, ou nulo.</summary>
    private static string? Write(Document doc, StructuralConnectionHandler handler, RevitConnection c)
    {
        try
        {
            using var reference = new Reference(handler);
            var id = SteelElementProperties.GetFabricationUniqueID(doc, reference);
            using var transaction = (IDisposable)Activator.CreateInstance(Find("Autodesk.SteelConnectionsDB.FabricationTransaction"), doc, false, "Medidas do Reação")!;
            dynamic manager = Find("Autodesk.AdvanceSteel.DocumentManagement.DocumentManager").GetMethod("GetCurrentDocument", Type.EmptyTypes)!.Invoke(null, null)!;
            object handle = manager.CurrentDatabase.getUidDictionary().GetHandle(id);
            dynamic? joint = Find("Autodesk.AdvanceSteel.CADAccess.FilerObject").GetMethod("GetFilerObjectByHandle", [handle.GetType()])!.Invoke(null, [handle]);
            if (joint is null)
                return "o Revit não abriu os parâmetros dela; ficou com as medidas padrão.";

            var filer = joint.Save();
            foreach (var (name, value) in RevitConnectionSizes.Of(c))
                filer.WriteItem((dynamic)value, name);
            joint.Load(filer);
            joint.UpdateDrivenConstruction();

            // Diâmetro fora do catálogo passa sem erro e deixa um chumbador de poucos centímetros.
            var stub = false;
            var parts = 0;
            foreach (object part in joint.CreatedObjects)
            {
                parts++;
                stub |= part.GetType().Name.Contains("Anchor") && part.GetType().GetProperty("ScrewLength")?.GetValue(part) is < 100.0;
            }

            if (parts == 0)
                return "o Revit apagou as peças com as medidas do Reação; ficou com as medidas padrão.";
            ((dynamic)transaction).Commit();
            return stub ? "o catálogo do Revit não tem esse chumbador: acerte o diâmetro e o comprimento." : null;
        }
        catch (Exception e) when (e is Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or TargetInvocationException or MissingMemberException or TypeLoadException or InvalidOperationException
            or NullReferenceException or System.Runtime.InteropServices.ExternalException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            return $"medidas não gravadas, ficou com as padrão do Revit: {(e as TargetInvocationException)?.InnerException?.Message ?? e.Message}";
        }
    }

    private static Type Find(string type) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(type)).FirstOrDefault(t => t is not null)
        ?? throw new TypeLoadException($"o Revit não carregou {type}");
}
