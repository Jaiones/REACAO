using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Codes.Wind;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Fachada do concreto armado pela ABNT NBR 6118:2023 para a tela de verificações: barras de concreto de seção
/// retangular nas combinações últimas. É um pré-dimensionamento: a armadura sai do cálculo. Na viga o aproveitamento da
/// flexão compara a armadura necessária com a máxima de 4 % da seção (17.3.5.2.4); no pilar e no pilar-parede é o esforço
/// sobre a resistência da seção com a armadura adotada (a necessária, com piso na mínima), e passa de 1 só quando ela
/// excede 4 % de Ac (17.3.5.3.2, 8 % já contando as emendas).
/// <list type="bullet">
/// <item>Viga (qualquer tipo que não seja pilar): flexão simples no plano de maior inércia (17.2.2 e 17.3.5.2) no ponto de
/// maior momento e cortante pelo modelo I (17.4.2.2), com VSd/VRd2.</item>
/// <item>Pilar: flexo-compressão oblíqua por fibras (17.2.5 e 15.8.3.3.5) com o momento total do pilar-padrão com curvatura
/// aproximada em cada direção (15.8.3.3.2), armadura simétrica de 8 barras iguais (cantos e meios dos lados).</item>
/// </list>
/// fck vem do nome do material (C20 a C90, como o catálogo grava); cobrimento pelo critério de concreto da barra.
/// shortcut: T e L só em viga, com a mesa em cima (+z local) e a largura do catálogo como bf; flexo-tração em viga fica como nota.
/// </summary>
public sealed partial class ConcreteMemberDesigner : IMemberDesigner
{
    private static readonly NormReference Norm = new("ABNT NBR 6118", "2023");

    public IReadOnlyList<MemberCheckResult> Check(StructuralModel model, IDesignForces forces, IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default, Action? memberChecked = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var lines = new Lazy<ColumnDrift.Lines>(() => new ColumnDrift.Lines(model));
        return MemberChecksRunner.Each(model, memberIds, cancellationToken, memberChecked, m =>
        {
            var r = CheckMember(model, m, forces, ultimate);
            // Fora da escolha das barras, que não mudam o deslocamento da estrutura.
            if (r.Checks.Count > 0 && model.EffectiveDesign(m).Role == MemberRole.Column)
                r = r with { Checks = [.. r.Checks, .. WindDrift(model, m, forces, lines.Value)] };
            return ClassNote(m.Material) is { } note ? r with { Notes = r.Notes.Append(note).ToList() } : r;
        }, m => Turn(model, m));
    }

    // Vez de cada peça: o pilar usa a armadura do lance de cima, a viga a dos pilares e a que passa por dentro no nó a das que a
    // cruzam. Pilares de cima para baixo, vigas de fora e vigas de dentro; primeiro uma de cada corrida, que acha a bitola de todas as dela.
    private static double Turn(StructuralModel model, Member m) => !IsConcrete(m.Material) ? 0
        : model.EffectiveDesign(m).Role == MemberRole.Column ? -1e9 - Math.Max(m.Start.Z, m.End.Z) : (Inner(m) ? 1 : 0) + (RunMembers(model, m, anyWidth: true).Min() == m.Id ? 0 : 0.5);

    /// <summary>Material de concreto: pelo tipo ou, sem tipo, pela classe Cxx no campo de classe ou no nome.</summary>
    public static bool IsConcrete(Material material) =>
        material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
        || (material.Kind == MaterialKind.Unspecified && (NamedFck(material.Grade, ClassName()) ?? NamedFck(material.Name, ClassName())) is not null);

    /// <summary>
    /// f_ck (MPa): o campo <see cref="Material.Fck"/> (kN/m², formato 48), depois a classe do campo
    /// <see cref="Material.Grade"/> e, sem eles, a do nome. Sem o tipo, só o nome que começa pela classe conta ("C30"); com o
    /// tipo de concreto, a classe vale em qualquer palavra do nome ("Concreto C30", "Bloco C 35").
    /// </summary>
    private static double? Fck(Material material) => FieldFck(material) ?? NameFck(material);

    /// <summary>f_ck (MPa) do material de concreto pela mesma ordem da verificação das barras; nulo sem classe.</summary>
    public static double? FckOf(Material material) => Fck(material);

    private static double? FieldFck(Material material) => material.Fck is > 0 and var f ? f / 1000 : NamedFck(material.Grade, AnyClassName());

    private static double? NameFck(Material material) =>
        NamedFck(material.Name, material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete ? AnyClassName() : ClassName());

    private static double? NamedFck(string? text, Regex regex) =>
        text is not null && regex.Match(text.Trim()) is { Success: true } match ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    /// <summary>Aviso quando o f_ck ou a classe dos dados do material discorda da classe no nome: vale o dado.</summary>
    private static CriteriaIssue? ClassNote(Material material) =>
        FieldFck(material) is { } field && NameFck(material) is { } named && Math.Abs(field - named) > 0.05
            ? new(CriteriaIssueKind.Note, "CONCRETO_CLASSE_DIVERGE", $"O material \"{material.Name}\" tem f_ck = {field.ToString("0.#", CultureInfo.InvariantCulture)} MPa nos dados, diferente do C{named.ToString("0", CultureInfo.InvariantCulture)} do nome: a verificação usa os dados. Corrija o nome ou os dados do material.", new NormReference("ABNT NBR 6118", "2023", "8.2.1"))
            : null;

    [GeneratedRegex(@"^C(\d{2})\b")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"(?:^|[\s_\-(/])C\s?(\d{2})\b")]
    private static partial Regex AnyClassName();

    private static MemberCheckResult Refuse(Member m, string id, string message, CriteriaIssueKind kind = CriteriaIssueKind.Error) =>
        new(m.Id, null, [], [new CriteriaIssue(kind, id, message)]);

    // joints: falso para quem só quer as barras do lance, porque a emenda pede as dos dois e um chamaria o outro sem fim.
    private static MemberCheckResult CheckMember(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations, bool joints = true)
    {
        var design = model.EffectiveDesign(m);
        if (design.ExcludeFromDesign)
            return Refuse(m, "FORA_DO_DIMENSIONAMENTO", "Barra fora do dimensionamento.", CriteriaIssueKind.Note);
        if (!IsConcrete(m.Material))
            return Refuse(m, "MATERIAL_NAO_CONCRETO", $"O material \"{m.Material.Name}\" não é concreto.");
        if (Fck(m.Material) is not { } fck || fck < 20 || fck > 90)
            return Refuse(m, "CONCRETO_SEM_FCK", $"O concreto \"{m.Material.Name}\" não tem f_ck entre C20 e C90: informe o f_ck ou a classe nos dados do material, ou ponha a classe no nome, por exemplo \"Concreto C30\".");
        if (m.Section.Bounds is not { } bounds || !m.IsPrismatic)
            return Refuse(m, "SECAO_SEM_DIMENSOES", "A seção não tem as dimensões gravadas (só seções retangulares, T e L).");
        var (b, h) = (bounds.YMax - bounds.YMin, bounds.ZMax - bounds.ZMin);
        Flange? flange = null;
        // Pilar circular: contorno quadrado e área πD²/4.
        var circle = design.Role == MemberRole.Column && b > 0 && Math.Abs(b - h) <= 1e-3 * b
            && Math.Abs(m.Section.Area - Math.PI * b * b / 4) <= 0.01 * m.Section.Area;
        // Pilar em L, T ou U pela designação do catálogo: CoreColumn.
        var core = design.Role == MemberRole.Column ? CoreOf(m) : null;
        if (core is null && !circle && (!(b > 0 && h > 0) || Math.Abs(m.Section.Area - b * h) > 0.01 * b * h))
        {
            // T e L pela designação do catálogo de seções de concreto ("T 20x60 mesa 80x12"), conferida pela área.
            if (model.EffectiveDesign(m).Role == MemberRole.Column || !ConcreteSections.TryParse(m.Section.Name, out var profile)
                || profile!.Shape is not (ProfileShape.ConcreteTee or ProfileShape.ConcreteL))
                return Refuse(m, "SECAO_NAO_RETANGULAR", "A fachada do concreto verifica vigas retangulares, T e L e pilares retangulares, circulares, L, T e U, com a designação do catálogo.");
            var mm = profile.Dimensions;
            var (bw, ht, bf, hf) = (mm["bw"] / 1000, mm["h"] / 1000, mm["bf"] / 1000, mm["hf"] / 1000);
            if (Math.Abs(m.Section.Area - (bw * ht + (bf - bw) * hf)) > 0.02 * m.Section.Area)
                return Refuse(m, "SECAO_NAO_RETANGULAR", $"A área da seção não confere com a designação \"{m.Section.Name}\".");
            (b, h, flange) = (bw, ht, new Flange(bf, hf, profile.Shape == ProfileShape.ConcreteL));
        }
        if (combinations.Count == 0)
            return Refuse(m, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");

        var concrete = new ConcreteDesignParameters(fck);
        ConcreteCriteria criteria;
        try
        {
            criteria = ConcreteCriteria.For(model, m);
        }
        catch (FormatException e)
        {
            return Refuse(m, "CRITERIO_INVALIDO", e.Message);
        }

        // Cobrimento + estribo de 5 mm + meia barra de 20 mm até o eixo da armadura.
        var edge = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015;
        // Viga que passa por dentro das barras da que a cruza nos nós perde esse φ de altura útil (CrossOffsets).
        var cross = design.Role == MemberRole.Column ? 0 : CrossOffsets(model, m, forces) is var (crossBottom, crossTop) ? Math.Max(crossBottom, crossTop) : 0;
        edge += cross;
        // Viga baixa demais para as duas faces de armadura (d' ≥ d): reprova só esta barra, com o motivo.
        if (design.Role != MemberRole.Column && h <= 2 * edge + 1e-9)
            return Refuse(m, "SECAO_BAIXA", $"Altura de {h * 100:0.#} cm não comporta o cobrimento, o estribo e a armadura nas duas faces (precisa passar de {2 * edge * 100:0.#} cm): aumente a altura da viga.");
        var (lists, delta, floor) = design.Role == MemberRole.Column ? (combinations.Select(c => (Combination: c, Stations: forces.Stations(m.Id, c))).ToList(), 1.0, false)
            : UltimateStations(model, m, forces, combinations, criteria);
        var stations = lists.SelectMany(l => l.Stations.Select(f => (l.Combination, F: f))).ToList();
        if (stations.Count == 0)
            return Refuse(m, "SEM_ESFORCOS", "A barra não tem esforços nas combinações últimas.");
        var flexures = new List<MemberCheck>();
        var result = design.Role == MemberRole.Column
            ? Columns.Of(forces, model).GetOrAdd(new(model, model.Reinforcements, model.Foundations, m, design.BucklingY, design.BucklingZ, edge, criteria.Humidity, criteria.LoadingAge,
                    string.Join('|', model.Combinations.Where(c => c.Kind == CombinationKind.ServiceQuasiPermanent).Select(c => c.Name))),
                _ => new(() => core is not null ? CoreColumn(model, m, design, core, concrete, criteria, combinations, forces) : Column(model, m, design, b, h, edge, concrete, criteria, combinations, forces, circle))).Value
            : SafeBeam();
        // A flexão recusa a seção que nem com armadura dupla fecha (d' acima da linha neutra limite, viga baixa com muito
        // momento): reprova só esta barra, com o motivo, em vez de derrubar a verificação do modelo.
        MemberCheckResult SafeBeam()
        {
            try { return Beam(m, b, h, flange, edge, concrete, stations, model, forces, criteria, flexures, cross); }
            catch (ArgumentException e)
            {
                return Refuse(m, "SECAO_INSUFICIENTE", $"Seção insuficiente para os esforços: {e.Message} Aumente a altura da viga.");
            }
        }
        if (delta < 1 - 1e-9)
            result = result with { Notes = [.. result.Notes, new CriteriaIssue(CriteriaIssueKind.Note, "MOMENTO_REDISTRIBUIDO",
                $"Momento negativo no pilar interno reduzido até δ = {delta:0.##}, com o positivo do vão e a cortante refeitos pelo equilíbrio (NBR 6118, 14.6.4.3)."
                + (delta < MomentRedistribution.MinimumDelta(swayFrame: true) - 1e-9 ? " δ abaixo de 0,90 só vale em estrutura de nós fixos: confira a estabilidade global." : ""))] };
        if (floor)
            result = result with { Notes = [.. result.Notes, new CriteriaIssue(CriteriaIssueKind.Note, "MOMENTO_POSITIVO_MINIMO",
                "Momento positivo do vão aumentado para o que ele teria com engastamento perfeito nos apoios internos, porque a viga contínua está sobre apoios simples, sem pilares no modelo (NBR 6118, 14.6.6.1).")] };
        if (design.Role != MemberRole.Column && criteria.Corbel is { } seat)
        {
            var (corbel, notes) = CorbelCheck(model, m, forces, combinations, seat, b);
            result = result with { Checks = [.. result.Checks, .. corbel], Notes = [.. result.Notes, .. notes] };
        }

        if (core is not null && joints && result.Checks.Count > 0)
            result = WithCoreJoints(model, m, result, forces, combinations);

        return WithAdopted(model, m, result, flexures);
    }

    // A conta do pilar é a mais demorada, e o memorial pede a mesma até três vezes: na verificação, na armadura dele e na
    // espera do lance de baixo. Fica guardada com os esforços (que são de um cálculo só) e some com eles.
    private static readonly DetailTable<ConcurrentDictionary<ColumnKey, Lazy<MemberCheckResult>>> Columns = new();

    // Tudo o que entra em Column além dos esforços (as barras gravadas também); seção e concreto vêm da barra, que não muda.
    private readonly record struct ColumnKey(StructuralModel Model, IReadOnlyList<MemberReinforcement> Reinforcements, IReadOnlyList<Foundation> Foundations, Member Member, BucklingAxis? BucklingY, BucklingAxis? BucklingZ,
        double Edge, double Humidity, double LoadingAge, string QuasiPermanent);

    // Mesa superior de viga T ou L, comprimida pelo My positivo (traciona a face −z, MemberChecks).
    private sealed record Flange(double Width, double Thickness, bool OneSide);

    private static MemberCheckResult Beam(Member m, double b, double h, Flange? flange, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria, List<MemberCheck> flexures, double cross = 0)
    {
        var d = h - edge;
        // A mesa não muda a conta da viga-parede: tirante e bielas ficam na alma, e o banzo comprimido na largura dela é a favor da segurança.
        if (DeepBeam(model, m, h, d).Span is { } deepSpan)
        {
            var deepBeam = DeepBeamChecks(model, m, deepSpan, b, h, edge, concrete, stations, forces, criteria);
            if (criteria.FireMinutes is { } required)
                deepBeam = deepBeam with { Notes = [.. deepBeam.Notes, FirePending(required, "viga-parede")] };
            return criteria.Precast is null ? deepBeam : deepBeam with { Notes = [.. deepBeam.Notes, new CriteriaIssue(CriteriaIssueKind.Error, "VIGA_COM_CAPA",
                "Viga-parede com capa: a montagem e o contato entre os dois concretos não são verificados (viga com capa não verificada).", Precast with { Item = "6.3" })] };
        }
        var ac = flange is null ? b * h : b * h + (flange.Width - b) * flange.Thickness;
        var maxAs = 0.04 * ac;
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();

        // Momento positivo comprime a mesa (T ou L); o negativo, a alma (retângulo bw × h).
        // Flexo-tração (17.2.2): N de tração no centro da seção, ys = d − h/2 até a armadura tracionada. Grande
        // excentricidade (e = M/N ≥ ys): flexão com Ms = Md − N·ys e As + N/fyd; pequena: as duas faces tracionadas,
        // As e As' pelo equilíbrio de momentos em torno de cada uma.
        (BeamFlexureResult Flex, double U) Bend(SectionForces f)
        {
            var flex = BeamBend(f, b, h, flange, edge, edge, concrete);
            var u = (flex.As + flex.AsCompression) / maxAs;
            return (flex, flex.ExceedsMaximum ? Math.Max(u, 1.01) : u);
        }

        MemberCheck Flexure((string Combination, SectionForces F) at)
        {
            var (flex, u) = Bend(at.F);
            var (md, nt, tee) = (Math.Abs(at.F.My), Math.Max(at.F.N, 0), flange is not null && at.F.My > 0);
            return new MemberCheck("FLEXAO", nt > 0 ? "Flexo-tração" : "Flexão simples", Norm with { Item = tee ? "17.2.2, 14.6.2.2 e 17.3.5.2" : "17.2.2 e 17.3.5.2" }, at.Combination, at.F.X, u,
                Step("FLEXAO", tee ? "Armadura de flexão (mesa comprimida)" : "Armadura de flexão", "As + As' ≤ 0,04·Ac", u,
                    Sym("Md", md, "kN·m", "momento de cálculo"), Sym("Nd", nt > 0 ? nt : double.NaN, "kN", "tração de cálculo"), Sym("b", b, "m", flange is null ? "largura" : "largura da alma"), Sym("h", h, "m", "altura"),
                    Sym("bf", tee ? flange!.Width : double.NaN, "m", "largura da mesa comprimida"),
                    Sym("hf", tee ? flange!.Thickness : double.NaN, "m", "espessura da mesa"),
                    Sym("d", d, "m", "altura útil"), Sym("As", flex.As * 1e4, "cm²", "armadura de tração (já com a mínima)"),
                    Sym("As'", flex.AsCompression * 1e4, "cm²", "armadura de compressão"), Sym("As,mín", flex.AsMin * 1e4, "cm²", "armadura mínima"),
                    Sym("x/d", flex.X / d, "", "posição da linha neutra"), Sym("As,máx", maxAs * 1e4, "cm²", "4 % de Ac"))) { Forces = at.F };
        }

        // Sem tração governa o maior momento de cada sinal; com ela, a pior seção pode não ser a de maior momento nem a de maior normal.
        // A pior de cada face fica em flexures, para a armadura editada; a verificação leva a pior das duas.
        flexures.AddRange(new[] { stations.MaxBy(s => s.F.My), stations.MinBy(s => s.F.My) }
            .Concat(stations.Where(s => s.F.N > 0).GroupBy(s => s.F.My >= 0).Select(g => g.MaxBy(s => Bend(s.F).U)))
            .Where(s => s.F.My != 0 || flange is null || s.F.N > 0).Distinct().Select(Flexure));
        var bending = flexures.Count > 0 ? flexures.MaxBy(k => k.Utilization)! : Flexure(stations[0]);
        checks.Add(bending);
        if (criteria.MaxSteelRatio is { } ratio && Bend(bending.Forces!).Flex is var steelAt)
            checks.Add(ProjectSteelRatio(steelAt.As + steelAt.AsCompression, ac, ratio, bending.Combination, bending.X, bending.Forces));
        var md = stations.Max(s => Math.Abs(s.F.My));

        var shearAt = stations.MaxBy(s => Math.Abs(s.F.Vz));
        var vd = Math.Abs(shearAt.F.Vz);
        var pulled = stations.Where(s => BeamShear.FullTension(s.F.N, s.F.My, b, h, d - h / 2, concrete)).Select(s => Math.Abs(s.F.Vz)).DefaultIfEmpty(0).Max();
        var shear = BeamShear.Design(b, d, vd, concrete, criteria.StrutAngle, pulled);
        var uShear = shear.VRd2 > 0 ? vd / shear.VRd2 : double.PositiveInfinity;
        checks.Add(new MemberCheck("CORTANTE", criteria.StrutAngle is null ? "Força cortante (modelo I)" : "Força cortante (modelo II)", Norm with { Item = criteria.StrutAngle is null ? "17.4.2.2" : "17.4.2.3" }, shearAt.Combination, shearAt.F.X, uShear,
            Step("CORTANTE", "Compressão das bielas e estribos", "VSd ≤ VRd2", uShear,
                Sym("VSd", vd, "kN", "cortante de cálculo"), Sym("VRd2", shear.VRd2, "kN", "resistência das bielas"),
                Sym("θ", criteria.StrutAngle ?? double.NaN, "°", "inclinação das bielas, do critério"),
                Sym("Vc", shear.Vc, "kN", "parcela do concreto"), Sym("VSd,t", pulled > 0 ? pulled : double.NaN, "kN", "maior cortante com a seção toda tracionada, onde Vc = 0"), Sym("Asw,calc/s", shear.Required * 1e4, "cm²/m", "estribos calculados, sem a mínima"),
                Sym("Asw/s", shear.AswPerS * 1e4, "cm²/m", "estribos (já com a mínima)"))) { Forces = shearAt.F });

        var staged = StageChecks(model, m, forces, criteria, b, h, flange, edge, concrete);
        checks.AddRange(staged.Checks);
        notes.AddRange(staged.Notes);

        if (flange is not null && FlangeInterface(flange, b, d, concrete, stations) is { } joint)
        {
            checks.Add(joint.Check);
            notes.Add(joint.Note);
        }

        if (stations.Max(s => Math.Abs(s.F.Mz)) > 0.05 * Math.Max(md, 1e-9))
        {
            if (flange is not null)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Error, "FLEXAO_OBLIQUA_VIGA", "A viga T ou L tem momento no plano de menor inércia: a flexão oblíqua só é verificada na seção retangular (barra não verificada)."));
            else
                checks.Add(SavedBeamDetail(model, m.Id, forces) is { Oblique: { } at } drawn
                    ? ObliqueCheck((stations.FirstOrDefault(s => s.F == at.Worst) is { F: not null } same ? same : (stations[0].Combination, at.Worst), at.U), drawn.Bottom.Area, drawn.Top?.Area ?? 0)
                    : BeamOblique(b, h, edge, concrete, stations, BeamSteel(stations, 1, null, b, h, d, edge, concrete), BeamSteel(stations, -1, null, b, h, d, edge, concrete)));
        }
        var a90 = Torsion(m, b, h, flange, edge, cross, shear.VRd2, concrete, stations, model, forces, criteria, checks, notes);
        if (stations.Max(s => Math.Abs(s.F.T)) > 1e-3 && m.Length <= 2 * h)
            checks.Add(ShortTwist(shearAt.Combination, shearAt.F, vd, shear.VRd2, m.Length, h));

