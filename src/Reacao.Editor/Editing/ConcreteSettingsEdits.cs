using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Fatores da rigidez à flexão da não linearidade física aproximada (NBR 6118:2023, 15.7.3) por tipo de peça. Os padrões
/// são os da norma para o caso usual; a viga com As' = As pode usar 0,5.
/// </summary>
public sealed record ConcreteStiffness(double Beam = 0.4, double Column = 0.8, double Slab = ConcreteSettingsEdits.SlabFactor)
{
    /// <summary>Nenhum fator acima do que a norma permite em algum caso (0,5 na viga, 0,8 no pilar, 0,3 na laje).</summary>
    public bool WithinNorm => Beam <= 0.5 && Column <= 0.8 && Slab <= ConcreteSettingsEdits.SlabFactor;

    /// <summary>Fator da barra pelo tipo; nulo nos tipos sem redução.</summary>
    public double? For(MemberRole role) => role switch
    {
        MemberRole.Column => Column,
        MemberRole.Beam => Beam,
        _ => null,
    };
}

/// <summary>
/// Configurações do concreto do projeto (janela do módulo Concreto): uma chave <c>concrete.*</c> gravada em todos os
/// critérios de concreto de uma vez, para o concreto se configurar separado do aço. Cada mudança é um passo do desfazer.
/// </summary>
public static class ConcreteSettingsEdits
{
    /// <summary>Critério de concreto moldado no local ou pré-moldado.</summary>
    public static bool IsConcrete(DesignCriterion c) => c.Material is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    /// <summary>Critérios de concreto do documento.</summary>
    public static IReadOnlyList<DesignCriterion> Criteria(ModelDocument d) => d.DesignCriteria.Where(IsConcrete).ToList();

    /// <summary>
    /// Valor comum da chave nos critérios de concreto; nulo quando nenhum a define. Se diferem, vale o do primeiro (a
    /// janela regrava todos ao mudar).
    /// </summary>
    public static string? Value(ModelDocument d, string key) =>
        Criteria(d).Select(c => c.Options is { } o && o.TryGetValue(key, out var v) ? v : null).FirstOrDefault(v => v is not null);

    /// <summary>Critérios de concreto dos pilares, ou os das vigas e demais barras.</summary>
    public static IReadOnlyList<DesignCriterion> Criteria(ModelDocument d, bool columns) =>
        Criteria(d).Where(c => c.Design.Role == MemberRole.Column == columns).ToList();

    /// <summary>Como <see cref="Value(ModelDocument, string)"/>, só nos critérios dos pilares ou nos das outras barras.</summary>
    public static string? Value(ModelDocument d, string key, bool columns) =>
        Criteria(d, columns).Select(c => c.Options is { } o && o.TryGetValue(key, out var v) ? v : null).FirstOrDefault(v => v is not null);

    /// <summary>
    /// Grava (ou apaga, com valor vazio) as chaves em todos os critérios de concreto, num passo só; as de
    /// <paramref name="columns"/> só nos dos pilares e as de <paramref name="others"/> só nos das vigas e demais barras.
    /// </summary>
    public static EditCommand SetOptions(IReadOnlyDictionary<string, string?> values, IReadOnlyDictionary<string, string?>? columns = null,
        IReadOnlyDictionary<string, string?>? others = null) =>
        new("edit.concreteOptions", d =>
        {
            var list = d.DesignCriteria;
            foreach (var c in d.DesignCriteria.Where(IsConcrete))
            {
                var options = new Dictionary<string, string>(c.Options ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                foreach (var (key, value) in values.Concat((c.Design.Role == MemberRole.Column ? columns : others) ?? new Dictionary<string, string?>()))
                {
                    if (string.IsNullOrWhiteSpace(value))
                        options.Remove(key);
                    else
                        options[key] = value.Trim();
                }

                var next = c with { Options = options.Count == 0 ? null : options };
                if (!next.Equals(c))
                    list = list.Replace(c, next);
            }

            return list == d.DesignCriteria ? d : d with { DesignCriteria = list };
        }, values.Count + (columns?.Count ?? 0) + (others?.Count ?? 0));

    /// <summary>Fator da rigidez à flexão das lajes de concreto em 15.7.3 (0,3·EcIc).</summary>
    public const double SlabFactor = 0.3;

    /// <summary>
    /// Fator da rigidez à torção das vigas na análise (NBR 6118:2023, 14.6.6.2: 15 % da elástica, salvo cálculo mais preciso).
    /// Só alivia a torção de compatibilidade; a necessária ao equilíbrio não depende da rigidez.
    /// </summary>
    public const double BeamTorsionFactor = 0.15;

    private static IEnumerable<Member> ConcreteBeams(ModelDocument d) =>
        d.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
                                    && CriterionEdits.Effective(d, m).Role == MemberRole.Beam);

