using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>Mísula numa ponta da barra: comprimento ao longo da barra (m) e altura a mais na ponta (mm). Zero = sem mísula.</summary>
public readonly record struct Haunch(double Length, double Depth)
{
    public bool IsNone => Length == 0 && Depth == 0;
}

/// <summary>
/// Mísulas por cota nas barras de concreto (roadmap 4.6c, ADR 00192): a seção do vão cresce em altura até cada ponta,
/// pelas seções de <see cref="ConcreteSections.HaunchStations"/>.
/// </summary>
public static class HaunchEdits
{
    private const double Tol = 1e-6;

    /// <summary>
    /// A seção do vão e as mísulas lidas das seções da barra, ou nulo quando a barra não é de concreto com altura h
    /// do catálogo (ou tem seções variáveis que não são mísulas de altura).
    /// </summary>
    public static (CatalogProfile Span, Haunch Start, Haunch End)? Read(Member m)
    {
        var stations = m.SectionProfile();
        var profiles = new List<(double X, CatalogProfile P)>();
        foreach (var s in stations)
        {
            if (!ConcreteSections.TryParse(s.Section.Name, out var p) || p is null || !p.Dimensions.ContainsKey("h"))
                return null;
            profiles.Add((s.Position, p));
        }

        var span = profiles.MinBy(p => p.P.Dimensions["h"]).P;
        double H(CatalogProfile p) => p.Dimensions["h"] - span.Dimensions["h"];
        if (profiles.Any(p => p.P.Shape != span.Shape
                || p.P.Dimensions.Any(d => d.Key != "h" && Math.Abs(d.Value - span.Dimensions[d.Key]) > Tol)))
            return null;

        var first = profiles.FindIndex(p => H(p.P) < Tol);
        var last = profiles.FindLastIndex(p => H(p.P) < Tol);
        var length = stations[^1].Position;
        var start = H(profiles[0].P) < Tol ? default : new Haunch(Math.Round(profiles[first].X, 6), H(profiles[0].P));
        var end = H(profiles[^1].P) < Tol ? default : new Haunch(Math.Round(length - profiles[last].X, 6), H(profiles[^1].P));
        return (span, start, end);
    }

    /// <summary>
    /// Troca as mísulas das barras: cada valor informado substitui o da barra, os nulos ficam. Uma mísula com só o
    /// comprimento ou só a altura recebe a outra cota padrão (L/6 e h/2 do vão); zerar uma das duas tira a mísula.
    /// Barras que não são de concreto com altura ficam como estão.
    /// </summary>
    /// <exception cref="ArgumentException">As mísulas não cabem na barra.</exception>
    public static EditCommand Set(IReadOnlyCollection<int> ids, double? startLength = null, double? startDepth = null,
        double? endLength = null, double? endDepth = null) =>
        new("edit.setHaunch", d =>
        {
            var members = d.Members;
            foreach (var id in ids)
            {
                var m = d.Members[id];
                if (Read(m) is not var (span, s0, e0))
                    continue;
                var start = Complete(new Haunch(startLength ?? s0.Length, startDepth ?? s0.Depth), m.Length, span, startLength is not null);
                var end = Complete(new Haunch(endLength ?? e0.Length, endDepth ?? e0.Depth), m.Length, span, endLength is not null);
                var stations = ConcreteSections.HaunchStations(span, m.Length, (start.Length, start.Depth), (end.Length, end.Depth));
                var sections = stations.Select(x => new SectionStation(x.Position, Section(m, x.Profile))).ToList();
                var atEnd = sections[^1].Section == sections[0].Section && end.IsNone && start.IsNone ? null : sections[^1].Section;
                var middle = sections.Count > 2 ? sections.Skip(1).Take(sections.Count - 2).ToList() : null;
                members = members.SetItem(id, m.With(section: sections[0].Section, sectionProfile: (atEnd, middle)));
            }

            return d with { Members = members };
        }, ids.Count);

    private static Haunch Complete(Haunch h, double memberLength, CatalogProfile span, bool lengthGiven)
    {
        if (h.Length <= 0 && h.Depth <= 0)
            return default;
        if (h.Length > 0 && h.Depth > 0)
            return h;
        // Só uma cota: zerar tira a mísula; a primeira cota de uma mísula nova recebe a outra padrão.
        if ((lengthGiven ? h.Length : h.Depth) <= 0)
            return default;
        return h.Length > 0
            ? h with { Depth = Math.Round(span.Dimensions["h"] / 2) }
            : h with { Length = Math.Round(memberLength / 6 / 0.05) * 0.05 };
    }

    /// <summary>A seção do catálogo no núcleo, em pé ou deitada como a seção atual da barra.</summary>
    private static Section Section(Member m, CatalogProfile p) =>
        m.Section.Name == p.Designation ? m.Section
            : p.ToCoreSection(m.Section.AxisOnLocalY == SectionAxis.Y ? BendingAxis.Y : BendingAxis.X);
}
