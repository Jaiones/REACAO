using System.IO;
using Autodesk.Revit.DB;

namespace Reacao.Revit;

/// <summary>
/// Nome da peça (V37, P3) num parâmetro de projeto da viga, do pilar e dos vergalhões. O Revit junta montagens iguais num tipo só, e a
/// segunda perde as vistas: com o nome diferente, a de uma peça não é igual à de outra.
/// </summary>
internal static class PieceName
{
    private const string Name = "Peça do Reação";
    private static readonly Guid Id = new("5d0f6c1e-7f0b-4c55-9a0e-2b6f2d6f7c31");

    /// <summary>Grava o nome; precisa de transação aberta.</summary>
    public static void Set(Document doc, string piece, IEnumerable<ElementId> elements)
    {
        Bind(doc);
        foreach (var id in elements)
            doc.GetElement(id).get_Parameter(Id)?.Set(piece);
    }

    private static void Bind(Document doc)
    {
        if (SharedParameterElement.Lookup(doc, Id) is not null)
            return;
        var app = doc.Application;
        var (before, file) = (app.SharedParametersFilename, Path.GetTempFileName());
        try
        {
            app.SharedParametersFilename = file;
            using var options = new ExternalDefinitionCreationOptions(Name, SpecTypeId.String.Text) { GUID = Id, Description = "Viga ou pilar a que o elemento pertence nas folhas do Reação." };
            var definition = app.OpenSharedParameterFile().Groups.Create("Reação").Definitions.Create(options);
            using var categories = app.Create.NewCategorySet();
            foreach (var category in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Rebar })
                categories.Insert(Category.GetCategory(doc, category));
            doc.ParameterBindings.Insert(definition, app.Create.NewInstanceBinding(categories), GroupTypeId.IdentityData);
        }
        finally
        {
            // O arquivo de parâmetros compartilhados do escritório volta como estava.
            app.SharedParametersFilename = before;
            File.Delete(file);
        }

        doc.Regenerate();
    }
}
