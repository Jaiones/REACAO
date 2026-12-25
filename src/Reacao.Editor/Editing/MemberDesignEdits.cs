using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Editing;

/// <summary>
/// Projeto da barra e disposição da seção (formato 7, ADR 0050; janela "Tipo de barra", ADR 0030). Uma edição troca as
/// propriedades de várias barras de uma vez, com desfazer. Os valores são conferidos antes, barra a barra, pelas regras
/// do núcleo (<see cref="MemberDesign.Validate"/>); a disposição com ponto 1 a 9 pede as dimensões da seção.
/// </summary>
public static class MemberDesignEdits
{
    /// <summary>
    /// Dimensões externas da seção: as do núcleo (<see cref="Section.Bounds"/>) ou, sem elas, as do contorno do
    /// catálogo usado no desenho (centrado no centroide, u = y local, v = z local).
    /// </summary>
    /// <remarks>shortcut: o contorno é o simplificado da tela (sem raios), só as medidas externas contam; quando o Catálogo preencher Section.Bounds, este caminho deixa de ser usado.</remarks>
    public static SectionBounds? BoundsOf(Section section, IProfileOutlineSource? outlines = null)
    {
        if (section.Bounds is { } b)
            return b;
        if ((outlines ?? CatalogOutlineSource.Instance).Find(section) is not { } o)
            return null;
        var pts = o.Loops.SelectMany(l => l.Points).ToList();
        return new SectionBounds(pts.Min(p => p.U), pts.Max(p => p.U), pts.Min(p => p.V), pts.Max(p => p.V));
    }

    /// <summary>Problemas dos valores novos (vazio quando servem), com o número da barra.</summary>
    public static IReadOnlyList<string> Problems(ModelDocument d, IReadOnlyDictionary<int, (MemberDesign Design, SectionPlacement Placement)> changes)
    {
        var errors = new List<string>();
        foreach (var (id, (design, placement)) in changes)
        {
            if (!d.Members.TryGetValue(id, out var m))
                continue;
            // Na peça, os travamentos são medidos ao longo dela, como a verificação os lê (ADR 00197).
            var length = d.Pieces.FirstOrDefault(p => p.Members.Contains(id))?.Members.Sum(x => d.Members.TryGetValue(x, out var part) ? part.Length : 0) ?? m.Length;
            errors.AddRange(design.Validate(length).Select(e => $"Barra {id}: {e}"));
            if (placement.Point != InsertionPoint.Centroid && BoundsOf(m.Section) is null)
                errors.Add($"Barra {id}: a seção {m.Section.Name} não tem as dimensões externas; use o centroide ou deslocamentos.");
        }

        return errors.Distinct().ToList();
    }

    /// <summary>Troca o projeto e a disposição das barras (padrões voltam a nulo, como o núcleo grava).</summary>
    public static EditCommand Set(IReadOnlyDictionary<int, (MemberDesign Design, SectionPlacement Placement)> changes) =>
        new("edit.memberDesign", d =>
        {
            if (Problems(d, changes) is { Count: > 0 } p)
                throw new InvalidOperationException(p[0]);
            var members = d.Members;
            foreach (var (id, (design, placement)) in changes)
            {
                if (!d.Members.TryGetValue(id, out var m))
                    continue;
                var newDesign = design.IsDefault ? null : design;
                var newPlacement = placement.IsNeutral && !placement.AffectsAnalysis ? null : placement;
                // Nada mudou no que vale para a barra: o registro dela fica como estava (não grava o do critério nela).
                if (Equals(design, CriterionEdits.Effective(d, m)) && Equals(newPlacement, m.Placement))
                    continue;
                // Barra ligada a critério (formato 14, ADR 0058): o que ficou diferente do critério passa a ser ajuste dela.
                var link = m.Criterion;
                if (link is not null && d.DesignCriteria.FirstOrDefault(c => string.Equals(c.Name, link.Name, StringComparison.OrdinalIgnoreCase)) is { } criterion)
                {
                    var own = criterion.Design.Differences(design);
                    link = link with { Own = own.Count == 0 ? null : own };
                }

                if (Equals(newDesign, m.Design) && Equals(newPlacement, m.Placement) && Equals(link, m.Criterion))
                    continue;
                // Ponto 1 a 9: a seção passa a levar as dimensões externas, que o núcleo exige para a disposição.
                var section = newPlacement is { Point: not InsertionPoint.Centroid } && m.Section.Bounds is null
                    ? m.Section with { Bounds = BoundsOf(m.Section) }
                    : m.Section;
                var copy = m.With(section: section);
                members = members.SetItem(id, new Member(copy.Id, copy.Start, copy.End, copy.Section, copy.Material, copy.Behavior)
                {
                    RollAngle = copy.RollAngle, ConnectionAtStart = copy.ConnectionAtStart, ConnectionAtEnd = copy.ConnectionAtEnd,
                    OffsetAtStart = copy.OffsetAtStart, OffsetAtEnd = copy.OffsetAtEnd, WarpingRestraint = copy.WarpingRestraint,
                    SectionAtEnd = copy.SectionAtEnd, SectionStations = copy.SectionStations, InertiaVariation = copy.InertiaVariation, AxialLimit = copy.AxialLimit,
                    Modifiers = copy.Modifiers, Foundation = copy.Foundation, Design = newDesign, Criterion = link, Placement = newPlacement,
                    WindExtraWidth = copy.WindExtraWidth, WebOpenings = copy.WebOpenings,
                });
            }

            return members == d.Members ? d : d with { Members = members };
        }, changes.Count);
}