        // ELS de flecha e de fissuras: sem a combinação de serviço, pendência declarada em vez de sumir.
        if (BeamDeflectionCheck(m, b, h, flange, d, edge, concrete, stations, model, forces, criteria) is { Count: > 0 } deflection)
        {
            checks.AddRange(deflection.Where(c => c.Id != WallTurn));
            if (deflection.FirstOrDefault(c => c.Id == WallTurn) is { Utilization: > 1 } turned)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "GIRO_SOB_PAREDE", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"Depois da parede, a viga gira {turned.Utilization * 0.0017:0.0000} rad, {turned.Utilization:0.00} vezes os 0,0017 rad da Tabela 13.3 da NBR 6118 para alvenaria. O programa avisa e não reprova; a flecha depois da parede é que é cobrada. Para reduzir o giro, aumente a altura da viga.")));
            // A correção viga a viga tira a fissuração de cada viga sozinha; a viga apoiada noutra ganha momento quando a de
            // apoio fissura e desce (na grelha fissurada de uma casa de cliente, a flecha subiu até 1,75 vez).
            if (deflection.FirstOrDefault(c => c.Id == "FLECHA") is { Utilization: >= NearDeflectionLimit } near
                && near.Trail.Symbols.FirstOrDefault(y => y.Name == "nv") is { Value: var node } && double.IsFinite(node))
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "FLECHA_APOIO_EM_VIGA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                    $"A viga se apoia noutra viga no nó {node:0} e a flecha usa {near.Utilization:P0} do limite: a correção viga a viga não conta a descida da viga de apoio fissurada, que pode levar a flecha até 1,75 vez. Ligue a grelha fissurada (concrete.crackedGrid) no critério do concreto para conferir.")));
            if (!deflection.Any(c => c.Id == "FLECHA_PAREDE") && WallCase(model, m) is { } wall)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "PAREDE_SEM_LIMITE",
                    $"A viga leva carga do caso \"{wall}\" e o limite da flecha depois da parede está vazio: a flecha que trinca a alvenaria (ℓ/500 e 10 mm, NBR 6118, Tabela 13.3) não foi verificada. Preencha o limite nas configurações do concreto (500 sob alvenaria, 250 sob divisória leve)."));
        }
        else
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "SEM_SERVICO", "Sem combinação quase permanente calculada: a flecha (17.3.2) não foi verificada." + UserCombinationsHint(model)));
        if (BeamCrackCheck(m, b, h, flange, d, edge, concrete, stations, model, forces, criteria, cross) is { } crack)
            checks.Add(crack);
        else
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "SEM_SERVICO", "Sem combinação frequente calculada: a abertura de fissuras (17.3.3) não foi verificada." + UserCombinationsHint(model)));

        if (criteria.FireMinutes is { } burning && AboveFireScope(concrete))
            notes.Add(FirePending(burning, StrongConcrete));
        else if (criteria.FireMinutes is { } minutes)
            checks.Add(BeamFire(model, m, b, BeamSteel(stations, 1, flange, b, h, d, edge, concrete), criteria, minutes, forces, stations.Select(s => s.Combination).Distinct()));

        notes.AddRange(Suspension(model, m, h, forces, checks, legs => shear.Hoops(legs, a90)));
        notes.AddRange(UnpatternedLive(model, m, forces));
        notes.AddRange(CoarseSlabMesh(model, m));
        notes.AddRange(BesidePinnedRibs(model, m));
        notes.AddRange(BeamProportions(model, m, b, h, flange));
        notes.AddRange(LoosePieceStability(model, m, criteria, b, h, flange));
        if (DeepBeam(model, m, h, d).Issue is { } deep)
            notes.Add(deep);
        checks.AddRange(WebHoles(m, b, h, concrete, criteria, stations, forces, notes, () => SavedBeamDetail(model, m.Id, forces)?.Openings ?? []));

        // Compressão relevante pede flexo-compressão (17.2.5), que a viga não faz: não verificada, em vez de "atende".
        if (-stations.Min(s => s.F.N) > 0.1 * concrete.Fcd * ac)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Error, "NORMAL_NA_VIGA",
                "Compressão acima de 10 % de fcd·Ac: a flexo-compressão, o momento mínimo e a 2ª ordem não foram verificados (barra não verificada). Marque a barra como pilar."));
        return new MemberCheckResult(m.Id, null, checks, notes);
    }

    // Torção da viga, esbelta ou parede (17.5.1 e 17.7.2.2): a soma com a cortante nas bielas; devolve o A90/s de um ramo.
    private static double Torsion(Member m, double b, double h, Flange? flange, double edge, double cross, double vRd2, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria, List<MemberCheck> checks, List<CriteriaIssue> notes)
    {
        var tMax = stations.Max(s => Math.Abs(s.F.T));
        if (tMax <= 1e-3)
            return 0;
        // 17.5.1 e 17.7.2.2: seção vazada equivalente, c1 até o eixo da barra do canto, cortante no mesmo ponto.
        // T e L: a alma fica com a parte de TSd pela rigidez dos retângulos (17.5.1.4.2).
        // c1 é o das barras do detalhamento; sem ele, o cobrimento mais 1,5 cm.
        var c1 = SavedBeamDetail(model, m.Id, forces)?.TorsionCorner ?? edge - cross;
        var (share, design, steel, neglected) = BeamTwist(m.Length, b, h, flange, c1, tMax, concrete, criteria);
        var torsion = design!;
        if (neglected)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_DESPREZADA", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Torção de até {share * tMax:0.##} kN·m sem armadura própria: fica abaixo de {BeamTorsion.Threshold(b, h, concrete):0.##} kN·m, um quarto da que fissura a seção (ACI 318-19, 22.7.4). Se ela for necessária ao equilíbrio, a NBR 6118 (17.5.1.2) pede a armadura mínima de torção: grave-a na barra.")));
        // A pior soma, e não o maior TSd: a torção costuma ser constante na barra e a cortante não.
        var twistAt = stations.MaxBy(s => BeamTorsion.StrutUtilization(s.F.Vz, vRd2, share * s.F.T, torsion.TRd2));
        var (tsd, vHere) = (Math.Abs(twistAt.F.T), Math.Abs(twistAt.F.Vz));
        var webTsd = share * tsd;
        var uTorsion = BeamTorsion.StrutUtilization(vHere, vRd2, webTsd, torsion.TRd2);
        checks.Add(new MemberCheck("TORCAO", "Torção com cortante", Norm with { Item = "17.5.1 e 17.7.2.2" }, twistAt.Combination, twistAt.F.X, uTorsion,
            Step("TORCAO", "Compressão das bielas com torção e cortante", "VSd/VRd2 + TSd/TRd2 ≤ 1", uTorsion,
                Sym("TSd", webTsd, "kN·m", flange is null ? "torção de cálculo" : $"torção da alma (de {tsd:0.##} kN·m na seção)"), Sym("VSd", vHere, "kN", "cortante no mesmo ponto"),
                Sym("TRd2", torsion.TRd2, "kN·m", "resistência das bielas à torção"), Sym("VRd2", vRd2, "kN", "resistência das bielas à cortante"),
                Sym("c1", c1, "m", "da face lateral ao eixo da barra do canto"), Sym("he", torsion.He, "m", "espessura da parede equivalente"), Sym("Ae", torsion.Ae, "m²", "área da parede equivalente"),
                Sym("A90/s", steel.A90PerS * 1e4, "cm²/m", neglected ? "torção desprezada" : "estribo do maior TSd da barra, um ramo; a mínima vale para a soma com a cortante"),
                Sym("Asl", neglected ? 0 : torsion.Asl * 1e4, "cm²", "armadura longitudinal do maior TSd da barra, no perímetro (já com a mínima)"),
                // Asl repartida pelo perímetro ue: a face de cima e a de baixo levam cada uma a parte do lado horizontal de Ae.
                Sym("Asl,face", steel.Face * 1e4, "cm²", "parte de Asl na face de cima e na de baixo"),
                Sym("Asl,lado", steel.Side * 1e4, "cm²", "parte de Asl em cada lateral"))) { Forces = twistAt.F });
        // A opção dos 15 % existe mas vem desligada: quem vê a viga reprovar precisa saber dela (não a ligamos sozinhos).
        if (uTorsion > 1 && !(m.Modifiers?.Torsion <= 0.15 + 1e-9))
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_COMPATIBILIDADE",
                "Se esta torção vem só da laje ou da viga que se apoia nesta (torção de compatibilidade), a NBR 6118 permite reduzir a rigidez à torção das vigas a 15 % (14.6.6.2) ou desprezá-la (17.5.1.2). A opção fica na janela Concreto, em Configurações do concreto…, aba Modelo de cálculo: \"Rigidez à torção das vigas em 15 % da elástica\". A torção necessária ao equilíbrio, como a de uma marquise engastada na viga, continua inteira."));
        return steel.A90PerS;
    }

    // Trecho de até 2h com torção, desprezada ou não: 17.5.1.2 limita também a cortante, para a peça poder torcer sem romper as bielas.
    private static MemberCheck ShortTwist(string combination, SectionForces f, double vd, double vRd2, double length, double h) =>
        new("TORCAO_TRECHO_CURTO", "Cortante em trecho curto com torção", Norm with { Item = "17.5.1.2" }, combination, f.X, vd / (0.7 * vRd2),
            Step("TORCAO_TRECHO_CURTO", "Cortante com torção em trecho de até 2h", "VSd ≤ 0,7·VRd2", vd / (0.7 * vRd2),
                Sym("VSd", vd, "kN", "cortante de cálculo"), Sym("VRd2", vRd2, "kN", "resistência das bielas à cortante"),
                Sym("ℓ", length, "m", "comprimento da barra"), Sym("2h", 2 * h, "m", "comprimento até o qual o limite vale"))) { Forces = f };

    // Ligação mesa–alma (18.3.7), só no momento positivo: no negativo as barras de cima ficam na alma e a mesa não conta. A
    // norma não dá a fórmula: treliça no plano da mesa a 45° sem parcela do concreto, como na alma pelo modelo I
    // (17.4.2.2), com a parte da compressão que cabe à aba. Wight e MacGregor (17-14) usam bielas 2:1, com metade do aço.
    private static (MemberCheck Check, CriteriaIssue Note)? FlangeInterface(Flange flange, double b, double d, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations)
    {
        var positive = stations.Where(s => s.F.My >= 0).ToList();
        if (positive.Count == 0)
            return null;
        var at = positive.MaxBy(s => Math.Abs(s.F.Vz));
        var share = (flange.Width - b) / flange.Width / (flange.OneSide ? 1 : 2);
        var flow = Math.Abs(at.F.Vz) / (0.9 * d) * share;
        var resistance = BeamShear.ModelI(flange.Thickness, 1, 0, concrete).VRd2;
        var steel = Math.Max(flow / Nbr6118.Fyd(500_000), 1.5e-4);
        var norm = Norm with { Item = "18.3.7" };
        var u = flow / resistance;
        return (new MemberCheck("LIGACAO_MESA_ALMA", "Ligação entre a mesa e a alma", norm, at.Combination, at.F.X, u,
            Step("LIGACAO_MESA_ALMA", "Compressão das bielas na mesa e armadura transversal", "vSd ≤ vRd2", u,
                Sym("VSd", Math.Abs(at.F.Vz), "kN", "maior cortante com a mesa comprimida"), Sym("d", d, "m", "altura útil"),
                Sym("bf", flange.Width, "m", "largura da mesa"), Sym("hf", flange.Thickness, "m", "espessura da mesa"),
                Sym("vSd", flow, "kN/m", "cisalhamento no plano entre a alma e uma aba, VSd/(0,9·d) vezes a parte da aba na mesa"),
                Sym("vRd2", resistance, "kN/m", "resistência das bielas na mesa, a 45°"),
                Sym("Asf/s", steel * 1e4, "cm²/m", "armadura transversal na mesa (já com a mínima de 1,5 cm²/m)"))) { Forces = at.F },
            new CriteriaIssue(CriteriaIssueKind.Note, "LIGACAO_MESA_ALMA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                $"A mesa precisa de {steel * 1e4:0.0#} cm²/m de barras transversais à viga, em toda a largura dela e ancoradas dos dois lados da alma. As barras da laje que cruzam a viga contam; o programa não as soma aqui."), norm));
    }

    /// <summary>
    /// Alternância da sobrecarga (14.6.6.3): só se dispensa com carga variável até 5 kN/m² e no máximo metade da total. Fora
    /// disso, viga contínua calculada com a sobrecarga em todos os vãos ao mesmo tempo sai com pendência. A proporção é a da
    /// carga da própria viga, pela diferença de cortante entre as pontas em cada caso. Caso em grupo alternativo já alterna, e o que
    /// tem os arranjos gerados (<see cref="LiveLoadArrangements"/>) também, desde que algum deles mude o momento desta viga.
    /// </summary>
    private static IEnumerable<CriteriaIssue> UnpatternedLive(StructuralModel model, Member m, IDesignForces forces)
    {
        var run = new[] { ContinuesAt(model, m, m.Start, anyWidth: true), ContinuesAt(model, m, m.End, anyWidth: true) }.OfType<int>().Select(model.GetMember).ToList();
        if (run.Count == 0)
            yield break;
        double[] Moments(LoadCase c) => [.. new[] { 0, 0.5, 1 }.Select(t => forces.CaseForcesAt(m.Id, c.Name, t * m.Length)?.My ?? 0)];
        // Laje de vários vãos numa placa só não alterna: os arranjos de outro piso quase não mudam o momento aqui.
        bool Alternates(LoadGroup g) => !g.IsArrangement || Moments(g.Cases[0]) is var whole
            && g.Cases.Skip(1).Any(c => Moments(c).Zip(whole).Any(p => Math.Abs(p.First - p.Second) > 0.05 * whole.Max(Math.Abs)));
        var partial = model.LoadGroups.Where(g => g.IsArrangement).SelectMany(g => g.Cases.Skip(1)).ToHashSet();
        var alternative = model.LoadGroups.Where(g => g.Relation == LoadGroupRelation.Alternative && Alternates(g)).SelectMany(g => g.Cases).ToHashSet();
        var live = model.LoadCases.Where(c => c is { Nature: LoadNature.Variable, Occurrence: LoadOccurrence.Normal, Imperfection: null } && !alternative.Contains(c) && !partial.Contains(c)).ToList();
        double OnBeam(Member o, LoadCase c) => forces.CaseForcesAt(o.Id, c.Name, 0) is { } s && forces.CaseForcesAt(o.Id, c.Name, o.Length) is { } e ? Math.Max(s.Vz - e.Vz, 0) : 0;
        double On(LoadCase c) => OnBeam(m, c);
        var q = live.Sum(On);
        // Vizinhas sem sobrecarga: o único vão carregado já é o pior arranjo.
        if (q < 1e-6 || !run.Any(o => live.Sum(c => OnBeam(o, c)) > 1e-3 * q))
            yield break;
        var g = model.LoadCases.Where(c => c is { Nature: LoadNature.Permanent, Imperfection: null }).Sum(On);
        // Só as lajes e os panos que chegam nesta viga e nas vizinhas dela na corrida (30 cm de cada lado do eixo): uma laje mais
        // carregada em outro canto do prédio não muda o momento daqui.
        var sides = run.Append(m)
            .SelectMany(o => (o.EndPoint - o.StartPoint).Normalized() is var u
                ? new[] { 0.1, 0.3, 0.5, 0.7, 0.9 }.SelectMany(t => new[] { 0.3, -0.3 }.Select(s => o.StartPoint + u * (t * o.Length) + new Vector3(-u.Y, u.X, 0) * s)) : []).ToList();
        bool Touches(IReadOnlyList<Vector3>? outline) => outline is not null && outline.Select(v => (v.X, v.Y)).ToList() is var ring
            && sides.Any(p => outline.Any(v => Math.Abs(v.Z - p.Z) < 0.5) && WindIsopleths.Inside((p.X, p.Y), ring));
        var area = live.SelectMany(c => c.PlatePressures.Where(p => p.Direction == ShellLoadDirection.GlobalZ && Touches(model.FindPlate(p.Plate)?.Outline)).Select(p => (Key: (true, p.Plate), p.Value))
                .Concat(c.PanelLoads.Where(p => p.Direction == LoadDirection.GlobalZ && Touches(model.FindLoadPanel(p.Panel)?.Outline)).Select(p => (Key: (false, p.Panel), p.Value))))
            .GroupBy(p => p.Key).Select(k => -k.Sum(p => p.Value)).DefaultIfEmpty(0).Max();
        if (q <= g * (1 + 1e-6) && area <= 5 + 1e-9)
            yield break;
        yield return new CriteriaIssue(CriteriaIssueKind.Note, "SOBRECARGA_SEM_ALTERNANCIA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
            $"A sobrecarga ({(q > g * (1 + 1e-6) ? $"{q / (g + q):0 %} da carga desta viga" : $"até {area:0.##} kN/m² nas lajes desta viga")}) passa do limite em que a norma dispensa a alternância entre vãos, e foi aplicada em todos ao mesmo tempo: o momento positivo do vão pode estar abaixo do real, e pode haver negativo onde não há barra."),
            Norm with { Item = "14.6.6.3" });
    }

    /// <summary>Aproveitamento da flecha a partir do qual a viga apoiada noutra ganha o aviso FLECHA_APOIO_EM_VIGA (1/1,75).</summary>
    private const double NearDeflectionLimit = 0.57;

    /// <summary>Nó de ponta do vão sem pilar nem apoio (a viga se apoia noutra viga), ou nulo.</summary>
    private static int? HangingEnd(StructuralModel model, IReadOnlyList<(int Member, double Length, bool Along)> span)
    {
        var (first, last) = (model.GetMember(span[0].Member), model.GetMember(span[^1].Member));
        var supported = model.Supports.Select(x => x.Node.Id).ToHashSet();
        bool Held(Node n) => supported.Contains(n.Id) || model.Members.Any(o => IsRole(model, o, MemberRole.Column) && (o.Start.Id == n.Id || o.End.Id == n.Id) && Holds(model, o, n));
        return new[] { span[0].Along ? first.Start : first.End, span[^1].Along ? last.End : last.Start }.FirstOrDefault(n => !Held(n))?.Id;
    }

    /// <summary>
    /// Combinação escrita à mão não tem tipo de serviço (quase permanente ou frequente), mesmo com nome "SERV" ou "ELS": a
    /// flecha e a fissura não a usam. Frase para somar à pendência SEM_SERVICO quando o projeto tem alguma.
    /// </summary>
    public static string UserCombinationsHint(StructuralModel model) => model.Combinations.Any(c => c.Kind == CombinationKind.User)
        ? " As combinações escritas à mão não contam como quase permanente nem como frequente: gere as da NBR 8681 em Carregamentos > Combinações."
        : "";

    // Flecha total da viga retangular, T ou L (17.3.2.1): elástica do cálculo na quase permanente, corrigida pela rigidez de
    // Branson (ponderada na contínua, Figura 17.3) e pela fluência; As de cada trecho é a das barras adotadas (sem
    // detalhamento, a do ELU). Na T e na L o vão tem a mesa comprimida e os apoios, a alma.
    // No vão contínuo o trecho negativo é 0,15·ℓ, como a norma admite; no balanço, que pode ter momento negativo de ponta a
    // ponta, é o trecho com My < 0 do próprio diagrama.
    // No balanço a flecha tem duas partes: a da flexão dele, com a rigidez e a fluência dele, e a do giro do apoio, que é
    // deformação do vão vizinho e leva a rigidez e a fluência desse vão.
    private static List<MemberCheck> BeamDeflectionCheck(Member m, double b, double h, Flange? flange, double d, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria)
    {
        // Todas as quase permanentes (vento, sobrecargas diferentes): governa a de maior flecha relativa, não a primeira da lista.
        var available = forces.Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToHashSet();
        return model.Combinations.Where(c => c.Kind == CombinationKind.ServiceQuasiPermanent && available.Contains(c.Name))
            .SelectMany(c => BeamDeflectionCheck(m, b, h, flange, d, edge, concrete, stations, model, forces, criteria, c))
            .GroupBy(c => c.Id).Select(g => g.MaxBy(c => c.Utilization)!).ToList();
    }

    private static List<MemberCheck> BeamDeflectionCheck(Member m, double b, double h, Flange? flange, double d, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria, LoadCombination combination)
    {
        var qp = combination.Name;
        if (forces.Deflection(m.Id, qp) is not { } reduced)
            return [];
        // A análise com o fator de 15.7.3 (0,4·EcIc) já dá a flecha de peça fissurada; Branson entra sobre a elástica com a
        // rigidez integral, senão a fissuração conta duas vezes (frente de comparação com outro programa: 1,9 a 2,7 vezes).
        // shortcut: desfaz só o fator da própria viga; o giro dos pilares (0,8) nos apoios fica como saiu.
        var bending = m.Modifiers?.BendingY is > 0 and < 1 ? m.Modifiers.BendingY : 1;
        var elastic = reduced * bending;
        if (BeamStiffness(m, b, h, flange, d, edge, concrete, stations.Select(s => s.F.My), model, forces, criteria, qp) is not { } own)
            return [];
        var (span, service, L, ecs, overhang) = (own.Span, own.Service, own.Length, own.Ecs, own.Overhang);
        var (m1, m2, m0) = (service[0].My, service[^1].My, service.Max(s => s.My));
        var (middle, left, right, a1, a2, ei) = own.Equivalent([.. service.Select(s => s.My)]);
        var factor = ecs * middle.Ic / ei;
        var points = service.Select(s => (X: own.Along(s.Member, s.X), s.My)).ToList();
        // ∫M·braço dx no vão, com M e o braço lineares entre duas seções.
        static double Virtual(List<(double X, double My)> along, Func<double, double> arm) => along.Zip(along.Skip(1)).Sum(p => (p.Second.X - p.First.X) / 6
            * (p.First.My * arm(p.First.X) + p.Second.My * arm(p.Second.X) + (p.First.My + p.Second.My) * (arm(p.First.X) + arm(p.Second.X))));
        var (whole, turn, support) = (Math.Abs(elastic), 0.0, (Member: 0, Factor: 1.0, Creep: criteria.Creep));
        if (overhang)
        {
            var atStart = Math.Abs(m1) >= Math.Abs(m2);
            // Flexão só do balanço (trabalhos virtuais): ∫M·(braço até a ponta livre)/(Ecs·Ic).
            var flexure = Math.Abs(Virtual(points, x => atStart ? L - x : x)) / (ecs * middle.Ic);
            // Giro que alivia a ponta não é separado: vale a conta de antes, tudo com a rigidez do balanço.
            if (Math.Abs(reduced) - flexure / bending is > 1e-9 and var rotation)
            {
                // shortcut: sem viga alinhada depois do apoio, o giro (pilar, torção da transversal) fica como saiu da análise,
                // só com a fluência; reduzir a rigidez da transversal fissurada se aparecer sacada presa só nela.
                support = SupportTurn(atStart ? span[0] : span[^1], atStart, Math.Abs(atStart ? m1 : m2));
                turn = rotation * (support.Member > 0 && model.GetMember(support.Member).Modifiers?.BendingY is > 0 and < 1 and var k ? k : 1);
                whole = flexure + turn;
            }
        }

        // Fator e fluência do vão que continua a viga depois do apoio do balanço, com o momento do balanço nesse apoio.
        (int Member, double Factor, double Creep) SupportTurn((int Member, double Length, bool Along) first, bool atStart, double moment)
        {
            var f = model.GetMember(first.Member);
            var root = first.Along == atStart ? f.Start : f.End;
            if (ContinuesAt(model, f, root, anyWidth: true) is not { } id || span.Any(p => p.Member == id))
                return (0, 1, criteria.Creep);
            var next = model.GetMember(id);
            if ((first.Along == atStart ? f.ConnectionAtStart : f.ConnectionAtEnd).My == 0 || (next.Start == root ? next.ConnectionAtStart : next.ConnectionAtEnd).My == 0
                || WebOf(next) is not var (bn, hn) || Fck(next.Material) is not (>= 20 and <= 90 and var fck))
                return (0, 1, criteria.Creep);
            ConcreteCriteria rules;
            try { rules = ConcreteCriteria.For(model, next); }
            catch (FormatException) { return (0, 1, criteria.Creep); }
            var (low, up) = CrossOffsets(model, next, forces);
            var far = rules.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015 + Math.Max(low, up);
            if (hn <= 2 * far + 1e-9)
                return (0, 1, criteria.Creep);
            var ultimate = UltimateStations(model, next, forces, forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name), rules).Lists.SelectMany(l => l.Stations).Select(s => s.My);
            try
            {
                return BeamStiffness(next, bn, hn, FlangeOf(next), hn - far, far, new ConcreteDesignParameters(fck), ultimate, model, forces, rules, qp) is { } back
                    ? (id, TurnFactor(back, root, moment), back.Creep) : (0, 1, criteria.Creep);
            }
            catch (ArgumentException) { return (0, 1, criteria.Creep); } // vizinha com seção insuficiente: já reprova nela
        }

        // Quanto a fissura do vão vizinho aumenta o giro no apoio do balanço. O giro é ∫M·(1 − x/ℓ)/EI dx, x do apoio: o trecho
        // fissurado junto dele é o que mais pesa, e a média de 17.3.2.1.1 (0,15·ℓ) o escondia. O apoio reparte o momento do
        // balanço entre o vizinho, que perde rigidez, e o resto do nó (pilar, transversal), que a mantém.
        double TurnFactor(BeamServiceSpan back, Node root, double moment)
        {
            var along = back.Service.Select(s => (X: back.Along(s.Member, s.X), s.My)).ToList();
            var (from, to) = (back.Span[0], back.Span[^1]);
            var atFirst = model.GetMember(from.Member) is var a && (from.Along ? a.Start : a.End) == root;
            if (!atFirst && (model.GetMember(to.Member) is var z && (to.Along ? z.End : z.Start) != root))
                return back.Equivalent([.. back.Service.Select(s => s.My)]) is var e ? back.Ecs * e.Span.Ic / e.EI : 1;
            double Turn(Func<double, double> stiffness) => Math.Abs(along.Zip(along.Skip(1)).Where(p => p.Second.X > p.First.X).Sum(p => Enumerable.Range(0, 10).Sum(i =>
            {
                var t = (i + 0.5) / 10;
                var (x, my) = (p.First.X + t * (p.Second.X - p.First.X), p.First.My + t * (p.Second.My - p.First.My));
                return (p.Second.X - p.First.X) / 10 * my * (atFirst ? 1 - x / back.Length : x / back.Length) / stiffness(my);
            })));
            var (gross, cracked) = (Turn(_ => back.Gross), Turn(back.At));
            if (!(gross > 0 && cracked > gross && moment > 0))
                return 1;
            var share = Math.Min(1, Math.Abs((atFirst ? along[0] : along[^1]).My) / moment);
            return 1 / (share * gross / cracked + 1 - share);
        }

        // Grelha fissurada: a análise já tem a rigidez de Branson de cada viga (e a do vão vizinho no giro do balanço), então
        // a flecha dela entra com fator 1 e só leva a fluência.
        var grid = criteria.CrackedGrid ? forces.CrackedDeflection(model, m.Id, qp) : null;
        // δel fica a elástica com a rigidez integral: δ/δel é o fator que as lajes aplicam à parte da viga na flecha delas.
        var integral = whole;
        if (grid is not null)
            (whole, turn, factor, support) = (Math.Abs(grid.Value), 0, 1, (0, 1, criteria.Creep));
        var immediate = (whole - turn) * factor + turn * support.Factor;
        var total = (whole - turn) * factor * (1 + own.Creep) + turn * support.Factor * (1 + support.Creep);
        // Viga com capa sem escora: o que a peça sozinha desce a mais, antes da parede.
        var erected = overhang || own.Steel(true).As <= 0 ? 0 : ErectionDeflection(model, m, forces, criteria, b, h, edge, own.Steel(true).As, concrete, ecs, L, middle.EI,
            [.. service.Select(s => (own.Along(s.Member, s.X), s.Member, s.X))]);
        total += erected;
        // No balanço, a média das duas partes: δ = δimediata·(1 + αf).
        var creep = turn > 0 && immediate > 0 ? total / immediate - 1 : own.Creep;
        // Balanço: o vão equivalente é o dobro do comprimento (Tabela 13.3).
        var hogging = overhang ? "comprimento com momento negativo no balanço" : "0,15·ℓ";
        var spanL = L * forces.DeflectionSpanFactor(m.Id);
        var allowed = model.EffectiveDesign(m).Deflection?.Total?.Allowed(spanL) ?? spanL / 250;
        var camber = criteria.Camber ? BeamDeflection.Camber(total, allowed, spanL) : 0;
        var u = (total - camber) / allowed;
        List<MemberCheck> checks = [new MemberCheck("FLECHA", camber > 0 ? $"Flecha total, com contraflecha de {(camber * 1000).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))} mm" : "Flecha total", Norm with { Item = "17.3.2.1 e Tabela 13.3" }, qp, m.Length / 2, u,
            Step("FLECHA", "Flecha total com fissuração e fluência", (grid is not null ? "δ = δfiss·(1 + αf)" : turn > 0 ? "δ = [(δel − δg)·Ecs·Ic/(EI)eq + δg·kv]·(1 + αf)" : "δ = δel·Ecs·Ic/(EI)eq·(1 + αf)") + (erected > 0 ? " + δ1" : "") + (camber > 0 ? "; δ − δc ≤ δlim" : " ≤ δlim"), u,
                Sym("δfiss", grid is not null ? whole : double.NaN, "m", grid is null ? "" : $"flecha imediata da grelha recalculada com a rigidez de Branson de cada viga ({grid.Iterations} volta(s), "
                    + (grid.Converged ? "convergiu" : $"sem convergir: mudança de {grid.Change:P1} na última") + ")"),
                Sym("δel", grid is not null ? integral : whole, "m", bending < 1 ? $"flecha elástica com EcIc integral (a do cálculo, com {bending:0.##}·EcIc de 15.7.3, vezes {bending:0.##})" : "flecha elástica do cálculo (quase permanente)"),
                Sym("δg", turn > 0 ? turn : double.NaN, "m", "parte da flecha elástica que vem do giro do apoio do balanço"),
                Sym("nv", !overhang && grid is null && HangingEnd(model, span) is { } hanging ? hanging : double.NaN, "", "nó da ponta do vão apoiada em outra viga, sem pilar"),
                Sym("kv", turn > 0 ? support.Factor : double.NaN, "", support.Member > 0 ? $"quanto a fissura do vão vizinho, barra {support.Member}, aumenta o giro do apoio" : "giro do apoio sem viga que continue o balanço"),
                Sym("M1", m1, "kN·m", "momento no apoio inicial"), Sym("M0", m0, "kN·m", "maior momento positivo"), Sym("M2", m2, "kN·m", "momento no apoio final"),
                Sym("Mr", middle.Mr, "kN·m", "momento de fissuração"),
                Sym("As", own.Steel(true).As * 1e4, "cm²", own.Steel(true).Adopted ? "armadura adotada no vão" : "armadura calculada no vão"),
                Sym("As,ap", a1 + a2 > 0 ? own.Steel(false).As * 1e4 : double.NaN, "cm²", own.Steel(false).Adopted ? "armadura adotada no apoio" : "armadura calculada no apoio"),
                Sym("(EI)eq,0", middle.EI, "kN·m²", "rigidez de Branson no trecho positivo"),
                Sym("ℓ", span.Count > 1 ? L : double.NaN, "m", "vão entre apoios, com as barras " + string.Join(", ", span.Select(p => p.Member))),
                Sym("(EI)eq,1", a1 > 0 ? left.EI : double.NaN, "kN·m²", $"rigidez no trecho negativo inicial (a1 = {hogging})"),
                Sym("(EI)eq,2", a2 > 0 ? right.EI : double.NaN, "kN·m²", $"rigidez no trecho negativo final (a2 = {hogging})"),
                Sym("a1", overhang && a1 > 0 ? a1 : double.NaN, "m", "trecho negativo a partir do apoio inicial"), Sym("a2", overhang && a2 > 0 ? a2 : double.NaN, "m", "trecho negativo a partir do apoio final"),
                Sym("(EI)eq", ei, "kN·m²", a1 + a2 > 0 ? "rigidez ponderada (Figura 17.3)" : "rigidez equivalente"),
                Sym("ρ'", own.RhoCompression > 0 ? own.RhoCompression * 100 : double.NaN, "%", overhang ? "armadura comprimida adotada no apoio do balanço" : "armadura comprimida adotada no meio do vão"),
                Sym("αf", creep, "", criteria.FixedCreep is not null ? "fator da flecha diferida, digitado no critério" : turn > 0 ? "fator da flecha diferida, média do balanço e do giro" : "fator da flecha diferida"), Sym("δ1", erected > 0 ? erected : double.NaN, "m", "a mais da montagem sem escora, com o peso próprio na peça pré-moldada sozinha"), Sym("δ", total, "m", "flecha total"),
                Sym("δc", camber > 0 ? camber : double.NaN, "m", "contraflecha, até ℓ/350 (Tabela 13.3)"), Sym("δlim", allowed, "m", "flecha limite")))];

        // Depois da parede (Tabela 13.3, efeitos em elementos não estruturais): da flecha final sai só o que com certeza veio
        // antes, a imediata do caso que tem apenas o peso próprio, com a rigidez do momento dele (a maior, desconta menos).
        // shortcut: sem a idade da parede no critério, toda a fluência conta depois dela.
        // Só com a relativa no critério, vale também a absoluta da tabela: 10 mm sob alvenaria, 25 mm sob divisória leve (ℓ/250).
        var active = model.EffectiveDesign(m).Deflection?.Active ?? model.DeflectionGroupOf(m.Id)?.Limits.Active;
        // Parede de alvenaria, a única linha da tabela com rotação: ℓ/500 ou 10 mm.
        var masonry = active is { Ratio: > 250 } or { Ratio: null, Absolute: <= 0.010 };
        if (active is { Absolute: null, Ratio: { } n })
            active = active with { Absolute = n > 250 ? 0.010 : 0.025 };
        if (active?.Allowed(spanL) is not { } after)
            return checks;
        // Rotação nas pontas do vão, da corda à tangente; no balanço, a da ponta livre: a flexão dele mais o giro do apoio (δg/ℓ).
        double[] Slopes(List<(double X, double My)> along) => overhang ? [Virtual(along, _ => 1)] : [Virtual(along, x => 1 - x / L), Virtual(along, x => x / L)];
        var hog = overhang ? Math.Sign(Virtual(points, _ => 1)) : 0;
        var slopes = Slopes(points).Select(t => t / ei * (1 + own.Creep) + hog * turn / L * support.Factor * (1 + support.Creep)).ToArray();
        var before = 0.0;
        foreach (var (weight, f) in combination.Terms.Where(t => t.Case is { IncludeSelfWeight: true, HasAppliedLoads: false } && t.Factor > 0))
        {
            var weigh = service.Select(s => forces.CaseForcesAt(s.Member, weight.Name, s.X)?.My ?? 0).ToList();
            // A flecha do caso vem sem sinal: só desconta quando ele flete a viga no mesmo sentido da combinação.
            if (forces.CaseDeflectionLocal(m.Id, weight.Name) is { } w && weigh.Zip(service, (x, s) => x * s.My).Sum() > 0)
            {
                // Giro do apoio sem fissuração (kv = 1): desconta menos, a favor da segurança.
                var stiff = own.Equivalent([.. weigh.Select(o => f * o)]);
                before += f * w.Z * bending * ((whole - turn) * ecs * stiff.Span.Ic / stiff.EI + turn) / whole;
                var early = Slopes([.. points.Zip(weigh, (p, o) => (p.X, f * o))]);
                for (var i = 0; i < slopes.Length; i++)
                    slopes[i] -= early[i] / stiff.EI;
            }
        }

        before += erected;
        var late = Math.Max(total - before, 0);
        var tilt = slopes.Max(Math.Abs);
        checks.Add(new MemberCheck("FLECHA_PAREDE", "Flecha depois da parede", Norm with { Item = "17.3.2.1 e Tabela 13.3" }, qp, m.Length / 2, late / after,
            Step("FLECHA_PAREDE", "Flecha depois da construção da parede", "δp = δ − δ0,pp ≤ δp,lim", late / after,
                Sym("δ", total, "m", "flecha total com fissuração e fluência"),
                Sym("δ0,pp", before, "m", before > 0 ? "flecha imediata só do peso próprio, anterior à parede" : "nada descontado: sem caso de carga só com o peso próprio nesta combinação"),
                Sym("δp", late, "m", "flecha depois da parede (com toda a fluência)"), Sym("δp,lim", after, "m", "limite do critério, com o absoluto da Tabela 13.3 quando só há o relativo"),
                Sym("θ", masonry ? tilt : double.NaN, "rad", overhang ? "giro da ponta do balanço depois da parede, só informado" : "maior giro nas pontas do vão, da reta entre os apoios, depois da parede, só informado"))));
        // O giro vai ao aviso, e não reprova (escolha do autor, 02/01/2027): em viga biapoiada, 0,0017 rad pede uns ℓ/1900.
        if (masonry)
            checks.Add(new MemberCheck(WallTurn, "", Norm, qp, 0, tilt / 0.0017, checks[^1].Trail));

        return checks;
    }

    /// <summary>
    /// Ecs·Ic/(EI)eq da viga de concreto na combinação de serviço, a mesma conta da verificação de flecha (Branson ponderado da
    /// Figura 17.3, NBR 6118:2023, 17.3.2.1.1), sem as outras verificações: para a grelha fissurada. A armadura (a adotada, ou a
    /// do ELU) sai de <paramref name="forces"/>; os momentos de serviço, de <paramref name="service"/>, quando dado. Nulo se a barra
    /// não é viga de concreto retangular, T ou L com fck de 20 a 90 MPa, ou se a conta recusa a seção.
    /// </summary>
    public static double? CrackedFactor(StructuralModel model, int memberId, IDesignForces forces, string combination, IDesignForces? service = null)
    {
        var m = model.GetMember(memberId);
        if (model.EffectiveDesign(m).Role == MemberRole.Column || WebOf(m) is not var (b, h) || Fck(m.Material) is not (>= 20 and <= 90 and var fck))
            return null;
        ConcreteCriteria rules;
        try { rules = ConcreteCriteria.For(model, m); }
        catch (FormatException) { return null; }
        var (low, up) = CrossOffsets(model, m, forces);
        var edge = rules.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + 0.015 + Math.Max(low, up);
        if (h <= 2 * edge + 1e-9)
            return null;
        try
        {
            var ultimate = UltimateStations(model, m, forces, forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name), rules).Lists.SelectMany(l => l.Stations).Select(s => s.My);
            return BeamStiffness(m, b, h, FlangeOf(m), h - edge, edge, new ConcreteDesignParameters(fck), ultimate, model, forces, rules, combination, serviceForces: service) is { } own
                && own.Equivalent([.. own.Service.Select(s => s.My)]) is var e ? own.Ecs * e.Span.Ic / e.EI : null;
        }
        catch (ArgumentException) { return null; }
    }

    // Vão de uma viga em serviço: momentos da combinação ao longo dele, armadura, fluência e a rigidez equivalente para um diagrama.
    private sealed record BeamServiceSpan(IReadOnlyList<(int Member, double Length, bool Along)> Span, List<(int Member, double X, double My)> Service, double Length, double Ecs, bool Overhang,
        double RhoCompression, double Creep)
    {
        public required Func<IReadOnlyList<double>, (EquivalentStiffness Span, EquivalentStiffness Left, EquivalentStiffness Right, double A1, double A2, double EI)> Equivalent { get; init; }
        public required Func<bool, (double As, double D, bool Adopted)> Steel { get; init; }
        /// <summary>Rigidez de uma seção sob o momento dela: Branson com expoente 4, o da seção (o 3 de 17.3.2.1.1 é a média do vão).</summary>
        public required Func<double, double> At { get; init; }
        public required double Gross { get; init; }

        // Posição no vão de uma seção de uma das barras dele.
        public double Along(int id, double x) => Span.TakeWhile(p => p.Member != id).Sum(p => p.Length) + (Span.First(p => p.Member == id) is { Along: true } ? x : Span.First(p => p.Member == id).Length - x);
    }

    private static BeamServiceSpan? BeamStiffness(Member m, double b, double h, Flange? flange, double d, double edge, ConcreteDesignParameters concrete,
        IEnumerable<double> ultimateMy, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria, string qp, IDesignForces? serviceForces = null)
    {
        // O vão da flecha pode ter várias barras (viga dividida por um pilar que nasce nela ou por viga que se apoia nela): o
        // limite, os momentos e a armadura são os do vão inteiro, como a flecha medida.
        var span = forces.DeflectionSpan(m.Id) ?? [(m.Id, m.Length, true)];
        List<T> InSpan<T>(Func<int, IEnumerable<T>> of) => [.. span.SelectMany(p => p.Along ? of(p.Member) : of(p.Member).Reverse())];
        var service = InSpan(id => (serviceForces ?? forces).Stations(id, qp).Select(s => (Member: id, s.X, s.My)));
        if (service.Count == 0)
            return null;
        var (L, ecs) = (span.Sum(p => p.Length), m.Material.ElasticModulus);
        var overhang = forces.DeflectionSpanFactor(m.Id) > 1;
        var rootAtStart = Math.Abs(service[0].My) >= Math.Abs(service[^1].My);
        // shortcut: b, h e mesa são os desta barra no vão inteiro; ponderar por trecho se aparecer viga que muda de seção no vão.
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var moments = ultimateMy
            .Concat(span.Where(p => p.Member != m.Id).SelectMany(p => ultimate.SelectMany(c => forces.Stations(p.Member, c))).Select(f => f.My)).ToList();
        // "Armaduras existentes no trecho" (17.3.2.1.1): as barras adotadas; a do ELU onde a viga não detalha.
        var details = span.Select(p => (Detail: SavedBeamDetail(model, p.Member, forces)!, Cross: CrossOffsets(model, model.GetMember(p.Member), forces) is var (low, up) ? Math.Max(low, up) : 0))
            .Where(x => x.Detail is not null).ToList();
        (double As, double D, bool Adopted) Steel(bool positive)
        {
            // A maior armadura adotada no vão, com o centro dela camada por camada; no empate, a de menor altura útil.
            if (details.Select(x => (Bars: positive ? x.Detail.Bottom : x.Detail.Top, x.Detail, x.Cross)).Where(x => x.Bars?.Area > 0)
                    .Select(x => (x.Bars!.Area, D: h - x.Cross - Detailing.BeamDetailing.FaceEdge(x.Bars, b, x.Detail.Cover, x.Detail.Stirrups.Diameter, x.Detail.Aggregate, positive ? 0 : x.Detail.VibratorGap)))
                    .OrderByDescending(x => x.Area).ThenBy(x => x.D).ToList() is [var most, ..])
                return (most.Area, most.D, true);
            var md = Math.Abs(moments.Where(x => Math.Sign(x) == (positive ? 1 : -1)).DefaultIfEmpty(0).MaxBy(Math.Abs));
            return (FlangedFlexure(flange, positive, b, h, d, edge, md, concrete).As, d, false);
        }

        // ρ' de 17.3.2.1.2 na seção crítica: em cima no meio do vão e, no balanço, embaixo no apoio.
        double Compression()
        {
            var at = overhang ? (rootAtStart ? 0 : L) : L / 2;
            var from = 0.0;
            foreach (var p in span)
            {
                if (at <= from + p.Length + 1e-9)
                {
                    var x = p.Along ? at - from : from + p.Length - at;
                    return SavedBeamDetail(model, p.Member, forces) is { } there
                        ? there.Result.Bars.Where(r => r.Bottom == overhang && r.Start <= x + 0.05 && r.End >= x - 0.05).Sum(r => r.Quantity * Math.PI * r.Diameter * r.Diameter / 4) / (b * d) : 0;
                }

                from += p.Length;
            }

            return 0;
        }

        EquivalentStiffness Stiff(double ma, bool positive) => Steel(positive) is var (area, depth, _) && flange is null
            ? BeamDeflection.Stiffness(b, h, depth, area, ma, concrete, ecs)
            : BeamDeflection.TeeStiffness(flange!.Width, flange.Thickness, b, h, depth, area, ma, concrete, ecs, positive);
        // Do apoio até onde o momento deixa de ser negativo, interpolado entre as seções; o vão inteiro se não deixa.
        double Hogging(List<(double X, double My)> fromSupport)
        {
            for (var i = 1; i < fromSupport.Count; i++)
                if (fromSupport[i].My >= -1e-9)
                    return fromSupport[i - 1] is var p && fromSupport[i] is var q && q.My - p.My > 0 ? p.X + (q.X - p.X) * -p.My / (q.My - p.My) : fromSupport[i].X;
            return L;
        }

        var rho = Compression();
        BeamServiceSpan result = null!;
        return result = new BeamServiceSpan(span, service, L, ecs, overhang, rho, criteria.FixedCreep ?? BeamDeflection.CreepFactor(criteria.LongTermLoadingMonths, rho))
        {
            Steel = Steel,
            Gross = Stiff(0, true).EI,
            At = my => Stiff(my, my > 0) is var s && s.Uncracked ? s.EI : Math.Pow(s.Mr / Math.Abs(my), 4) is var r ? ecs * Math.Min(s.Ic, r * s.Ic + (1 - r) * s.III) : 0,
            Equivalent = my =>
            {
                var (start, positive, end) = (my[0], my.Max(), my[^1]);
                var field = Stiff(Math.Max(positive, 0), true);
                var (s1, s2) = (start < 0 ? 0.15 * L : 0, end < 0 ? 0.15 * L : 0);
                if (overhang)
                {
                    // Só o lado engastado: a ponta livre não tem trecho negativo próprio.
                    var x = service.Select(s => result.Along(s.Member, s.X)).ToList();
                    (s1, s2) = Math.Abs(start) >= Math.Abs(end)
                        ? (start < 0 ? Hogging([.. x.Zip(my)]) : 0, 0.0)
                        : (0.0, end < 0 ? Hogging([.. x.Zip(my).Reverse().Select(p => (L - p.First, p.Second))]) : 0);
                }

                var (first, last) = (s1 > 0 ? Stiff(start, false) : field, s2 > 0 ? Stiff(end, false) : field);
                return (field, first, last, s1, s2, BeamDeflection.WeightedStiffness(L, first.EI, s1, field.EI, last.EI, s2));
            },
        };
    }

    private const string WallTurn = "GIRO";

    // Caso permanente de parede, pelo nome, com carga nesta viga: a carga não diz o que é.
    private static string? WallCase(StructuralModel model, Member m) => model.LoadCases.FirstOrDefault(c => c.Nature == LoadNature.Permanent
        && new[] { "alvenaria", "parede", "divisória" }.Any(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase))
        && (c.UniformLoads.Any(l => l.Member.Id == m.Id) || c.DistributedLoads.Any(l => l.Member.Id == m.Id)))?.Name;

    /// <summary>
    /// Flexão oblíqua da viga retangular (17.2.5 e 17.2.2) com a armadura calculada, para a viga que não detalha: a de flexão
    /// de cada face (a de baixo, do My positivo, e a de cima, do negativo, já com a mínima) em três barras iguais por face,
    /// cantos e meio, contra (N, My, Mz) de cada seção pelo diagrama parábola-retângulo integrado por fibras, a mesma conta
    /// do pilar. Com detalhamento, valem as barras dele (<see cref="ObliqueSection"/>). Sem as barras de pele, a favor da segurança.
    /// </summary>
    private static MemberCheck BeamOblique(double b, double h, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, double bottom, double top)
    {
        var (x, y) = (b / 2 - edge, h / 2 - edge);
        var section = new RectangularColumnSection(b, h,
            [new(-x, -y, bottom / 3), new(0, -y, bottom / 3), new(x, -y, bottom / 3), new(-x, y, top / 3), new(0, y, top / 3), new(x, y, top / 3)], concrete);
        // Seção: compressão positiva, Mx positivo comprime a face de cima (o My positivo da viga, que traciona a de baixo).
        var worst = (At: stations[0], U: double.NegativeInfinity);
        foreach (var s in stations)
            if (!section.Below(-s.F.N, s.F.My, s.F.Mz, worst.U) && section.Utilization(-s.F.N, s.F.My, s.F.Mz) is var u && u > worst.U)
                worst = (s, u);
        return ObliqueCheck(worst, bottom, top);
    }

    /// <summary>
    /// Seção da viga com as barras de cada face no lugar delas (camadas a partir da face, espalhadas na largura), menos a parte
    /// de cada barra que a longitudinal da torção já ocupa (17.7.1.2).
    /// </summary>
    private static RectangularColumnSection ObliqueSection(double b, double h, double cover, double stirrup, double cross, double aggregate,
        Detailing.AdoptedBars bottom, Detailing.AdoptedBars? top, Detailing.TorsionSteel torsion, ConcreteDesignParameters concrete, double vibrator = 0)
    {
        IEnumerable<ReinforcingBar> Face(Detailing.AdoptedBars bars, int side, double gap)
        {
            var pitch = Detailing.BeamDetailing.LayerPitch(bars.Diameter, aggregate);
            var perLayer = Detailing.BeamDetailing.PerLayer(bars.Diameter, b, cover, stirrup, aggregate, gap);
            var (x, edge) = (b / 2 - cover - stirrup - bars.Diameter / 2, cover + stirrup + bars.Diameter / 2 + cross);
            var area = Math.Max(bars.Area - torsion.Face, 1e-9) / bars.Count;
            return Enumerable.Range(0, bars.Count).Select(i =>
            {
                var (layer, at) = (i / perLayer, i % perLayer);
                var n = Math.Min(perLayer, bars.Count - layer * perLayer);
                return new ReinforcingBar(-x + Detailing.BarChoice.Place(at, n, 2 * x, bars.Diameter, gap), side * (h / 2 - edge - layer * pitch), area);
            });
        }

        return new RectangularColumnSection(b, h, [.. Face(bottom, -1, 0), .. top is null ? [] : Face(top, 1, vibrator)], concrete);
    }

    private static MemberCheck ObliqueCheck(((string Combination, SectionForces F) At, double U) worst, double bottom, double top)
    {
        return new MemberCheck("FLEXAO_OBLIQUA_VIGA", "Flexão oblíqua", Norm with { Item = "17.2.5 e 17.2.2" }, worst.At.Combination, worst.At.F.X, worst.U,
            Step("FLEXAO_OBLIQUA_VIGA", "Momentos nos dois planos com a armadura das faces", "Md ≤ MRd na mesma direção", worst.U,
                Sym("My,d", worst.At.F.My, "kN·m", "momento no plano de maior inércia"), Sym("Mz,d", worst.At.F.Mz, "kN·m", "momento no plano de menor inércia"),
                Sym("Nd", worst.At.F.N, "kN", "normal (tração positiva)"), Sym("As,inf", bottom * 1e4, "cm²", "armadura de baixo"),
                Sym("As,sup", top * 1e4, "cm²", "armadura de cima"))) { Forces = worst.At.F };
    }

    // Flexão simples da viga: retangular, ou T e L com a mesa de cima comprimida (momento que traciona embaixo) ou tracionada.
    private static BeamFlexureResult FlangedFlexure(Flange? flange, bool bottom, double b, double h, double d, double far, double md, ConcreteDesignParameters concrete) =>
        flange is null ? RectangularBeamFlexure.Design(b, h, d, far, md, concrete)
        : bottom ? TeeBeamFlexure.Design(flange.Width, flange.Thickness, b, h, d, far, md, concrete)
        : TeeBeamFlexure.DesignFlangeInTension(flange.Width, flange.Thickness, b, h, d, far, md, concrete);

    // Armadura da seção com My e a tração N (17.2.2); low e high: da face de baixo e da de cima ao centro das barras delas.
    private static BeamFlexureResult BeamBend(SectionForces f, double b, double h, Flange? flange, double low, double high, ConcreteDesignParameters concrete)
    {
        var (near, far) = f.My >= 0 ? (low, high) : (high, low);
        var d = h - near;
        var md = Math.Abs(f.My);
        var nt = Math.Max(f.N, 0);
        var ys = d - h / 2;
        if (nt > 0 && md < nt * ys)
        {
            var lever = (d - far) * (500_000 / 1.15);
            var plain = FlangedFlexure(flange, f.My >= 0, b, h, d, far, 0, concrete);
            var tension = nt * (h / 2 - far + md / nt) / lever;
            return plain with { As = Math.Max(tension, plain.AsMin), AsCompression = nt * (ys - md / nt) / lever, AsRequired = tension };
        }

        var ms = md - nt * ys;
        var flex = FlangedFlexure(flange, f.My >= 0, b, h, d, far, ms, concrete);
        if (nt == 0)
            return flex;
        // A mínima (17.3.5.2.1) vale para o total: não se soma à parte da tração.
        var total = flex.AsRequired + nt / (500_000 / 1.15);
        return flex with { As = Math.Max(total, flex.AsMin), AsRequired = total };
    }

    // As do ELU na face tracionada pelo momento de sinal dado (com a mínima); T e L com a mesa no positivo.
    private static double BeamSteel(List<(string Combination, SectionForces F)> stations, int sign, Flange? flange, double b, double h, double d,
        double edge, ConcreteDesignParameters concrete)
    {
        var md = Math.Abs(stations.Where(s => Math.Sign(s.F.My) == sign).Select(s => s.F.My).DefaultIfEmpty(0).MaxBy(Math.Abs));
        return FlangedFlexure(flange, sign > 0, b, h, d, edge, md, concrete).As;
    }

    private static List<(string Combination, SectionForces F)> ServiceStations(StructuralModel model, Member m, IDesignForces forces)
    {
        var available = forces.Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToHashSet();
        return [.. model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent && available.Contains(c.Name)).SelectMany(c => forces.Stations(m.Id, c.Name).Select(f => (c.Name, f)))];
    }

    private static MemberCheck ColumnCracking(string combination, SectionForces at, double stress, double width, double phi, ConcreteCriteria criteria)
    {
        var limit = criteria.CrackWidthLimit;
        return new MemberCheck("FISSURACAO", "Abertura de fissuras", Norm with { Item = "17.3.3.2 e Tabela 13.4" }, combination, at.X, width / limit,
            Step("FISSURACAO", "Abertura de fissuras na barra mais tracionada do pilar", "wk ≤ wk,lim", width / limit,
                Sym("N", at.N, "kN", "normal da combinação frequente (tração positiva)"), Sym("My", at.My, "kN·m", "momento em torno de y"), Sym("Mz", at.Mz, "kN·m", "momento em torno de z"),
                Sym("φ", phi, "m", "bitola das barras"), Sym("σs", stress, "kN/m²", "tensão no aço no estádio II (αe = 15)"), Sym("wk", width, "m", "abertura característica"),
                Sym("wk,lim", limit, "m", limit < BeamCracking.Limit(criteria.Exposure) ? "limite do critério, abaixo do da Tabela 13.4" : "limite da Tabela 13.4"))) { Forces = at };
    }

    // Abertura de fissuras da viga (17.3.3.2) na combinação frequente, nas duas faces: as barras adotadas, σs no estádio II (na T com a mesa comprimida, largura da mesa) e Acr até 7,5φ do eixo das
    // barras; limite da Tabela 13.4 pela classe de agressividade do critério.
    private static MemberCheck? BeamCrackCheck(Member m, double b, double h, Flange? flange, double d, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, StructuralModel model, IDesignForces forces, ConcreteCriteria criteria, double cross)
    {
        // Todas as frequentes: em cada face governa o maior momento de qualquer delas (a de vento pode passar da primeira).
        var available = forces.Combinations.Where(c => !c.Ultimate).Select(c => c.Name).ToHashSet();
        var service = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceFrequent && available.Contains(c.Name))
            .SelectMany(c => ServiceWithErection(model, m, forces, criteria, forces.Stations(m.Id, c.Name)).Select(f => (Combination: c.Name, F: f))).ToList();
        if (service.Count == 0)
            return null;
        var limit = criteria.CrackWidthLimit;
        var detail = SavedBeamDetail(model, m.Id, forces);
        MemberCheck? worst = null;
        foreach (var sign in new[] { 1, -1 })
        {
            var (frequent, at) = service.MaxBy(f => Pull(f.F, sign, h));
            var (ms, nt) = (sign * at.My, Math.Max(at.N, 0));
            var steel = BeamSteel(stations, sign, flange, b, h, d, edge, concrete);
            if (Pull(at, sign, h) <= 0 || steel <= 0)
                continue;
            var width = flange is not null && sign > 0 ? flange.Width : b;
            var place = new BarPlace(criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn), detail?.Stirrups.Diameter ?? criteria.StirrupDiameter, cross, criteria.Aggregate, sign < 0 ? criteria.VibratorGap : 0);
            // As barras adotadas. Onde a viga não detalha (e no apoio da viga-parede, com a armadura em faixas), as da BarChoice para a As do ELU
            // ou, se não atendem, as que atendem (CrackBars). Só reprova quando nem assim fecha.
            Detailing.ChosenBars chosen;
            var (least, source) = (0.0, "barras adotadas");
            if ((sign > 0 ? detail?.Bottom : detail?.DeepMiddle > 0 ? null : detail?.Top) is { } adopted)
                chosen = new(adopted.Count, adopted.Diameter, (adopted.Count - 1) / Detailing.BeamDetailing.PerLayer(adopted.Diameter, b, place.Cover, place.Stirrup, place.Aggregate, place.Vibrator) + 1);
            else
            {
                least = steel;
                try { chosen = Detailing.BarChoice.ForArea(steel, b, place.Cover, place.Stirrup, criteria.Aggregate, criteria.BarDiameters, criteria.MaxLayers, criteria.BeamFewestBars, place.Vibrator); }
                catch (ArgumentException) { chosen = new(2, criteria.BarDiameters.Max(), 1); }
                if (CrackWidth(chosen, ms, nt, width, b, h, place, concrete).Wk > limit && CrackBars(steel, ms, nt, width, b, h, place, criteria, concrete, limit) is { } better)
                    (chosen, source) = (better, "aumentada para a abertura de fissuras");
            }

            var (wk, sigma, rho, depth) = CrackWidth(chosen, ms, nt, width, b, h, place, concrete, least);
            var (phi, area) = (chosen.Diameter, Math.Max(least, chosen.Area));
            var u = wk / limit;
            if (sigma <= 0 || worst is not null && u <= worst.Utilization)
                continue;
            worst = new MemberCheck("FISSURACAO", "Abertura de fissuras", Norm with { Item = "17.3.3.2 e Tabela 13.4" }, frequent, at.X, u,
                Step("FISSURACAO", sign > 0 ? "Abertura de fissuras na face de baixo" : "Abertura de fissuras na face de cima", "wk ≤ wk,lim", u,
                    Sym("Mfreq", ms, "kN·m", "momento da combinação frequente"), Sym("Nfreq", nt, "kN", "tração na mesma seção"), Sym("As", steel * 1e4, "cm²", "armadura do ELU"),
                    Sym("As,adot", area * 1e4, "cm²", $"{chosen}, {source}"),
                    Sym("φ", phi, "m", "bitola das barras"), Sym("d", depth, "m", "altura útil até o centro delas, camada por camada"), Sym("σs", sigma, "kN/m²", "tensão no aço no estádio II (αe = 15)"),
                    Sym("ρr", rho, "", "taxa na área de envolvimento"), Sym("wk", wk, "m", "abertura característica"),
                    Sym("wk,lim", limit, "m", criteria.CrackWidthLimit < BeamCracking.Limit(criteria.Exposure) ? "limite do critério, abaixo do da Tabela 13.4" : "limite da Tabela 13.4"))) { Forces = at };
        }

        return worst;
    }

    // Onde as barras de uma face ficam: cobrimento, estribo, o que descem para passar pelas da viga que cruza, brita e folga do vibrador.
    internal readonly record struct BarPlace(double Cover, double Stirrup, double Cross, double Aggregate, double Vibrator);

    // Quanto a seção puxa a face: momento dela mais a tração com braço de uns 0,45·h, para achar a que mais abre fissura.
    private static double Pull(SectionForces f, int sign, double h) => sign * f.My + Math.Max(f.N, 0) * 0.45 * h;

    // wk (17.3.3.2) com as barras dadas: σs no estádio II com a tração da seção e o centro delas, camada por camada, e Acr da face até 7,5φ além da última camada.
    private static (double Wk, double Stress, double Rho, double D) CrackWidth(Detailing.ChosenBars bars, double ms, double nt, double width, double b, double h, BarPlace at, ConcreteDesignParameters concrete, double least = 0)
    {
        var (phi, area) = (bars.Diameter, Math.Max(bars.Area, least));
        var d = h - at.Cross - Detailing.BeamDetailing.FaceEdge(new(bars.Count, phi), b, at.Cover, at.Stirrup, at.Aggregate, at.Vibrator);
        var above = (bars.Count - 1) / Detailing.BeamDetailing.PerLayer(phi, b, at.Cover, at.Stirrup, at.Aggregate, at.Vibrator) * Detailing.BeamDetailing.LayerPitch(phi, at.Aggregate);
        var rho = area / (b * Math.Min(at.Cover + at.Stirrup + at.Cross + phi / 2 + above + 7.5 * phi, h / 2));
        // Fora do núcleo entre as duas armaduras, a tração vai ao eixo das barras e alivia o momento; dentro dele, as duas faces dividem a força pelo braço.
        var arm = d - h / 2;
        var sigma = ms > nt * arm ? BeamCracking.SteelStress(width, d, area, ms - nt * arm) + nt / area : Math.Max(0, nt / 2 + ms / (2 * arm)) / area;
        return (BeamCracking.Width(phi, sigma, rho, concrete).Wk, sigma, rho, d);
    }

    /// <summary>
    /// Menor armadura (área, depois menor bitola) das bitolas do critério que atende wk ≤ limite no momento frequente,
    /// a partir da As do ELU, até 2 camadas e o dobro da As; nula se nenhuma atende. Como o projetista faz quando passa
    /// pouco do limite: desce a bitola ou aumenta a área.
    /// </summary>
    internal static Detailing.ChosenBars? CrackBars(double steel, double ms, double nt, double width, double b, double h, BarPlace at,
        ConcreteCriteria criteria, ConcreteDesignParameters concrete, double limit)
    {
        var free = b - 2 * (at.Cover + at.Stirrup);
        return criteria.BarDiameters.SelectMany(phi =>
            {
                var perLayer = Detailing.BarChoice.PerLayer(free, phi, at.Aggregate, at.Vibrator);
                var a = Math.PI * phi * phi / 4;
                var first = Math.Max(2, (int)Math.Ceiling(steel / a - 1e-9));
                return perLayer < 2 ? [] : Enumerable.Range(first, Math.Max(0, Math.Min(2 * perLayer, (int)Math.Floor(2 * steel / a)) - first + 1))
                    .Select(n => new Detailing.ChosenBars(n, phi, (int)Math.Ceiling((double)n / perLayer)));
            })
            .Where(c => CrackWidth(c, ms, nt, width, b, h, at, concrete).Wk <= limit)
            .OrderBy(c => c.Layers > (criteria.MaxLayers ?? 2)).ThenBy(c => criteria.BeamFewestBars ? c.Count : 0).ThenBy(c => c.Area).ThenBy(c => c.Diameter).FirstOrDefault();
    }

    // Taxa máxima do escritório, abaixo dos 4 % da norma: sobra para a emenda e para concretar.
    private static MemberCheck ProjectSteelRatio(double steel, double ac, double ratio, string combination, double x, SectionForces? at) =>
        new("TAXA_PROJETO", "Taxa de armadura do projeto", Norm with { Item = "critério do projeto" }, combination, x, steel / (ratio * ac),
            Step("TAXA_PROJETO", "Armadura contra a taxa máxima do critério", "As/Ac ≤ ρmáx,projeto", steel / (ratio * ac),
                Sym("As", steel * 1e4, "cm²", "armadura necessária"), Sym("ρ", steel / ac * 100, "%", "taxa"), Sym("ρmáx,projeto", ratio * 100, "%", "limite do critério"))) { Forces = at };

    private static bool IsRole(StructuralModel model, Member o, MemberRole role) => IsConcrete(o.Material) && model.EffectiveDesign(o).Role == role;

    // Vão de viga-parede: as barras alinhadas de um apoio ao outro, com a posição do começo e o sentido de cada uma.
    // StartNext e EndNext: a viga do vão vizinho no apoio, só quando ele também é viga-parede de mesma seção, e o vão dele.
    private sealed record DeepSpan(IReadOnlyList<(Member Member, double From, bool Along)> Pieces, double Length, Node Start, Node End, bool StartContinues, bool EndContinues,
        (Member Member, double Length)? StartNext, (Member Member, double Length)? EndNext)
    {
        public int ContinuousEnds => (StartContinues ? 1 : 0) + (EndContinues ? 1 : 0);

        // shortcut: o vão dividido em barras sai sem as automáticas, porque o tirante se emendaria no meio dele; juntar as barras do vão se aparecer.
        public bool Detailed => Pieces.Count == 1;
    }

    private sealed record DeepCase(string Combination, DeepBeamResult Governing, DeepBeamResult? Other, double Width, double Utilization)
    {
        public double As => Math.Max(Governing.As, Other?.As ?? 0);
        public double Tie => Math.Max(Governing.Tie, Other?.Tie ?? 0);
        public double TopAs => Math.Max(Governing.TopAs, Other?.TopAs ?? 0);
    }

    /// <summary>
    /// Bielas e tirantes do vão em cada combinação, nos dois apoios. Na ponta em que a viga continua, o positivo e a reação da
    /// outra ponta sobem pelo que o negativo perde com a deformação por cortante, que a análise não tem
    /// (<see cref="Beams.DeepBeam.NegativeKept"/>); o negativo cai só onde o vão vizinho também é viga-parede, por
    /// <see cref="Beams.DeepBeam.NegativeDesign"/> e na parte que os dois lados do apoio têm em comum: o do balanço e o que vai para o
    /// pilar não dependem da rigidez da viga. A inclinação mínima da biela só reprova no apoio de
    /// maior reação: com a carga perto dele, a outra biela é abatida, e a cortante de lá desce por estribos.
    /// </summary>
    private static List<DeepCase> DeepCases(DeepSpan span, double b, double h, ConcreteDesignParameters concrete, double startWidth, double endWidth,
        Func<Member, IEnumerable<(string Combination, SectionForces F)>> stations)
    {
        var points = span.Pieces.SelectMany(p => stations(p.Member).Select(s => (s.Combination, X: p.From + (p.Along ? s.F.X : p.Member.Length - s.F.X), s.F.My, Vz: Math.Abs(s.F.Vz))));
        var cases = new List<DeepCase>();
        foreach (var group in points.GroupBy(p => p.Combination))
        {
            var list = group.OrderBy(p => p.X).ToList();
            (double Hogging, double Reaction) At(double x)
            {
                var here = list.Where(p => Math.Abs(p.X - x) < 1e-6).ToList();
                return (Math.Max(0, -here.Min(p => p.My)), here.Max(p => p.Vz));
            }

            var (start, end) = (At(list[0].X), At(list[^1].X));
            var lost = 1 - Beams.DeepBeam.NegativeKept(span.Length, h);
            var (lostStart, lostEnd) = (span.StartContinues ? lost * start.Hogging : 0, span.EndContinues ? lost * end.Hogging : 0);
            double Shared((Member Member, double Length)? next, Node n, double hogging) => next is not { } o ? 0
                : (1 - Math.Max(Beams.DeepBeam.NegativeDesign(span.Length, h), Beams.DeepBeam.NegativeDesign(o.Length, h))) * Math.Min(hogging, Math.Max(0,
                    -stations(o.Member).Where(s => s.Combination == group.Key && Math.Abs(s.F.X - (o.Member.Start.Id == n.Id ? 0 : o.Member.Length)) < 1e-6)
                        .Select(s => s.F.My).DefaultIfEmpty(0).Min()));
            var positive = Math.Max(0, list.Max(p => p.My + lostStart * (1 - p.X / span.Length) + lostEnd * p.X / span.Length));
            start.Reaction += Math.Max(0, (lostEnd - lostStart) / span.Length);
            end.Reaction += Math.Max(0, (lostStart - lostEnd) / span.Length);
            start.Hogging -= Shared(span.StartNext, span.Start, start.Hogging);
            end.Hogging -= Shared(span.EndNext, span.End, end.Hogging);
            DeepBeamResult? Support((double Hogging, double Reaction) at, double width) => at.Reaction <= 1e-6 || positive + at.Hogging <= 1e-6 ? null
                : Beams.DeepBeam.Design(span.Length, h, b, positive, at.Reaction, width, concrete, at.Hogging, span.ContinuousEnds);
            var (one, two) = ((R: Support(start, startWidth), W: startWidth, Inner: span.StartContinues), (R: Support(end, endWidth), W: endWidth, Inner: span.EndContinues));
            var (main, other) = one.R is null || two.R is not null && end.Reaction > start.Reaction ? (two, one) : (one, two);
            if (main.R is not { } r)
                continue;
            var d = r.EffectiveHeight - r.TieZone / 2;
            // No apoio interno as bielas dos dois vãos se apertam: só a tensão vertical (Araújo, v. 4, p. 109, Eq. 4.3.20).
            static double Stress(DeepBeamResult x, bool inner) => (inner ? x.NodeStress : Math.Max(x.NodeStress, x.StrutStress)) / x.Fcd3;
            var u = new[] { 2 * Math.Max(positive, Math.Max(start.Hogging, end.Hogging)) / (b * r.Fcd1) / (d * d), 0.57 / Math.Max(r.TanTheta, 1e-9), Stress(r, main.Inner), other.R is { } o ? Stress(o, other.Inner) : 0 }.Max();
            cases.Add(new(group.Key, r, other.R, main.W, u));
        }

        return cases;
    }

    /// <summary>
    /// Viga-parede (ℓ/h &lt; 2 na biapoiada e &lt; 3 na contínua, 22.4.1) pelo modelo de bielas e tirantes de
    /// <see cref="Beams.DeepBeam.Design"/>, na combinação última que governa: banzo comprimido com fcd1, biela entre 0,57 e 2 (22.3.1)
    /// e, nos apoios, tensão vertical e, na ponta da viga, a da biela contra fcd3 (22.4.3). A flexão e a cortante de viga esbelta não valem e ficam
    /// de fora. A largura do apoio é a do pilar na direção do vão, e no apoio interno só a parte deste lado do nó; sem pilar,
    /// a espessura da viga, com nota. O detalhamento da biapoiada leva o tirante inteiro aos apoios e a malha de 0,075 % de b por
    /// face, e o da contínua também a armadura do apoio por faixas da altura; o tirante em 0,15·h, a ancoragem sem gancho vertical e as
    /// barras do vão dividido ficam a fazer: pendência VIGA_PAREDE_DETALHAMENTO.
    /// </summary>
    private static MemberCheckResult DeepBeamChecks(StructuralModel model, Member m, DeepSpan span, double b, double h, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations, IDesignForces forces, ConcreteCriteria criteria)
    {
        var notes = new List<CriteriaIssue>();
        var bare = false;
        double Width(Member piece, Node n, bool continues)
        {
            var width = continues ? ColumnFace(model, piece, n) : ColumnSupport(model, piece, n, forces) is var s ? s.Outer + s.Inner : 0;
            if (width > 1e-9)
                return width;
            bare = true;
            return continues ? b / 2 : b;
        }

        var (startWidth, endWidth) = (Width(span.Pieces[0].Member, span.Start, span.StartContinues), Width(span.Pieces[^1].Member, span.End, span.EndContinues));
        if (bare)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PAREDE_APOIO",
                $"Apoio sem pilar de concreto: a tensão no apoio (22.4.3) foi conferida com largura igual à espessura, {b * 100:0.#} cm."));

        var combinations = stations.Select(s => s.Combination).Distinct().ToList();
        var cases = DeepCases(span, b, h, concrete, startWidth, endWidth, o => o.Id == m.Id ? stations
            : UltimateStations(model, o, forces, combinations, criteria).Lists.SelectMany(l => l.Stations.Select(f => (l.Combination, f))));
        if (cases.Count == 0)
        {
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PAREDE",
                "Viga-parede sem momento nas combinações últimas: o modelo de bielas e tirantes não se aplica, nada a verificar."));
            return new MemberCheckResult(m.Id, null, [], notes);
        }

        var w = cases.MaxBy(c => c.Utilization)!;
        var tie = cases.MaxBy(c => c.As)!; // os maiores de todas, que podem não ser os da combinação que governa as bielas
        var top = cases.Max(c => c.TopAs);
        var share = span.ContinuousEnds > 0 ? Beams.DeepBeam.TopShare(span.Length, h) : 1;
        var zone = Math.Min(h, span.Length);
        const string byHand = "Distribua-o em 0,15·h (22.4.4.1) e ancore-o com laços horizontais ou grampos (22.4.4.2).";
        const string hung = " A conta supõe a carga na face de cima: a que chega embaixo pede também estribos de suspensão para a carga toda (22.4.4.3), que não são calculados.";
        var flat = cases.Any(c => c.Other is { TanTheta: < 0.57 - 1e-12 }) ? " No apoio de menor reação a biela fica abaixo de tg θ = 0,57 (22.3.1): leve a cortante de lá em estribos, que também não são calculados." : "";
        notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PAREDE_DETALHAMENTO", (span.Detailed
            ? "Viga-parede (22.4) dimensionada por bielas e tirantes: as barras saem com o tirante inteiro até os apoios e a malha mínima de 0,075 % de b por face, mas o tirante fica em camadas junto da face de baixo, com gancho em pé. " + byHand
                + (top <= 0 || span.ContinuousEnds == 0 ? "" : $" Dos {top * 1e4:0.0} cm² dos apoios, {share * top * 1e4:0.0} saem em cima e {(1 - share) * top * 1e4:0.0} nas laterais, de 0,2 a 0,8 de {zone:0.##} m (22.4.4.1).")
            : "Viga-parede (22.4) dimensionada por bielas e tirantes; as barras do vão dividido em várias barras não saem automáticas. Embaixo, {tie.As * 1e4:0.0} cm² corridos de apoio a apoio, em {0.15 * zone * 100:0} cm de altura."
                + (top <= 0 ? "" : span.ContinuousEnds == 0 ? $" Em cima, nos apoios, {top * 1e4:0.0} cm²."
                    : $" Nos apoios, {top * 1e4:0.0} cm² (22.4.4.1): {share * top * 1e4:0.0} nos {0.2 * zone * 100:0} cm de cima e {(1 - share) * top * 1e4:0.0} nos {0.6 * zone * 100:0} cm do meio, metade em todo o vão e o resto até {0.4 * zone * 100:0} cm das faces do apoio (Araújo, v. 4).")
                + $" Nas duas faces, malha de {Beams.DeepBeam.MeshMinimumPerFace(b) * 1e4:0.00} cm²/m nas duas direções. Ancore o tirante com laços horizontais ou grampos (22.4.4.2).") + flat + hung));

        var res = w.Governing;
        List<Reacao.Codes.Trail.TrailSymbol> symbols = [
            Sym("ℓ", span.Length, "m", "vão"), Sym("h", res.EffectiveHeight, "m", "altura considerada (até o vão)"),
            Sym("u", res.TieZone, "m", "faixa do tirante, 0,15·h"), Sym("a", res.Lever, "m", "braço da carga, (Md + |Md−|)/R"),
            Sym("y", res.Compression, "m", "altura do banzo comprimido"), Sym("z", res.Arm, "m", "braço entre tirante e banzo"),
            Sym("tg θ", res.TanTheta, "", "inclinação da biela"), Sym("FSd", tie.Tie, "kN", "força no tirante"),
            Sym("As", tie.As, "m²", "armadura do tirante, FSd/fyd"), Sym("c", w.Width, "m", "largura do apoio"),
            Sym("σapoio", res.NodeStress, "kPa", "tensão vertical no apoio"), Sym("σbiela", res.StrutStress, "kPa", "tensão na biela junto ao apoio"),
            Sym("fcd1", res.Fcd1, "kPa", "bielas prismáticas"), Sym("fcd3", res.Fcd3, "kPa", "nó CCT"),
            Sym("As,malha", Beams.DeepBeam.MeshMinimumPerFace(b), "m²/m", "mínima por face, horizontal e vertical")];
        if (top > 0)
            symbols.Add(Sym("As,sup", share * top, "m²", span.ContinuousEnds > 0 ? "nos apoios, nos 20 % de cima da altura" : "nos apoios, na face de cima"));
        if (top > 0 && share < 1)
            symbols.Add(Sym("As,meio", (1 - share) * top, "m²", "nos apoios, nos 60 % do meio da altura"));
        var check = new MemberCheck("VIGA_PAREDE", "Viga-parede por bielas e tirantes", Norm with { Item = "22.3 e 22.4" }, w.Combination,
            stations.Where(s => s.Combination == w.Combination).MaxBy(s => s.F.My).F.X, w.Utilization,
            Step("VIGA_PAREDE", "Banzo, biela e apoio", "y ≤ d; 0,57 ≤ tg θ ≤ 2; R/(b·c) ≤ fcd3; σbiela ≤ fcd3", w.Utilization, [.. symbols]))
        { Forces = stations.Where(s => s.Combination == w.Combination).MaxBy(s => s.F.My).F };
        List<MemberCheck> checks = [check];
        // A cortante da viga-parede desce pelas bielas, e a torção soma compressão a elas: 17.7.2.2 com a VRd2 da alma.
        var a90 = Torsion(m, b, h, null, edge, 0, BeamShear.ModelI(b, h - edge, 0, concrete).VRd2, concrete, stations, model, forces, criteria, checks, notes);
        notes.AddRange(Suspension(model, m, h, forces, checks, legs => DeepHoops(b, legs, concrete) + legs * a90));
        return new MemberCheckResult(m.Id, null, checks, notes);
    }

    // Estribos da viga-parede: a malha vertical, com um ramo em cada face, e a mínima da viga (17.4.1.1.1). A cortante desce pelas bielas.
    private static double DeepHoops(double b, int legs, ConcreteDesignParameters concrete) =>
        Math.Max(legs * Beams.DeepBeam.MeshMinimumPerFace(b), 0.2 * concrete.Fctm / 500_000 * b);

    // Viga-parede (22.4): ℓ/h < 2 na biapoiada e < 3 na contínua; balanço com ℓ ≤ d é consolo (22.5). A flexão e a cortante
    // de viga esbelta dão armadura a menos nelas: o vão achado vai para DeepBeamChecks. Ele segue pelas barras alinhadas até um
    // apoio ou pilar; o pilar que só nasce no nó carrega a viga, e não encerra o vão. shortcut: nó sobre parede de cascas ou sobre viga transversal não encerra o vão de quem continua.
    private static (CriteriaIssue? Issue, DeepSpan? Span) DeepBeam(StructuralModel model, Member m, double h, double d, bool neighbours = true)
    {
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var span = m.Length;
        // Free: ponta solta; Continues: a viga segue além do apoio; Run: o que a corrida somou além da barra; Indirect: o que
        // somou até o primeiro nó cruzado por viga transversal pelo menos tão alta (apoio indireto possível, que não encerra o vão).
        // Path: as barras somadas, com o nó de cada uma mais perto de m; End: onde a corrida parou.
        (bool Free, bool Continues, double Run, double? Indirect, bool BeamTip, List<(Member Member, Node Near)> Path, Node End, Member? Next) Follow(Member at, Node n)
        {
            var path = new List<(Member, Node)>();
            double run = 0;
            double? indirect = null;
            for (var seen = new HashSet<int> { at.Id }; ;)
            {
                var here = model.Members.Where(o => o.Id != at.Id && (o.Start.Id == n.Id || o.End.Id == n.Id)).ToList();
                var dir = Along(at, n);
                var next = here.FirstOrDefault(o => IsConcrete(o.Material) && Vector3.Dot(Along(o, n), dir) < -0.98);
                // Parede de cascas embaixo do nó apoia a viga como um pilar.
                if (supported.Contains(n.Id) || here.Any(o => (IsRole(model, o, MemberRole.Column) || Math.Abs(Along(o, n).Z) > 0.7) && Holds(model, o, n)) || WallBelow(model, n))
                    return (false, next is not null, run, indirect, false, path, n, next);
                // Ponta sem pilar: solta, ou só com a viga de borda que morre nela (balanço que carrega a viga da ponta, como na
                // sacada); viga que atravessa o nó é apoio indireto e encerra o vão.
                // BeamTip: ponta sem pilar só com vigas transversais (ex.: balanço com a viga de borda atravessando a ponta):
                // não se sabe quem apoia quem.
                if (next is null || !seen.Add(next.Id))
                {
                    var free = here.Count == 0 || next is null && here.Count == 1 && Math.Abs(Vector3.Dot(Along(here[0], n), dir)) < 0.98;
                    return (free, false, run, indirect, !free && next is null, path, n, null);
                }
                // Só viga transversal que atravessa o nó e não é mais baixa: a que morre nele, ou a mais baixa, é apoiada por esta.
                var cross = here.Where(o => o.Id != next.Id && IsConcrete(o.Material) && Math.Abs(Vector3.Dot(Along(o, n), dir)) < 0.98
                    && WebOf(o) is { } web && web.H >= h - 1e-6).ToList();
                if (indirect is null && cross.Any(o => cross.Any(q => Vector3.Dot(Along(o, n), Along(q, n)) < -0.98)))
                    indirect = run;
                path.Add((next, n));
                span += next.Length;
                run += next.Length;
                (at, n) = (next, next.Start.Id == n.Id ? next.End : next.Start);
            }
        }

        var (a, b) = (Follow(m, m.Start), Follow(m, m.End));
        var ratio = span / h;
        // Ponta que não sai do pilar (viga de borda fora do eixo dele, ligada por um trecho curto): não há balanço nem consolo.
        if (a.Free != b.Free && a.Path.Count + b.Path.Count == 0 && m.Length <= ColumnFace(model, m, a.Free ? m.End : m.Start) + 1e-6)
            return (null, null);
        if (a.Free || b.Free)
            return (a.Free && b.Free || span > d ? null
                : new CriteriaIssue(CriteriaIssueKind.Error, "VIGA_PAREDE",
                    $"Balanço de {span:0.##} m com altura útil de {d:0.##} m: é consolo (22.5), e a conta de viga esbelta não vale (barra não verificada). Use o cálculo de consolo do módulo Concreto."), null);
        var limit = a.Continues || b.Continues ? 3 : 2;
        // Ponta apoiada só em viga transversal: se esta viga (em balanço) carrega a transversal, a conta de viga vale; se a
        // transversal a apoia, é viga-parede. Pendência para conferir em vez de barra não verificada (achado da casa do Eberick).
        if ((a.BeamTip || b.BeamTip) && ratio < limit - 1e-9)
            return (new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PAREDE_APOIO_INDIRETO",
                $"Ponta sem pilar apoiada só em viga transversal: vão de {span:0.##} m com altura de {h:0.##} m (ℓ/h = {ratio:0.##}, abaixo de {limit}). Se a transversal apoia esta viga, ela é viga-parede (22.4) e a conta de viga esbelta não vale; se esta viga carrega a transversal (balanço), vale. Confira quem apoia quem."), null);
        if (ratio >= limit - 1e-9) // 1,2/0,4 dá 2,9999...: ℓ/h igual ao limite não é viga-parede
        {
            // Medido até as vigas transversais, o vão pode cair abaixo de ℓ/h = 3: se elas apoiam esta viga, ela é viga-parede.
            var shortSpan = m.Length + (a.Indirect ?? a.Run) + (b.Indirect ?? b.Run);
            return (a.Indirect is not null || b.Indirect is not null) && shortSpan / h < 3
                ? (new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PAREDE_APOIO_INDIRETO",
                    $"Entre as vigas transversais o trecho tem {shortSpan:0.##} m com altura de {h:0.##} m (ℓ/h = {shortSpan / h:0.##}, abaixo de 3): se elas apoiam esta viga, ela é viga-parede (22.4) e a conta de viga esbelta não vale. Confira quem apoia quem."), null)
                : (null, null);
        }
        // Viga transversal que atravessa o vão pode apoiá-lo, e a mudança de seção muda o modelo: aí sai não verificada.
        var pieces = a.Path.AsEnumerable().Reverse().Select(p => (p.Member, Along: p.Member.End.Id == p.Near.Id)).Append((Member: m, Along: true))
            .Concat(b.Path.Select(p => (p.Member, Along: p.Member.Start.Id == p.Near.Id))).ToList();
        if (a.Indirect is null && b.Indirect is null
            && pieces.All(p => WebOf(p.Member) is { } web && WebOf(m) is { } own && Math.Abs(web.B - own.B) < 1e-6 && Math.Abs(web.H - own.H) < 1e-6))
        {
            var at = 0.0;
            (Member, double)? Beyond(Member? next) => neighbours && next is not null && WebOf(next) is { } web && WebOf(m) is { } own
                && Math.Abs(web.B - own.B) < 1e-6 && Math.Abs(web.H - own.H) < 1e-6 && DeepBeam(model, next, h, d, false).Span is { } s ? (next, s.Length) : null;
            return (null, new([.. pieces.Select(p => (p.Member, (at += p.Member.Length) - p.Member.Length, p.Along))], span, a.End, b.End, a.Continues, b.Continues, Beyond(a.Next), Beyond(b.Next)));
        }

        return (new CriteriaIssue(CriteriaIssueKind.Error, "VIGA_PAREDE",
            $"Vão de {span:0.##} m com altura de {h:0.##} m: ℓ/h = {ratio:0.##}, abaixo de {limit}, é viga-parede (22.4). A flexão e a cortante de viga esbelta dão armadura a menos, e o modelo de bielas e tirantes não cobre o vão que muda de seção ou que uma viga transversal da mesma altura atravessa (barra não verificada)."), null);
    }

    /// <summary>
    /// Pilar (ou barra em pé) que segura a viga no nó: desce dele, ou o nó tem apoio ou solo. O que só nasce na viga a carrega.
    /// shortcut: o pendural, que segura a viga por cima, conta como pilar que nasce; ler o sinal da normal se aparecer viga pendurada.
    /// </summary>
    internal static bool Holds(StructuralModel model, Member column, Node n) =>
        Math.Min(column.Start.Z, column.End.Z) < n.Z - 1e-3 || model.GetSupport(n.Id) is not null || OnSoil(model, n);

    /// <summary>Nó sobre viga ou casca em base elástica: quem o segura é o solo.</summary>
    public static bool OnSoil(StructuralModel model, Node n) =>
        model.Members.Any(o => o.Foundation is { IsActive: true } && (o.Start.Id == n.Id || o.End.Id == n.Id))
        || model.Shells.Any(e => e.FoundationModulus > 0 && e.Nodes.Any(x => x.Id == n.Id));

    /// <summary>Casca de parede (elemento com nó abaixo deste, no mesmo plano vertical) ou placa vertical cujo topo passa pelo nó.</summary>
    public static bool WallBelow(StructuralModel model, Node n)
    {
        const double tol = 0.01;
        if (model.Shells.Any(e => e.Nodes.Any(x => x.Id == n.Id) && e.Nodes.Any(x => x.Z < n.Z - tol)))
            return true;
        return model.Plates.Any(p => p.Outline.Max(v => v.Z) is var top && Math.Abs(top - n.Z) < tol && p.Outline.Min(v => v.Z) < top - tol
            && p.Outline.Min(v => v.X) - tol <= n.X && n.X <= p.Outline.Max(v => v.X) + tol
            && p.Outline.Min(v => v.Y) - tol <= n.Y && n.Y <= p.Outline.Max(v => v.Y) + tol
            && OnPlane(p.Outline, n, tol));

        static bool OnPlane(IReadOnlyList<Vector3> o, Node n, double tol)
        {
            var normal = Vector3.Zero;
            for (var i = 0; i < o.Count; i++)
                normal += Vector3.Cross(o[i], o[(i + 1) % o.Count]);
            if (normal.Length < 1e-9)
                return false;
            return Math.Abs(Vector3.Dot(normal * (1 / normal.Length), new Vector3(n.X, n.Y, n.Z) - o[0])) < tol;
        }
    }

    private static Vector3 Along(Member o, Node from)
    {
        var (a, b) = o.Start.Id == from.Id ? (o.Start, o.End) : (o.End, o.Start);
        return new Vector3(b.X - a.X, b.Y - a.Y, b.Z - a.Z).Normalized(); // de nó a nó: com trecho rígido, maior que o.Length
    }

    /// <summary>
    /// Laje apoiada na viga com malha grossa: a carga da casca junto ao pilar desce direto no nó, e a viga perde esforço
    /// (prédio de 16 pavimentos da UFRJ, contra a malha de 0,25 m: malha de 0,5 m, −3 % no momento e −9 % na cortante da
    /// ponta; 1 m, −20 % e −39 %). A malha de quadriláteros da laje-objeto refina sozinha junto aos pilares e não precisa
    /// de aviso (Reacao.Solver.Tests.SlabBeamShearMeshTests). A de triângulos (contorno torto) ganha anéis de nós em volta dos
    /// pilares e nós ao longo das vigas, e fecha a 5 % da cortante até 0,5 m: pendência acima disso. As cascas lançadas à mão
    /// não refinam: pendência quando o elemento ao longo da viga passa de 0,25 m, que fica a 3 % da cortante. shortcut: a
    /// laje-objeto só conta com uma borda colinear à viga; trocar por uma medida pela reação da casca se aparecer viga
    /// dentro de laje de contorno torto.
    /// </summary>
    internal static IEnumerable<CriteriaIssue> CoarseSlabMesh(StructuralModel model, Member m)
    {
        // Quadriláteros refinados junto aos pilares: cortante a menos de 5% com até 2 m, mas o momento no apoio fica 7% abaixo
        // com 2 m e a 3% com 1 m (Reacao.Solver.Tests.SlabBeamShearMeshTests).
        const double fine = 0.25, triangles = 0.5, quads = 1.0;
        var (a, b) = (m.StartPoint, m.EndPoint);
        var dir = (b - a).Normalized();
        static double ToSegment(Vector3 x, Vector3 p, Vector3 q)
        {
            var pq = q - p;
            var t = Math.Clamp(Vector3.Dot(x - p, pq) / Vector3.Dot(pq, pq), 0, 1);
            return (x - (p + pq * t)).Length;
        }

        var coarse = model.Plates.Where(p => p.Kind == PlateKind.Slab && p.MeshSize > (Reacao.Core.Preprocessing.AnalysisModel.RefinesAtColumns(p) ? quads : triangles) + 1e-9
            // Faixas sem capa (alveolar, steel deck) não viram cascas: a carga vai às vigas pelas faixas.
            && !(p.System is { Type: SlabType.HollowCore or SlabType.SteelDeck } strips && !(strips.Topping > 0))).FirstOrDefault(p =>
            Enumerable.Range(0, p.Outline.Count).Any(e =>
            {
                var (p0, p1) = (p.Outline[e], p.Outline[(e + 1) % p.Outline.Count]);
                return Math.Abs(Vector3.Dot((p1 - p0).Normalized(), dir)) > 0.999 && ToSegment((a + b) * 0.5, p0, p1) < 0.01;
            }));
        if (coarse is not null)
        {
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "MALHA_LAJE_GROSSA",
                Reacao.Core.Preprocessing.AnalysisModel.RefinesAtColumns(coarse)
                    ? $"A laje {coarse.Id} apoiada nesta viga tem malha de {coarse.MeshSize:0.##} m, acima de {quads:0.##} m: a cortante da viga fecha, mas o momento nos apoios pode ficar uns 7% abaixo do real. Refine a malha da laje para {quads:0.##} m ou menos."
                    : $"A laje {coarse.Id} apoiada nesta viga tem malha de triângulos de {coarse.MeshSize:0.##} m, acima de {triangles:0.##} m: mesmo com os nós a mais junto aos pilares, parte da carga da laje desce direto no pilar, e o momento e a cortante da viga podem estar abaixo do real. Refine a malha da laje ou deixe o contorno em esquadro.");
            yield break;
        }

        // Cascas de laje lançadas à mão (não as da malha das placas) com um lado sobre a viga saindo de uma ponta dela.
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        bool Flat(ShellElement s) => Math.Abs(Vector3.Cross(P(s.Nodes[1]) - P(s.Nodes[0]), P(s.Nodes[2]) - P(s.Nodes[0])).Normalized().Z) > 0.7;
        bool AtEnd(Vector3 x) => (x - a).Length < 0.01 || (x - b).Length < 0.01;
        var longest = model.Shells.Where(s => s.Id < Reacao.Core.Preprocessing.AnalysisModel.PlateShellBlock && Flat(s))
            .SelectMany(s => s.Nodes.Select((n, i) => (P: P(n), Q: P(s.Nodes[(i + 1) % s.Nodes.Count]))))
            .Where(e => ToSegment(e.P, a, b) < 0.01 && ToSegment(e.Q, a, b) < 0.01 && (AtEnd(e.P) || AtEnd(e.Q)))
            .Select(e => (e.Q - e.P).Length)
            .DefaultIfEmpty(0)
            .Max();
        if (longest > fine + 1e-9)
        {
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "MALHA_LAJE_GROSSA",
                $"As cascas lançadas sobre esta viga têm lado de {longest:0.##} m ao longo dela, acima de {fine:0.##} m, e não refinam junto aos pilares: parte da carga desce direto no pilar, e o momento e a cortante da viga podem estar abaixo do real. Refine as cascas junto aos pilares ou lance a laje como laje.");
        }
    }

    /// <summary>
    /// Viga paralela às vigotas biapoiadas (<see cref="SlabSystem.PinnedRibs"/>, ADR 00200): a capa do cálculo não tem flexão e leva a
    /// ela só a faixa vizinha. O cálculo soma a ela a faixa de <see cref="Reacao.Core.Preprocessing.JoistEdgeShare"/>, com a nota FAIXA_DA_VIGOTA; na laje em que
    /// isso não é feito (fora do retângulo, sem viga na ponta das vigotas), a pendência diz a faixa a somar.
    /// </summary>
    private static IEnumerable<CriteriaIssue> BesidePinnedRibs(StructuralModel model, Member m)
    {
        var (dir, middle) = ((m.EndPoint - m.StartPoint).Normalized(), (m.StartPoint + m.EndPoint) * 0.5);
        var strips = new List<(int Plate, double Width)>();
        var pinned = model.Plates.Where(p => p.Kind == PlateKind.Slab && p.System is { PinnedRibs: true, TwoWay: false }).ToList();
        if (pinned.Count == 0)
            yield break;
        var carried = Reacao.Core.Preprocessing.JoistEdgeShare.Of(model).Where(s => s.Member == m.Id && s.Width > 0).ToList();
        if (carried.Count > 0)
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "FAIXA_DA_VIGOTA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
                $"As vigotas da laje {string.Join(" e da ", carried.Select(s => s.Plate).Distinct())} correm paralelas a esta viga. O cálculo já soma a ela a carga de uma faixa de {carried.GroupBy(s => s.Plate).Sum(g => g.Max(s => s.Width)):0.00} m, que a capa leva, e a tira das vigas em que as vigotas se apoiam."));
        foreach (var p in pinned.Where(p => carried.All(s => s.Plate != p.Id)))
        {
            var ribs = (p.System!.Direction ?? (p.Outline[1] - p.Outline[0])).Normalized();
            if (Math.Abs(Vector3.Dot(ribs, dir)) < 0.999 || !p.Outline.Select((a, i) => (A: a, B: p.Outline[(i + 1) % p.Outline.Count]))
                    .Any(e => Math.Abs(Vector3.Dot((e.B - e.A).Normalized(), dir)) > 0.999 && PointToSegment(middle, e.A, e.B) < 0.01))
                continue;
            double Extent(Vector3 axis) => p.Outline.Max(o => Vector3.Dot(o, axis)) - p.Outline.Min(o => Vector3.Dot(o, axis));
            var (span, width) = (Extent(ribs), Extent(Vector3.Cross(PlaneGeometry.Normal(p.Outline), ribs)));
            strips.Add((p.Id, Reacao.Core.Preprocessing.JoistEdgeShare.Width(width, span)));
        }

        if (strips.Count == 0)
            yield break;
        yield return new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_PARALELA_VIGOTA", string.Create(CultureInfo.GetCultureInfo("pt-BR"),
            $"As vigotas biapoiadas da laje {string.Join(" e da ", strips.Select(s => s.Plate))} correm paralelas a esta viga, e o cálculo leva quase toda a carga às vigas em que elas se apoiam. A capa também apoia nesta viga: a parte dela é a carga de uma faixa de cerca de {strips.Sum(s => s.Width):0.00} m de laje. Se esta viga estiver perto do limite, some essa faixa como carga em linha."));
    }

    /// <summary>
    /// Largura mínima de 12 cm (13.2.2) e instabilidade lateral pelo critério aproximado de 15.10 (b ≥ ℓ0/50 e b ≥ βfl·h,
    /// βfl = 0,40 na seção retangular, Tabela 15.1), com ℓ0 = vão inteiro quando nenhuma laje do modelo tem borda ao longo
    /// da viga nem casca lançada sobre ela: a face comprimida pode estar solta. Viga T ou L do catálogo tem a mesa e fica de
    /// fora. Pendências, porque o travamento real (laje fora do modelo, escoras) o programa não vê.
    /// </summary>
    private static IEnumerable<CriteriaIssue> BeamProportions(StructuralModel model, Member m, double b, double h, Flange? flange)
    {
        if (b < 0.12 - 1e-9)
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_ESTREITA",
                $"Largura de {b * 100:0.#} cm abaixo dos 12 cm da 13.2.2 (até 10 cm só em casos excepcionais, com as condições do item): aumente a largura ou confira as condições.",
                Norm with { Item = "13.2.2" });
        // ℓ0 = trecho entre pilares ou vigas que cruzam, que travam a viga de lado; o pilar que só nasce nela não trava.
        var span = m.Length;
        foreach (var from in new[] { m.Start, m.End })
        {
            var (current, node) = (m, from);
            for (var i = 0; i < 100 && ContinuesAt(model, current, node, anyWidth: true) is { } next && !Braced(node, current.Id, next); i++)
            {
                current = model.GetMember(next);
                span += current.Length;
                node = current.Start == node ? current.End : current.Start;
            }
        }

        bool Braced(Node n, int here, int next) => model.GetSupport(n.Id) is not null || WallBelow(model, n)
            || model.Members.Any(o => o.Id != here && o.Id != next && (o.Start == n || o.End == n)
                && (Math.Abs(o.EndPoint.Z - o.StartPoint.Z) < 0.7 * o.Length || Holds(model, o, n)));

        if (flange is not null || b >= Math.Max(span / 50, 0.40 * h) - 1e-9)
            yield break;
        var (a, e) = (m.StartPoint, m.EndPoint);
        var (dir, mid) = ((e - a).Normalized(), (a + e) * 0.5);
        static double ToSegment(Vector3 x, Vector3 p, Vector3 q)
        {
            var pq = q - p;
            var t = Math.Clamp(Vector3.Dot(x - p, pq) / Vector3.Dot(pq, pq), 0, 1);
            return (x - (p + pq * t)).Length;
        }
        static Vector3 P(Node n) => new(n.X, n.Y, n.Z);
        var slab = model.Plates.Any(p => p.Kind == PlateKind.Slab && Enumerable.Range(0, p.Outline.Count).Any(k =>
                Math.Abs(Vector3.Dot((p.Outline[(k + 1) % p.Outline.Count] - p.Outline[k]).Normalized(), dir)) > 0.999
                && ToSegment(mid, p.Outline[k], p.Outline[(k + 1) % p.Outline.Count]) < 0.01))
            || model.Shells.Any(s => s.Nodes.Select((n, i) => (P(n), P(s.Nodes[(i + 1) % s.Nodes.Count])))
                .Any(x => ToSegment(x.Item1, a, e) < 0.01 && ToSegment(x.Item2, a, e) < 0.01 && (x.Item2 - x.Item1).Length > 1e-6));
        if (!slab)
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "INSTABILIDADE_LATERAL",
                $"Viga sem laje no modelo travando a face comprimida: pelo critério aproximado da 15.10, b ≥ ℓ0/50 = {span / 50 * 100:0.#} cm e b ≥ 0,4·h = {0.40 * h * 100:0.#} cm, com ℓ0 = vão de {span:0.##} m; a viga tem b = {b * 100:0.#} cm. Confira o travamento lateral ou aumente a largura.",
                Norm with { Item = "15.10" });
    }

    /// <summary>Viga que se apoia em outra num nó: reação de cálculo, área de suspensão, faixa que a recebe e o quanto ela entra na barra a partir do nó.</summary>
    private sealed record HungBeam(Node Node, Member Beam, IReadOnlyList<Member> Line, double Rd, string Combination, bool Whole, double Area, double Zone, double Reach, bool First);

    /// <summary>
    /// Apoios indiretos (18.3.6) na viga <paramref name="m"/>: vigas que se apoiam nela num nó sem apoio nem pilar. Quem apoia quem
    /// sai do sentido da força, e não de quem continua no nó: a ponta de um balanço carrega a viga que passa por ela. A
    /// reação de cálculo Rd da viga apoiada sobe pela de apoio em estribos de
    /// suspensão: As,susp = Rd·(h1/h2)/fyd com h1 ≤ h2, h1 contado da face de cima desta viga, e Rd/fyd com h1 &gt; h2 (Leonhardt e
    /// Mönnig, Construções de Concreto, v. 3, Interciência, 1978; Celestino e Horowitz, Rev. IBRACON Estrut. Mater.,
    /// v. 16, n. 1, 2023, eq. 3 e 4), numa faixa de bw da apoiada mais h1/2 de cada lado, até a altura h2 da viga de apoio (h2/2 de cada
    /// lado do eixo, Leonhardt e Mönnig).
    /// </summary>
    private static IEnumerable<HungBeam> HungBeams(StructuralModel model, Member m, double h2, IDesignForces forces)
    {
        var supported = model.Supports.Select(s => s.Node.Id).ToHashSet();
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        foreach (var n in new[] { m.Start, m.End })
        {
            if (supported.Contains(n.Id))
                continue;
            var here = model.Members.Where(o => o.Id != m.Id && (o.Start.Id == n.Id || o.End.Id == n.Id)).ToList();
            if (here.Any(o => IsRole(model, o, MemberRole.Column) && Holds(model, o, n)))
                continue;
            var dir = Along(m, n);
            var inLine = here.Where(o => IsRole(model, o, MemberRole.Beam) && Vector3.Dot(Along(o, n), dir) < -0.98).ToList();
            var across = here.Where(o => IsRole(model, o, MemberRole.Beam) && Math.Abs(Vector3.Dot(Along(o, n), dir)) < 0.5).ToList();
            while (across.Count > 0)
            {
                // A linha da outra viga no nó: uma barra se ela acaba aqui, duas se passa.
                var k = across.MinBy(o => o.Id)!;
                var line = across.Where(o => Math.Abs(Vector3.Dot(Along(o, n), Along(k, n))) > 0.98).ToList();
                across.RemoveAll(line.Contains);
                // Força de m para cima na outra viga: a cortante no início da barra e o oposto dela no fim. Negativa, é m que se apoia.
                double Up(string c) => line.Sum(o => (o.Start.Id == n.Id ? 1 : -1) * (forces.ForcesAt(o.Id, c, o.Start.Id == n.Id ? 0 : o.Length)?.Vz ?? 0));
                var (rd, combo) = ultimate.Select(c => (Up(c), c)).DefaultIfEmpty((0, "")).MaxBy(t => t.Item1);
                if (rd < 1e-3 || k.Section.Bounds is not { } kb)
                    continue;
                var h1 = kb.ZMax - kb.ZMin;
                // Com a apoiada rebaixada, conta a altura da face de cima desta até a de baixo dela: o que está perto do fundo sobe todo. As duas
                // sem posição dada ficam pelo centro no modelo e contam como niveladas por cima.
                double Level(Member o) => (AxisOffsets(o) is var (start, end) && o.Start.Id == n.Id ? o.StartPoint + start : o.EndPoint + end).Z - n.Z;
                var (mine, there) = (Level(m), Level(k));
                var depth = mine == 0 && there == 0 ? h1 : Math.Max(h1, mine + h2 / 2 - there + h1 / 2);
                var factor = Math.Min(1, depth / h2);
                var reach = Math.Min(kb.YMax - kb.YMin + h1, h2) / 2;
                // Na ponta de m só há viga de um lado do nó.
                yield return new HungBeam(n, k, line, rd, combo, factor >= 1 - 1e-9, rd * factor / (500_000 / 1.15), reach * (inLine.Count > 0 ? 2 : 1), reach, inLine.All(o => o.Id > m.Id));
            }
        }
    }

    /// <summary>
    /// Apoios indiretos de <see cref="HungBeams"/> contra os estribos da viga, gravados ou do detalhamento: a sobra deles sobre os que
    /// ela já pede (<paramref name="hoops"/>, m²/m pelo número de ramos) na faixa entra como verificação em
    /// <paramref name="checks"/>. Sem detalhamento, sai o aviso com a área.
    /// </summary>
    private static IEnumerable<CriteriaIssue> Suspension(StructuralModel model, Member m, double h2, IDesignForces forces, List<MemberCheck> checks, Func<int, double> hoops)
    {
        // shortcut: estribo pedido pela cortante e pela torção é o da seção que governa a barra (a favor da segurança); trocar pelo do nó se reprovar suspensão boa.
        foreach (var x in HungBeams(model, m, h2, forces))
        {
            if (SavedBeamDetail(model, m.Id, forces)?.Stirrups is { } st)
            {
                var (have, need) = (st.AreaPerLength, hoops(st.Legs));
                var spare = (have - need) * x.Zone;
                var u = spare > 0 ? x.Area / spare : double.PositiveInfinity;
                checks.Add(new MemberCheck("ARMADURA_SUSPENSAO", $"Suspensão da barra {x.Beam.Id} (nó {x.Node.Id})", Norm with { Item = "18.3.6" }, x.Combination, m.Start.Id == x.Node.Id ? 0 : m.Length, u,
                    Step("ARMADURA_SUSPENSAO", "Estribos da viga contra cortante, torção e suspensão", "As,susp ≤ (Asw/s,adot − Asw/s,nec)·faixa", u,
                        Sym("Rd", x.Rd, "kN", $"reação da barra {x.Beam.Id}"), Sym("As,susp", x.Area * 1e4, "cm²", "estribos de suspensão"),
                        Sym("Asw/s,adot", have * 1e4, "cm²/m", "estribos da viga"),
                        Sym("Asw/s", need * 1e4, "cm²/m", "estribos da cortante e da torção"), Sym("faixa", x.Zone, "m", "bw da apoiada mais h1/2 de cada lado, até a altura da viga"))));
                continue;
            }

            // Só a barra de id menor da viga de apoio avisa, para o mesmo apoio não sair duas vezes.
            if (!x.First)
                continue;
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            var who = x.Line.Count == 1 ? $"A barra {x.Beam.Id} apoia-se" : $"As barras {string.Join(" e ", x.Line.Select(o => o.Id).Order())} apoiam-se";
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "ARMADURA_SUSPENSAO",
                $"{who} nesta viga no nó {x.Node.Id} (apoio indireto, 18.3.6): Rd = {x.Rd.ToString("0.0", pt)} kN, "
                + $"As,susp = Rd·{(x.Whole ? "1" : "h1/h2")}/fyd = {(x.Area * 1e4).ToString("0.00", pt)} cm² em estribos de suspensão junto ao apoio, "
                + "somados aos da cortante.");
        }
    }

    /// <summary>
    /// Pilar que nasce numa viga (<see cref="CarryingBeams"/>): as barras dele ancoram na viga, por aderência, sem gancho por estarem
    /// comprimidas (9.4.2.4 e 9.4.2.5). Aviso com o maior φ cujo ℓb cabe nela; as barras escolhidas são conferidas em ANCORAGEM_PILAR_NA_VIGA.
    /// </summary>
    private static CriteriaIssue? ColumnOnBeam(StructuralModel model, Member m, ConcreteDesignParameters concrete, double cover)
    {
        if (StartersOnBeam(model, m, cover, 0.010) is not { Room: var room, Beam: var beam })
            return null;
        var hb = beam.Section.Bounds!.ZMax - beam.Section.Bounds.ZMin;
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        var fits = new[] { 0.010, 0.0125, 0.016, 0.020, 0.025, 0.032 }.Where(d => Detailing.Anchorage.Basic(d, concrete) <= room).ToList();
        var text = fits.Count == 0 ? "nenhuma bitola de 10 a 32 mm ancora reta nessa altura: use gancho no fim da espera ou aumente a viga"
            : $"cabem barras retas até φ{(fits[^1] * 1000).ToString("0.#", pt)} (ℓb = {(Detailing.Anchorage.Basic(fits[^1], concrete) * 100).ToString("0", pt)} cm)";
        return new CriteriaIssue(CriteriaIssueKind.Note, "PILAR_SOBRE_VIGA",
            $"O pilar nasce na viga {beam.Id} (viga de transição, h = {(hb * 100).ToString("0", pt)} cm): "
            + $"as barras dele ancoram na viga (9.4.2.4); {text}. A viga já recebe a carga do pilar no cálculo.");
    }

    /// <summary>
    /// Viga rotulada no eixo do pilar: no modelo a reação dela não dá momento, e na obra ela entra pela face ou pelo consolo
    /// (Elliott, Precast Concrete Structures, 2002, 6.2.3: e = h/2 + distância do apoio à face + folga de montagem). Conta até a
    /// face, e no pré-moldado mais 10 cm (o livro usa 8 e 10); ponta já levada até a face pelo trecho rígido fica fora. As vigas de lados opostos se compensam na mesma
    /// combinação. Avisa quando a parte deste lance, somada ao momento da análise, passa do mínimo de 11.3.3.4.3, que já
    /// está na conta. Nó com momento digitado fica como o projetista fez.
    /// shortcut: o momento se reparte por igual entre os lances do nó; pela rigidez se o aviso errar com lances muito diferentes.
    /// </summary>
    private static IEnumerable<CriteriaIssue> EccentricBeams(StructuralModel model, Member m, double b, double h, bool circle,
        IDesignForces forces, IReadOnlyList<string> combinations)
    {
        bool Precast(Member o) => MaterialKind.PrecastConcrete == m.Material.Kind || MaterialKind.PrecastConcrete == o.Material.Kind;
        var axes = m.LocalAxes();
        Vector3 y = new(axes[1, 0], axes[1, 1], axes[1, 2]), z = new(axes[2, 0], axes[2, 1], axes[2, 2]);
        foreach (var n in new[] { m.Start, m.End })
        {
            var here = model.Members.Where(o => o.Start.Id == n.Id || o.End.Id == n.Id).ToList();
            var columns = here.Where(o => IsRole(model, o, MemberRole.Column)).ToList();
            if (!columns.Any(o => Holds(model, o, n)) || model.LoadCases.Any(c => c.NodalLoads.Any(l => l.Node.Id == n.Id && (l.Mx != 0 || l.My != 0))))
                continue;
            var beams = new List<(Member Beam, Vector3 Arm)>();
            foreach (var o in here.Where(o => Math.Abs(Along(o, n).Z) < 0.5 && (o.Start.Id == n.Id ? o.ConnectionAtStart : o.ConnectionAtEnd).My == 0))
            {
                var into = Along(o, n);
                var (dy, dz) = (Math.Abs(Vector3.Dot(into, y)), Math.Abs(Vector3.Dot(into, z)));
                var face = circle ? b / 2 : Math.Min(dy > 1e-6 ? b / 2 / dy : double.PositiveInfinity, dz > 1e-6 ? h / 2 / dz : double.PositiveInfinity);
                var given = Vector3.Dot(o.Start.Id == n.Id ? o.OffsetAtStart : o.OffsetAtEnd, into);
                // Com o consolo no critério, a distância é a dele; sem ele, a ponta levada até a face já basta.
                var seat = ConcreteCriteria.For(model, o).Corbel?.Distance;
                if (given < face + (seat ?? 0) - 0.01)
                    beams.Add((o, into * (face + (seat ?? (Precast(o) ? CorbelSeat.UsualDistance : 0)) - given)));
            }

            (string Combination, double Moment, double Share)? worst = null;
            foreach (var c in beams.Count == 0 ? [] : combinations)
            {
                // Reação para baixo no pilar: a cortante no início da viga e o oposto dela no fim.
                var sum = beams.Aggregate(Vector3.Zero, (v, x) => v + x.Arm * (x.Beam.Start.Id == n.Id ? 1 : -1) * (forces.ForcesAt(x.Beam.Id, c, x.Beam.Start.Id == n.Id ? 0 : x.Beam.Length)?.Vz ?? 0));
                if (forces.ForcesAt(m.Id, c, m.Start.Id == n.Id ? 0 : m.Length) is not { } own)
                    continue;
                foreach (var (moment, side, acting) in new[] { (Math.Abs(Vector3.Dot(sum, z)), h, Math.Abs(own.My)), (Math.Abs(Vector3.Dot(sum, y)), b, Math.Abs(own.Mz)) })
                {
                    var (share, minimum) = (moment / columns.Count, ColumnSecondOrder.MinimumMoment(Math.Max(-own.N, 0), side));
                    if (share > 0.1 * minimum && share > 0.5 && share + acting > minimum && share > (worst?.Share ?? 0))
                        worst = (c, moment, share);
                }
            }

            if (worst is not { } w)
                continue;
            var pt = CultureInfo.GetCultureInfo("pt-BR");
            var ids = beams.Select(x => x.Beam.Id).Order().ToList();
            yield return new CriteriaIssue(CriteriaIssueKind.Note, "VIGA_ROTULADA_NO_EIXO", string.Create(pt,
                $"{(ids.Count == 1 ? $"A viga {ids[0]} chega rotulada" : $"As vigas {string.Join(", ", ids)} chegam rotuladas")} ao eixo do pilar no nó {n.Id}, e a reação não dá momento no pilar. Com o apoio {(beams.Any(x => ConcreteCriteria.For(model, x.Beam).Corbel is not null) ? "no consolo do critério" : beams.Any(x => Precast(x.Beam)) ? "a 10 cm da face" : "na face")} são {w.Moment:0.0} kN·m no nó ({w.Combination}), {w.Share:0.0} kN·m neste lance, que não entraram na conta."),
                Norm with { Item = "11.3.3.4.3 e 14.6.6.1" });
        }
    }

    // Área mínima da seção do pilar, com qualquer lado (13.2.3).
    private const double MinColumnArea = 0.036;

    private static MemberCheckResult Column(StructuralModel model, Member m, MemberDesign design, double b, double h, double edge,
        ConcreteDesignParameters concrete, ConcreteCriteria criteria, IReadOnlyList<string> combinations, IDesignForces forces, bool circle = false)
    {
        var ac = circle ? Math.PI * b * b / 4 : b * h;
        // Sem ℓe informado, o comprimento vai de travamento a travamento em cada direção: nó sem viga, laje, diafragma ou
        // apoio que segure o deslocamento naquela direção não divide o pilar (o lance de cima ou de baixo entra junto).
        var axes = m.LocalAxes();
        var (reachY, unbracedY, freeY, footY) = BracedLength(model, m, new Vector3(axes[2, 0], axes[2, 1], axes[2, 2]));
        var (reachZ, unbracedZ, freeZ, footZ) = BracedLength(model, m, new Vector3(axes[1, 0], axes[1, 1], axes[1, 2]));
        var (leY, leZ) = (Le(design.BucklingY, m, reachY, freeY), Le(design.BucklingZ, m, reachZ, freeZ));
        // Só quem balança tem ℓe maior que o próprio comprimento: com ℓe menor digitado, há travamento fora do modelo.
        (freeY, freeZ) = (freeY && leY > reachY * (1 + 1e-9), freeZ && leZ > reachZ * (1 + 1e-9));
        // Raio de giração: h/√12 no retângulo, D/4 no círculo.
        var (lambdaY, lambdaZ) = circle ? (4 * leY / b, 4 * leZ / b) : (leY * Math.Sqrt(12) / h, leZ * Math.Sqrt(12) / b);
        if (Math.Max(lambdaY, lambdaZ) > 200)
            return Refuse(m, "PILAR_ESBELTO", "Pilar com λ > 200, fora do que a norma permite (15.8.1): aumente a seção ou trave o pilar."
                + ((lambdaY >= lambdaZ ? freeY : freeZ) ? " " + FreeTopNote(lambdaY >= lambdaZ ? "y" : "z", lambdaY >= lambdaZ ? leY : leZ).Message : ""));

        // 15.8.4: acima de λ = 90 a fluência entra como ecc, com Msg e Nsg da combinação quase permanente.
        double eccY = 0, eccZ = 0, phi = 0;
        if (lambdaY > 90 || lambdaZ > 90)
        {
            var available = forces.Combinations.Select(c => c.Name).ToHashSet();
            var qp = model.Combinations.Where(c => c.Kind == CombinationKind.ServiceQuasiPermanent && available.Contains(c.Name))
                .SelectMany(c => forces.Stations(m.Id, c.Name)).ToList();
            if (qp.Count == 0)
                return Refuse(m, "SEM_QUASE_PERMANENTE",
                    "Pilar com λ > 90: a fluência (15.8.4) pede os esforços da combinação quase permanente; gere as combinações de serviço e calcule de novo.");
            var nsg = -qp.Min(f => f.N);
            // 2Ac/u: no círculo dá D/2, o mesmo do quadrado D × D.
            phi = ConcreteCreep.Coefficient(concrete.FckMPa, criteria.Humidity, ConcreteCreep.RectangleNotionalThicknessCm(b, h), criteria.LoadingAge);
            // Eci = Ecs/αi (8.2.8): o material guarda o módulo secante da análise.
            var eci = m.Material.ElasticModulus / Math.Min(1, 0.8 + 0.2 * concrete.FckMPa / 80);
            // 11.3.3.4.2: falta de retilineidade a meia altura ou, com o topo livre, desaprumo na altura toda.
            static double Ea(double length, double arm) => Math.Clamp(1 / (100 * Math.Sqrt(length)), 1.0 / 300, 1.0 / 200) * arm;
            var (eaY, eaZ) = (freeY ? Ea(reachY, reachY) : Ea(m.Length, m.Length / 2), freeZ ? Ea(reachZ, reachZ) : Ea(m.Length, m.Length / 2));
            try
            {
                if (nsg > 0 && lambdaY > 90)
                    eccY = ColumnSecondOrder.CreepEccentricity(qp.Max(f => Math.Abs(f.My)), nsg, eaY, phi, eci, circle ? Math.PI * Math.Pow(b, 4) / 64 : b * h * h * h / 12, leY);
                if (nsg > 0 && lambdaZ > 90)
                    eccZ = ColumnSecondOrder.CreepEccentricity(qp.Max(f => Math.Abs(f.Mz)), nsg, eaZ, phi, eci, circle ? Math.PI * Math.Pow(b, 4) / 64 : h * b * b * b / 12, leZ);
            }
            catch (ArgumentException)
            {
                return Refuse(m, "PILAR_INSTAVEL", "A carga quase permanente passa da carga crítica Ne = 10·Eci·Ic/ℓe² (15.8.4): o pilar perde estabilidade.");
            }
        }

        MemberCheck? worst = null;
        double? worstSteel = null;
        (double Area, RectangularColumnSection Section)? screen = null;
        var least = 0.0;
        var demands = new List<(string Combination, double Nd, Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?> Moments)>();
        var notes = new List<CriteriaIssue>();
        foreach (var (axis, le, nodes, free) in new[] { ("y", leY, design.BucklingY is null ? unbracedY : null, freeY), ("z", leZ, design.BucklingZ is null ? unbracedZ : null, freeZ) })
            if (free)
                notes.Add(FreeTopNote(axis, le));
            else if (nodes is { Count: > 0 })
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "FLAMBAGEM_SEM_TRAVAMENTO",
                    $"Em torno de {axis} nada trava o pilar no(s) nó(s) {string.Join(", ", nodes)}: ℓe = {le.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"))} m, somando os lances até o travamento (15.6). Informe ℓe se houver travamento fora do modelo."));
        foreach (var (axis, typed, foot) in new[] { ("y", design.BucklingY, footY), ("z", design.BucklingZ, footZ) })
            if (foot && typed is null)
                notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "PE_SEM_TRAVAMENTO",
                    $"O pé do pilar nasce em viga e, em torno de {axis}, só a rigidez lateral dela o segura: não há laje nem outra viga nessa direção. O comprimento de flambagem supõe o pé travado (15.6). Lance a laje ou uma viga nessa direção, ou informe ℓe."));
        if (ColumnOnBeam(model, m, concrete, criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn)) is { } onBeam)
            notes.Add(onBeam);
        MemberCheck? onSmaller = null;
        if (WiderAbove(model, m) is { } wider && (onSmaller = WiderStoreyCheck(model, m, wider, forces, combinations)) is null)
            notes.Add(WiderNote(wider));
        notes.AddRange(EccentricBeams(model, m, b, h, circle, forces, combinations));
        // As combinações mais carregadas primeiro: as outras só são calculadas se não passarem com a armadura já achada.
        var ordered = combinations.Select(c => (Name: c, S: forces.Stations(m.Id, c))).Where(c => c.S.Count > 0)
            .OrderByDescending(c => c.S.Max(f => Math.Abs(f.My)) + c.S.Max(f => Math.Abs(f.Mz)) - 0.05 * Math.Min(h, b) * c.S.Min(f => f.N));
        // Pilar com menor dimensão entre 14 e 19 cm: esforços majorados por γn (Tabela 13.1); abaixo de 14 cm, recusado.
        double gammaN;
        try { gammaN = ColumnSecondOrder.GammaN(circle ? b : Math.Min(b, h)); }
        catch (ArgumentOutOfRangeException) { return Refuse(m, "PILAR_FINO", "Pilar com menor dimensão abaixo de 14 cm, fora do que a norma permite (13.2.3)."); }
        if (gammaN > 1)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "GAMA_N", $"Pilar com lado de {(Math.Min(b, h) * 100).ToString("0.#", CultureInfo.GetCultureInfo("pt-BR"))} cm, entre 14 e 19 cm: todos os esforços de cálculo entram multiplicados por γn = {gammaN.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"))} (13.2.3, Tabela 13.1)."));
        foreach (var (combination, raw) in ordered)
        {
            var s = gammaN > 1 ? raw.Select(f => f with { N = gammaN * f.N, Vy = gammaN * f.Vy, Vz = gammaN * f.Vz, My = gammaN * f.My, Mz = gammaN * f.Mz }).ToList() : raw;
            var nd = -s.Min(f => f.N); // compressão positiva, a maior ao longo da barra
            var (myMax, mzMax) = (s.Max(f => Math.Abs(f.My)), s.Max(f => Math.Abs(f.Mz)));
            Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?> moments;
            string method;
            try
            {
                if (nd > 0)
                {
                    // Topo livre: αb = 1 (15.8.2 c, a favor da segurança), com o momento do engaste nas duas pontas do pilar
                    // biapoiado equivalente de 2ℓ, em que o engaste é o meio.
                    var y = Direction(h, b, leY, lambdaY, nd, freeY ? myMax : s[^1].My, freeY ? myMax : s[0].My, myMax, eccY, edge, concrete, circle, minimumFloor: false);
                    var z = Direction(b, h, leZ, lambdaZ, nd, freeZ ? mzMax : s[^1].Mz, freeZ ? mzMax : s[0].Mz, mzMax, eccZ, edge, concrete, circle, minimumFloor: false, turned: true);
                    if (Math.Max(lambdaY, lambdaZ) <= 90)
                    {
                        // 15.3.2 e Figura 15.2: a oblíqua leva os momentos da análise (com 2ª ordem); o mínimo de 11.3.3.4.3,
                        // com 2ª ordem, entra pela envoltória mínima, elipse que passa pelas duas flexões compostas normais
                        // isoladas, conferida nelas e em mais três pontos por quadrante (22,5°, 45° e 67,5°).
                        var real = (y(0, null)!.Value, z(0, null)!.Value);
                        var minY = Direction(h, b, leY, lambdaY, nd, 0, 0, 0, 0, edge, concrete, circle)(0, null)!.Value;
                        var minZ = Direction(b, h, leZ, lambdaZ, nd, 0, 0, 0, 0, edge, concrete, circle)(0, null)!.Value;
                        var cases = new[] { 0.0, 22.5, 45, 67.5, 90 }.Select(deg => deg * Math.PI / 180)
                            .Select(t => (minY * Math.Cos(t), minZ * Math.Sin(t))).Prepend(real).ToArray();
                        moments = (_, _) => cases;
                    }
                    else
                    {
                        // shortcut: com λ > 90 os dois mínimos seguem juntos na oblíqua (a favor da segurança); separar como acima
                        // quando o método geral aceitar M1 abaixo do mínimo.
                        moments = (total, bars) => y(total, bars) is { } my && z(total, bars) is { } mz ? [(my, mz)] : null;
                    }
                    method = Math.Max(lambdaY, lambdaZ) switch
                    {
                        <= 90 => "pilar-padrão com curvatura aproximada",
                        <= 140 => "pilar-padrão com M, N, 1/r e fluência",
                        _ => "método geral com fluência e γn1",
                    };
                }
                else
                {
                    moments = (_, _) => [(myMax, mzMax)];
                    method = "sem 2ª ordem (tração)";
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                return Refuse(m, "PILAR_ESBELTO", "Pilar fora do alcance dos métodos de 2ª ordem (15.8).");
            }

            var asMin = nd > 0 ? ColumnDetailing.MinimumSteel(nd, ac) : 0.004 * ac;
            // A seção de menos compressão (o topo, sem o peso do lance) governa quando o aço tracionado manda: a normal dela com os
            // momentos dela. Entre as pontas a interação é convexa; o pico no meio entra à parte.
            var sections = new[] { s.MaxBy(f => f.N)!, s.MaxBy(f => Math.Abs(f.My))!, s.MaxBy(f => Math.Abs(f.Mz))! }.Distinct().Where(f => -f.N < nd - 1e-9)
                .Select(f => (N: -f.N, Moments: (Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?>)((_, _) => [(Math.Abs(f.My), Math.Abs(f.Mz))]),
                    How: "da análise, na seção de menor compressão", At: f)).Prepend((N: nd, Moments: moments, How: method, At: s.MinBy(f => f.N)!)).ToList();
            demands.AddRange(sections.Select(e => (combination, e.N, e.Moments)));
            least = Math.Max(least, asMin);
            foreach (var (n, acts, how, station) in sections)
            {
                // Triagem na seção com a armadura já achada, a mesma para todas as combinações (as fatias dela ficam guardadas); depois
                // com 8 e 24 direções (subconjuntos das 72): o polígono fica por dentro, então passar nela garante passar com 72.
                if (worstSteel is { } known && asMin <= known && acts(known, null) is { } acting)
                {
                    if (screen?.Area != known)
                        screen = (known, Section(b, h, edge, known, concrete, circle));
                    var section = screen.Value.Section;
                    if (acting.All(c => section.Below(n, c.Y, c.Z, 1))
                        || acting.All(c => section.Utilization(n, c.Y, c.Z, 8) <= 1) || acting.All(c => section.Utilization(n, c.Y, c.Z, 24) <= 1))
                        continue;
                }
                var required = RequiredSteel(b, h, edge, n, acts, concrete, out var reached, circle);
                var asReq = Math.Max(required, asMin);
                var u = reached ? asReq / (0.04 * ac) : double.PositiveInfinity;
                if (worst is not null && !(u > worst.Utilization))
                    continue;
                worstSteel = reached ? asReq : null;
                var final = reached && acts(asReq, null) is { } fc ? (Y: fc.Max(c => c.Y), Z: fc.Max(c => c.Z)) : ((double Y, double Z)?)null;
                worst = new MemberCheck("FLEXO_COMPRESSAO", "Flexo-compressão oblíqua", Norm with { Item = "17.2.5, 15.8.3 e 17.3.5.3" }, combination, station.X, u,
                    Step("FLEXO_COMPRESSAO", "Armadura longitudinal (8 barras iguais)", "As ≤ 0,04·Ac e (Nd, Md,tot) dentro da resistência com As", u,
                        Sym("Nd", n, "kN", gammaN > 1 ? "compressão de cálculo, já com γn" : "compressão de cálculo"),
                        Sym("γn", gammaN, "", "majora os esforços do pilar com lado entre 14 e 19 cm (13.2.3, Tabela 13.1)"),
                        Sym("λy", lambdaY, "", "esbeltez em torno de y"), Sym("λz", lambdaZ, "", "esbeltez em torno de z"),
                        Sym("Md,tot,y", final?.Y ?? double.NaN, "kN·m", $"momento total em torno de y ({how})"),
                        Sym("Md,tot,z", final?.Z ?? double.NaN, "kN·m", $"momento total em torno de z ({how})"),
                        Sym("φ", phi, "", "coeficiente de fluência (Tabela 8.1), só com λ > 90"),
                        Sym("ecc,y", eccY, "m", "excentricidade de fluência em torno de y (15.8.4)"),
                        Sym("ecc,z", eccZ, "m", "excentricidade de fluência em torno de z (15.8.4)"),
                        Sym("b", b, "m", circle ? "diâmetro" : "lado em y"), Sym("h", h, "m", circle ? "diâmetro" : "lado em z"),
                        Sym("ℓe,y", leY, "m", "comprimento de flambagem em torno de y"), Sym("ℓe,z", leZ, "m", "comprimento de flambagem em torno de z"),
                        Sym("As,mín", asMin * 1e4, "cm²", "armadura mínima (17.3.5.3.1)"),
                        Sym("As", reached ? asReq * 1e4 : double.NaN, "cm²", reached ? "armadura necessária" : "não passa nem com 8 % de Ac"),
                        Sym("As,máx", 0.04 * ac * 1e4, "cm²", "4 % de Ac"))) { Forces = station };
            }
        }

        if (worst is null)
            return Refuse(m, "SEM_ESFORCOS", "O pilar não tem esforços nas combinações últimas.");
        // Aproveitamento = esforço contra a resistência da seção com as barras que o detalhamento adota para a As necessária
        // (com piso na mínima), na pior combinação; acima de 4 % de Ac fica As/As,máx (> 1). Com a As necessária pura o
        // aproveitamento saía 1,00 sempre que ela passava da mínima, e o pilar parecia no limite (frente de testes, 26/12).
        // As barras entram no lugar do detalhamento (cobrimento + estribo + φ/2, contagem e φ adotados): as 8 barras a 1,5 cm
        // do cobrimento do dimensionamento passavam até uns 5 % a favor com φ 25 (pilar 47 do prédio de Paiva, 27/12).
        // Barras gravadas valem como estão; as automáticas sobem até passar. Acima de 4 % de Ac com as 8 barras do cálculo, a
        // seção com as gravadas, ou com mais barras e mais finas, ainda pode passar: é testada, e só reprova se não passar.
        // Torção (17.5.1 e 17.7): Asl sai das barras da flexo-compressão, repartida por igual no perímetro.
        // shortcut: não reduz Asl na zona comprimida (17.7.1.3), a favor da segurança; reduzir se pilar bem comprimido pedir aço demais.
        var (tMax, vyMax, vzMax) = (gammaN * ordered.SelectMany(c => c.S).Max(f => Math.Abs(f.T)), gammaN * ordered.SelectMany(c => c.S).Max(f => Math.Abs(f.Vy)), gammaN * ordered.SelectMany(c => c.S).Max(f => Math.Abs(f.Vz)));
        var (sideB, sideH) = circle ? (b * Math.Sqrt(Math.PI) / 2, b * Math.Sqrt(Math.PI) / 2) : (b, h); // círculo: quadrado de mesma área, só para o limite
        var threshold = BeamTorsion.Threshold(sideB, sideH, concrete);
        var twisted = tMax > 1e-3 && (tMax > threshold || m.Length <= 2 * Math.Max(b, h));
        // Cortante nas duas direções (17.4.2.2, modelo I, a favor da segurança sem o acréscimo de Vc pela compressão). A mínima de
        // 17.4.1.1.1 só se dispensa sem tração acima de fctk em nenhum ponto, no estádio I, e com VSd ≤ Vc
        // (17.4.1.1.2 c). Momentos da análise com a 2ª ordem local; o mínimo de 11.3.3.4.3 não entra com λ até 90.
        double Edge(double n, double my, double mz) => circle ? n / ac + 32 * Math.Sqrt(my * my + mz * mz) / (Math.PI * b * b * b) : n / ac + 6 * Math.Abs(my) / (b * h * h) + 6 * Math.Abs(mz) / (h * b * b);
        var cracked = Math.Max(gammaN * ordered.SelectMany(c => c.S).Max(f => Edge(f.N, f.My, f.Mz)),
            demands.Select(x => x.Moments(worstSteel ?? 0.04 * ac, null) is [var real, ..] ? Edge(-x.Nd, real.Y, real.Z) : double.PositiveInfinity).Max()) > 0.7 * concrete.Fctm;
        var shears = new List<(string Name, double Width, double Depth, (string Name, SectionForces F) At, double Vd, double Pulled, BeamShearResult Result)>();
        if (!circle)
            foreach (var (name, width, height, v, moment) in new (string, double, double, Func<SectionForces, double>, Func<SectionForces, double>)[]
                     { ("z", b, h, f => f.Vz, f => f.My), ("y", h, b, f => f.Vy, f => f.Mz) })
            {
                var all = ordered.SelectMany(c => c.S.Select(f => (c.Name, F: f))).ToList();
                var at = all.MaxBy(x => Math.Abs(v(x.F)));
                var vd = gammaN * Math.Abs(v(at.F));
                if (vd <= 0)
                    continue;
                var pulled = all.Where(x => BeamShear.FullTension(gammaN * x.F.N, gammaN * moment(x.F), width, height, height / 2 - edge, concrete))
                    .Select(x => gammaN * Math.Abs(v(x.F))).DefaultIfEmpty(0).Max();
                var r = BeamShear.Design(width, height - edge, vd, concrete, null, pulled);
                shears.Add(($" em {name}", width, height - edge, at, vd, pulled, cracked || vd > r.Vc ? r : r with { AswPerS = r.Required, AswPerSMin = 0 }));
            }
        else
        {
            // Circular: a resultante das duas direções, na seção inteira tracionada quando a normal passa entre as duas metades do
            // anel de barras (o centro de cada metade fica a 2/π do raio) e a borda fissura.
            static double Resultant(SectionForces f) => Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz);
            bool AllPulled(SectionForces f) => f.N > 0 && Math.Sqrt(f.My * f.My + f.Mz * f.Mz) < f.N * 2 / Math.PI * (b / 2 - edge)
                && gammaN * Edge(f.N, f.My, f.Mz) > 0.7 * concrete.Fctm / concrete.GammaC;
            var all = ordered.SelectMany(c => c.S.Select(f => (c.Name, F: f))).ToList();
            var at = all.MaxBy(x => Resultant(x.F));
            var vd = gammaN * Resultant(at.F);
            if (vd > 0)
            {
                var pulled = all.Where(x => AllPulled(x.F)).Select(x => gammaN * Resultant(x.F)).DefaultIfEmpty(0).Max();
                var r = BeamShear.Circular(b, b - 2 * criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) - criteria.StirrupDiameter, vd, concrete, pulled);
                shears.Add(("", b, 0.8 * b, at, vd, pulled, cracked || vd > r.Vc ? r : r with { AswPerS = r.Required, AswPerSMin = 0 }));
            }
        }
        // Um ramo do estribo de fora com a cortante sozinha; com a torção, em Twist.
        var shearLeg = shears.Select(x => x.Result.AswPerS / 2).DefaultIfEmpty(0).Max();
        (BeamTorsionResult Result, double Leg)? Twist(double t, double phiL)
        {
            if (!twisted) return null;
            try
            {
                var c1 = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn) + t + phiL / 2;
                var r = circle ? BeamTorsion.Circular(b, c1, tMax, concrete) : BeamTorsion.Design(b, h, c1, tMax, concrete);
                // O ramo externo leva A90 e metade da cortante calculada da direção que mais pede (17.7.2.3).
                return (r, r.A90PerS + shears.Select(x => x.Result.Required).DefaultIfEmpty(0).Max() / 2);
            }
            catch (ArgumentException) { return null; }
        }

        var twist = Twist(criteria.StirrupDiameter, 0.02);
        var above = SteelAbove(model, m, forces);
        (double Area, RectangularColumnSection Section, IReadOnlyList<ReinforcingBar> Bars)? adoptedBars = null;
        var over = !(worstSteel <= 0.04 * ac * (1 + 1e-9));
        Detailing.AdoptedBars? chosen;
        MemberCheck? cracking = null;
        {
            var needed = over ? Math.Max(0.02 * ac, least) : worstSteel!.Value;
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
            var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
            (double Area, RectangularColumnSection Section, IReadOnlyList<ReinforcingBar> Bars, (BeamTorsionResult Result, double Leg)? Twist)? Placed(Detailing.AdoptedBars? bars)
            {
                if (bars is null || bars.Area > 0.04 * ac * (1 + 1e-9)) return null;
                double Hoop(double leg) => saved?.Stirrups?.Diameter
                    ?? Detailing.ColumnDetailing.AutoStirrups(b, h, bars.Diameter, criteria.StirrupDiameter, circle ? 0 : bars.Count, criteria.StirrupSpacing, criteria.ColumnLongFaces, leg, highStrength: Fck(m.Material) > 50).Diameter;
                var t = Hoop(shearLeg);
                if (Twist(t, bars.Diameter) is { } first) t = Hoop(Math.Max(first.Leg, shearLeg));
                var own = Twist(t, bars.Diameter);
                try
                {
                    var positions = ColumnBarPositions(model, m, circle, b, h, cover, t, bars.Diameter, bars.Count, criteria.ColumnLongFaces);
                    var each = Math.Max(bars.Area - (own?.Result.Asl ?? 0), 1e-9) / bars.Count;
                    ReinforcingBar[] placed = [.. positions.Select(p => new ReinforcingBar(p.Y - b / 2, p.Z - h / 2, each))];
                    return (bars.Area, circle ? RectangularColumnSection.Circular(b, placed, concrete) : new RectangularColumnSection(b, h, placed, concrete), placed, own);
                }
                catch (ArgumentException) { return null; }
            }

            // Só a pior interessa: o caso que com certeza fica abaixo dela não precisa da conta inteira.
            (string Combination, double U) Effort(double area, RectangularColumnSection section, IReadOnlyList<ReinforcingBar>? bars)
            {
                var (worstName, most) = (demands[0].Combination, double.NegativeInfinity);
                foreach (var d in demands)
                {
                    var u = double.NegativeInfinity;
                    if (d.Moments(area, bars) is not { } cases)
                        u = double.PositiveInfinity;
                    else
                        foreach (var (y, z) in cases)
                            foreach (var (sy, sz) in section.Senses)
                                if (!section.Below(d.Nd, sy * y, sz * z, Math.Max(u, most)))
                                    u = Math.Max(u, section.Utilization(d.Nd, sy * y, sz * z));
                    if (u > most)
                        (worstName, most) = (d.Combination, u);
                }

                return (worstName, most);
            }

            var fixedBars = saved?.Longitudinal is { } l ? new Detailing.AdoptedBars(l.Count, l.Diameter) : null;
            // Fissuração (17.3.3.2) na combinação frequente, com a barra mais tracionada e a Acr inteira dela, a favor da segurança.
            // shortcut: sem a 2ª ordem local em serviço, que só pesa em pilar esbelto; somar se um λ > 60 chegar perto do limite.
            var frequent = ServiceStations(model, m, forces);
            (string Combination, SectionForces At, double Stress, double Width)? Crack((double Area, RectangularColumnSection Section, IReadOnlyList<ReinforcingBar> Bars, (BeamTorsionResult, double)?) p, double phi) =>
                frequent.SelectMany(f => p.Section.Senses.Select(q =>
                {
                    var (bar, stress) = p.Section.CrackedStress(-f.F.N, q.X * f.F.My, q.Y * f.F.Mz);
                    double Side(double size, double at) => Math.Min(Math.Min(7.5 * phi, size / 2 - Math.Abs(at)) + 7.5 * phi, size / 2);
                    return (f.Combination, f.F, stress, stress > 0 ? BeamCracking.Width(phi, stress, bar.Area / (Side(b, bar.X) * Side(h, bar.Y)), concrete).Wk : 0);
                })).Cast<(string, SectionForces, double Stress, double Width)?>().MaxBy(x => x!.Value.Width);

            // As do cálculo supõe 8 barras no contorno: menos barras, nos cantos, resistem com menos aço. Cada arranjo é testado no lugar, da
            // área mínima para cima; a combinação que reprovou o anterior vem primeiro, porque costuma reprovar o seguinte.
            var (tested, first) = (new Dictionary<Detailing.AdoptedBars, bool>(), 0);
            bool Resists(Detailing.AdoptedBars x)
            {
                if (tested.TryGetValue(x, out var known))
                    return known;
                return tested[x] = Placed(x) is { } p && Enumerable.Range(0, demands.Count).All(i =>
                {
                    var at = (first + i) % demands.Count;
                    var ok = demands[at].Moments(p.Area, p.Bars) is { } cases && cases.All(c => p.Section.Senses.All(q => p.Section.Below(demands[at].Nd, q.X * c.Y, q.Y * c.Z, 1)
                        || p.Section.Utilization(demands[at].Nd, q.X * c.Y, q.Y * c.Z) <= 1));
                    if (!ok)
                        first = at;
                    return ok;
                }) && !(Crack(p, x.Diameter)?.Width > criteria.CrackWidthLimit);
            }

            chosen = fixedBars ?? AutoColumnBars(model, m, b, h, circle, needed, criteria, above, inPlace: (least, Resists))
                ?? AutoColumnBars(model, m, b, h, circle, needed, criteria, above);
            var current = Placed(chosen);
            var effort = current is { } c0 ? Effort(c0.Area, c0.Section, c0.Bars) : default;
            var grown = false;
            while (fixedBars is null && current is { } c1 && effort.U > 1 && AutoColumnBars(model, m, b, h, circle, c1.Area * (1 + 1e-6), criteria, full: true) is { } more && Placed(more) is { } next && next.Area > c1.Area)
                (chosen, current, effort, grown) = (more, next, Effort(next.Area, next.Section, next.Bars), true);

            if (current is { } placed && chosen is { } cage && Crack(placed, cage.Diameter) is { Width: > 0 } open)
                cracking = ColumnCracking(open.Combination, open.At, open.Stress, open.Width, cage.Diameter, criteria);

            var fits = current is { } c2 && effort.U <= 1 && c2.Area >= least - 1e-12;
            // Acima de 4 % sem barras que passem, fica o resultado do cálculo: As/As,máx.
            if (!over || fits || current is not null && fixedBars is not null)
            {
                // O detalhamento escolhe as barras pela As: passa a ser a das barras que atendem no lugar delas.
                if (fits && (fixedBars is null && (grown || over) || !(worstSteel <= current!.Value.Area)))
                    worst.Trail.Symbols = [.. worst.Trail.Symbols.Select(x => x.Name == "As" ? Sym("As", current!.Value.Area * 1e4, "cm²",
                        fixedBars is null ? "armadura necessária com as barras no lugar delas" : "das barras gravadas, que atendem no lugar delas") : x)];
                if (fits && (over || fixedBars is null && worstSteel > current!.Value.Area)) worstSteel = current!.Value.Area;
                twist = current is { } c3 ? c3.Twist : twist;
                adoptedBars = current is { } c4 ? (c4.Area, c4.Section, c4.Bars) : null;
                var adopted = current?.Area ?? Math.Min(needed, 0.04 * ac);
                if (current is null)
                {
                    var section = Section(b, h, edge, Math.Max(adopted - (twist?.Result.Asl ?? 0), 0), concrete, circle);
                    effort = Effort(adopted, section, null);
                }
                // Com λ > 90 a rigidez, e com ela o momento total, sai das barras: mostra o das adotadas, o mesmo do aproveitamento.
                if (adoptedBars is { } shown && demands.First(d => d.Combination == worst.Combination && d.Nd == worst.Trail.Symbols.First(x => x.Name == "Nd").Value)
                        .Moments(shown.Area, shown.Bars) is { } totals)
                    worst.Trail.Symbols = [.. worst.Trail.Symbols.Select(x => x.Name switch
                    {
                        "Md,tot,y" => x with { Value = totals.Max(c => c.Y) },
                        "Md,tot,z" => x with { Value = totals.Max(c => c.Z) },
                        _ => x,
                    })];
                worst.Trail.Value = effort.U;
                worst.Trail.Verdict = new TrailVerdict(effort.U <= 1, effort.U);
                worst.Trail.Symbols = [.. worst.Trail.Symbols, Sym("η", effort.U, "", $"esforço sobre a resistência com As (pior combinação: {effort.Combination})"),
                    Sym("As,adot", adopted * 1e4, "cm²", "barras que o detalhamento adota para a As")];
                worst = worst with { Utilization = effort.U };
            }
        }

        ColumnDemands.AddOrUpdate(worst.Trail, demands);
        List<MemberCheck> checks = [worst];
        if (cracking is not null)
            checks.Add(cracking);
        if (ac < MinColumnArea - 1e-9)
            checks.Add(new MemberCheck("AREA_MINIMA_PILAR", "Área mínima da seção do pilar", Norm with { Item = "13.2.3" }, worst.Combination, worst.X, MinColumnArea / ac,
                Step("AREA_MINIMA_PILAR", "Área da seção transversal", "Ac ≥ 360 cm²", MinColumnArea / ac, Sym("Ac", ac * 1e4, "cm²", "área da seção"), Sym("Ac,mín", MinColumnArea * 1e4, "cm²", "13.2.3"))) { Forces = worst.Forces });
        if (onSmaller is not null)
            checks.Add(onSmaller);
        if (criteria.FireMinutes is { } minutes && worstSteel is { } fireSteel && fireSteel <= 0.04 * ac * (1 + 1e-9))
        {
            var area = Math.Min(chosen?.Area ?? fireSteel, 0.04 * ac);
            // Com as barras no lugar delas, como no aproveitamento; sem elas, as 8 iguais do dimensionamento.
            var section = Section(b, h, edge, area, concrete, circle);
            if (adoptedBars is { } laid)
                (area, section, _) = laid;
            // Cada caso de momentos da combinação (o da análise e a envoltória mínima) entra como um esforço.
            var efforts = demands.DistinctBy(d => d.Combination).SelectMany(d => ordered.First(c => c.Name == d.Combination).S is var s && (s.Max(f => gammaN * Math.Abs(f.My)), s.Max(f => gammaN * Math.Abs(f.Mz))) is var first
                ? (d.Moments(area, adoptedBars?.Bars) ?? []).Select(k => (d.Combination, d.Nd, first, k.Y, k.Z)) : []).ToList();
            var (fire, pending) = ColumnFireCheck(model, m, b, h, ac, leY, leZ, efforts, (n, y, z) => section.Worst(n, y, z).Utilization, concrete, criteria, minutes, circle, chosen);
            if (fire is not null)
                checks.Add(fire);
            if (pending is not null)
                notes.Add(pending);
        }
        if (criteria.MaxSteelRatio is { } ratio && worstSteel is { } calculated)
            checks.Add(ProjectSteelRatio(calculated, ac, ratio, worst.Combination, worst.X, worst.Forces));
        if (!circle && Math.Max(b, h) >= 5 * Math.Min(b, h) - 1e-9)
        {
            if (WallStrip(b, h, (leY, freeY), (leZ, freeZ), edge, gammaN, concrete, ordered.Select(c => (c.Name, c.S)).ToList()) is not { } wall)
                return Refuse(m, "PILAR_PAREDE_ESBELTO", "Lâmina de pilar-parede com λ ≥ 90: o processo aproximado de 15.9.3 não vale; aumente a espessura ou trave a lâmina.");
            checks.Add(wall);
        }

        // As barras do detalhamento (as gravadas ou as automáticas, também pela faixa do pilar-parede), para a tela e a folha.
        if (worstSteel is { } steel && steel <= 0.04 * ac * (1 + 1e-9))
        {
            var need = worst.Trail.Symbols.First(x => x.Name == "As").Value / 1e4;
            if (checks.FirstOrDefault(c => c.Id == "PILAR_PAREDE") is { } strip && WallSteel(strip, m) is var w && double.IsFinite(w))
                need = Math.Max(need, w);
            if ((model.Reinforcements.FirstOrDefault(r => r.Member == m.Id)?.Longitudinal is { } set ? new Detailing.AdoptedBars(set.Count, set.Diameter)
                : chosen?.Area >= need - 1e-12 ? chosen : AutoColumnBars(model, m, b, h, circle, need, criteria, above)) is { } bars)
                worst.Trail.Symbols = [.. worst.Trail.Symbols, Sym("n,adot", bars.Count, "", "barras longitudinais do detalhamento"),
                    Sym("φ,adot", bars.Diameter * 1000, "mm", "bitola das barras do detalhamento")];
        }

        foreach (var x in shears)
        {
            var u = x.Result.VRd2 > 0 ? x.Vd / x.Result.VRd2 : double.PositiveInfinity;
            checks.Add(new MemberCheck("CORTANTE", $"Força cortante{x.Name} (modelo I)", Norm with { Item = "17.4.2.2" }, x.At.Name, x.At.F.X, u,
                Step("CORTANTE", "Compressão das bielas e estribos", "VSd ≤ VRd2", u,
                    Sym("VSd", x.Vd, "kN", "cortante de cálculo"), Sym("bw", x.Width, "m", circle ? "diâmetro" : "largura"), Sym("d", x.Depth, "m", circle ? "altura útil, 0,8·D" : "altura útil"),
                    Sym("VRd2", x.Result.VRd2, "kN", "resistência das bielas"), Sym("Vc", x.Result.Vc, "kN", "parcela do concreto"),
                    Sym("VSd,t", x.Pulled > 0 ? x.Pulled : double.NaN, "kN", "maior cortante com a seção toda tracionada, onde Vc = 0"),
                    Sym("Asw/s", x.Result.AswPerS * 1e4, "cm²/m", x.Result.AswPerSMin > 0 ? "estribos (já com a mínima)" : "seção sem fissura e VSd ≤ Vc: bastam os estribos de 18.4.3 (17.4.1.1.2 c)"))) { Forces = x.At.F });
        }

        var (joint, opening) = JointChecks(model, m, b, h, circle, edge, gammaN, concrete, forces, combinations);
        if (joint is not null)
            checks.Add(joint);
        if (opening is not null)
            notes.Add(opening);
        if (adoptedBars is { } own)
        {
            var (end, weak) = EndConcreteCheck(model, m, b, h, !circle && Math.Max(b, h) >= 5 * Math.Min(b, h) - 1e-9, gammaN, concrete,
                c => circle ? RectangularColumnSection.Circular(b, own.Bars, c) : new RectangularColumnSection(b, h, own.Bars, c), forces, combinations);
            if (end is not null)
                checks.Add(end);
            if (weak is not null)
                notes.Add(weak);
        }

        static string Pt(double v) => v.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR"));
        if (tMax > 1e-3 && !twisted)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_DESPREZADA",
                $"Torção de até {Pt(tMax)} kN·m sem armadura própria: fica abaixo de {Pt(threshold)} kN·m, um quarto da que fissura a seção (ACI 318-19, 22.7.4.1)."));
        else if (twisted && twist is null)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "TORCAO_PILAR_NAO_VERIFICADA", $"A torção de até {Pt(tMax)} kN·m do pilar não foi verificada (17.5.1): o cobrimento não deixa parede para a seção vazada equivalente."));
        else if (twist is { } tw)
        {
            var (vRdZ, vRdY) = circle ? (BeamShear.ModelI(b, 0.8 * b, 0, concrete).VRd2, double.PositiveInfinity)
                : (BeamShear.ModelI(b, h - edge, vzMax, concrete).VRd2, BeamShear.ModelI(h, b - edge, vyMax, concrete).VRd2);
            (double V, double R)[] Shears(SectionForces f) => circle ? [(gammaN * Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz), vRdZ)]
                : [(gammaN * Math.Abs(f.Vz), vRdZ), (gammaN * Math.Abs(f.Vy), vRdY)];
            var (at, vd, vRd2, u) = ordered.SelectMany(c => c.S.SelectMany(f => Shears(f)
                .Select(v => (At: (c.Name, F: f), v.V, v.R, U: BeamTorsion.StrutUtilization(v.V, v.R, gammaN * f.T, tw.Result.TRd2))))).MaxBy(x => x.U);
            checks.Add(new MemberCheck("TORCAO", "Torção com cortante", Norm with { Item = "17.5.1 e 17.7.2.2" }, at.Name, at.F.X, u,
                Step("TORCAO", "Compressão das bielas com torção e cortante", "VSd/VRd2 + TSd/TRd2 ≤ 1", u,
                    Sym("TSd", gammaN * Math.Abs(at.F.T), "kN·m", "torção de cálculo"), Sym("VSd", vd, "kN", "cortante no mesmo ponto"),
                    Sym("TRd2", tw.Result.TRd2, "kN·m", "resistência das bielas à torção"), Sym("VRd2", vRd2, "kN", "resistência das bielas à cortante"),
                    Sym("he", tw.Result.He, "m", "espessura da parede equivalente"), Sym("Ae", tw.Result.Ae, "m²", "área da parede equivalente"),
                    Sym("A90/s", tw.Result.A90PerS * 1e4, "cm²/m", "estribo do maior TSd do lance, um ramo"),
                    Sym("Aramo/s", tw.Leg * 1e4, "cm²/m", "um ramo do estribo com a torção e metade da cortante calculada"),
                    Sym("Asl", tw.Result.Asl * 1e4, "cm²", "longitudinal do maior TSd do lance, já tirada das barras na flexo-compressão"))) { Forces = at.F });
            if (m.Length <= 2 * Math.Max(b, h) && shears.MaxBy(x => x.Vd / x.Result.VRd2) is { Result: not null } worstShear)
                checks.Add(ShortTwist(worstShear.At.Name, worstShear.At.F, worstShear.Vd, worstShear.Result.VRd2, m.Length, Math.Max(b, h)));
        }

        return new MemberCheckResult(m.Id, null, checks, notes);
    }

    /// <summary>
    /// Pilar-parede (maior lado ≥ 5 vezes o menor, 15.9.1): efeito localizado de 2ª ordem pelo processo aproximado de
    /// 15.9.3. A lâmina se divide em faixas de até 3t ≤ 1 m (<see cref="WallColumn.Strips"/>); a faixa mais comprimida,
    /// com Ni de Nd e do momento no plano e o momento fora do plano por metro vezes a largura, vira pilar isolado de
    /// espessura t com o ℓe fora do plano. O momento no plano é o da análise ou o mínimo de 11.3.3.4.3, que vale também para
    /// pilares-parede, com a 2ª ordem. null quando λ da lâmina passa de 90 (limite do processo).
    /// </summary>
    private static MemberCheck? WallStrip(double b, double h, (double Le, bool Free) aboutY, (double Le, bool Free) aboutZ, double edge, double gammaN,
        ConcreteDesignParameters concrete, IReadOnlyList<(string Name, IReadOnlyList<SectionForces> S)> combinations)
    {
        // b no eixo y e h no z: com b comprido a lâmina fica no plano y, o momento fora do plano é My (usa h) e ℓe é o de y.
        var alongY = b >= h;
        var (length, t, (le, free), (leIn, freeIn)) = alongY ? (b, h, aboutY, aboutZ) : (h, b, aboutZ, aboutY);
        if (le * Math.Sqrt(12) / t >= 90)
            return null;
        MemberCheck? worst = null;
        var worstAs = 0.0;
        foreach (var (name, raw) in combinations)
        {
            var s = raw.Select(f => f with { N = gammaN * f.N, My = gammaN * f.My, Mz = gammaN * f.Mz }).ToList();
            var nd = -s.Min(f => f.N);
            if (!(nd > 0))
                continue;
            Func<SectionForces, double> outOf = alongY ? f => f.My : f => f.Mz, inPlane = alongY ? f => f.Mz : f => f.My;
            // αb = 1 com o topo livre (15.8.2 c) ou o maior momento no meio do lance (15.8.2 b), com ele nas duas pontas.
            double Total(Func<SectionForces, double> of, double side, double other, double length, bool top, double n, double share, out ColumnMoment moment)
            {
                var (start, end, most) = (of(s[0]) * share, of(s[^1]) * share, s.Max(f => Math.Abs(of(f))) * share);
                var one = top || most > Math.Max(Math.Abs(start), Math.Abs(end)) + 1e-9;
                moment = ColumnSecondOrder.Design(other, side, length, n, one ? most : end, one ? most : start, concrete, alphaBIsOne: one);
                return Math.Max(moment.MdTotal, most);
            }

            var along = leIn * Math.Sqrt(12) / length <= 90 ? Total(inPlane, length, t, leIn, freeIn, nd, 1, out _)
                : Math.Max(s.Max(f => Math.Abs(inPlane(f))), nd * (0.015 + 0.03 * length));
            var strips = WallColumn.Strips(length, t, nd, along, 0);
            var strip = strips.MaxBy(x => x.Nd)!;
            if (!(strip.Nd > 0))
                continue;
            var share = strip.Width / length;
            var total = Total(outOf, t, strip.Width, le, free, strip.Nd, share, out var moment);
            var steel = RequiredSteel(strip.Width, t, edge, strip.Nd, (_, _) => [(total, 0)], concrete, out var reached);
            var asMin = ColumnDetailing.MinimumSteel(strip.Nd, strip.Width * t);
            var asReq = Math.Max(steel, asMin);
            var u = !reached ? double.PositiveInfinity
                : asReq > 0.04 * strip.Width * t ? asReq / (0.04 * strip.Width * t)
                : Section(strip.Width, t, edge, asReq, concrete).Utilization(strip.Nd, total, 0);
            if (worst is not null && !(asReq > worstAs || (asReq == worstAs && u > worst.Utilization)))
                continue;
            worstAs = asReq;
            worst = new MemberCheck("PILAR_PAREDE", "Pilar-parede: faixa mais comprimida", Norm with { Item = "15.9.3" }, name, 0, u,
                Step("PILAR_PAREDE", "Efeito localizado de 2ª ordem (faixa isolada)", "As,faixa ≤ 0,04·a·t e (Nd,i, Md,tot,i) dentro da resistência", u,
                    Sym("faixas", strips.Count, "", "número de faixas de largura até 3t ≤ 1 m"),
                    Sym("a", strip.Width, "m", "largura da faixa"), Sym("t", t, "m", "espessura da lâmina"),
                    Sym("ℓe", le, "m", "comprimento de flambagem fora do plano"), Sym("λ", moment.Lambda, "", "esbeltez da faixa"),
                    Sym("Nd,i", strip.Nd, "kN", "compressão da faixa (Nd e momento no plano)"), Sym("Md,plano", along, "kN·m", "momento no plano da lâmina (da análise ou o mínimo, 11.3.3.4.3)"),
                    Sym("M1d,i", moment.M1dA, "kN·m", "momento de 1ª ordem fora do plano na faixa (com o mínimo)"),
                    Sym("Md,tot,i", total, "kN·m", "momento total fora do plano na faixa"),
                    Sym("As,faixa", reached ? asReq * 1e4 : double.NaN, "cm²", reached ? "armadura da faixa" : "não passa nem com 8 % da faixa"),
                    Sym("As,faixa/m", reached ? asReq / strip.Width * 1e4 : double.NaN, "cm²/m", "a mesma por metro de lâmina"))) { Forces = s.MinBy(f => f.N) };
        }

        return worst;
    }

    /// <summary>
    /// Comprimento do pilar entre nós travados contra o deslocamento na direção <paramref name="dir"/> (horizontal),
    /// seguindo os lances colineares para cima e para baixo. Trava: apoio, barra não vertical com componente na direção,
    /// diafragma rígido ou laje horizontal que cobre o nó. Devolve também os nós sem travamento que ficaram no meio e se
    /// o topo do último lance fica livre nessa direção, e se o pé, que nasce em viga, só tem a rigidez lateral dela.
    /// </summary>
    private static (double Length, List<int>? Unbraced, bool FreeTop, bool LooseFoot) BracedLength(StructuralModel model, Member m, Vector3 dir)
    {
        var axis = Along(m, m.Start);
        var total = m.Length;
        List<int>? loose = null;
        var (free, based, hangs) = (false, false, false);
        foreach (var start in new[] { m.Start, m.End })
            for (var (at, n, seen) = (m, start, new HashSet<int> { m.Id }); ;)
            {
                var here = model.Members.Where(o => o.Id != at.Id && (o.Start.Id == n.Id || o.End.Id == n.Id)).ToList();
                var next = here.FirstOrDefault(o => Math.Abs(Vector3.Dot(Along(o, n), axis)) > 0.98 && IsConcrete(o.Material) && seen.Add(o.Id));
                var braced = Braced(n, here);
                if (braced || next is null)
                {
                    // shortcut: só o topo fica livre; a base que nasce em viga segue como travada por ela, com aviso (PE_SEM_TRAVAMENTO).
                    if (n.Z > (at.Start.Id == n.Id ? at.End : at.Start).Z)
                        free = !braced && !Held(n);
                    else
                        (based, hangs) = (braced || here.Count > 0 || Held(n), !braced && here.Count > 0 && !Held(n));
                    break;
                }

                (loose ??= []).Add(n.Id);
                total += next.Length;
                (at, n) = (next, next.Start.Id == n.Id ? next.End : next.Start);
            }

        // Pilar solto do resto do modelo nas duas pontas não balança em lugar nenhum: fica o biapoiado.
        return (total, loose, free && based, hangs);

        // Ligações que Braced não conta nos nós do meio e que também seguram o topo: laje inclinada, parede, casca, corpo rígido.
        bool Held(Node n) => OnSoil(model, n) || WallBelow(model, n) || model.Shells.Any(e => e.Nodes.Any(x => x.Id == n.Id))
            || model.RigidBodies.Any(r => r.Nodes.Any(x => x.Id == n.Id)) || model.EqualConstraints.Any(r => r.Nodes.Any(x => x.Id == n.Id))
            || model.Plates.Any(p => p.Kind == PlateKind.Slab && p.Outline.Min(v => v.X) - 0.01 <= n.X && n.X <= p.Outline.Max(v => v.X) + 0.01
                && p.Outline.Min(v => v.Y) - 0.01 <= n.Y && n.Y <= p.Outline.Max(v => v.Y) + 0.01
                && Math.Abs(Vector3.Dot(PlaneGeometry.Normal(p.Outline), new Vector3(n.X, n.Y, n.Z) - p.Outline[0])) < 0.01);

        bool Braced(Node n, List<Member> here) =>
            model.Supports.Any(s => s.Node.Id == n.Id)
            || here.Any(o => Math.Abs(Along(o, n).Z) < 0.7 && Math.Abs(Vector3.Dot(Along(o, n), dir)) > 0.2)
            || model.Diaphragms.Any(d => d.Nodes.Any(x => x.Id == n.Id))
            || model.Plates.Any(p => p.Kind == PlateKind.Slab && p.Outline.All(v => Math.Abs(v.Z - n.Z) < 0.01)
                && p.Outline.Min(v => v.X) - 0.01 <= n.X && n.X <= p.Outline.Max(v => v.X) + 0.01
                && p.Outline.Min(v => v.Y) - 0.01 <= n.Y && n.Y <= p.Outline.Max(v => v.Y) + 0.01);
    }

    /// <summary>O lance (ou a prumada dele) acaba em cima sem nada que o trave em alguma das duas direções da seção.</summary>
    public static bool HasFreeTop(StructuralModel model, Member m) => m.LocalAxes() is var a
        && Enumerable.Range(1, 2).Any(i => BracedLength(model, m, new Vector3(a[i, 0], a[i, 1], a[i, 2])).FreeTop);

    // ℓe digitado, K digitado vezes o lance ou, sem nenhum dos dois, a distância entre travamentos (2ℓ com o topo livre, 15.6).
    private static double Le(BucklingAxis? axis, Member m, double braced, bool freeTop) =>
        axis is null ? (freeTop ? 2 : 1) * braced : axis.Length ?? (axis.Factor ?? 1.0) * m.Length;

    private static CriteriaIssue FreeTopNote(string axis, double le) => new(CriteriaIssueKind.Note, "FLAMBAGEM_TOPO_LIVRE",
        $"Em torno de {axis} nada trava o topo do pilar: ℓe = {le.ToString("0.00", CultureInfo.GetCultureInfo("pt-BR"))} m, como pilar engastado na base e livre no topo (15.6). Informe ℓe se houver travamento fora do modelo.");

    /// <summary>
    /// Momento total numa direção ("side" é o lado na direção da flexão, "other" o outro) em função da armadura total.
    /// Até λ = 90 não depende dela (curvatura aproximada); acima, pelo diagrama M, N, 1/r da seção armada (até 140) ou
    /// pelo método geral; null quando o pilar perde estabilidade com essa armadura.
    /// </summary>
    private static Func<double, IReadOnlyList<ReinforcingBar>?, double?> Direction(double side, double other, double le, double lambda, double nd, double mTop, double mBottom,
        double mMax, double ecc, double edge, ConcreteDesignParameters concrete, bool circle = false, bool minimumFloor = true, bool turned = false)
    {
        if (lambda <= 90)
        {
            var total = Math.Max(ColumnSecondOrder.Design(other, side, le, nd, mTop, mBottom, concrete,
                area: circle ? Math.PI * side * side / 4 : null, gyration: circle ? side / 4 : null, minimumFloor: minimumFloor).MdTotal, mMax);
            return (_, _) => total;
        }

        // Com as barras no lugar, a rigidez sai delas; sem elas, das 8 do cálculo.
        return (steel, bars) =>
        {
            var section = bars is null ? Section(other, side, edge, steel, concrete, circle)
                : Shared(bars, other, side, concrete, circle, turned, mirrored: false);
            double Total(RectangularColumnSection s) => (lambda <= 140
                ? ColumnSecondOrder.DesignWithDiagram(s, le, nd, mTop, mBottom, ecc)
                : ColumnSecondOrder.GeneralMethod(s, le, nd, mTop, mBottom, ecc)).MdTotal;
            try
            {
                var total = Total(section);
                // Barra fora do meio da face: a rigidez muda com o sentido da flexão, e vale o maior momento dos dois.
                if (bars is not null && !circle && section.Senses.Count > 1)
                    total = Math.Max(total, Total(Shared(bars, other, side, concrete, circle, turned, mirrored: true)));
                return Math.Max(total, mMax + nd * ecc);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        };
    }

    // A seção de cada arranjo testado, uma vez só: montar as fibras custava mais que a conta, em cada combinação.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<ReinforcingBar>, System.Collections.Concurrent.ConcurrentDictionary<(ConcreteDesignParameters, bool Turned, bool Mirrored), RectangularColumnSection>> SharedSections = [];

    // turned: a seção deitada, para a flexão na outra direção; mirrored: com a outra face comprimida.
    private static RectangularColumnSection Shared(IReadOnlyList<ReinforcingBar> bars, double width, double height, ConcreteDesignParameters concrete, bool circle, bool turned, bool mirrored) =>
        SharedSections.GetOrCreateValue(bars).GetOrAdd((concrete, turned, mirrored), _ =>
        {
            ReinforcingBar[] placed = [.. bars.Select(r => turned ? r with { X = r.Y, Y = r.X } : r).Select(r => mirrored ? r with { Y = -r.Y } : r)];
            return circle ? RectangularColumnSection.Circular(height, placed, concrete) : new RectangularColumnSection(width, height, placed, concrete);
        });

    // 8 barras iguais: cantos e meios dos lados, a "edge" das faces; a seção trabalha em Mx com altura "height".
    // No círculo, 8 barras a 45° no raio D/2 − edge.
    private static RectangularColumnSection Section(double width, double height, double edge, double total, ConcreteDesignParameters concrete,
        bool circle = false)
    {
        if (circle)
        {
            var r = width / 2 - edge;
            return RectangularColumnSection.Circular(width,
                [.. Enumerable.Range(0, 8).Select(i => new ReinforcingBar(r * Math.Cos(i * Math.PI / 4), r * Math.Sin(i * Math.PI / 4), Math.Max(total, 1e-9) / 8))],
                concrete);
        }


        var (x, y, a) = (width / 2 - edge, height / 2 - edge, Math.Max(total, 1e-9) / 8);
        return new RectangularColumnSection(width, height,
            [new(-x, -y, a), new(x, -y, a), new(x, y, a), new(-x, y, a), new(0, -y, a), new(0, y, a), new(-x, 0, a), new(x, 0, a)], concrete);
    }

    private static bool Passes(double b, double h, double edge, double nd, Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?> moments,
        ConcreteDesignParameters concrete, double total, int directions = 72, bool circle = false)
    {
        if (moments(total, null) is not { } cases) return false;
        var section = Section(b, h, edge, total, concrete, circle);
        return cases.All(c => section.Utilization(nd, c.Y, c.Z, directions) <= 1);
    }

    // Área total de 8 barras iguais para utilização ≤ 1, por bissecção até 8 % de Ac (passo de 8 %/1024); os momentos
    // podem depender dela.
    private static double RequiredSteel(double b, double h, double edge, double nd, Func<double, IReadOnlyList<ReinforcingBar>?, (double Y, double Z)[]?> moments,
        ConcreteDesignParameters concrete, out bool reached, bool circle = false)
    {
        double lo = 0, hi = 0.08 * (circle ? Math.PI * b * b / 4 : b * h);
        reached = Passes(b, h, edge, nd, moments, concrete, hi, circle: circle);
        if (!reached)
            return hi;
        if (Passes(b, h, edge, nd, moments, concrete, 1e-9, circle: circle))
            return 0;
        for (var i = 0; i < 10; i++)
        {
            var mid = (lo + hi) / 2;
            if (Passes(b, h, edge, nd, moments, concrete, mid, circle: circle)) hi = mid; else lo = mid;
        }

        return hi;
    }

    private static TrailSymbol Sym(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    private static CalcStep Step(string id, string title, string formula, double utilization, params TrailSymbol[] symbols) => new()
    {
        Id = id,
        Title = title,
        Formula = formula,
        Symbols = symbols,
        Value = utilization,
        Norm = Norm,
        Verdict = new TrailVerdict(utilization <= 1, utilization),
    };
}