    /// <summary>Verdadeiro quando há vigas de concreto e todas estão com <see cref="BeamTorsionFactor"/>.</summary>
    public static bool HasReducedBeamTorsion(ModelDocument d) =>
        ConcreteBeams(d).Any() && ConcreteBeams(d).All(m => m.Modifiers?.Torsion == BeamTorsionFactor);

    /// <summary>Liga (0,15) ou desliga (1) a redução da torção em todas as vigas de concreto; os outros fatores ficam.</summary>
    public static EditCommand SetReducedBeamTorsion(bool enabled) =>
        new("edit.beamTorsion", d => WithBeamTorsion(d, ConcreteBeams(d), enabled ? BeamTorsionFactor : 1));

    private static ModelDocument WithBeamTorsion(ModelDocument d, IEnumerable<Member> beams, double factor)
    {
        var members = d.Members;
        foreach (var m in beams)
        {
            var f = (m.Modifiers ?? new StiffnessModifiers()) with { Torsion = factor };
            var next = f == new StiffnessModifiers() ? null : f;
            if (!Equals(next, m.Modifiers))
                members = members.SetItem(m.Id, m.WithModifiers(next));
        }

        return members == d.Members ? d : d with { Members = members };
    }

    /// <summary>
    /// Limite da flecha total das vigas (denominador de L/n) nos critérios de viga de concreto; nulo volta ao padrão da
    /// verificação, L/250 (Tabela 13.3). O limite absoluto do critério fica. Com <paramref name="afterWall"/>, o da flecha
    /// depois da parede; nulo = não verificada.
    /// </summary>
    public static EditCommand SetBeamDeflection(double? ratio, bool afterWall = false) =>
        new("edit.concreteDeflection", d =>
        {
            var list = d.DesignCriteria;
            foreach (var c in Criteria(d).Where(c => c.Design.Role == MemberRole.Beam))
            {
                var limits = c.Design.Deflection ?? new DeflectionLimits();
                var limit = ((afterWall ? limits.Active : limits.Total) ?? new DeflectionLimit()) with { Ratio = ratio };
                var kept = limit == new DeflectionLimit() ? null : limit;
                limits = afterWall ? limits with { Active = kept } : limits with { Total = kept };
                list = list.Replace(c, c with { Design = c.Design with { Deflection = limits == new DeflectionLimits() ? null : limits } });
            }

            return d with { DesignCriteria = list };
        });

    /// <summary>Denominador do limite da flecha total (ou depois da parede) no primeiro critério de viga de concreto que o define.</summary>
    public static double? BeamDeflection(ModelDocument d, bool afterWall = false) =>
        Criteria(d).Where(c => c.Design.Role == MemberRole.Beam).Select(c => (afterWall ? c.Design.Deflection?.Active : c.Design.Deflection?.Total)?.Ratio).FirstOrDefault(r => r is not null);

    private static IEnumerable<Plate> NonlinearitySlabs(ModelDocument d) =>
        d.Plates.Values.Where(p => p.Kind == PlateKind.Slab && p.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete);

    private static IEnumerable<(Member Member, MemberRole Role)> NonlinearityTargets(ModelDocument d) =>
        d.Members.Values.Where(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete)
            .Select(m => (m, CriterionEdits.Effective(d, m).Role)).Where(t => t.Role is MemberRole.Beam or MemberRole.Column);

