using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace Reacao.Revit;

/// <summary>
/// Põe em dia a tabela de ferros das folhas e as etiquetas da folha das lajes (<see cref="SlabSheet.Retag"/>). O Revit 2026 calcula a tabela certa, mas só redesenha a cópia que está na
/// folha quando alguém abre a tabela ou o arquivo. Mover a cópia e voltar, na mesma transação, a refaz.
/// Os números continuam sendo os do Revit.
/// </summary>
internal sealed class SheetTables(AddInId addIn) : IUpdater
{
    private readonly UpdaterId _id = new(addIn, new Guid("0c1d9a52-7a36-4a0e-9b0b-54d1c1c0e6f7"));

    public static void Register(AddInId addIn)
    {
        var updater = new SheetTables(addIn);
        if (UpdaterRegistry.IsUpdaterRegistered(updater._id))
            return;
        // Opcional: num computador sem o add-in o Revit abre o arquivo sem perguntar por ele.
        UpdaterRegistry.RegisterUpdater(updater, isOptional: true);
        // A montagem entra porque muda quando a edição dela termina ou quando um vergalhão dela é apagado.
        foreach (var type in new[] { typeof(Rebar), typeof(AssemblyInstance) })
        {
            using var filter = new ElementClassFilter(type);
            UpdaterRegistry.AddTrigger(updater._id, filter, Element.GetChangeTypeAny());
            UpdaterRegistry.AddTrigger(updater._id, filter, Element.GetChangeTypeElementAddition());
        }
    }

    public void Execute(UpdaterData data)
    {
        var doc = data.GetDocument();
        var changed = data.GetModifiedElementIds().Concat(data.GetAddedElementIds()).Select(doc.GetElement).ToList();
        var assemblies = changed.Select(e => e is Rebar bar ? AssemblyOf(doc, bar) : e as AssemblyInstance).OfType<AssemblyInstance>()
            .Where(a => a.GetMemberIds().Any(m => doc.GetElement(m) is var host and (FamilyInstance or Floor) && BarNumbers.Of(host) is not null))
            .Select(a => a.Id).ToHashSet();
        // A folha das lajes não tem montagem: a tabela dela é achada pelo nível.
        var slabs = changed.OfType<Rebar>().Select(r => r.GetHostId()).Distinct().Select(doc.GetElement).OfType<Floor>()
            .Where(f => BarNumbers.Of(f) is not null && !ModelReader.IsFoundation(f)).ToList();
        // A peça igual à desenhada não tem montagem, mas as barras dela contam na folha.
        var keyed = assemblies.Count > 0 || changed.OfType<Rebar>().Any(b => SheetKey.Of(b).Length > 0);
        if (!keyed && slabs.Count == 0)
            return;
        foreach (var bar in changed.OfType<Rebar>().Where(r => slabs.Exists(s => s.Id == r.GetHostId())))
            SlabSheet.Retag(bar, bar.NumberOfBarPositions);

        using var collector = new FilteredElementCollector(doc);
        foreach (var copy in collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().ToList())
        {
            // Folha presa por outra pessoa no modelo compartilhado: mover a tabela barraria a mudança do vergalhão.
            if (doc.GetElement(copy.ScheduleId) is not ViewSchedule table || !(assemblies.Contains(table.AssociatedAssemblyInstanceId) || (keyed && PieceSheets.IsSheetTable(table)) || SlabSheet.IsTable(table, slabs))
                || (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, copy.Id) == CheckoutStatus.OwnedByOtherUser))
                continue;
            var step = XYZ.BasisX / 304.8;
            ElementTransformUtils.MoveElement(doc, copy.Id, step);
            ElementTransformUtils.MoveElement(doc, copy.Id, -step);
        }
    }

    public UpdaterId GetUpdaterId() => _id;

    public ChangePriority GetChangePriority() => ChangePriority.Annotations;

    public string GetUpdaterName() => "Reação: tabela de ferros na folha";

    public string GetAdditionalInformation() => "Redesenha a tabela de ferros da folha quando a armadura muda.";

    /// <summary>Durante a edição da montagem o vergalhão pode estar fora dela: vale a da peça.</summary>
    private static AssemblyInstance? AssemblyOf(Document doc, Rebar bar) =>
        (doc.GetElement(bar.AssemblyInstanceId) ?? doc.GetElement(doc.GetElement(bar.GetHostId())?.AssemblyInstanceId ?? ElementId.InvalidElementId)) as AssemblyInstance;
}
