using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

namespace Reacao.Revit;

/// <summary>
/// Folha em que o vergalhão está, pelo nome da primeira peça dela (V37), num parâmetro de projeto. É por ele que as tabelas da folha contam
/// também as peças iguais à desenhada, que não têm vista própria: o filtro por folha do Revit só conta o que aparece nela.
/// </summary>
internal static class SheetKey
{
    private const string Name = "Folha do Reação";
    private static readonly Guid Id = new("c7f0a2d4-3f0e-4b86-8a55-91d6e3b0c842");

    /// <summary>O parâmetro no projeto; nulo antes da primeira folha.</summary>
    public static ElementId? Parameter(Document doc) => SharedParameterElement.Lookup(doc, Id)?.Id;

    /// <summary>Folha da barra; vazio se ela não está em nenhuma.</summary>
    public static string Of(Rebar bar) => bar.get_Parameter(Id)?.AsString() ?? "";

    /// <summary>Barras do projeto que estão na folha.</summary>
    public static List<Rebar> BarsOf(Document doc, string key)
    {
        using var collector = new FilteredElementCollector(doc);
        return key.Length == 0 ? [] : collector.OfClass(typeof(Rebar)).Cast<Rebar>().Where(b => Of(b) == key).ToList();
    }

    /// <summary>Grava a folha nas barras; precisa de transação aberta.</summary>
    public static void Set(Document doc, string key, IEnumerable<Rebar> bars)
    {
        Bind(doc);
        foreach (var bar in bars.Where(b => Of(b) != key))
            bar.get_Parameter(Id)?.Set(key);
    }

    private static void Bind(Document doc)
    {
        if (SharedParameterElement.Lookup(doc, Id) is not null)
            return;
        // O Revit às vezes não consegue gravar no arquivo recém-criado; com outro arquivo, passa.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Insert(doc);
                break;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) when (attempt < 3)
            {
                Thread.Sleep(200);
            }
        }

        doc.Regenerate();
    }

    private static void Insert(Document doc)
    {
        var app = doc.Application;
        var (before, file) = (app.SharedParametersFilename, Path.GetTempFileName());
        try
        {
            app.SharedParametersFilename = file;
            using var options = new ExternalDefinitionCreationOptions(Name, SpecTypeId.String.Text) { GUID = Id, Description = "Primeira peça da folha de armação em que o vergalhão está." };
            var definition = app.OpenSharedParameterFile().Groups.Create("Reação").Definitions.Create(options);
            using var categories = app.Create.NewCategorySet();
            categories.Insert(Category.GetCategory(doc, BuiltInCategory.OST_Rebar));
            doc.ParameterBindings.Insert(definition, app.Create.NewInstanceBinding(categories), GroupTypeId.IdentityData);
        }
        finally
        {
            // O arquivo de parâmetros compartilhados do escritório volta como estava.
            app.SharedParametersFilename = before;
            File.Delete(file);
        }
    }
}
