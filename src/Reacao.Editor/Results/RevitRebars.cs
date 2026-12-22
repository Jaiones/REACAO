using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Interop.Revit;

namespace Reacao.Editor.Results;

/// <summary>Armaduras dos pilares e vigas de concreto no pacote do Revit (ADR 0180, 10.1e), pela geometria de <see cref="ConcreteMemberDesigner"/>.</summary>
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
        var concrete = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).ToList();
        if (concrete.Count == 0)
            return package;
        if (forces is null)
            return package with { Warnings = [.. package.Warnings, "Sem armaduras no pacote: calcule o modelo antes de exportar para o Revit."] };

        var (rebars, without) = (new List<RevitRebar>(), new List<int>());
        var elements = package.Bars.Select(b => b.Id).ToHashSet();
        foreach (var m in concrete)
        {
            var found = model.EffectiveDesign(m).Role == MemberRole.Column
                ? ConcreteMemberDesigner.ColumnRebars(model, m.Id, forces)
                : ConcreteMemberDesigner.BeamRebars(model, m.Id, forces);
            if (found is null)
            {
                without.Add(m.Id);
                continue;
            }

            // O trecho de uma peça arma o elemento do Revit, que tem o menor número dela.
            var element = elements.Contains(m.Id) ? m.Id : model.PieceOf(m.Id)?.Members.Min() ?? m.Id;
            rebars.AddRange(found.Bars.Select(b => new RevitRebar(element, b.Mark, b.Kind == RebarKind.Stirrup, b.Diameter, b.Steel,
                b.Points.Select(PointOf).ToList(), PointOf(b.Direction), b.Count, b.Spacing, b.HookAngle * Math.PI / 180, b.Radius)));
        }

        return package with
        {
            Rebars = rebars,
            Warnings = without.Count == 0 ? package.Warnings
                : [.. package.Warnings, $"Barras de concreto sem detalhamento, sem armadura no pacote: {string.Join(", ", without)}."],
        };
    }

    private static RevitPoint PointOf(Vector3 v) => new(v.X, v.Y, v.Z);
}
