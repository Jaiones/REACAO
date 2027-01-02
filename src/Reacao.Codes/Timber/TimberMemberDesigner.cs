using Reacao.Catalogs.Materials;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Timber;

/// <summary>
/// Verificação de barras de madeira maciça pela ABNT NBR 7190-1:2022, seções retangular e circular (as roliças pelo
/// diâmetro da seção): tração (6.3.2), compressão e esbeltez (6.3.3, 6.5.3), flexão simples e oblíqua (6.3.4, 6.3.5),
/// flexotração (6.3.6), flexocompressão (6.3.7), estabilidade (6.5.4, 6.5.5), cisalhamento (6.4.2) e estabilidade
/// lateral da viga retangular (6.5.6). A classe vem do nome do material (D20 a D60, C14 a C50); k_mod, umidade e produto
/// vêm do critério da barra (<see cref="TimberCriteria"/>). Unidades: kN e m.
/// </summary>
public sealed class TimberMemberDesigner : IMemberDesigner
{
    public IReadOnlyList<MemberCheckResult> Check(StructuralModel model, IDesignForces forces, IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default, Action? memberChecked = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var wind = WindLed(model, ultimate);
        var others = ultimate.Except(wind).ToList();
        var timber = model.Members.Where(m => m.Material.Kind == MaterialKind.Timber && (memberIds is null || memberIds.Contains(m.Id))).Select(m => m.Id).ToList();
        var joints = TimberBuiltUpDesign.Joints(model, forces, ultimate);
        var roof = new TimberRoof(model, forces, ultimate);
        return MemberChecksRunner.Each(model, timber, cancellationToken, memberChecked, m =>
        {
            var piece = DesignPiece.Of(model, m, out var pieceNote);
            var length = piece?.Length ?? m.Length;
            var r = CheckMember(model, m, forces, wind.Count == 0 ? ultimate : others, length);
            if (wind.Count > 0)
                r = Worst(r, CheckMember(model, m, forces, wind, length, TimberLoadClass.Instantaneous));
            r = roof.WithBracing(m, r, length);
            r = roof.WithConstructionLoad(m, r, length);
            if (joints.TryGetValue(m.Id, out var j))
                r = r with { Checks = r.Checks.Concat(j.Checks).ToList(), Notes = r.Notes.Concat(j.Notes).ToList() };
            if (ClassNote(m.Material) is { } classNote)
                r = r with { Notes = r.Notes.Append(classNote).ToList() };
            return pieceNote is null ? r : r with { Notes = r.Notes.Append(pieceNote).ToList() };
        });
    }

    /// <summary>
    /// Combinações com o vento como ação variável principal, de classe instantânea (5.8.4.1, Tabela 4): o vento entra com o
    /// maior coeficiente entre as variáveis. Vazio quando as outras combinações não trazem as cargas permanentes com o mesmo
    /// coeficiente, porque então a permanente, de longa duração, só seria vista com o k_mod do vento.
    /// </summary>
    internal static IReadOnlyList<string> WindLed(StructuralModel model, IReadOnlyList<string> ultimate)
    {
        static double Top(LoadCombination c, Func<LoadNature, bool> nature) => c.Terms.Where(t => nature(t.Case.Nature)).Select(t => Math.Abs(t.Factor)).DefaultIfEmpty(0).Max();
        var known = model.Combinations.Where(c => ultimate.Contains(c.Name)).ToList();
        var led = known.Where(c => Top(c, n => n == LoadNature.Wind) is > 0 and var w && w > Top(c, n => n is not (LoadNature.Wind or LoadNature.Permanent))).ToList();
        var rest = known.Except(led).ToList();
        double Dead(List<LoadCombination> set, LoadCase g) => set.SelectMany(c => c.Terms).Where(t => t.Case == g).Select(t => t.Factor).DefaultIfEmpty(0).Max();
        return led.SelectMany(c => c.Terms).Select(t => t.Case).Where(g => g.Nature == LoadNature.Permanent).Distinct().All(g => Dead(rest, g) >= Dead(led, g) - 1e-9)
            && rest.Count > 0 ? led.Select(c => c.Name).ToList() : [];
    }

    /// <summary>Junta as verificações das combinações comuns e das de vento principal: em cada uma, a de maior aproveitamento.</summary>
    private static MemberCheckResult Worst(MemberCheckResult common, MemberCheckResult wind)
    {
        static bool Idle(MemberCheckResult r) => r.Notes.Any(n => n.Id == "SEM_ESFORCOS");
        if (Idle(wind) || (common.Checks.Count == 0 && !Idle(common)))
            return common;
        if (Idle(common))
            return wind;
        static (string, string) Key(MemberCheck c) => (c.Id, c.Trail.Title);
        var checks = common.Checks.Concat(wind.Checks).GroupBy(Key).Select(g => g.MaxBy(c => c.Utilization)!).ToList();
        var seen = common.Notes.Select(n => n.Message).ToHashSet();
        return common with { Checks = checks, Notes = [.. common.Notes, .. wind.Notes.Where(n => !seen.Contains(n.Message)).Select(n => n with { Message = "Vento como ação principal: " + n.Message })] };
    }