    /// <summary>
    /// Fatores de 15.7.3 do modelo: nulo quando alguma viga, pilar ou laje está com a rigidez cheia ou com fator diferente das
    /// outras do mesmo tipo. O tipo sem peças leva o padrão.
    /// </summary>
    public static ConcreteStiffness? Stiffness(ModelDocument d) => Stiffness(NonlinearityTargets(d), NonlinearitySlabs(d));

    /// <summary>Como <see cref="Stiffness(ModelDocument)"/>, com as vigas, os pilares e as lajes de concreto já separados.</summary>
    public static ConcreteStiffness? Stiffness(IEnumerable<(Member Member, MemberRole Role)> members, IEnumerable<Plate> slabs)
    {
        var (bars, plates, norm) = (members.ToList(), slabs.ToList(), new ConcreteStiffness());
        if (bars.Count + plates.Count == 0)
            return null;
        double? Common(IEnumerable<double> factors, double standard) => factors.Distinct().Take(2).ToList() switch
        {
            [] => standard,
            [< 1 and var only] => only,
            _ => null,
        };
        double? Bars(MemberRole role, double standard) =>
            Common(bars.Where(t => t.Role == role).SelectMany(t => new[] { t.Member.Modifiers?.BendingY ?? 1, t.Member.Modifiers?.BendingZ ?? 1 }), standard);
        return Bars(MemberRole.Beam, norm.Beam) is { } beam && Bars(MemberRole.Column, norm.Column) is { } column
            && Common(plates.Select(p => p.StiffnessFactor), norm.Slab) is { } slab ? new ConcreteStiffness(beam, column, slab) : null;
    }

    /// <summary>Verdadeiro quando as vigas, os pilares e as lajes de concreto já estão com fatores que 15.7.3 aceita.</summary>
    public static bool HasPhysicalNonlinearity(ModelDocument d) => Stiffness(d) is { WithinNorm: true };

    /// <summary>
    /// Liga ou desliga 15.7.3 nas vigas, pilares e lajes de concreto: grava o fator nas duas flexões dos
    /// <see cref="Member.Modifiers"/> (os outros fatores ficam) e o <see cref="Plate.StiffnessFactor"/> das lajes (formato
    /// 33), ou volta tudo a 1. Paredes ficam como estão. Um passo do desfazer.
    /// </summary>
    public static EditCommand SetPhysicalNonlinearity(bool enabled, ConcreteStiffness? factors = null) =>
        new("edit.physicalNonlinearity", d =>
        {
            factors ??= new ConcreteStiffness();
            var members = d.Members;
            foreach (var (m, role) in NonlinearityTargets(d))
            {
                var factor = enabled ? factors.For(role)!.Value : 1;
                var f = (m.Modifiers ?? new StiffnessModifiers()) with { BendingY = factor, BendingZ = factor };
                var next = f == new StiffnessModifiers() ? null : f;
                if (!Equals(next, m.Modifiers))
                    members = members.SetItem(m.Id, m.WithModifiers(next));
            }

            var plates = d.Plates;
            foreach (var p in NonlinearitySlabs(d))
            {
                var factor = enabled ? factors.Slab : 1;
                if (p.StiffnessFactor != factor)
                    plates = plates.SetItem(p.Id, p with { StiffnessFactor = factor });
            }

            return members == d.Members && plates == d.Plates ? d : d with { Members = members, Plates = plates };
        });

    /// <summary>Fator de torção das lajes de concreto, se todas têm o mesmo; nulo sem lajes ou com fatores diferentes.</summary>
    public static double? SlabTwist(ModelDocument d) =>
        NonlinearitySlabs(d).Select(p => p.TwistFactor).Distinct().Take(2).ToList() is [var only] ? only : null;

    /// <summary>Grava o fator de torção (de 0 exclusive a 1) em todas as lajes de concreto (formato 55, ADR 0278).</summary>
    public static EditCommand SetSlabTwist(double factor)
    {
        if (!(factor > 0 && factor <= 1))
            throw new ArgumentOutOfRangeException(nameof(factor));
        return new("edit.slabTwist", d =>
        {
            var plates = d.Plates;
            foreach (var p in NonlinearitySlabs(d).Where(p => p.TwistFactor != factor))
                plates = plates.SetItem(p.Id, p with { TwistFactor = factor });
            return plates == d.Plates ? d : d with { Plates = plates };
        });
    }

