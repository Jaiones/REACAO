using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Armaduras dos pilares, vigas e fundações de concreto no pacote do Revit (ADR 0180, 10.1e), pela geometria de <see cref="ConcreteMemberDesigner"/>.</summary>
public static class RevitRebars
{
    /// <summary>
    /// O pacote com as armaduras gravadas ou, sem elas, as do detalhamento automático. Sem <paramref name="forces"/> (modelo não
    /// calculado) ou quando a peça não se detalha, ela vai sem armadura, com aviso.
    /// </summary>
    public static RevitPackage AddTo(RevitPackage package, StructuralModel model, IDesignForces? forces)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(model);
        package = Foundations(package, model, forces);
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
        var slabs = package.Slabs.Select(s => model.Foundations.Any(f => f.Id == s.Number && f.Bars is { Count: > 0 }) && ConcreteMemberDesigner.FoundationRebars(model, s.Number, forces) is { } found
            ? s with { Rebars = found.Bars.Select(b => RebarOf(s.Number, b)).ToList() } : s).ToList();
        var without = slabs.Where(s => s.Rebars.Count == 0).Select(s => s.Number).ToList();
        return package with
        {
            Slabs = slabs,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Fundações sem armadura adotada, só com o concreto no pacote: {string.Join(", ", without)}."],
        };
    }

    private static RevitRebar RebarOf(int element, RebarPlacement b) => new(element, b.Mark, b.Kind != RebarKind.Longitudinal, b.Diameter, b.Steel,
        b.Points.Select(PointOf).ToList(), PointOf(b.Direction), b.Count, b.Spacing, b.HookAngle * Math.PI / 180, b.Radius, b.Layer);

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
