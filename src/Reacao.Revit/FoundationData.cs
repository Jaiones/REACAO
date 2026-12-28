using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>Fundação de pilar de concreto, com o pilar que nasce nela e as direções dela em planta.</summary>
/// <param name="Along">Lado mais perto do X do projeto.</param>
/// <param name="Across">Lado mais perto do Y do projeto.</param>
internal sealed record LocatedFoundation(Element Element, int Number, List<FamilyInstance> Columns, XYZ Along, XYZ Across);

/// <summary>
/// O que a tabela da planta de locação mostra e o Revit não tem na fundação: o pilar, o lugar dele, as medidas e os esforços do cálculo. Fica em
/// parâmetros de projeto.
/// </summary>
internal static class FoundationData
{
    internal static readonly Guid Column = new("2f6c1b8e-7d04-4e5a-9c31-b85a0e64d7f2"), Section = new("8a13e7c5-40bd-4f92-a6e8-1c7d3f529b04"), X = new("d5907a2b-6e3c-41f8-8b74-e20f91ac5d36"),
        Y = new("63be42f1-9a58-4d07-b1c9-7f4e80d23a5c"), SideX = new("b04d8f69-1c72-4a3e-95d0-6ae7c25f138b"), SideY = new("197e5ac3-d846-4b20-8f6d-c93b0a71e452"),
        Edge = new("e6a29d70-5b1f-4c84-a037-48d2f6be9c15"), Height = new("50c8f314-2ea7-4960-bd58-9f16e3a07d42"), Bottom = new("7c4b06da-f395-4128-8ea1-d05c72b9634f");

    /// <summary>Cada esforço, com o nome do parâmetro e se é momento.</summary>
    internal static readonly (Guid Id, string Name, bool Moment, Func<RevitFoundationLoads, double> Of)[] Loads =
    [
        (new("a90d35e7-4c6b-4f18-92da-3b7e10f58c61"), "Carga máxima", false, l => l.NMax), (new("38f5c0b2-e71a-4d69-b483-6d92ea04f7c5"), "Carga mínima", false, l => l.NMin),
        (new("c271e94a-08bd-4a53-9f6e-5e80b3d71f28"), "Mx positivo", true, l => l.MxMax), (new("04eb7d16-a35f-4c92-8d0b-f1c6295ae873"), "Mx negativo", true, l => l.MxMin),
        (new("9d62f8a0-b41c-4e37-a5f9-27083cde416b"), "My positivo", true, l => l.MyMax), (new("71ac0e5d-3f98-4b64-86c2-e4d9517fb03a"), "My negativo", true, l => l.MyMin),
        (new("ed381b47-6c0a-4f25-b97e-805fa2c6d914"), "Fx positivo", false, l => l.FxMax), (new("56b7d9f2-814e-4a0c-93e5-1ad0c7f36b28"), "Fx negativo", false, l => l.FxMin),
        (new("bf0e6a83-27d5-4c91-8a4f-d63e95b1702c"), "Fy positivo", false, l => l.FyMax), (new("1da594c6-ef72-4b38-a0d6-7c4b28e9f05d"), "Fy negativo", false, l => l.FyMin),
    ];

    /// <summary>Fundações do Reação com pilar de concreto em cima, na ordem do número.</summary>
    internal static List<LocatedFoundation> Find(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        var footings = ModelReader.Slabs(doc).Where(ModelReader.IsFoundation)
            .Concat<Element>(collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(f => ModelReader.IsPyramid(f.Symbol) && BarNumbers.Of(f) is not null))
            .GroupBy(f => BarNumbers.Of(f)!.Value).OrderBy(g => g.Key).ToList();
        if (footings.Count == 0)
            return [];
        var columns = ModelReader.Bars(doc).Where(b => b.StructuralType == StructuralType.Column && b.StructuralMaterialType is StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete)
            .Select(c => (Column: c, Run: FormData.RunOf(c))).ToList();
        var found = new List<LocatedFoundation>();
        foreach (var group in footings)
        {
            // Cópias trazem o número da original: vale a mais antiga.
            var footing = group.MinBy(f => f.Id.Value)!;
            var corners = Corners(footing);
            if (corners.Count == 0)
                continue;
            var top = ModelReader.ToMeters(corners.Max(p => p.Z));
            var axis = Faces(footing).Select(f => f.Normal).FirstOrDefault(n => Math.Abs(n.Z) < 1e-3) ?? XYZ.BasisX;
            var side = XYZ.BasisZ.CrossProduct(axis);
            var (along, across) = Math.Abs(axis.X) >= Math.Abs(side.X) ? (axis, side) : (side, axis);
            (along, across) = (along.X < 0 ? -along : along, across.Y < 0 ? -across : across);
            bool Over(RevitColumnRun run)
            {
                var center = new XYZ(ModelReader.ToFeet(run.Plan.X + run.Plan.Width / 2), ModelReader.ToFeet(run.Plan.Y + run.Plan.Height / 2), 0);
                return Math.Abs(run.Bottom - top) < 0.5 && new[] { along, across }.All(d => FormSheet.Span(corners, d) is var (low, high) && center.DotProduct(d) > low && center.DotProduct(d) < high);
            }

            if (columns.Where(c => Over(c.Run)).Select(c => c.Column).ToList() is { Count: > 0 } over)
                found.Add(new(footing, group.Key, over, along, across));
        }

        return found;
    }