    private static IEnumerable<Plate> HingeableSlabs(ModelDocument d) => NonlinearitySlabs(d).Where(p => p.Tendons is not { Count: > 0 });

    /// <summary>Lajes de concreto apoiadas sem continuidade (formato 56): todas, nenhuma (também sem lajes) ou nulo quando variam.</summary>
    public static bool? HingedSlabs(ModelDocument d) =>
        HingeableSlabs(d).Select(p => p.Hinged).Distinct().Take(2).ToList() switch { [] => false, [var only] => only, _ => null };

    /// <summary>Apoia todas as lajes de concreto sem continuidade com as vigas (ADR 0279), ou volta a contínua. A protendida fica fora.</summary>
    public static EditCommand SetHingedSlabs(bool hinged) => new("edit.slabHinged", d =>
    {
        var plates = d.Plates;
        foreach (var p in HingeableSlabs(d).Where(p => p.Hinged != hinged))
            plates = plates.SetItem(p.Id, p with { Hinged = hinged });
        return plates == d.Plates ? d : d with { Plates = plates };
    });

    /// <summary>
    /// 15.7.3 por padrão no que nasce no modelo (pedido da frente Motor, 26/12): a viga, o pilar ou a laje de concreto
    /// novos já levam os fatores das outras peças (0,4, 0,8 e 0,3 no projeto novo) quando nenhuma está sem eles.
    /// Projeto novo nasce assim; arquivo antigo com peças sem os fatores fica como está, com o aviso, e a chave da janela
    /// do concreto liga ou desliga tudo. A viga e a laje novas também levam a torção reduzida, e a laje nova o apoio sem continuidade, quando todas as outras os têm.
    /// <paramref name="before"/> é o documento antes da peça nova.
    /// </summary>
    public static ModelDocument WithDefaultNonlinearity(ModelDocument before, ModelDocument after, IEnumerable<int> members, IEnumerable<int> plates)
    {
        var factors = NonlinearityTargets(before).Any() || NonlinearitySlabs(before).Any() ? Stiffness(before) : new ConcreteStiffness();
        var (memberIds, plateIds) = (members.ToHashSet(), plates.ToHashSet());
        ModelDocument Torsion(ModelDocument d)
        {
            if (SlabTwist(before) is < 1 and { } twist)
                d = d with { Plates = d.Plates.SetItems(NonlinearitySlabs(d).Where(p => plateIds.Contains(p.Id) && p.TwistFactor == 1).Select(p => KeyValuePair.Create(p.Id, p with { TwistFactor = twist }))) };
            if (HingedSlabs(before) == true)
                d = d with { Plates = d.Plates.SetItems(HingeableSlabs(d).Where(p => plateIds.Contains(p.Id)).Select(p => KeyValuePair.Create(p.Id, p with { Hinged = true }))) };
            return HasReducedBeamTorsion(before) ? WithBeamTorsion(d, ConcreteBeams(d).Where(m => memberIds.Contains(m.Id)), BeamTorsionFactor) : d;
        }

        if (factors is null)
            return Torsion(after);
        var list = after.Members;
        foreach (var (m, role) in NonlinearityTargets(after).Where(t => memberIds.Contains(t.Member.Id) && t.Member.Modifiers is null))
            list = list.SetItem(m.Id, m.WithModifiers(new StiffnessModifiers { BendingY = factors.For(role)!.Value, BendingZ = factors.For(role)!.Value }));
        var slabs = after.Plates;
        foreach (var p in NonlinearitySlabs(after).Where(p => plateIds.Contains(p.Id) && p.StiffnessFactor == 1))
            slabs = slabs.SetItem(p.Id, p with { StiffnessFactor = factors.Slab });
        return Torsion(list == after.Members && slabs == after.Plates ? after : after with { Members = list, Plates = slabs });
    }
}
