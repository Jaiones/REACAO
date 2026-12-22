using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Cria as armaduras do pacote como Rebar nativo no elemento de cada barra. As que o Reação criou antes (marcadas com o
/// número da barra) são refeitas; as lançadas à mão ficam. Precisa de transação aberta.
/// </summary>
internal sealed class RebarWriter(Document doc)
{
    private readonly List<string> _warnings = [];

    public List<string> Apply(IReadOnlyList<RevitRebar> rebars)
    {
        doc.Delete(Existing(doc, rebars.Select(r => r.Bar).ToHashSet()));
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(RebarBarType)).Cast<RebarBarType>().ToList();
        using var hookCollector = new FilteredElementCollector(doc);
        var hooks = hookCollector.OfClass(typeof(RebarHookType)).Cast<RebarHookType>().Where(h => h.Style == RebarStyle.StirrupTie).ToList();
        var hosts = ModelReader.Bars(doc).Where(b => BarNumbers.Of(b) is not null).GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First());

        var (noType, noHook) = (new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal));
        foreach (var group in rebars.GroupBy(r => r.Bar))
        {
            if (!hosts.TryGetValue(group.Key, out var host))
            {
                _warnings.Add($"Armadura da barra {group.Key}: a barra não está no Revit.");
                continue;
            }

            if (!RebarHostData.IsValidHost(host))
            {
                _warnings.Add($"Armadura da barra {group.Key}: o elemento do Revit não aceita vergalhão; confira se o material dele é concreto.");
                continue;
            }

            foreach (var r in group)
            {
                if (TypeOf(types, r) is not { } type)
                {
                    noType.Add($"{r.Diameter * 1000:0.#} mm {r.Steel}");
                    continue;
                }

                var hook = r.HookAngle > 0 ? hooks.FirstOrDefault(h => Math.Abs(h.HookAngle - r.HookAngle) < 0.01) : null;
                if (r.HookAngle > 0 && hook is null)
                    noHook.Add($"{r.HookAngle * 180 / Math.PI:0}°");
                Create(r, host, type, hook);
            }
        }

        if (noType.Count > 0)
            _warnings.Add($"Falta no projeto o tipo de vergalhão, e estas armaduras ficaram de fora: {string.Join(", ", noType)}.");
        if (noHook.Count > 0)
            _warnings.Add($"Falta no projeto o gancho de estribo de {string.Join(", ", noHook)}; os estribos saíram sem gancho.");
        return _warnings;
    }

    /// <summary>Armaduras que o Reação criou nestas barras.</summary>
    public static List<ElementId> Existing(Document doc, HashSet<int> bars)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(Rebar)).Where(r => BarNumbers.Of(r) is { } n && bars.Contains(n)).Select(r => r.Id).ToList();
    }

    private static RebarBarType? TypeOf(List<RebarBarType> types, RevitRebar r)
    {
        // Os nomes variam com o template ("10.0 CA-50", "ø10 CA50"): o aço decide só entre os do diâmetro certo.
        var steel = RevitNames.Key(r.Steel).Replace("-", "", StringComparison.Ordinal);
        var same = types.Where(t => Math.Abs(ModelReader.ToMeters(t.BarNominalDiameter) - r.Diameter) < 2e-4).ToList();
        return same.FirstOrDefault(t => RevitNames.Key(t.Name).Replace("-", "", StringComparison.Ordinal).Contains(steel, StringComparison.Ordinal)) ?? same.FirstOrDefault();
    }

    private void Create(RevitRebar r, Element host, RebarBarType type, RebarHookType? hook)
    {
        var points = r.Points.Select(ModelWriter.Feet).ToList();
        var direction = new XYZ(r.Direction.X, r.Direction.Y, r.Direction.Z).Normalize();
        // O Revit repete o conjunto ao longo da normal.
        var normal = r.Stirrup || r.Count > 1 ? direction : PlaneOf(points);
        var curves = Curves(r, points, direction);
        // O gancho dobra para dentro: à esquerda no polígono anti-horário visto da normal.
        var side = r.Stirrup && r.Radius == 0 && Turn(points, normal) < 0 ? RebarTerminationOrientation.Right : RebarTerminationOrientation.Left;
        using var ends = new BarTerminationsData(doc) { TerminationOrientationAtStart = side, TerminationOrientationAtEnd = side };
        if (hook is not null)
            (ends.HookTypeIdAtStart, ends.HookTypeIdAtEnd) = (hook.Id, hook.Id);
        var rebar = Rebar.CreateFromCurves(doc, r.Stirrup ? RebarStyle.StirrupTie : RebarStyle.Standard, type, host, normal, curves, ends,
            useExistingShapeIfPossible: true, createNewShape: true);
        if (rebar is null)
        {
            _warnings.Add($"Armadura {r.Mark} da barra {r.Bar}: o Revit não aceitou a forma.");
            return;
        }

        if (r.Count > 1)
            rebar.GetShapeDrivenAccessor().SetLayoutAsNumberWithSpacing(r.Count, ModelReader.ToFeet(r.Spacing), barsOnNormalSide: true, includeFirstBar: true, includeLastBar: true);
        BarNumbers.Set(rebar, r.Bar);
        rebar.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set($"Reação {r.Mark}");

        // A posição do Revit separa barras iguais espelhadas; a marca de tabela leva a do Reação.
        rebar.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.Set(r.Mark);
    }

    private static List<Curve> Curves(RevitRebar r, List<XYZ> points, XYZ normal)
    {
        if (r.Radius > 0)
        {
            var x = Perpendicular(normal);
            var (y, radius) = (normal.CrossProduct(x), ModelReader.ToFeet(r.Radius));
            return [Arc.Create(points[0], radius, 0, Math.PI, x, y), Arc.Create(points[0], radius, Math.PI, 2 * Math.PI, x, y)];
        }

        var ends = r.Stirrup && points.Count > 2 ? points.Skip(1).Append(points[0]) : points.Skip(1);
        return points.Zip(ends, (a, b) => (Curve)Line.CreateBound(a, b)).ToList();
    }

    private static double Turn(List<XYZ> points, XYZ normal)
    {
        var area = XYZ.Zero;
        for (var i = 1; i < points.Count - 1; i++)
            area += (points[i] - points[0]).CrossProduct(points[i + 1] - points[0]);
        return area.DotProduct(normal);
    }

    /// <summary>Normal do plano da barra: a da primeira dobra ou, na barra reta, qualquer perpendicular.</summary>
    private static XYZ PlaneOf(List<XYZ> points)
    {
        var first = points[1] - points[0];
        for (var i = 1; i + 1 < points.Count; i++)
        {
            if (first.Normalize().CrossProduct((points[i + 1] - points[i]).Normalize()) is var n && n.GetLength() > 1e-3)
                return n.Normalize();
        }

        return Perpendicular(first);
    }

    private static XYZ Perpendicular(XYZ v)
    {
        var d = v.Normalize();
        return d.CrossProduct(Math.Abs(d.Z) < 0.9 ? XYZ.BasisZ : XYZ.BasisX).Normalize();
    }
}