    /// <summary>Grava os esforços do pacote; precisa de transação aberta. O que o pacote não traz fica em branco.</summary>
    internal static void WriteLoads(Document doc, RevitPackage package)
    {
        foreach (var slab in package.Slabs.Where(s => s.Foundation))
        {
            if (ModelReader.Foundation(doc, slab.Number) is not { } footing || (slab.Loads is null && footing.get_Parameter(Loads[0].Id) is null))
                continue;
            BindLoads(doc);
            foreach (var (id, _, moment, of) in Loads)
            {
                if (slab.Loads is { } loads)
                    footing.get_Parameter(id)?.Set(UnitUtils.ConvertToInternalUnits(of(loads), moment ? UnitTypeId.KilonewtonMeters : UnitTypeId.Kilonewtons));
                else
                    footing.get_Parameter(id)?.ClearValue();
            }
        }
    }

    private static void BindLoads(Document doc)
    {
        foreach (var (id, name, moment, _) in Loads)
            SharedParameter.Bind(doc, id, name, "Esforço de serviço do pilar no topo da fundação, calculado pelo Reação. Gravado ao receber o modelo.", moment ? SpecTypeId.Moment : SpecTypeId.Force, BuiltInCategory.OST_StructuralFoundation);
    }

    /// <summary>Grava o pilar, o lugar e as medidas; precisa de transação aberta.</summary>
    internal static void Write(Document doc, List<LocatedFoundation> foundations)
    {
        void Bind(Guid id, string name, string description, ForgeTypeId spec) =>
            SharedParameter.Bind(doc, id, name, $"{description} Gravado pelo Reação na planta de locação.", spec, BuiltInCategory.OST_StructuralFoundation);
        Bind(Column, "Pilar da fundação", "Pilar que nasce na fundação.", SpecTypeId.String.Text);
        Bind(Section, "Seção do pilar", "Seção do pilar que nasce na fundação.", SpecTypeId.String.Text);
        Bind(X, "X do pilar", "Centro do pilar, medido do ponto base do projeto.", SpecTypeId.Length);
        Bind(Y, "Y do pilar", "Centro do pilar, medido do ponto base do projeto.", SpecTypeId.Length);
        Bind(SideX, "Lado X da fundação", "Lado mais perto da direção X.", SpecTypeId.Length);
        Bind(SideY, "Lado Y da fundação", "Lado mais perto da direção Y.", SpecTypeId.Length);
        Bind(Edge, "h0 da fundação", "Altura na borda.", SpecTypeId.Length);
        Bind(Height, "h1 da fundação", "Altura total.", SpecTypeId.Length);
        Bind(Bottom, "Nível do fundo", "Altura do fundo da fundação no projeto.", SpecTypeId.Length);
        BindLoads(doc);
        var start = BasePoint.GetProjectBasePoint(doc).Position;
        foreach (var (footing, number, columns, along, across) in foundations)
        {
            if (footing.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) is { IsReadOnly: false } own && string.IsNullOrWhiteSpace(own.AsString()))
                own.Set(FoundationSheet.NameOf(doc, number));
            footing.get_Parameter(Column)?.Set(string.Join(", ", columns.Select(c => c.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString())));
            footing.get_Parameter(Section)?.Set(string.Join(", ", columns.Select(c => RevitFormPieces.SectionText(ModelReader.SectionOf(c.Symbol)) ?? c.Symbol.Name).Distinct()));
            // Com mais de um pilar, o lugar é o do meio deles.
            var center = Middle([.. columns.Select(CenterOf)]);
            footing.get_Parameter(X)?.Set(center.X - start.X);
            footing.get_Parameter(Y)?.Set(center.Y - start.Y);
            var corners = Corners(footing);
            var (low, high) = (corners.Min(p => p.Z), corners.Max(p => p.Z));
            footing.get_Parameter(SideX)?.Set(Extent(corners, along));
            footing.get_Parameter(SideY)?.Set(Extent(corners, across));
            footing.get_Parameter(Edge)?.Set(footing is FamilyInstance pyramid ? pyramid.Symbol.LookupParameter("h1").AsDouble() : high - low);
            footing.get_Parameter(Height)?.Set(high - low);
            footing.get_Parameter(Bottom)?.Set(low - doc.GetElement(footing.LevelId) switch { Level level => level.ProjectElevation - level.Elevation, _ => 0 });
        }
    }

    /// <summary>Centro do pilar em planta, na altura zero.</summary>
    internal static XYZ CenterOf(FamilyInstance column)
    {
        var plan = FormData.RunOf(column).Plan;
        return new(ModelReader.ToFeet(plan.X + plan.Width / 2), ModelReader.ToFeet(plan.Y + plan.Height / 2), 0);
    }
}