    /// <summary>
    /// Classe da madeira: a do campo <see cref="Material.Grade"/> (formato 48) ou, sem ele, a do nome inteiro ("D40") ou de
    /// uma palavra dele ("Eucalipto D40"). <see cref="Material.Fck"/> troca o f_c0,k da classe; sem classe ele não basta,
    /// porque faltam f_v0,k e E_0. Com f_c0,k abaixo do da classe, f_v0,k, E_0 e G caem também: o menor entre a proporção
    /// do f_c0,k e a classe mais forte da mesma família que não passa do f_c0,k dado (sem ela, só a proporção); acima, ficam
    /// os da classe. Nula se não houver classe da NBR 7190-1.
    /// </summary>
    public static TimberClass? ClassOf(Material material)
    {
        if ((Find(material.Grade) ?? Find(material.Name)) is not { } c)
            return null;
        if (material.Fck is not (> 0 and var f) || Math.Abs(f - c.Fc0k) <= 1)
            return c;
        var named = c with { Name = $"{c.Name} (f_c0,k = {f / 1000:0.#} MPa)", Fc0k = f };
        if (f >= c.Fc0k)
            return named;
        var ratio = f / c.Fc0k;
        var below = TimberClasses.All.Where(x => x.Name[0] == c.Name[0] && x.Fc0k <= f + 1).MaxBy(x => x.Fc0k);
        double Least(double own, double? other) => Math.Min(own * ratio, other ?? double.PositiveInfinity);
        return named with
        {
            Fv0k = Least(c.Fv0k, below?.Fv0k),
            E0Mean = Least(c.E0Mean, below?.E0Mean),
            GMean = Least(c.ShearModulus, below?.ShearModulus),
        };
    }

