using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Número da barra no Reação, gravado no elemento por Extensible Storage (ADR 0180). As informações do projeto guardam,
/// no mesmo campo, a marca da numeração (<see cref="RevitNumbering"/>).
/// </summary>
internal static class BarNumbers
{
    private const string Field = "Number";
    private static readonly Guid SchemaId = new("b1b0f7f4-52f5-4c8e-8a63-0d6f0f3f7a21");

    private static Schema Schema
    {
        get
        {
            if (Schema.Lookup(SchemaId) is { } existing)
                return existing;
            using var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("ReacaoBar");
            builder.SetDocumentation("Número da barra no Reação.");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField(Field, typeof(int));
            return builder.Finish();
        }
    }

    public static int? Of(Element element)
    {
        using var entity = element.GetEntity(Schema);
        return entity.IsValid() ? entity.Get<int>(Field) : null;
    }

    public static void Set(Element element, int number)
    {
        using var entity = new Entity(Schema);
        entity.Set(Field, number);
        element.SetEntity(entity);
    }

    /// <summary>Dá número a quem não tem e renumera as cópias. Precisa de transação aberta.</summary>
    public static void AssignAll(Document doc)
    {
        var bars = ModelReader.Bars(doc);
        var (numbers, mark) = RevitNumbering.Assign(bars.Select(b => Of(b)).ToList(), Of(doc.ProjectInformation) ?? 0);
        for (var i = 0; i < bars.Count; i++)
        {
            if (Of(bars[i]) != numbers[i])
                Set(bars[i], numbers[i]);
        }

        RaiseMark(doc, mark);
    }

    /// <summary>Sobe a marca, para os números novos do Revit não baterem com os que o Reação já usou.</summary>
    public static void RaiseMark(Document doc, int mark)
    {
        if (mark > (Of(doc.ProjectInformation) ?? 0))
            Set(doc.ProjectInformation, mark);
    }
}
