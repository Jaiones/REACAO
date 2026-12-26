using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;

namespace Reacao.Revit;

/// <summary>
/// Marca que a barra tem no Reação, guardada quando a marca de tabela passa a ser o número dela na folha (<see cref="PieceSheets"/>).
/// É por ela que um pacote novo reconhece a barra.
/// </summary>
internal static class RebarMarks
{
    private const string Field = "Mark";
    private static readonly Guid SchemaId = new("5d3c5f0e-6a0b-4c5e-9a1d-2b7f4e80c913");

    private static Schema Schema
    {
        get
        {
            if (Schema.Lookup(SchemaId) is { } existing)
                return existing;
            using var builder = new SchemaBuilder(SchemaId);
            builder.SetSchemaName("ReacaoRebarMark");
            builder.SetDocumentation("Marca da barra no Reação.");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField(Field, typeof(string));
            return builder.Finish();
        }
    }

    /// <summary>Marca no Reação; nula na barra que não foi numerada por uma folha.</summary>
    private static string? Kept(Rebar rebar)
    {
        using var entity = rebar.GetEntity(Schema);
        return entity.IsValid() ? entity.Get<string>(Field) : null;
    }

    public static string Of(Rebar rebar) => Kept(rebar) ?? rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "";

    /// <summary>Marca vinda do pacote. O número da folha, se há, continua à vista até a folha ser numerada de novo.</summary>
    public static void Receive(Rebar rebar, string mark)
    {
        if (Kept(rebar) is null)
            rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.Set(mark);
        else
            Keep(rebar, mark);
    }

    /// <summary>Número da barra na folha, à vista nas etiquetas e nas tabelas.</summary>
    public static void Show(Rebar rebar, string number)
    {
        if (Kept(rebar) is null)
            Keep(rebar, Of(rebar));
        if (rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK) is { } mark && mark.AsString() != number)
            mark.Set(number);
    }

    private static void Keep(Rebar rebar, string mark)
    {
        using var entity = new Entity(Schema);
        entity.Set(Field, mark);
        rebar.SetEntity(entity);
    }
}