    private static TimberClass? Find(string? text) => string.IsNullOrWhiteSpace(text) ? null
        : TimberClasses.Find(text.Trim())
          ?? text.Split([' ', '_', '-', '/', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries).Select(TimberClasses.Find).FirstOrDefault(c => c is not null);

    /// <summary>Aviso quando o campo do material (classe ou f_c0,k) discorda da classe no nome: vale o campo.</summary>
    private static CriteriaIssue? ClassNote(Material material)
    {
        if (Find(material.Name) is not { } named)
            return null;
        var grade = Find(material.Grade);
        var differs = grade is not null && grade.Name != named.Name;
        var fck = material.Fck is > 0 and var f && Math.Abs(f - (grade ?? named).Fc0k) > 1 ? f : (double?)null;
        if (!differs && fck is null)
            return null;
        var field = string.Join(" e ", new[] { differs ? $"classe {grade!.Name}" : null, fck is { } v ? $"f_c0,k = {v / 1000:0.#} MPa" : null }.Where(t => t is not null));
        return new(CriteriaIssueKind.Note, "MADEIRA_CLASSE_DIVERGE", $"O material \"{material.Name}\" tem {field} nos dados, diferente da classe {named.Name} do nome: a verificação usa os dados. Corrija o nome ou os dados do material.");
    }

    private static MemberCheckResult Refuse(Member m, string id, string message, CriteriaIssueKind kind = CriteriaIssueKind.Error) =>
        new(m.Id, null, [], [new CriteriaIssue(kind, id, message)]);

    /// <summary>
    /// Área líquida pelas ligações de madeira nas pontas da barra (NBR 7190-1:2022, 6.3.2 e 6.3.3). Pinos: furos de diâmetro
    /// d (pregos e pinos; pré-furação até d, 7.1.11) ou d + 1 mm (parafusos passantes, 7.1.11) atravessando b, com o maior
    /// número de pinos que cabe numa seção ao longo de h pelos espaçamentos mínimos da Tabela 14 (a2 e a4,c = 3d; a2 = 4d nos
    /// parafusos), porque o arranjo não é gravado: a favor da segurança. Entalhe: a barra que recebe o dente perde e·b.
    /// </summary>
    private static (double Area, CriteriaIssue Note) NetArea(StructuralModel model, Member m, Solid sec, double gross, bool spaced)
    {
        var joints = model.TimberJoints.Where(j => j.Members.Contains(m.Id) && (j.Node == m.Start.Id || j.Node == m.End.Id)).ToList();
        if (joints.Count == 0)
            return (gross, new(CriteriaIssueKind.Note, "MADEIRA_AREA_BRUTA", "Sem ligação de madeira gravada nas pontas: tensões na área bruta, sem descontar furos e entalhes.", Nbr7190.Ref("6.3.2")));
        if (spaced || sec.Circle)
            return (gross, new(CriteriaIssueKind.Note, "MADEIRA_AREA_LIQUIDA_PENDENTE", "Ligação de madeira na ponta de coluna de peças afastadas ou de seção circular: furos e entalhes não descontados; confira a área líquida.", Nbr7190.Ref("6.3.2")));
        var loss = 0.0;
        var parts = new List<string>();
        foreach (var j in joints)
        {
            double? cut = j switch
            {
                { Kind: TimberJointKind.Dowel, Fastener: { Type: not TimberFastenerType.Glued, Diameter: > 0 } f, Count: > 0 } => Holes(f, j.Count),
                { Kind: TimberJointKind.Notch } when j.Members[0] == m.Id => 0,
                { Kind: TimberJointKind.Notch, Depth: > 0 and var e } => e * sec.B,
                _ => null,
            };
            if (cut is null)
                return (gross, new(CriteriaIssueKind.Note, "MADEIRA_AREA_LIQUIDA_PENDENTE", $"Ligação de madeira {j.Id} sem os dados do pino ou do entalhe: furos e entalhes não descontados; confira a área líquida.", Nbr7190.Ref("6.3.2")));
            if (cut > loss)
                loss = cut.Value;
            parts.Add($"ligação {j.Id}: {cut.Value * 1e4:0.##} cm²");
        }

        double Holes(TimberFastener f, int count)
        {
            var d = f.Diameter;
            var d0 = f.Type == TimberFastenerType.Bolt ? d + 0.001 : d;
            var a2 = f.Type is TimberFastenerType.Bolt or TimberFastenerType.Screw ? 4 * d : 3 * d;
            var rows = Math.Clamp((int)Math.Floor((sec.H - 2 * 3 * d) / a2 + 1e-9) + 1, 1, count);
            return rows * d0 * sec.B;
        }

        var net = gross - loss;
        if (net <= 0)
            return (gross, new(CriteriaIssueKind.Note, "MADEIRA_AREA_LIQUIDA_PENDENTE", "Os furos ou o entalhe das ligações tomam a seção inteira: confira a ligação.", Nbr7190.Ref("6.3.2")));
        return (net, new(CriteriaIssueKind.Note, "MADEIRA_AREA_LIQUIDA", $"Tração e compressão na área líquida: A = {gross * 1e4:0.##} − {loss * 1e4:0.##} = {net * 1e4:0.##} cm² (pior ponta; {string.Join("; ", parts)}). Pinos atravessando b, com o maior número que cabe numa seção pelos espaçamentos mínimos.", Nbr7190.Ref("6.3.2", "Tabela 14")));
    }

    /// <summary>Seção maciça reconhecida pelas propriedades: retângulo b × h (h na direção z local) ou círculo de diâmetro d.</summary>
    /// <summary>
    /// Nota quando a seção fica abaixo do mínimo de 9.2.1. Terça, contraventamento e tirante contam como peça secundária. É
    /// nota, e não reprovação, porque a norma aceita menos em estrutura industrializada com comprovação.
    /// </summary>
    private static CriteriaIssue? MinSectionNote(Solid sec, (int N, double B, double H)? spaced, MemberRole role)
    {
        var secondary = role is MemberRole.Purlin or MemberRole.Brace or MemberRole.Tie;
        var (b, h) = spaced is { } p ? (p.B, p.H) : (sec.B, sec.H);
        var area = sec.Circle ? Math.PI * b * b / 4 : b * h;
        var (minArea, minT) = Nbr7190.MinSection(secondary, spaced is not null);
        if (area >= minArea * (1 - 1e-3) && Math.Min(b, h) >= minT * (1 - 1e-3))
            return null;
        return new(CriteriaIssueKind.Note, "MADEIRA_SECAO_MINIMA",
            $"Seção de {area * 1e4:0.#} cm² e {Math.Min(b, h) * 100:0.#} cm de espessura{(spaced is null ? "" : " por peça")}, abaixo do mínimo da norma para peça {(secondary ? "secundária" : "principal")} "
            + $"({minArea * 1e4:0} cm² e {minT * 100:0.#} cm): aumente a seção, ou comprove a menor se a estrutura for industrializada.", Nbr7190.Ref("9.2.1"));
    }

    internal sealed record Solid(bool Circle, double B, double H)
    {
        public static Solid? Of(Section s)
        {
            if (!(s.Area > 0 && s.InertiaY > 0 && s.InertiaZ > 0))
                return null;
            var d = Math.Sqrt(4 * s.Area / Math.PI);
            if (Math.Abs(s.InertiaY - s.InertiaZ) <= 1e-6 * s.InertiaY && Math.Abs(s.InertiaY - Math.PI * Math.Pow(d, 4) / 64) <= 1e-3 * s.InertiaY)
                return new(true, d, d);
            double h = Math.Sqrt(12 * s.InertiaY / s.Area), b = Math.Sqrt(12 * s.InertiaZ / s.Area);
            return Math.Abs(b * h - s.Area) <= 1e-3 * s.Area ? new(false, b, h) : null;
        }

        public double Wy => Circle ? Math.PI * Math.Pow(B, 3) / 32 : B * H * H / 6;

        public double Wz => Circle ? Wy : H * B * B / 6;

        public double Km => Circle ? 1.0 : 0.7;
    }

    internal static MemberCheckResult CheckMember(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations, double length,
        TimberLoadClass? load = null)
    {
        var design = model.EffectiveDesign(m);
        if (design.ExcludeFromDesign)
            return Refuse(m, "FORA_DO_DIMENSIONAMENTO", "Barra fora do dimensionamento.", CriteriaIssueKind.Note);
        if (ClassOf(m.Material) is not { } timber)
            return Refuse(m, "MADEIRA_SEM_CLASSE", $"A madeira \"{m.Material.Name}\" não diz a classe da NBR 7190-1 (D20 a D60, C14 a C50), então faltam f_c0,k e f_v0,k. Informe a classe nos dados do material ou ponha no nome, por exemplo \"Ipê D60\".");
        // Peça composta do modelo (formato 40): a viga vai ao método γ; a coluna de peças afastadas usa a seção das n peças
        // juntas (b = n·b_1, h = h_1, com h na direção z local) e a esbeltez efetiva de 6.8.2 em torno de z.
        var builtUp = model.TimberBuiltUps.FirstOrDefault(b => b.Member == m.Id);
        var spaced = builtUp is { Kind: TimberBuiltUpKind.SpacedColumn, Pieces: { } n } ? (N: n, builtUp.Layers[0].B, builtUp.Layers[0].H) : default((int N, double B, double H)?);
        var solid = spaced is { } sp ? new Solid(false, sp.N * sp.B, sp.H) : Solid.Of(m.Section);
        if (!m.IsPrismatic || (solid is null && builtUp?.Kind != TimberBuiltUpKind.Beam))
            return Refuse(m, "SECAO_NAO_MACICA", "A verificação de madeira cobre seções maciças retangulares e circulares de barra prismática, por enquanto.");
        TimberCriteria criteria;
        try
        {
            criteria = TimberCriteria.For(model, m);
            if (load is { } forced)
                criteria = criteria with { Load = forced };
        }
        catch (FormatException e)
        {
            return Refuse(m, "CRITERIO_INVALIDO", e.Message);
        }

        if (combinations.Count == 0)
            return Refuse(m, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");
        var all = combinations.SelectMany(c => forces.Stations(m.Id, c).Select(f => (C: c, F: f))).ToList();
        if (all.All(t => t.F.IsZero))
            return Refuse(m, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas (ausentes ou todos nulos, como no tirante desligado na compressão).");

        var s = Nbr7190.Strengths(timber, criteria.Load, criteria.Moisture, criteria.Product, criteria.Kmod3);
        if (builtUp?.Kind == TimberBuiltUpKind.Beam)
        {
            var (bc, bn) = TimberBuiltUpDesign.Beam(builtUp, timber, s, length, all);
            // O cálculo usa a seção da barra, maciça; os pinos escorregam: a flecha cresce na razão E·I/(EI)_ef, com K_ser (6.7.2 e 7.1.12).
            var flexible = TimberBuiltUpDesign.GammaBeam(builtUp, timber, length, service: true)?.Stiffness;
            if (Deflection(model, m, forces, criteria, length, flexible) is { } bd)
                bc.Add(bd);
            return new MemberCheckResult(m.Id, null, bc, [.. bn, .. PendingChecks.ActiveDeflectionNote(model, m)]);
        }

        var sec = solid!;
        var a = spaced is { } sa ? sa.N * sa.B * sa.H : m.Section.Area;
        var notes = new List<CriteriaIssue>
        {
            new(CriteriaIssueKind.Note, "MADEIRA_KMOD", $"k_mod = {s.Kmod:0.00#} (classe de carregamento {(int)criteria.Load + 1} e de umidade {criteria.Moisture}{(criteria.Product == TimberProduct.Glued ? $"; k_mod3 = {criteria.Kmod3 ?? Nbr7190.GluedKmod3:0.00##} da madeira colada" : string.Empty)}), γ_w = 1,4 nas tensões normais e 1,8 no cisalhamento.", Nbr7190.Ref(criteria.Product == TimberProduct.Glued ? "5.8.4, 5.8.5 e 6.7.4.9" : "5.8.4 e 5.8.5")),
        };
        // Área líquida (6.3.2 e 6.3.3) pelas ligações de madeira gravadas nas pontas; sem ligação no modelo, a bruta, com nota.
        var (an, netNote) = NetArea(model, m, sec, a, spaced is not null);
        notes.Add(netNote);
        var checks = new List<MemberCheck>();
        void Add(string title, (string C, SectionForces F) at, CalcStep trail) =>
            checks.Add(new MemberCheck(trail.Id, title, trail.Norm!, at.C, at.F.X, trail.Verdict!.Utilization, trail) { Forces = at.F });
        TrailSymbol Sym(string name, double v, string unit, string meaning) => new(name, v, unit, meaning);

        // Esbeltez nos dois eixos (6.5.3), com L_0 = K_E·L.
        var l0y = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
        var l0z = (design.BucklingZ ?? new BucklingAxis()).EffectiveLength(length);
        var lambdaY = spaced is { } sy ? l0y * Math.Sqrt(12) / sy.H : l0y / Math.Sqrt(m.Section.InertiaY / a);
        var lambdaZ = l0z / Math.Sqrt(m.Section.InertiaZ / a);
        if (spaced is { } sz)
        {
            if (TimberBuiltUpDesign.Eta(builtUp!, criteria.Load) is not { } eta || builtUp!.SpacerSpacing is not { } l1)
                return Refuse(m, "MADEIRA_COMPOSTA_DADOS", "Coluna de peças afastadas: falta a distância entre espaçadores, ou a ligação está fora da Tabela 12 (parafuso só com espaçadores interpostos).");
            var column = Nbr7190Composite.Spaced(sz.N, sz.B, sz.H, builtUp.Gap ?? 0, l0z, l1, eta, builtUp.Interposed);
            lambdaZ = column.Effective;
            notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_COLUNA_AFASTADA",
                $"Coluna de {sz.N} peças afastadas: λ_ef,z = √(λ² + η·(n/2)·λ_1²) = {column.Effective:0.#} (η = {eta:0.#}, λ_1 = {column.Lambda1:0.#})"
                + (column.LocalExempt ? "; trechos entre espaçadores dispensados da verificação local." : "; trechos entre espaçadores fora da dispensa de 6.8.2: verifique cada peça entre espaçadores.")
                + " A flexão em z usa as peças juntas, sem o afastamento (a favor da segurança).", Nbr7190.Ref("6.8.2", "Tabela 12")));
        }
        var relY = Nbr7190.RelativeSlenderness(lambdaY, s);
        var relZ = Nbr7190.RelativeSlenderness(lambdaZ, s);
        var kcy = Nbr7190.Kc(relY, s.BetaC);
        var kcz = Nbr7190.Kc(relZ, s.BetaC);

        var tension = all.MaxBy(t => t.F.N);
        if (tension.F.N > 0)
            Add("Tração", tension, Nbr7190.Stress("nbr7190.tracao", "Tração paralela às fibras", "σ_Nt,d = N_t,d/A ≤ f_t0,d", "6.3.2",
                tension.F.N / an, s.Ft0d, "σ_Nt,d", "f_t0,d", Sym("N_t,d", tension.F.N, "kN", "força de tração"), Sym("A", an, "m²", "área líquida")));
        // Só acima do ruído numérico: na viga à flexão a tração residual do cálculo não faz dela uma peça tracionada.
        if (tension.F.N > 1e-3 * an * s.Ft0d)
        {
            var lambda = Math.Max(lambdaY, lambdaZ);
            Add("Esbeltez à tração", tension, new CalcStep
            {
                Id = "nbr7190.esbeltez-tracao",
                Title = "Esbeltez da peça tracionada",
                Formula = "λ = L_0/√(I/A) ≤ 50·√12 (L_0 ≤ 50 vezes a dimensão transversal)",
                Symbols = [Sym("λ_y", lambdaY, "", "esbeltez em y"), Sym("λ_z", lambdaZ, "", "esbeltez em z")],
                Value = lambda,
                Norm = Nbr7190.Ref("9.3"),
                Verdict = new TrailVerdict(lambda <= Nbr7190.MaxTensionSlenderness, lambda / Nbr7190.MaxTensionSlenderness),
            });
        }

        if (MinSectionNote(sec, spaced, design.Role) is { } minSection)
            notes.Add(minSection);

        var compression = all.MinBy(t => t.F.N);
        var compressed = compression.F.N < 0;
        if (compressed)
        {
            Add("Compressão", compression, Nbr7190.Stress("nbr7190.compressao", "Compressão paralela às fibras", "σ_Nc,d = N_c,d/A ≤ f_c0,d", "6.3.3",
                -compression.F.N / an, s.Fc0d, "σ_Nc,d", "f_c0,d", Sym("N_c,d", -compression.F.N, "kN", "força de compressão"), Sym("A", an, "m²", "área líquida")));
            if (!design.SkipBuckling)
            {
                var lambda = Math.Max(lambdaY, lambdaZ);
                var trail = new CalcStep
                {
                    Id = "nbr7190.esbeltez",
                    Title = "Esbeltez da peça comprimida",
                    Formula = "λ = L_0/√(I/A) ≤ 140",
                    Symbols = [Sym("L_0,y", l0y, "m", "comprimento de flambagem em y"), Sym("L_0,z", l0z, "m", "comprimento de flambagem em z"),
                        Sym("λ_y", lambdaY, "", "esbeltez em y"), Sym("λ_z", lambdaZ, "", "esbeltez em z")],
                    Value = lambda,
                    Norm = Nbr7190.Ref("6.5.3", "Tabela 7"),
                    Verdict = new TrailVerdict(lambda <= Nbr7190.MaxSlenderness, lambda / Nbr7190.MaxSlenderness),
                };
                Add("Esbeltez", compression, trail);
            }
        }

        // Flexão, flexotração, flexocompressão e estabilidade em cada estação; vale a pior de cada.
        (CalcStep T, (string, SectionForces) At)? bending = null, tensionBending = null, compressionBending = null, stability = null;
        void Keep(ref (CalcStep, (string, SectionForces))? worst, CalcStep step, (string, SectionForces) at)
        {
            if (worst is null || step.Value > worst.Value.Item1.Value)
                worst = (step, at);
        }

        foreach (var t in all)
        {
            double sMy = Math.Abs(t.F.My) / sec.Wy, sMz = Math.Abs(t.F.Mz) / sec.Wz;
            var moment = sMy > 0 || sMz > 0;
            if (moment && t.F.N == 0)
                Keep(ref bending, Nbr7190.Combined("nbr7190.flexao", "Flexão simples", t.F.My != 0 && t.F.Mz != 0 ? "6.3.5" : "6.3.4", 0, "0", sMy, sMz, s.Fmd, sec.Km), t);
            if (moment && t.F.N > 0)
                Keep(ref tensionBending, Nbr7190.Combined("nbr7190.flexotracao", "Flexotração", "6.3.6", t.F.N / an / s.Ft0d, "σ_Nt,d/f_t0,d", sMy, sMz, s.Fmd, sec.Km,
                    Sym("σ_Nt,d", t.F.N / an, "kN/m²", "tensão de tração"), Sym("f_t0,d", s.Ft0d, "kN/m²", "resistência de cálculo à tração")), t);
            if (t.F.N < 0)
            {
                var sN = -t.F.N / a;
                if (moment)
                    Keep(ref compressionBending, Nbr7190.Combined("nbr7190.flexocompressao", "Flexocompressão", "6.3.7", Math.Pow(sN / s.Fc0d, 2), "(σ_Nc,d/f_c0,d)²", sMy, sMz, s.Fmd, sec.Km,
                        Sym("σ_Nc,d", sN, "kN/m²", "tensão de compressão"), Sym("f_c0,d", s.Fc0d, "kN/m²", "resistência de cálculo à compressão")), t);
                if (!design.SkipBuckling && (relY > 0.3 || relZ > 0.3))
                {
                    // k_cy multiplica o termo com M_y em cheio; k_cz, o termo com M_z em cheio (6.5.5).
                    var first = sN / (kcy * s.Fc0d) + sMy / s.Fmd + sec.Km * sMz / s.Fmd;
                    var second = sN / (kcz * s.Fc0d) + sec.Km * sMy / s.Fmd + sMz / s.Fmd;
                    var u = Math.Max(first, second);
                    Keep(ref stability, new CalcStep
                    {
                        Id = "nbr7190.estabilidade",
                        Title = "Estabilidade da peça comprimida",
                        Formula = "σ_Nc,d/(k_c,y·f_c0,d) + σ_My,d/f_m,d + k_M·σ_Mz,d/f_m,d ≤ 1 e σ_Nc,d/(k_c,z·f_c0,d) + k_M·σ_My,d/f_m,d + σ_Mz,d/f_m,d ≤ 1",
                        Symbols = [Sym("λ_rel,y", relY, "", "esbeltez relativa em y (6.5.4)"), Sym("λ_rel,z", relZ, "", "esbeltez relativa em z (6.5.4)"),
                            Sym("β_c", s.BetaC, "", "fator do produto"), Sym("k_c,y", kcy, "", "coeficiente de estabilidade em y"), Sym("k_c,z", kcz, "", "coeficiente de estabilidade em z"),
                            Sym("σ_Nc,d", sN, "kN/m²", "tensão de compressão"), Sym("σ_My,d", sMy, "kN/m²", "flexão de M_y"), Sym("σ_Mz,d", sMz, "kN/m²", "flexão de M_z"),
                            Sym("f_c0,d", s.Fc0d, "kN/m²", "resistência de cálculo à compressão"), Sym("f_m,d", s.Fmd, "kN/m²", "resistência de cálculo à flexão"),
                            Sym("k_M", sec.Km, "", "0,7 na seção retangular, 1,0 nas demais (6.3.5)"), Sym("E_0,05", s.E005, "kN/m²", "módulo característico (5.8.7)")],
                        Value = u,
                        Norm = Nbr7190.Ref("6.5.5"),
                        Verdict = new TrailVerdict(u <= 1 + 1e-12, u),
                    }, t);
                }
            }
        }

        if (bending is { } b0) Add("Flexão", b0.At, b0.T);
        if (tensionBending is { } b1) Add("Flexotração", b1.At, b1.T);
        if (compressionBending is { } b2) Add("Flexocompressão", b2.At, b2.T);
        if (stability is { } b3) Add("Estabilidade", b3.At, b3.T);
        if (compressed && design.SkipBuckling)
            notes.Add(new(CriteriaIssueKind.Note, "FLAMBAGEM_DESLIGADA", "Flambagem desligada na barra: esbeltez e estabilidade não verificadas."));

        // Cisalhamento (6.4.2): 1,5·V/A no retângulo e 4·V/(3·A) no círculo, com a resultante dos dois cortantes.
        var factor = sec.Circle ? 4.0 / 3 : 1.5;
        var shear = all.MaxBy(t => sec.Circle ? Math.Sqrt(t.F.Vy * t.F.Vy + t.F.Vz * t.F.Vz) : Math.Max(Math.Abs(t.F.Vy), Math.Abs(t.F.Vz)));
        var v = sec.Circle ? Math.Sqrt(shear.F.Vy * shear.F.Vy + shear.F.Vz * shear.F.Vz) : Math.Max(Math.Abs(shear.F.Vy), Math.Abs(shear.F.Vz));
        if (v > 0)
            Add("Cisalhamento", shear, Nbr7190.Stress("nbr7190.cisalhamento", "Cisalhamento longitudinal", sec.Circle ? "τ_d = (4/3)·V_d/A ≤ f_v0,d" : "τ_d = 1,5·V_d/A ≤ f_v0,d", "6.4.2",
                factor * v / a, s.Fvd, "τ_d", "f_v0,d", Sym("V_d", v, "kN", "força cortante"), Sym("A", a, "m²", "área")));

        // Torção (6.4.5): τ_T,d ≤ f_v0,d pela teoria da elasticidade. Círculo: 16·T/(π·d³). Retângulo de lados a ≥ b:
        // τ = 3·T/(a·b²)·(1 + 0,6095·r + 0,8865·r² − 1,8023·r³ + 0,9100·r⁴), r = b/a (Roark, 7. ed., Tabela 10.7, caso 4).
        var torsion = all.MaxBy(t => Math.Abs(t.F.T));
        if (Math.Abs(torsion.F.T) > 1e-6)
        {
            // Peças afastadas: cada uma torce sozinha com a sua parte, sem contar com os espaçadores.
            var tq = Math.Abs(torsion.F.T) / (spaced?.N ?? 1);
            var width = spaced?.B ?? sec.B;
            var (big, small) = (Math.Max(width, sec.H), Math.Min(width, sec.H));
            var r = small / big;
            var tau = sec.Circle
                ? 16 * tq / (Math.PI * Math.Pow(sec.B, 3))
                : 3 * tq / (big * small * small) * (1 + 0.6095 * r + 0.8865 * r * r - 1.8023 * r * r * r + 0.9100 * r * r * r * r);
            Add("Torção", torsion, Nbr7190.Stress("nbr7190.torcao", "Torção", sec.Circle ? "τ_T,d = 16·T_d/(π·d³) ≤ f_v0,d" : "τ_T,d = 3·T_d/(a·b²)·k(b/a) ≤ f_v0,d", "6.4.5",
                tau, s.Fvd, "τ_T,d", "f_v0,d", Sym("T_d", tq, "kN·m", spaced is null ? "momento de torção" : "momento de torção por peça")));
            notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_TORCAO", "A norma recomenda evitar a torção de equilíbrio na madeira (tração normal às fibras no estado múltiplo de tensões).", Nbr7190.Ref("6.4.5")));
        }

        // Compressão normal às fibras nos apoios (6.3.3 e 6.2.4): a reação vem da cortante nas pontas e é aplicada a
        // menos de 7,5 cm da extremidade, então α_n = 1 e f_c90,d = 0,25·f_c0,d; área de apoio b·a'.
        var tol = 1e-6 * m.Length;
        var ends = all.Where(t => t.F.X <= tol || t.F.X >= m.Length - tol).ToList();
        if (!sec.Circle && ends.Count > 0 && ends.MaxBy(t => Math.Max(Math.Abs(t.F.Vz) / sec.B, Math.Abs(t.F.Vy) / sec.H)) is var support && (support.F.Vz != 0 || support.F.Vy != 0))
        {
            // V_z apoia na face de largura b e V_y (carga fora do plano, barra girada) na de largura h: vale a de maior tensão.
            var side = Math.Abs(support.F.Vy) / sec.H > Math.Abs(support.F.Vz) / sec.B;
            var (r, face) = side ? (Math.Abs(support.F.Vy), sec.H) : (Math.Abs(support.F.Vz), sec.B);
            var fc90 = 0.25 * s.Fc0d;
            if (criteria.Bearing is { } bearing)
                Add("Compressão normal às fibras", support, Nbr7190.Stress("nbr7190.compressao.normal", "Compressão normal às fibras no apoio", "σ_c90,d = R_d/(b·a') ≤ f_c90,d = 0,25·f_c0,d·α_n", "6.3.3",
                    r / (face * bearing), fc90, "σ_c90,d", "f_c90,d", Sym("R_d", r, "kN", "reação: cortante na ponta"), Sym("b", face, "m", "largura da face apoiada"),
                    Sym("a'", bearing, "m", "extensão do apoio"), Sym("α_n", 1.0, "", "força a menos de 7,5 cm da ponta (6.2.4)")));
            else
                notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_APOIO_MINIMO", $"Compressão normal às fibras: comprimento de apoio mínimo a' = {r / (face * fc90) * 100:0.0} cm (R_d = {r:0.##} kN, f_c90,d = 0,25·f_c0,d). Informe a' no critério para verificar.", Nbr7190.Ref("6.3.3")));
        }

        // Estabilidade lateral da viga retangular (6.5.6): L_1 entre travamentos da borda comprimida. Dispensada quando
        // L_1/b ≤ E_0,ef/(β_M·f_m,d); senão σ_c,d ≤ E_0,ef/((L_1/b)·β_M).
        if (!sec.Circle)
        {
            var l1 = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
                .SelectMany(f => (f ?? new FlangeBracing()).Segments(length)).DefaultIfEmpty(length).Max();
            foreach (var (h, w, pick, axis) in new (double, double, Func<SectionForces, double>, string)[] { (sec.H, sec.B, f => f.My, "y"), (sec.B, sec.H, f => f.Mz, "z") })
            {
                var peak = all.MaxBy(t => Math.Abs(pick(t.F)));
                var sigma = Math.Abs(pick(peak.F)) / (axis == "y" ? sec.Wy : sec.Wz);
                if (h <= w || sigma == 0)
                    continue;
                var betaM = Nbr7190.BetaM(h, w);
                var limit = s.E0ef / (l1 / w * betaM);
                if (limit >= s.Fmd)
                    continue;
                Add("Estabilidade lateral", peak, Nbr7190.Stress("nbr7190.estabilidade.lateral", $"Estabilidade lateral (flexão em {axis})", "σ_c,d ≤ E_0,ef/((L_1/b)·β_M)", "6.5.6",
                    sigma, limit, "σ_c,d", "E_0,ef/((L_1/b)·β_M)", Sym("L_1", l1, "m", "distância entre travamentos da borda comprimida"),
                    Sym("b", w, "m", "largura"), Sym("h", h, "m", "altura no plano do momento"), Sym("β_M", betaM, "", "com β_E = 4 e γ_f = 1,4"),
                    Sym("E_0,ef", s.E0ef, "kN/m²", "k_mod·E_0,med")));
            }
            notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_ESTABILIDADE_LATERAL", "Estabilidade lateral com as rotações impedidas nos apoios e L_1 igual ao maior trecho entre travamentos das bordas.", Nbr7190.Ref("6.5.6")));
        }

        if (forces.SecondOrder is null)
            notes.Add(new(CriteriaIssueKind.Note, "ESFORCOS_DA_ANALISE", "Esforços como vieram da análise: os efeitos de 2ª ordem entram só se a análise os calculou."));
        else if (forces.SecondOrder == false)
            notes.Add(new(CriteriaIssueKind.Note, "ESFORCOS_DE_1A_ORDEM", "Esforços de análise linear (1ª ordem): confira a estabilidade global e, se a estrutura for deslocável, calcule com o botão P-Delta da aba Análise."));
        var deflection = Deflection(model, m, forces, criteria, length);
        if (deflection is null)
            // Sem nenhuma combinação de serviço é pendência (SEM_SERVICO, como no concreto), não "atende" com nota.
            notes.Add(forces.Combinations.Any(c => !c.Ultimate) ? new(CriteriaIssueKind.Note, "FLECHA_NAO_VERIFICADA",
                "Flecha não verificada: sem limite de flecha nos critérios da barra (Tabela 21 como guia) ou sem a flecha da combinação de serviço.", Nbr7190.Ref("8.2")) : new(CriteriaIssueKind.Note, "SEM_SERVICO", "Flecha não verificada: não há combinação de serviço (ELS) no cálculo. Gere as combinações de serviço da NBR 8681 em Carregamentos > Combinações, ou escreva combinações à mão com nome começando por \"ELS\".", Nbr7190.Ref("8.2")));
        if (deflection is not null)
        {
            checks.Add(deflection);
            notes.Add(new(CriteriaIssueKind.Note, "MADEIRA_FLECHA_FLUENCIA", "Flecha final como (1 + ϕ) vezes a maior flecha das combinações de serviço: igual à da norma na combinação quase permanente e a favor da segurança na rara. A análise deve usar E_0,med.", Nbr7190.Ref("8.1")));
        }

        return new MemberCheckResult(m.Id, null, checks, [.. notes, .. PendingChecks.ActiveDeflectionNote(model, m)]);
    }

    /// <summary>
    /// Flecha final com fluência (8.1 e 8.2): δ_fin = δ_inst·(1 + ϕ), com ϕ da Tabela 20 pela classe de umidade e δ_inst a
    /// maior flecha das combinações de serviço; limite do critério da barra ou do grupo de flecha (Tabela 21 como guia).
    /// </summary>
    private static MemberCheck? Deflection(StructuralModel model, Member m, IDesignForces forces, TimberCriteria criteria, double length, double? stiffness = null)
    {
        var group = model.DeflectionGroupOf(m.Id);
        // Sem limite nos critérios, viga e terça usam L/300, o lado mais rigoroso da faixa de δ_fin da Tabela 21 (L/150 a L/300).
        var limit = model.EffectiveDesign(m).Deflection?.Total ?? group?.Limits.Total;
        var span = group is not null ? group.Members.Sum(id => model.Members.First(x => x.Id == id).Length) : length;
        var overhang = forces.DeflectionSpanFactor(m.Id) > 1;
        span *= forces.DeflectionSpanFactor(m.Id); // balanço: L é o dobro do comprimento
        if (limit?.Allowed(span) is not { } allowed)
            return null;
        var worst = forces.Combinations.Where(c => !c.Ultimate)
            .Select(c => (c.Name, D: forces.Deflection(m.Id, c.Name)))
            .Where(t => t.D is not null)
            .DefaultIfEmpty()
            .MaxBy(t => Math.Abs(t.D ?? 0));
        if (worst.D is not { } d)
            return null;
        var solidStiffness = m.Material.ElasticModulus * m.Section.InertiaY;
        if (stiffness is { } ei)
            d *= solidStiffness / ei;
        var phi = Nbr7190.Creep(criteria.Moisture);
        var fin = Math.Abs(d) * (1 + phi);
        var reference = Nbr7190.Ref("8.1 e 8.2", "Tabelas 20 e 21");
        var trail = new CalcStep
        {
            Id = "nbr7190.flecha.final",
            Title = "Flecha final com fluência",
            Formula = "δ_fin = δ_inst·(1 + ϕ) ≤ δ_lim",
            Symbols = new[]
            {
                new TrailSymbol("δ_inst", Math.Abs(d), "m", "maior flecha das combinações de serviço" + (stiffness is { } k
                    ? $", vezes E·I da barra sobre (EI)_ef da viga composta com K_ser: {solidStiffness:0.#}/{k:0.#} kN·m²" : "")),
                new TrailSymbol("ϕ", phi, "", $"coeficiente de fluência, classe de umidade {criteria.Moisture}"),
                new TrailSymbol("L", span, "m", overhang ? "vão: dobro do comprimento do balanço" : group is not null ? "vão do grupo de flecha" : "comprimento da barra ou da peça"),
                new TrailSymbol("δ_lim", allowed, "m", "flecha limite"),
            },
            Value = fin,
            Unit = "m",
            Norm = reference,
            Verdict = new TrailVerdict(fin <= allowed, fin / allowed),
        };
        return new MemberCheck("nbr7190.flecha.final", "Flecha final", reference, worst.Name, m.Length / 2, fin / allowed, trail);
    }
}
