using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Critérios de projeto por material e tipo de barra na tela (roadmap 4.2c; formato 14, ADR 0058): ligar e desligar
/// barras, voltar ao critério, gravar a barra no critério, duplicar e excluir. Cada uma é um passo do desfazer.
/// </summary>
public static class CriterionEdits
{
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static DesignCriterion? Find(ModelDocument d, string name) => d.DesignCriteria.FirstOrDefault(c => Same(c.Name, name));

    /// <summary>Projeto que vale para a barra (o mesmo de <see cref="StructuralModel.EffectiveDesign"/>).</summary>
    public static MemberDesign Effective(ModelDocument d, Member m)
    {
        var own = m.Design ?? MemberDesign.Default;
        return m.Criterion is { } link && Find(d, link.Name) is { } c ? c.Design.Override(own, link.Own ?? []) : own;
    }

    /// <summary>Critérios do material da barra.</summary>
    public static IReadOnlyList<DesignCriterion> For(ModelDocument d, Material material) =>
        d.DesignCriteria.Where(c => c.Material == material.Kind).ToList();

    /// <summary>Quantas barras usam o critério.</summary>
    public static int Users(ModelDocument d, string name) => d.Members.Values.Count(m => m.Criterion is { } l && Same(l.Name, name));

    private static MemberDesign? Stored(MemberDesign design) => design.IsDefault ? null : design;

    private static ModelDocument Relink(ModelDocument d, IEnumerable<int> ids, Func<Member, (CriterionLink?, MemberDesign?)> change)
    {
        var members = d.Members;
        foreach (var id in ids.Where(d.Members.ContainsKey))
        {
            var m = d.Members[id];
            var (link, design) = change(m);
            if (!Equals(link, m.Criterion) || !Equals(design, m.Design))
                members = members.SetItem(id, m.With(criterion: (link, design)));
        }

        return members == d.Members ? d : d with { Members = members };
    }

    /// <summary>
    /// Liga as barras ao critério, herdando tudo dele (os ajustes próprios saem), ou desliga (nome nulo): a barra passa a
    /// guardar o projeto que valia para ela. Barras de outro material ficam como estão.
    /// </summary>
    public static EditCommand Link(IReadOnlyCollection<int> ids, string? name) =>
        new("edit.criterionLink", d =>
        {
            if (name is null)
                return Relink(d, ids, m => (null, Stored(Effective(d, m))));
            var c = Find(d, name) ?? throw new InvalidOperationException($"O critério \"{name}\" não existe.");
            // As posições de travamento são da barra: ficam como ajuste próprio quando a barra tem.
            return Relink(d, ids, m => m.Material.Kind != c.Material ? (m.Criterion, m.Design) : Inherit(d, m, c));
        }, ids.Count, name ?? "");

    private static (CriterionLink?, MemberDesign?) Inherit(ModelDocument d, Member m, DesignCriterion c)
    {
        var effective = Effective(d, m);
        string[] braces = [.. new[] { ("lateralBuckling.top", effective.LateralBuckling?.Top), ("lateralBuckling.bottom", effective.LateralBuckling?.Bottom) }
            .Where(x => x.Item2?.BracePositions is { Count: > 0 }).Select(x => x.Item1)];
        return (new CriterionLink(c.Name) { Own = braces.Length == 0 ? null : braces, Options = null }, Stored(effective));
    }

    /// <summary>Tira os ajustes próprios das barras ligadas: elas voltam a herdar tudo do critério.</summary>
    public static EditCommand ResetOwn(IReadOnlyCollection<int> ids) =>
        new("edit.criterionReset", d => Relink(d, ids, m => m.Criterion is { } l && Find(d, l.Name) is { } c ? Inherit(d, m, c) with { Item2 = m.Design } : (m.Criterion, m.Design)
            ), ids.Count);

    /// <summary>
    /// Grava no critério o projeto que vale para a barra (sem as posições de travamento, que são da barra); ela deixa de
    /// ter ajustes. As outras barras do critério passam a herdar os valores novos, menos os ajustes delas.
    /// </summary>
    public static EditCommand SaveToCriterion(int memberId) =>
        new("edit.criterionSave", d =>
        {
            var m = d.Members[memberId];
            if (m.Criterion is not { } link || Find(d, link.Name) is not { } c)
                throw new InvalidOperationException("A barra não está ligada a um critério.");
            var values = WithoutBracePositions(Effective(d, m));
            var next = d with { DesignCriteria = d.DesignCriteria.Replace(c, c with { Design = values }) };
            return Relink(next, [memberId], x => Inherit(next, x, next.DesignCriteria.First(k => Same(k.Name, c.Name))));
        }, memberId);

    private static MemberDesign WithoutBracePositions(MemberDesign d) => d.LateralBuckling is not { } lb ? d : d with
    {
        LateralBuckling = lb with
        {
            Top = lb.Top is { } t ? t with { BracePositions = null } : null,
            Bottom = lb.Bottom is { } b ? b with { BracePositions = null } : null,
        },
    };

