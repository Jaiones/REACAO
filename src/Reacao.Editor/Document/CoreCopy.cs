using Reacao.Core.Model;

namespace Reacao.Editor.Document;

/// <summary>
/// Cópias das entidades do núcleo que são classes (sem <c>with</c>), trocando só o que se pede.
/// Toda propriedade nova dessas classes precisa entrar aqui; o teste <c>CoreShapeGuardTests</c> acusa quando
/// o núcleo muda e esta cópia fica para trás.
/// <para>
/// Registros do núcleo (<see cref="Section"/>, <see cref="GridAxis"/>, <see cref="Level"/>, <see cref="ProjectInfo"/>, <see cref="AnalysisSettings"/>, <see cref="Material"/> com o tipo, <see cref="Layer"/>, <see cref="Plate"/>, <see cref="LoadPanel"/>, <see cref="DeflectionGroup"/>, <see cref="AssistantEntry"/>, <see cref="MemberDesign"/>, <see cref="SectionPlacement"/>, as cargas) passam
/// inteiros, com as propriedades de <c>init</c>: a orientação e a referência de catálogo da seção seguem com a
/// barra sem cópia. Para trocar só a seção mantendo o resto, use <see cref="WithSection"/>.
/// </para>
/// </summary>
public static class CoreCopy
{
    /// <summary>
    /// Cópia de uma barra, com nós, seção ou material trocados se informados; <paramref name="sectionProfile"/> troca a
    /// seção final e as intermediárias (nulas = barra prismática).
    /// </summary>
    public static Member With(this Member m, Node? start = null, Node? end = null, Section? section = null,
        Material? material = null, MemberBehavior? behavior = null, int? id = null, double? rollAngle = null,
        EndConnection? connectionAtStart = null, EndConnection? connectionAtEnd = null, AxialLimit? axialLimit = null,
        MemberDesign? design = null, SectionPlacement? placement = null,
        (Section? AtEnd, IReadOnlyList<SectionStation>? Stations)? sectionProfile = null,
        (CriterionLink? Link, MemberDesign? Design)? criterion = null, double? windExtraWidth = null,
        (Vector3 Start, Vector3 End)? offsets = null) =>
        new(id ?? m.Id, start ?? m.Start, end ?? m.End, section ?? m.Section, material ?? m.Material, behavior ?? m.Behavior)
        {
            RollAngle = rollAngle ?? m.RollAngle,
            ConnectionAtStart = connectionAtStart ?? m.ConnectionAtStart,
            ConnectionAtEnd = connectionAtEnd ?? m.ConnectionAtEnd,
            OffsetAtStart = offsets?.Start ?? m.OffsetAtStart,
            OffsetAtEnd = offsets?.End ?? m.OffsetAtEnd,
            WarpingRestraint = m.WarpingRestraint,
            SectionAtEnd = sectionProfile is { } sp ? sp.AtEnd : m.SectionAtEnd,
            SectionStations = sectionProfile is { } sq ? sq.Stations : m.SectionStations,
            InertiaVariation = m.InertiaVariation,
            AxialLimit = axialLimit ?? m.AxialLimit,
            Modifiers = m.Modifiers,
            Foundation = m.Foundation,
            Design = criterion is { } cd ? cd.Design : design ?? m.Design,
            Criterion = criterion is { } cr ? cr.Link : m.Criterion,
            Placement = placement ?? m.Placement,
            WindExtraWidth = windExtraWidth ?? m.WindExtraWidth,
            WebOpenings = m.WebOpenings,
        };

    /// <summary>Cópia da barra com outros fatores de rigidez (nulo = sem fatores).</summary>
    public static Member WithModifiers(this Member m, StiffnessModifiers? modifiers) =>
        new(m.Id, m.Start, m.End, m.Section, m.Material, m.Behavior)
        {
            RollAngle = m.RollAngle,
            ConnectionAtStart = m.ConnectionAtStart,
            ConnectionAtEnd = m.ConnectionAtEnd,
            OffsetAtStart = m.OffsetAtStart,
            OffsetAtEnd = m.OffsetAtEnd,
            WarpingRestraint = m.WarpingRestraint,
            SectionAtEnd = m.SectionAtEnd,
            SectionStations = m.SectionStations,
            InertiaVariation = m.InertiaVariation,
            AxialLimit = m.AxialLimit,
            Modifiers = modifiers,
            Foundation = m.Foundation,
            Design = m.Design,
            Criterion = m.Criterion,
            Placement = m.Placement,
            WindExtraWidth = m.WindExtraWidth,
            WebOpenings = m.WebOpenings,
        };

