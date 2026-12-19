using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;
using ColdFormedLippedChannelSection = Reacao.Catalogs.Sections.ColdFormedLippedChannelSection;
using CatalogI = Reacao.Catalogs.Sections.ISection;
using CodeSteel = Reacao.Codes.Nbr.SteelGrade;

namespace Reacao.Codes.Design;

/// <summary>
/// Fachada de dimensionamento pela NBR 8800:2024 (roteiro 4.1a, ADR 0200). Primeira parte: perfis I e H de mesas
/// paralelas, laminados ou soldados, de catálogo, em pé (eixo x do perfil no y local). Verifica esbeltez (5.2.8 e
/// 5.3.4), tração (5.2), compressão (5.3), flexão nos dois eixos (5.4.2 e Anexo D), cortante nos dois eixos (5.4.3) e
/// a interação (5.5.1.2), no pior caso entre as combinações últimas e as seções que a fonte de esforços dá. As demais
/// seções e a NBR 14762 voltam como não verificadas, com o motivo.
/// </summary>
public sealed class SteelMemberDesigner : IMemberDesigner
{
    /// <inheritdoc />
    public IReadOnlyList<MemberCheckResult> Check(
        StructuralModel model,
        IDesignForces forces,
        IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var results = new List<MemberCheckResult>();
        foreach (var member in model.Members.Where(m => memberIds is null || memberIds.Contains(m.Id)).OrderBy(m => m.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = CheckMember(member, model.EffectiveDesign(member), forces, ultimate);
            results.Add(result.Code is null || result.Notes.Any(n => n.Kind == CriteriaIssueKind.Error)
                ? result
                : result with { Checks = result.Checks.Concat(Deflection(model, member, forces)).ToList() });
        }

        return results;
    }

    private static MemberCheckResult Refuse(Member m, SteelDesignCode? code, string id, string message, CriteriaIssueKind kind = CriteriaIssueKind.Error) =>
        new(m.Id, code, Array.Empty<MemberCheck>(), new[] { new CriteriaIssue(kind, id, message) });

    private static MemberCheckResult CheckMember(Member m, MemberDesign design, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        if (design.ExcludeFromDesign)
            return Refuse(m, null, "FORA_DO_DIMENSIONAMENTO", "Barra fora do dimensionamento.", CriteriaIssueKind.Note);
        if (m.Material.Kind != MaterialKind.Steel)
            return Refuse(m, null, "MATERIAL_NAO_ACO", $"O material \"{m.Material.Name}\" não é aço; a fachada só dimensiona aço por enquanto.");
        if (SteelGrades.Find(m.Material.Name) is not { } grade)
            return Refuse(m, SteelDesignCode.Nbr8800, "ACO_SEM_FY", $"O aço \"{m.Material.Name}\" não está no catálogo de aços: sem f_y e f_u.");
        if (!m.IsPrismatic)
            return Refuse(m, SteelDesignCode.Nbr8800, "SECAO_VARIAVEL", "Barra de seção variável: use o Anexo G (Nbr8800Tapered) à parte.");
        if (Profile(m.Section) is not { } found)
            return Refuse(m, null, "SECAO_SEM_CATALOGO", "A seção não veio de um perfil de catálogo; a fachada precisa das cotas do perfil.");
        var (profile, family) = found;
        if (family.Fabrication == Fabrication.ColdFormed)
            return ColdFormed(m, profile, grade, design, forces, combinations);
        if (profile.Shape != ProfileShape.ParallelFlangeI || m.Section.Profile!.Arrangement is not null || profile.Section is not CatalogI shape)
            return Refuse(m, SteelDesignCode.Nbr8800, "SECAO_PENDENTE", $"Perfil \"{profile.Designation}\": a fachada só verifica I e H de mesas paralelas simples por enquanto.");
        if (m.Section.AxisOnLocalY == SectionAxis.Y)
            return Refuse(m, SteelDesignCode.Nbr8800, "PERFIL_DEITADO", "Perfil deitado (eixo y do perfil no y local): ainda não verificado pela fachada.");
        if (combinations.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_COMBINACAO_ULTIMA", "Não há combinações últimas nos resultados.");

        var notes = new List<CriteriaIssue>();
        if (m.Section.AxisOnLocalY is null)
            notes.Add(new(CriteriaIssueKind.Note, "EIXO_PRESUMIDO", "Disposição da seção não informada: considerado o perfil em pé (eixo x no y local)."));
        var p = profile.Properties;
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        var welded = family.Fabrication == Fabrication.Welded;
        var s = new ISection(shape.D, shape.Bf, shape.Tf, shape.Tw, shape.D - 2 * shape.Tf - 2 * shape.R, p.Area, p.Ix, p.Iy, p.J, p.Wx, p.Zx, welded);
        var length = m.Length;
        var lx = (design.BucklingY ?? new BucklingAxis()).EffectiveLength(length);
        var ly = (design.BucklingZ ?? new BucklingAxis()).EffectiveLength(length);

        // Envoltória: para cada esforço, o maior valor e onde ocorre.
        var all = combinations.SelectMany(c => forces.Stations(m.Id, c).Select(f => (Combination: c, F: f))).ToList();
        if (all.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr8800, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas.");
        (string C, SectionForces F) Max(Func<SectionForces, double> pick) => all.MaxBy(t => pick(t.F));

        var checks = new List<MemberCheck>();
        void Add(string id, string title, NormReference reference, (string C, SectionForces F) at, CalcStep trail)
        {
            var u = trail.Verdict?.Utilization ?? 0.0;
            checks.Add(new MemberCheck(id, title, trail.Norm ?? reference, at.C, at.F.X, u, trail));
        }

        var tension = Max(f => f.N);
        var compression = Max(f => -f.N);
        bool? compressed = compression.F.N < 0 ? true : tension.F.N > 0 ? false : null;
        if (compressed is not null && Nbr8800.Slenderness(m, compressed, design: design) is { Exempt: false } sl)
        {
            var trail = new CalcStep
            {
                Id = "nbr8800.esbeltez",
                Title = sl.Compression ? "Esbeltez da barra comprimida" : "Esbeltez da barra tracionada",
                Formula = "L/r ≤ limite",
                Value = sl.Ratio,
                Norm = sl.Reference,
                Verdict = new TrailVerdict(sl.Ratio <= sl.Limit, sl.Ratio / sl.Limit),
            };
            Add("nbr8800.esbeltez", trail.Title, sl.Reference, sl.Compression ? compression : tension, trail);
        }

        // shortcut: área líquida = bruta e C_t = 1 (sem furos), até a barra guardar as ligações das pontas.
        double? nt = null;
        if (tension.F.N > 0)
        {
            var r = Nbr8800Tension.Resistance(p.Area, p.Area, 1.0, steel, tension.F.N);
            nt = r.Resistance;
            Add("nbr8800.tracao", "Tração", Nbr8800.Ref("5.2.2"), tension, r.Trail);
            notes.Add(new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração com área líquida igual à bruta e C_t = 1 (ligações não informadas).", Nbr8800.Ref("5.2.4")));
        }

        double? nc = null;
        if (compression.F.N < 0 && !design.SkipBuckling)
        {
            var section = new CompressionSection(p.Area, p.Ix, p.Iy, p.J, s.Cw)
            {
                Elements = new[]
                {
                    new PlateElement("mesa", shape.Bf / 2, shape.Tf, welded ? PlateGroup.AL5 : PlateGroup.AL4, 4),
                    new PlateElement("alma", s.H, shape.Tw, PlateGroup.AA2),
                },
            };
            var r = Nbr8800Compression.Resistance(section, new UnbracedLengths(lx, ly, length), steel, axialForce: -compression.F.N);
            nc = r.Resistance;
            Add("nbr8800.compressao", "Compressão", Nbr8800.Ref("5.3.2"), compression, r.Trail);
        }

        // Flexão em x por trecho destravado de cada mesa e por combinação: Cb do diagrama do trecho (5.4.2.3), salvo o
        // informado. Sem esforços nos pontos do trecho, Cb = 1, a favor da segurança.
        var segments = new[] { design.LateralBuckling?.Top, design.LateralBuckling?.Bottom }
            .SelectMany(f =>
            {
                // Lb informado sem posições: vale na barra toda, e o Cb fica 1 (não se sabe onde está o trecho).
                if (f?.UnbracedLength is { } given)
                    return new[] { (A: 0.0, B: length, Lb: given) };
                var start = 0.0;
                return (f ?? new FlangeBracing()).Segments(length).Select(lb => (A: (start += lb) - lb, B: start, Lb: lb)).ToArray();
            })
            .Distinct().ToList();
        var mxRdAt = new Dictionary<(string C, int Seg), double>();
        (double U, string C, SectionForces F, double Lb, double Cb)? flex = null;
        foreach (var c in combinations)
        {
            var stations = all.Where(t => t.Combination == c).Select(t => t.F).ToList();
            for (var i = 0; i < segments.Count; i++)
            {
                var (a, b, lbi) = segments[i];
                var known = Math.Abs(b - a - lbi) < 1e-9;
                var pts = new[] { 0.25, 0.5, 0.75 }.Select(k => known ? forces.ForcesAt(m.Id, c, a + k * lbi) : null).ToList();
                var inside = stations.Where(f => f.X >= a - 1e-9 && f.X <= b + 1e-9).Concat(pts.OfType<SectionForces>()).ToList();
                if (inside.Count == 0)
                    continue;
                var peak = inside.MaxBy(f => Math.Abs(f.My))!;
                var cbi = design.LateralBuckling?.Cb
                    ?? (pts.All(q => q is not null) && peak.My != 0
                        ? Math.Min(3.0, Nbr8800Flexure.Cb(peak.My, pts[0]!.My, pts[1]!.My, pts[2]!.My))
                        : 1.0);
                var rd = Nbr8800Flexure.Resistance(s, steel, lbi, cbi).Resistance;
                mxRdAt[(c, i)] = rd;
                var u = Math.Abs(peak.My) / rd;
                if (peak.My != 0 && (flex is null || u > flex.Value.U))
                    flex = (u, c, peak, lbi, cbi);
            }
        }

        double MxRd(string c, double x) =>
            Enumerable.Range(0, segments.Count)
                .Where(i => x >= segments[i].A - 1e-9 && x <= segments[i].B + 1e-9 && mxRdAt.ContainsKey((c, i)))
                .Select(i => mxRdAt[(c, i)]).DefaultIfEmpty(Nbr8800Flexure.Resistance(s, steel, length, 1.0).Resistance).Min();
        var my = Max(f => Math.Abs(f.Mz));
        var myRd = Nbr8800FlexureShapes.MinorAxis(s, steel).Resistance;
        if (flex is { } fx)
            Add("nbr8800.flexao.x", "Flexão em x", Nbr8800.Ref("5.4.2"), (fx.C, fx.F), Nbr8800Flexure.Resistance(s, steel, fx.Lb, fx.Cb, Math.Abs(fx.F.My)).Trail);
        if (Math.Abs(my.F.Mz) > 0)
            Add("nbr8800.flexao.y", "Flexão em y", Nbr8800.Ref("5.4.2"), my, Nbr8800FlexureShapes.MinorAxis(s, steel, moment: Math.Abs(my.F.Mz)).Trail);

        var vx = Max(f => Math.Abs(f.Vz));
        var vy = Max(f => Math.Abs(f.Vy));
        if (Math.Abs(vx.F.Vz) > 0)
            Add("nbr8800.cortante.alma", "Cortante na alma", Nbr8800.Ref("5.4.3.1"), vx, Nbr8800Flexure.Shear(s, steel, shear: Math.Abs(vx.F.Vz)).Trail);
        if (Math.Abs(vy.F.Vy) > 0)
            Add("nbr8800.cortante.mesas", "Cortante nas mesas", Nbr8800.Ref("5.4.3"), vy, Nbr8800Shear.MinorAxis(s, steel, Math.Abs(vy.F.Vy)).Trail);

        // Interação nas seções com força axial e momento, ou momentos nos dois eixos; vale o maior valor.
        CalcStep? worst = null;
        (string C, SectionForces F) worstAt = default;
        foreach (var t in all)
        {
            var nRd = t.F.N >= 0 ? nt : nc;
            var combined = t.F.N != 0 && (t.F.My != 0 || t.F.Mz != 0) || t.F.My != 0 && t.F.Mz != 0;
            if (!combined || (nRd is null && t.F.N != 0))
                continue;
            var step = Nbr8800Combined.Interaction(t.F.N, nRd ?? 1.0, t.F.My, MxRd(t.Combination, t.F.X), t.F.Mz, myRd);
            if (worst is null || step.Value > worst.Value)
                (worst, worstAt) = (step, t);
        }

        if (worst is not null)
            Add("nbr8800.interacao", "Força axial e flexão", worst.Norm!, worstAt, worst);
        if (design.SkipBuckling && compression.F.N < 0)
            notes.Add(new(CriteriaIssueKind.Note, "FLAMBAGEM_DESLIGADA", "Flambagem por compressão desligada na barra: compressão e interação não verificadas."));
        notes.Add(new(CriteriaIssueKind.Note, "ESFORCOS_DA_ANALISE", "Esforços como vieram da análise: os efeitos de 2ª ordem entram só se a análise os calculou."));
        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr8800, checks, notes);
    }

    /// <summary>
    /// Flecha total nas combinações de serviço contra o limite da barra ou do grupo de flecha (NBR 8800, Anexo C). A
    /// flecha vem da fonte, já medida em relação à reta entre as pontas da barra ou do grupo.
    /// </summary>
    private static IEnumerable<MemberCheck> Deflection(StructuralModel model, Member m, IDesignForces forces)
    {
        var group = model.DeflectionGroupOf(m.Id);
        var limit = model.EffectiveDesign(m).Deflection?.Total ?? group?.Limits.Total;
        var span = group is null ? m.Length : group.Members.Sum(id => model.Members.First(x => x.Id == id).Length);
        if (limit?.Allowed(span) is not { } allowed)
            yield break;
        var worst = forces.Combinations.Where(c => !c.Ultimate)
            .Select(c => (c.Name, D: forces.Deflection(m.Id, c.Name)))
            .Where(t => t.D is not null)
            .MaxBy(t => Math.Abs(t.D!.Value));
        if (worst.D is not { } d)
            yield break;
        var reference = Nbr8800.Ref("Anexo C", "Tabela C.1");
        var trail = new CalcStep
        {
            Id = "nbr8800.flecha.total",
            Title = "Flecha total",
            Formula = "δ ≤ δ_lim, δ_lim = min(L/n; δ_abs)",
            Symbols = new[]
            {
                new TrailSymbol("δ", Math.Abs(d), "m", "flecha em relação à reta entre as pontas" + (group is null ? string.Empty : $" do grupo \"{group.Name}\"")),
                new TrailSymbol("L", span, "m", group is null ? "comprimento da barra" : "vão do grupo de flecha"),
                new TrailSymbol("δ_lim", allowed, "m", "flecha limite"),
            },
            Value = Math.Abs(d),
            Unit = "m",
            Norm = reference,
            Verdict = new TrailVerdict(Math.Abs(d) <= allowed, Math.Abs(d) / allowed),
        };
        yield return new MemberCheck("nbr8800.flecha.total", "Flecha total", reference, worst.Name, m.Length / 2, Math.Abs(d) / allowed, trail);
    }

    /// <summary>Perfil formado a frio pela NBR 14762 (<see cref="ColdFormedMemberDesigner"/>); por enquanto só o U enrijecido em pé.</summary>
    private static MemberCheckResult ColdFormed(Member m, CatalogProfile profile, Reacao.Catalogs.Materials.SteelGrade grade, MemberDesign design, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        if (profile.Section is not ColdFormedLippedChannelSection ue || m.Section.Profile!.Arrangement is not null)
            return Refuse(m, SteelDesignCode.Nbr14762, "NBR14762_SECAO_PENDENTE", $"Perfil \"{profile.Designation}\": a fachada só verifica o U enrijecido simples pela NBR 14762 por enquanto.");
        if (m.Section.AxisOnLocalY == SectionAxis.Y)
            return Refuse(m, SteelDesignCode.Nbr14762, "PERFIL_DEITADO", "Perfil deitado (eixo y do perfil no y local): ainda não verificado pela fachada.");
        var all = combinations.SelectMany(c => forces.Stations(m.Id, c).Select(f => (Combination: c, F: f))).ToList();
        if (all.Count == 0)
            return Refuse(m, SteelDesignCode.Nbr14762, "SEM_ESFORCOS", "Sem esforços da barra nas combinações últimas.");
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();
        var steel = new CodeSteel(grade.Fy, grade.Fu, grade.ElasticModulus, grade.ShearModulus);
        ColdFormedMemberDesigner.Check(ue, profile.Properties, steel, design, m.Length, all,
            (id, title, reference, at, trail) => checks.Add(new MemberCheck(id, title, trail.Norm ?? reference, at.C, at.F.X, trail.Verdict?.Utilization ?? 0.0, trail)),
            notes);
        return new MemberCheckResult(m.Id, SteelDesignCode.Nbr14762, checks, notes);
    }

    private static (CatalogProfile Profile, ProfileFamily Family)? Profile(Section section)
    {
        if (section.Profile is not { } reference)
            return null;
        var catalog = ProfileCatalogs.All.FirstOrDefault(c => c.Name == reference.Catalog);
        if (catalog is null || !catalog.TryFind(reference.Designation, out var profile))
            return null;
        return (profile, catalog.Family(profile.Family));
    }
}