    /// <summary>Cópia do critério com outro nome (para casos particulares, como "Viga de cobertura").</summary>
    public static EditCommand Duplicate(string name, string newName) =>
        new("edit.criterionDuplicate", d =>
        {
            var c = Find(d, name) ?? throw new InvalidOperationException($"O critério \"{name}\" não existe.");
            if (string.IsNullOrWhiteSpace(newName) || Find(d, newName) is not null)
                throw new InvalidOperationException($"Já existe um critério \"{newName}\" ou o nome está vazio.");
            return d with { DesignCriteria = d.DesignCriteria.Insert(d.DesignCriteria.IndexOf(c) + 1, c with { Name = newName.Trim() }) };
        }, name, newName);

    /// <summary>
    /// Duplica o critério e passa para a cópia as barras dadas que estavam nele, com os ajustes próprios delas (a cópia
    /// tem os mesmos valores, então nada muda no projeto das barras).
    /// </summary>
    public static EditCommand DuplicateFor(IReadOnlyCollection<int> ids, string name, string newName) =>
        new("edit.criterionDuplicate", d =>
        {
            var next = Duplicate(name, newName).Apply(d);
            var copy = Find(next, newName)!.Name;
            return Relink(next, ids, m => m.Criterion is { } l && Same(l.Name, name) ? (l with { Name = copy }, m.Design) : (m.Criterion, m.Design));
        }, name, newName);

    /// <summary>Exclui o critério; recusa o que ainda tem barras ligadas (elas perderiam os valores herdados).</summary>
    public static EditCommand Remove(string name) =>
        new("edit.criterionRemove", d =>
        {
            if (Find(d, name) is not { } c)
                return d;
            if (Users(d, name) > 0)
                throw new InvalidOperationException($"O critério \"{c.Name}\" ainda é usado por {Users(d, name)} barra(s).");
            return d with { DesignCriteria = d.DesignCriteria.Remove(c) };
        }, name);

    /// <summary>Nome do critério de aço de cada tipo, o mesmo da migração do formato 13 (ADR 0058, decisão 6).</summary>
    public static string SteelName(MemberRole role) => Name(MaterialKind.Steel, role);

    /// <summary>Nome do critério de cada material e tipo ("Aço, viga", "Concreto, pilar", "Madeira, viga"…).</summary>
    public static string Name(MaterialKind material, MemberRole role)
    {
        var prefix = material switch
        {
            MaterialKind.Steel => "Aço",
            MaterialKind.CastInPlaceConcrete => "Concreto",
            MaterialKind.PrecastConcrete => "Concreto pré-moldado",
            MaterialKind.Timber => "Madeira",
            MaterialKind.Aluminum => "Alumínio",
            MaterialKind.Masonry => "Alvenaria",
            _ => "Outro",
        };
        return prefix + ", " + role switch
        {
            MemberRole.Column => "pilar",
            MemberRole.Beam => "viga",
            MemberRole.Brace => "contravento",
            MemberRole.Purlin => "terça ou longarina",
            MemberRole.Tie => "tirante",
            _ => "genérica",
        };
    }

    /// <summary>Liga as barras de aço sem critério ao critério do tipo delas (<see cref="LinkByRole"/>).</summary>
    public static EditCommand LinkSteelByRole(IReadOnlyCollection<int> ids) => LinkByRole(ids, [MaterialKind.Steel]);

    /// <summary>
    /// Liga as barras sem critério, dos materiais informados, ao critério do material e do tipo delas, criando-o com os
    /// valores padrão quando falta, como a migração do formato 13: o que a barra tinha de diferente vira ajuste próprio,
    /// então nada muda no projeto dela. Material sem tipo fica de fora.
    /// </summary>
    public static EditCommand LinkByRole(IReadOnlyCollection<int> ids, IReadOnlyCollection<MaterialKind> materials) =>
        new("edit.criterionByRole", d =>
        {
            var next = d;
            foreach (var id in ids.Where(d.Members.ContainsKey))
            {
                var m = next.Members[id];
                var kind = m.Material.Kind;
                if (m.Criterion is not null || kind == MaterialKind.Unspecified || !materials.Contains(kind))
                    continue;
                var design = m.Design ?? MemberDesign.Default;
                var name = Name(kind, design.Role);
                if (Find(next, name) is not { } c)
                {
                    c = new DesignCriterion(name, kind, MemberDesign.Default with { Role = design.Role });
                    next = next with { DesignCriteria = next.DesignCriteria.Add(c) };
                }

                var own = c.Design.Differences(design);
                next = next with { Members = next.Members.SetItem(id, m.With(criterion: (new CriterionLink(c.Name) { Own = own.Count == 0 ? null : own }, m.Design))) };
            }

            return next;
        }, ids.Count);

    /// <summary>Nome livre para uma cópia: "nome (2)", "nome (3)"…</summary>
    public static string CopyName(ModelDocument d, string name)
    {
        for (var i = 2; ; i++)
        {
            var candidate = $"{name} ({i})";
            if (Find(d, candidate) is null)
                return candidate;
        }
    }
}
