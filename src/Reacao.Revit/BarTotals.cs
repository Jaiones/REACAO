using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace Reacao.Revit;

/// <summary>
/// Total de barras de cada posição, para a etiqueta: a do Revit mostra a quantidade de um conjunto só, mesmo marcando
/// vários. O valor fica no parâmetro "Reação Total" de cada vergalhão e é refeito a cada mudança de armadura enquanto o
/// add-in está carregado.
/// </summary>
internal sealed class BarTotals(AddInId addIn) : IUpdater
{
    private const string ParameterName = "Reação Total";
    private static readonly Guid ParameterId = new("5f0c7c55-9c0b-4a5e-8f0e-2f6a4c7d1b90");
    private readonly UpdaterId _id = new(addIn, new Guid("c7f4a7c1-3f1d-4c56-9a1b-0d7be0a3c2e4"));

    public static void Register(AddInId addIn)
    {
        var updater = new BarTotals(addIn);
        if (UpdaterRegistry.IsUpdaterRegistered(updater._id))
            return;
        // Opcional: num computador sem o add-in o Revit abre o arquivo sem perguntar por ele.
        UpdaterRegistry.RegisterUpdater(updater, isOptional: true);
        using var rebars = new ElementClassFilter(typeof(Rebar));
        UpdaterRegistry.AddTrigger(updater._id, rebars, Element.GetChangeTypeAny());
        UpdaterRegistry.AddTrigger(updater._id, rebars, Element.GetChangeTypeElementAddition());
        UpdaterRegistry.AddTrigger(updater._id, rebars, Element.GetChangeTypeElementDeletion());
    }

    public void Execute(UpdaterData data) => Refresh(data.GetDocument());

    public UpdaterId GetUpdaterId() => _id;

    public ChangePriority GetChangePriority() => ChangePriority.Rebar;

    public string GetUpdaterName() => "Reação: total de barras por posição";

    public string GetAdditionalInformation() => "Refaz o parâmetro \"Reação Total\" dos vergalhões.";

    /// <summary>Cria o parâmetro no projeto, se faltar, e calcula os totais. Precisa de transação aberta.</summary>
    public static void Prepare(Document doc)
    {
        if (SharedParameterElement.Lookup(doc, ParameterId) is null)
            Bind(doc);
        Refresh(doc);
    }

    /// <summary>Soma por elemento armado, marca e bitola: se só parte das barras mudar de bitola, os totais mostram.</summary>
    private static void Refresh(Document doc)
    {
        // Projeto que nunca usou a folha não tem o parâmetro: nada a fazer.
        if (SharedParameterElement.Lookup(doc, ParameterId) is null)
            return;
        using var collector = new FilteredElementCollector(doc);
        var marked = collector.OfClass(typeof(Rebar)).Cast<Rebar>()
            .Select(r => (Rebar: r, Mark: r.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "")).Where(r => r.Mark.Length > 0);
        foreach (var group in marked.GroupBy(r => (Host: r.Rebar.GetHostId(), r.Mark, Type: r.Rebar.GetTypeId())))
        {
            var total = group.Sum(r => r.Rebar.Quantity);
            foreach (var (rebar, _) in group)
            {
                if (rebar.get_Parameter(ParameterId) is { IsReadOnly: false } p && p.AsInteger() != total)
                    p.Set(total);
            }
        }
    }

    private static void Bind(Document doc)
    {
        // O Revit só cria parâmetro compartilhado por um arquivo de texto; o do usuário é devolvido no fim.
        var app = doc.Application;
        var (previous, file) = (app.SharedParametersFilename, Path.GetTempFileName());
        try
        {
            app.SharedParametersFilename = file;
            using var definitions = app.OpenSharedParameterFile();
            using var options = new ExternalDefinitionCreationOptions(ParameterName, SpecTypeId.Int.Integer) { GUID = ParameterId, UserModifiable = false };
            var definition = definitions.Groups.Create("Reação").Definitions.Create(options);
            using var categories = app.Create.NewCategorySet();
            categories.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
            using var binding = app.Create.NewInstanceBinding(categories);
            if (!doc.ParameterBindings.Insert(definition, binding, GroupTypeId.Structural))
                throw new InvalidOperationException($"O Revit não aceitou o parâmetro \"{ParameterName}\".");
        }
        finally
        {
            app.SharedParametersFilename = previous;
            File.Delete(file);
        }

        doc.Regenerate();
    }
}