    /// <summary>
    /// Barra <paramref name="target"/> (número, nós e excentricidades dela) com as propriedades de <paramref name="source"/>:
    /// seção, material, comportamento, giro, liberações, limites, verificação e critério. Usado pelos grupos de barras.
    /// </summary>
    public static Member ShareFrom(this Member target, Member source) =>
        new(target.Id, target.Start, target.End, source.Section, source.Material, source.Behavior)
        {
            RollAngle = source.RollAngle,
            ConnectionAtStart = source.ConnectionAtStart,
            ConnectionAtEnd = source.ConnectionAtEnd,
            OffsetAtStart = target.OffsetAtStart,
            OffsetAtEnd = target.OffsetAtEnd,
            WarpingRestraint = source.WarpingRestraint,
            SectionAtEnd = source.SectionAtEnd,
            SectionStations = source.SectionStations,
            InertiaVariation = source.InertiaVariation,
            AxialLimit = source.AxialLimit,
            Modifiers = source.Modifiers,
            Foundation = source.Foundation,
            Design = source.Design,
            Criterion = source.Criterion,
            Placement = source.Placement,
            WindExtraWidth = source.WindExtraWidth,
            WebOpenings = target.WebOpenings, // o furo é da posição na barra, não propriedade do grupo
        };

    /// <summary>
    /// Seção com outras propriedades geométricas, mantendo o nome, a orientação no y local e a referência de
    /// catálogo da original. Usar em vez de <c>new Section(...)</c>, que perderia esses dados.
    /// </summary>
    public static Section WithSection(this Section s, double? area = null, double? inertiaY = null, double? inertiaZ = null,
        double? torsionConstant = null, double? shearAreaY = null, double? shearAreaZ = null, double? warpingConstant = null) =>
        s with
        {
            Area = area ?? s.Area,
            InertiaY = inertiaY ?? s.InertiaY,
            InertiaZ = inertiaZ ?? s.InertiaZ,
            TorsionConstant = torsionConstant ?? s.TorsionConstant,
            ShearAreaY = shearAreaY ?? s.ShearAreaY,
            ShearAreaZ = shearAreaZ ?? s.ShearAreaZ,
            WarpingConstant = warpingConstant ?? s.WarpingConstant,
        };

    /// <summary>Cópia de um apoio, no nó informado.</summary>
    public static Support With(this Support s, Node node) =>
        new(node, s.Fixes, s.Springs) { Axes = s.Axes is null ? null : (double[,])s.Axes.Clone() };

    /// <summary>Cópia de uma casca, com os nós informados (mesma quantidade) e, se dados, outro número e outra direção do material.</summary>
    public static ShellElement With(this ShellElement s, IReadOnlyList<Node> nodes, int? id = null, Vector3? materialDirection = null)
    {
        if (nodes.Count != s.Nodes.Count)
            throw new ArgumentException("A casca precisa manter o número de nós.", nameof(nodes));
        return nodes.Count == 3
            ? new ShellElement(id ?? s.Id, nodes[0], nodes[1], nodes[2], s.Thickness, s.Material)
            {
                ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy, MaterialDirection = materialDirection ?? s.MaterialDirection,
            }
            : new ShellElement(id ?? s.Id, nodes[0], nodes[1], nodes[2], nodes[3], s.Thickness, s.Material)
            {
                ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy, MaterialDirection = materialDirection ?? s.MaterialDirection,
            };
    }

    /// <summary>Cópia de uma casca com outro material (o resto igual).</summary>
    public static ShellElement WithMaterial(this ShellElement s, Material material) =>
        s.Nodes.Count == 3
            ? new ShellElement(s.Id, s.Nodes[0], s.Nodes[1], s.Nodes[2], s.Thickness, material)
            {
                ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection,
            }
            : new ShellElement(s.Id, s.Nodes[0], s.Nodes[1], s.Nodes[2], s.Nodes[3], s.Thickness, material)
            {
                ThinPlate = s.ThinPlate, BendingThickness = s.BendingThickness, Modifiers = s.Modifiers,
                FoundationModulus = s.FoundationModulus, FoundationContact = s.FoundationContact,
                Orthotropy = s.Orthotropy, MaterialDirection = s.MaterialDirection,
            };

    /// <summary>Cópia de um sólido, com os nós informados.</summary>
    public static SolidElement With(this SolidElement s, IReadOnlyList<Node> nodes) => new(s.Id, nodes, s.Material);

    /// <summary>Cópia independente dos critérios de projeto (opções e desvios inclusive).</summary>
    public static ProjectCriteria Clone(this ProjectCriteria c)
    {
        var copy = new ProjectCriteria { Code = c.Code, Level = c.Level };
        foreach (var (key, value) in c.Options)
            copy.Options[key] = value;
        foreach (var o in c.Overrides)
            copy.Overrides.Add(o);
        return copy;
    }
}
