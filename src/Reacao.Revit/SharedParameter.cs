using System.IO;
using Autodesk.Revit.DB;

namespace Reacao.Revit;

/// <summary>Parâmetro de projeto do Reação, criado na primeira vez em que é usado.</summary>
internal static class SharedParameter
{
    /// <summary>Cria o parâmetro se ele ainda não existe; precisa de transação aberta.</summary>
    public static void Bind(Document doc, Guid id, string name, string description, ForgeTypeId spec, params BuiltInCategory[] on)
    {
        if (SharedParameterElement.Lookup(doc, id) is not null)
            return;
        // O Revit às vezes não consegue gravar no arquivo recém-criado; com outro arquivo, passa.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Insert(doc, id, name, description, spec, on);
                break;
            }
            catch (Exception e) when (attempt < 3 && e is (Autodesk.Revit.Exceptions.ApplicationException or System.Runtime.InteropServices.ExternalException))
            {
                Thread.Sleep(200);
            }
        }

        doc.Regenerate();
    }

    private static void Insert(Document doc, Guid id, string name, string description, ForgeTypeId spec, BuiltInCategory[] on)
    {
        var app = doc.Application;
        var (before, file) = (app.SharedParametersFilename, Path.GetTempFileName());
        try
        {
            app.SharedParametersFilename = file;
            using var options = new ExternalDefinitionCreationOptions(name, spec) { GUID = id, Description = description };
            var definition = app.OpenSharedParameterFile().Groups.Create("Reação").Definitions.Create(options);
            using var categories = app.Create.NewCategorySet();
            foreach (var category in on)
                categories.Insert(Category.GetCategory(doc, category));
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
