using System.Collections.Immutable;
using System.Globalization;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Codes.Concrete;
using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Pavimento com as peças de concreto dele. O pilar é do pavimento em que o lance termina; a viga e a laje, do pavimento
/// mais próximo (a viga rebaixada fica no pavimento dela).
/// </summary>
public sealed record ConcreteLevel(string Name, double Elevation, IReadOnlyList<int> Beams, IReadOnlyList<int> Columns, IReadOnlyList<int> Slabs);

/// <summary>Valores novos de um pavimento; f_ck em MPa e cobrimento em metros. Nulo = não muda; cobrimento 0 = volta ao do critério.</summary>
public sealed record ConcreteLevelChange(ConcreteLevel Level)
{
    public double? BeamFck { get; init; }

    public double? ColumnFck { get; init; }

    public double? SlabFck { get; init; }

    public double? BeamCover { get; init; }

    public double? ColumnCover { get; init; }

    public double? SlabCover { get; init; }
}

/// <summary>Concreto e cobrimento por pavimento (janela do módulo Concreto).</summary>
public static class ConcreteLevelEdits
{
    private static bool IsConcrete(Material m) => m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    /// <summary>Pavimentos com vigas, pilares ou lajes de concreto, de baixo para cima.</summary>
    public static IReadOnlyList<ConcreteLevel> Levels(ModelDocument d)
    {
        var (z0, storeys) = StoreyLevels.Of(ModelBridge.ToModel(d));
        double[] levels = [z0, .. storeys];
        double Nearest(double z) => levels.MinBy(l => Math.Abs(l - z));
        ILookup<double, int> Of(MemberRole role, Func<Member, double> z) => d.Members.Values
            .Where(m => IsConcrete(m.Material) && CriterionEdits.Effective(d, m).Role == role).ToLookup(m => Nearest(z(m)), m => m.Id);
        var beams = Of(MemberRole.Beam, m => (m.Start.Z + m.End.Z) / 2);
        var columns = Of(MemberRole.Column, m => Math.Max(m.Start.Z, m.End.Z));
        var slabs = d.Plates.Values.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).ToLookup(p => Nearest(p.Outline.Average(v => v.Z)), p => p.Id);
        return [.. levels.Select(z => new ConcreteLevel(
                d.Levels.FirstOrDefault(l => Math.Abs(l.Elevation - z) < 0.01)?.Name ?? z.ToString("+0.00;-0.00;0.00", CultureInfo.CurrentCulture),
                z, [.. beams[z].Order()], [.. columns[z].Order()], [.. slabs[z].Order()]))
            .Where(l => l.Beams.Count + l.Columns.Count + l.Slabs.Count > 0)];
    }

    /// <summary>f_ck comum, MPa; nulo sem peças, sem classe ou com valores diferentes.</summary>
    public static double? Fck(IEnumerable<Material> materials) =>
        materials.Select(ConcreteMemberDesigner.FckOf).Distinct().Take(2).ToList() is [var only] ? only : null;

    /// <summary>Cobrimento próprio comum das barras, m; nulo sem ajuste próprio ou com valores diferentes.</summary>
    public static double? OwnCover(ModelDocument d, IEnumerable<int> ids) =>
        ids.Select(id => OwnCover(d.Members[id])).Distinct().Take(2).ToList() is [{ } only]
        && double.TryParse(only, NumberStyles.Float, CultureInfo.InvariantCulture, out var c) ? c : null;

    /// <summary>Verdadeiro quando as barras têm cobrimentos próprios diferentes entre si.</summary>
    public static bool MixedCover(ModelDocument d, IEnumerable<int> ids) => ids.Select(id => OwnCover(d.Members[id])).Distinct().Take(2).Count() > 1;

    /// <summary>Cobrimento próprio das lajes do pavimento, m; nulo quando seguem o do projeto. As cotas diferentes entre si dizem <paramref name="mixed"/>.</summary>
    public static double? SlabCover(ModelDocument d, ConcreteLevel level, out bool mixed)
    {
        var own = SlabCovers(d);
        var found = level.Slabs.Select(id => own.FirstOrDefault(c => Same(c.Z, Elevation(d.Plates[id]))) is { Cover: > 0 } c ? c.Cover : (double?)null).Distinct().Take(2).ToList();
        mixed = found.Count > 1;
        return found is [var only] ? only : null;
    }

    private static double Elevation(Plate p) => p.Outline.Average(v => v.Z);

    private static bool Same(double a, double b) => Math.Abs(a - b) <= 0.05;

    private static IReadOnlyList<(double Z, double Cover)> SlabCovers(ModelDocument d)
    {
        try
        {
            return d.DesignCriteria.FirstOrDefault(ConcreteSettingsEdits.IsConcrete)?.Options is { } o
                ? ConcreteCriteria.FromOptions(o).SlabLevelCovers ?? [] : [];
        }
        catch (FormatException)
        {
            return [];
        }
    }

    private static string? OwnCover(Member m) => m.Criterion?.Options?.GetValueOrDefault(ConcreteCriteriaKeys.Cover);

    /// <summary>
    /// Grava os valores num passo só do desfazer. O f_ck troca o material da peça pela classe nova, com o módulo de
    /// elasticidade na mesma proporção do que ela tinha (agregado). O cobrimento fica como ajuste próprio da barra sobre
    /// o critério; a barra sem critério não muda. O das lajes vai pela cota nos critérios de concreto
    /// (<see cref="ConcreteCriteriaKeys.SlabLevelCovers"/>): a laje nova na mesma cota já o segue.
    /// </summary>
    public static EditCommand Set(IReadOnlyList<ConcreteLevelChange> changes) =>
        new("edit.concreteLevels", d =>
        {
            var (members, plates) = (d.Members, d.Plates);
            foreach (var c in changes)
            {
                foreach (var (ids, fck, cover) in new[] { (c.Level.Beams, c.BeamFck, c.BeamCover), (c.Level.Columns, c.ColumnFck, c.ColumnCover) })
                    foreach (var m in ids.Select(id => members[id]))
                    {
                        var next = fck is { } f ? m.With(material: WithFck(m.Material, f)) : m;
                        if (cover is { } value && next.Criterion is { } link)
                            next = next.With(criterion: (WithCover(link, value), next.Design));
                        members = members.SetItem(m.Id, next);
                    }

                if (c.SlabFck is { } slab)
                    plates = plates.SetItems(c.Level.Slabs.Select(id => KeyValuePair.Create(id, plates[id] with { Material = WithFck(plates[id].Material, slab) })));
            }

            var changed = d with { Members = members, Plates = plates };
            if (changes.All(c => c.SlabCover is null))
                return changed;
            var covers = SlabCovers(d).ToList();
            foreach (var c in changes.Where(c => c.SlabCover is not null))
                foreach (var z in c.Level.Slabs.Select(id => Math.Round(Elevation(d.Plates[id]), 3)).Distinct())
                {
                    covers.RemoveAll(x => Same(x.Z, z));
                    if (c.SlabCover > 0)
                        covers.Add((z, c.SlabCover.Value));
                }

            var text = string.Join(";", covers.OrderBy(c => c.Z).Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Z:R}:{c.Cover:R}")));
            return ConcreteSettingsEdits.SetOptions(new Dictionary<string, string?> { [ConcreteCriteriaKeys.SlabLevelCovers] = text }).Apply(changed);
        }, changes.Count);

    private static CriterionLink WithCover(CriterionLink link, double cover)
    {
        var options = (link.Options ?? new Dictionary<string, string>()).ToImmutableSortedDictionary(StringComparer.Ordinal);
        options = cover > 0 ? options.SetItem(ConcreteCriteriaKeys.Cover, cover.ToString("R", CultureInfo.InvariantCulture)) : options.Remove(ConcreteCriteriaKeys.Cover);
        return link with { Options = options.IsEmpty ? null : options };
    }

    private static Material WithFck(Material old, double fck)
    {
        var before = ConcreteMemberDesigner.FckOf(old);
        if (before is { } same && Math.Abs(same - fck) < 1e-9)
            return old;
        var target = Concrete.FromFck(fck).ToCoreMaterial();
        // Sem classe conhecida não há proporção: vale o módulo da classe nova.
        var ratio = before is >= 20 and <= 90 ? target.ElasticModulus / Concrete.FromFck(before.Value).SecantModulus : (double?)null;
        return old with
        {
            Name = target.Name,
            ElasticModulus = ratio is { } r ? old.ElasticModulus * r : target.ElasticModulus,
            ShearModulus = ratio is { } g ? old.ShearModulus * g : target.ShearModulus,
            Fck = old.Fck is null ? null : fck * 1000,
            Grade = old.Grade is null ? null : target.Name,
        };
    }
}
