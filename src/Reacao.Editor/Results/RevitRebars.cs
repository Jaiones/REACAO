using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Armaduras dos pilares, vigas, lajes e fundações de concreto no pacote do Revit (ADR 0180, 10.1e), pela geometria de <see cref="ConcreteMemberDesigner"/>.</summary>
public static class RevitRebars
{
    /// <summary>
    /// O pacote com as armaduras gravadas ou, sem elas, as do detalhamento automático. Sem <paramref name="forces"/> (modelo não
    /// calculado) ou quando a peça não se detalha, ela vai sem armadura, com aviso.
    /// </summary>
    /// <param name="results">Resultados das cascas, para as lajes sem malha gravada; sem eles, só vão as malhas gravadas.</param>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model, IDesignForces? forces, ResultSet? results = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        package = Slabs(Foundations(package, model, forces), model, results);
        var concrete = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).ToList();
        if (concrete.Count == 0)
            return package;
        if (forces is null)
            return package with { Warnings = [.. package.Warnings, "Sem armaduras no pacote: calcule o modelo antes de exportar para o Revit."] };

        var (rebars, without) = (new List<RevitRebar>(), new List<int>());
        foreach (var m in concrete)
        {
            var column = model.EffectiveDesign(m).Role == MemberRole.Column;
            var found = column
                ? ConcreteMemberDesigner.ColumnRebars(model, m.Id, forces)
                : ConcreteMemberDesigner.BeamRebars(model, m.Id, forces);
            if (found is null)
            {
                without.Add(m.Id);
                continue;
            }

            // O trecho de uma peça arma o elemento do Revit, que tem o menor número dela.
            var element = RevitExchange.ElementOf(package, model, m.Id);
            rebars.AddRange((column ? found.Bars : Together(found.Bars)).Select(b => RebarOf(element, b)));
        }

        return package with
        {
            Rebars = rebars,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Barras de concreto sem detalhamento, sem armadura no pacote: {string.Join(", ", without)}."],
        };
    }

    /// <summary>Sem resultados as malhas adotadas vão do mesmo jeito; só as esperas dependem da armadura calculada do pilar.</summary>
    private static RevitPackage Foundations(RevitPackage package, StructuralModel model, IDesignForces? forces)
    {
        var slabs = package.Slabs.Select(s => s.Foundation && model.Foundations.Any(f => f.Id == s.Number && f.Bars is { Count: > 0 }) && ConcreteMemberDesigner.FoundationRebars(model, s.Number, forces) is { } found
            ? s with { Rebars = found.Bars.Select(b => RebarOf(s.Number, b)).ToList() } : s).ToList();
        var without = slabs.Where(s => s is { Foundation: true, Rebars.Count: 0 }).Select(s => s.Number).ToList();
        return package with
        {
            Slabs = slabs,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Fundações sem armadura adotada, só com o concreto no pacote: {string.Join(", ", without)}."],
        };
    }

    /// <summary>
    /// Malhas e negativos das lajes, como no módulo de concreto. A posição é uma só para as barras iguais de um pavimento, que vão
    /// juntas na mesma folha.
    /// </summary>
    private static RevitPackage Slabs(RevitPackage package, StructuralModel model, ResultSet? results)
    {
        if (package.Slabs.All(s => s.Foundation))
            return package;
        var set = results is { HasResults: true } ? results : null;
        var flexure = set is null ? [] : SlabChecks.Flexure(model, set).Where(r => r.Ok).ToDictionary(r => r.Plate);
        var ribbed = set is null ? [] : SlabChecks.Ribbed(model, set).Where(r => r is { Error: null, FlexureOk: true }).ToDictionary(r => r.Plate);
        var moments = set is null ? null : SlabChecks.Moments(model, set);
        var marks = new Dictionary<(double Level, double Diameter, string Steel, string Shape), string>();
        var perLevel = new Dictionary<double, int>();
        string MarkOf(double level, RebarPlacement b)
        {
            var shape = string.Join("-", b.Points.Zip(b.Points.Skip(1), (p, q) => Math.Round((q - p).Length * 100)));
            var key = (level, b.Diameter, b.Steel, shape);
            if (!marks.TryGetValue(key, out var mark))
                marks[key] = mark = $"N{perLevel[level] = perLevel.GetValueOrDefault(level) + 1}";
            return mark;
        }

        var neighbours = flexure.ToDictionary(kv => kv.Key, kv => (kv.Value.AsBottomX, kv.Value.AsBottomY, kv.Value.AsTopX, kv.Value.AsTopY));
        var slabs = package.Slabs.Select(s =>
        {
            if (s.Foundation)
                return s;
            // A mesma escolha do módulo de concreto: a maior entre a de cálculo e a mínima, em cada direção e face.
            (double, double, double, double)? required = flexure.TryGetValue(s.Number, out var r) ? (r.AsBottomX, r.AsBottomY, r.AsTopX, r.AsTopY) : null;
            var found = ribbed.TryGetValue(s.Number, out var rib) ? ConcreteMemberDesigner.RibbedRebars(model, s.Number, rib.AsPositive, rib.AsNegative, rib.SolidAs, moments)
                : ConcreteMemberDesigner.SlabRebars(model, s.Number, required, moments, neighbours);
            // Laje rebaixada fica na folha do mesmo nível, e a tabela soma por posição.
            var top = s.Outline[0].Z;
            var level = Math.Round(package.Levels.MinBy(l => Math.Abs(l.Elevation - top))?.Elevation ?? top, 2);
            // Na laje aliviada a placa tem a espessura equivalente, e o piso do Revit, a altura total: o que falta fica embaixo, e as barras de baixo descem com a face.
            var plate = model.Plates.First(p => p.Id == s.Number);
            var (middle, drop) = (top - plate.Thickness / 2, s.Thickness - plate.Thickness);
            RevitRebar Lowered(RevitRebar r) => r.Points.All(p => p.Z < middle) ? r with { Points = [.. r.Points.Select(p => p with { Z = p.Z - drop })] } : r;
            return s with { Rebars = found is null ? [] : found.Bars.Select(b => Lowered(RebarOf(s.Number, b) with { Mark = MarkOf(level, b) })).ToList() };
        }).ToList();
        var without = slabs.Where(s => s is { Foundation: false, Rebars.Count: 0 }).Select(s => s.Number).ToList();
        return package with
        {
            Slabs = slabs,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Lajes só com o concreto no pacote, sem malha gravada nem resultado calculado: {string.Join(", ", without)}."],
        };
    }

    private static RevitRebar RebarOf(int element, RebarPlacement b) => new(element, b.Mark, b.Kind != RebarKind.Longitudinal, b.Diameter, b.Steel,
        Uncranked(b).Select(PointOf).ToList(), PointOf(b.Direction), b.Count, b.Spacing, b.HookAngle * Math.PI / 180, b.Radius, b.Layer);

    /// <summary>
    /// Desvio de emenda que dobra em menos de 1 cm (1 ou 2 mm de lado): o Revit devolve a barra sem linha de eixo, então ela vai reta, no eixo do pé.
    /// </summary>
    internal static IReadOnlyList<Vector3> Uncranked(RebarPlacement b)
    {
        if (b.Kind != RebarKind.Longitudinal || b.Points.Count != 4 || (b.Points[2] - b.Points[1]).Length >= 0.01)
            return b.Points;
        var along = (b.Points[1] - b.Points[0]).Normalized();
        return [b.Points[0], b.Points[0] + along * Vector3.Dot(b.Points[3] - b.Points[0], along)];
    }

    /// <summary>
    /// Junta as barras soltas iguais, lado a lado e igualmente espaçadas num conjunto: a etiqueta do Revit mostra a quantidade
    /// do conjunto. No pilar as barras ficam no contorno e seguem soltas.
    /// </summary>
    internal static List<RebarPlacement> Together(IReadOnlyList<RebarPlacement> bars)
    {
        var list = new List<RebarPlacement>();
        // As barras vêm com os cantos primeiro; em ordem de posição, as vizinhas ficam seguidas.
        var inOrder = bars.GroupBy(b => b.Mark).SelectMany(g => g.OrderBy(b => b.Layer).ThenBy(b => Math.Round(b.Points[0].X, 6))
            .ThenBy(b => Math.Round(b.Points[0].Y, 6)).ThenBy(b => Math.Round(b.Points[0].Z, 6)));
        foreach (var bar in inOrder)
        {
            if (list is [.., var last] && bar is { Kind: RebarKind.Longitudinal, Count: 1 } && last.Kind == bar.Kind && last.Mark == bar.Mark
                && last.Diameter == bar.Diameter && last.Points.Count == bar.Points.Count)
            {
                var step = bar.Points[0] - (last.Points[0] + last.Direction * ((last.Count - 1) * last.Spacing));
                var same = Enumerable.Range(0, bar.Points.Count).All(i => (bar.Points[i] - last.Points[i] - (bar.Points[0] - last.Points[0])).Length < 1e-6)
                    && Enumerable.Range(1, bar.Points.Count - 1).All(i => Math.Abs(Vector3.Dot(bar.Points[i] - bar.Points[i - 1], step)) < 1e-6);
                if (same && step.Length > 1e-6 && (last.Count == 1 || (step - last.Direction * last.Spacing).Length < 1e-6))
                {
                    list[^1] = last with { Count = last.Count + 1, Spacing = step.Length, Direction = step.Normalized() };
                    continue;
                }
            }

            list.Add(bar);
        }

        return list;
    }

    private static RevitPoint PointOf(Vector3 v) => new(v.X, v.Y, v.Z);
}
