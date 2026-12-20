using System.Globalization;
using System.Text.RegularExpressions;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Fachada do concreto armado pela ABNT NBR 6118:2023 para a tela de verificações: barras de concreto de seção
/// retangular nas combinações últimas. É um pré-dimensionamento: a armadura sai do cálculo, e o aproveitamento compara a
/// armadura necessária com a máxima de 4 % da seção (17.3.5.2.4 e 17.3.5.3.2, 8 % já contando as emendas).
/// <list type="bullet">
/// <item>Viga (qualquer tipo que não seja pilar): flexão simples no plano de maior inércia (17.2.2 e 17.3.5.2) no ponto de
/// maior momento e cortante pelo modelo I (17.4.2.2), com VSd/VRd2.</item>
/// <item>Pilar: flexo-compressão oblíqua por fibras (17.2.5 e 15.8.3.3.5) com o momento total do pilar-padrão com curvatura
/// aproximada em cada direção (15.8.3.3.2), armadura simétrica de 8 barras iguais (cantos e meios dos lados).</item>
/// </list>
/// fck vem do nome do material (C20 a C90, como o catálogo grava); cobrimento pelo critério de concreto da barra.
/// shortcut: só seção retangular; flexo-tração em viga e pilar acima de λ = 90 ficam como nota.
/// </summary>
public sealed partial class ConcreteMemberDesigner : IMemberDesigner
{
    private static readonly NormReference Norm = new("ABNT NBR 6118", "2023");

    public IReadOnlyList<MemberCheckResult> Check(StructuralModel model, IDesignForces forces, IReadOnlyCollection<int>? memberIds = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToList();
        var results = new List<MemberCheckResult>();
        foreach (var m in model.Members.Where(m => memberIds is null || memberIds.Contains(m.Id)).OrderBy(m => m.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(CheckMember(model, m, forces, ultimate));
        }

        return results;
    }

    /// <summary>Material de concreto: pelo tipo ou, sem tipo, pelo nome Cxx.</summary>
    public static bool IsConcrete(Material material) =>
        material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
        || (material.Kind == MaterialKind.Unspecified && Fck(material) is not null);

    private static double? Fck(Material material) =>
        ClassName().Match(material.Name) is { Success: true } match ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

    [GeneratedRegex(@"^C(\d{2})\b")]
    private static partial Regex ClassName();

    private static MemberCheckResult Refuse(Member m, string id, string message, CriteriaIssueKind kind = CriteriaIssueKind.Error) =>
        new(m.Id, null, [], [new CriteriaIssue(kind, id, message)]);

    private static MemberCheckResult CheckMember(StructuralModel model, Member m, IDesignForces forces, IReadOnlyList<string> combinations)
    {
        var design = model.EffectiveDesign(m);
        if (design.ExcludeFromDesign)
            return Refuse(m, "FORA_DO_DIMENSIONAMENTO", "Barra fora do dimensionamento.", CriteriaIssueKind.Note);
        if (!IsConcrete(m.Material))
            return Refuse(m, "MATERIAL_NAO_CONCRETO", $"O material \"{m.Material.Name}\" não é concreto.");
        if (Fck(m.Material) is not { } fck || fck < 20 || fck > 90)
            return Refuse(m, "CONCRETO_SEM_FCK", $"O nome do concreto \"{m.Material.Name}\" não diz a classe (C20 a C90).");
        if (m.Section.Bounds is not { } bounds || !m.IsPrismatic)
            return Refuse(m, "SECAO_SEM_DIMENSOES", "A seção não tem as dimensões gravadas (só seções retangulares por enquanto).");
        var (b, h) = (bounds.YMax - bounds.YMin, bounds.ZMax - bounds.ZMin);
        if (!(b > 0 && h > 0) || Math.Abs(m.Section.Area - b * h) > 0.01 * b * h)
            return Refuse(m, "SECAO_NAO_RETANGULAR", "A fachada do concreto verifica só seções retangulares por enquanto.");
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
        var stations = combinations.SelectMany(c => forces.Stations(m.Id, c).Select(f => (Combination: c, F: f))).ToList();
        if (stations.Count == 0)
            return Refuse(m, "SEM_ESFORCOS", "A barra não tem esforços nas combinações últimas.");
        return design.Role == MemberRole.Column
            ? Column(m, design, b, h, edge, concrete, combinations, forces)
            : Beam(m, b, h, edge, concrete, stations);
    }

    private static MemberCheckResult Beam(Member m, double b, double h, double edge, ConcreteDesignParameters concrete,
        List<(string Combination, SectionForces F)> stations)
    {
        var d = h - edge;
        var maxAs = 0.04 * b * h;
        var checks = new List<MemberCheck>();
        var notes = new List<CriteriaIssue>();

        var bending = stations.MaxBy(s => Math.Abs(s.F.My));
        var md = Math.Abs(bending.F.My);
        var flex = RectangularBeamFlexure.Design(b, h, d, edge, md, concrete);
        var asTotal = flex.As + flex.AsCompression;
        var uFlex = flex.ExceedsMaximum ? Math.Max(asTotal / maxAs, 1.01) : asTotal / maxAs;
        checks.Add(new MemberCheck("FLEXAO", "Flexão simples", Norm with { Item = "17.2.2 e 17.3.5.2" }, bending.Combination, bending.F.X, uFlex,
            Step("FLEXAO", "Armadura de flexão", "As + As' ≤ 0,04·Ac", uFlex,
                Sym("Md", md, "kN·m", "momento de cálculo"), Sym("b", b, "m", "largura"), Sym("h", h, "m", "altura"),
                Sym("d", d, "m", "altura útil"), Sym("As", flex.As * 1e4, "cm²", "armadura de tração (já com a mínima)"),
                Sym("As'", flex.AsCompression * 1e4, "cm²", "armadura de compressão"), Sym("As,mín", flex.AsMin * 1e4, "cm²", "armadura mínima"),
                Sym("x/d", flex.X / d, "", "posição da linha neutra"), Sym("As,máx", maxAs * 1e4, "cm²", "4 % de Ac"))));

        var shearAt = stations.MaxBy(s => Math.Abs(s.F.Vz));
        var vd = Math.Abs(shearAt.F.Vz);
        var shear = BeamShear.ModelI(b, d, vd, concrete);
        var uShear = shear.VRd2 > 0 ? vd / shear.VRd2 : double.PositiveInfinity;
        checks.Add(new MemberCheck("CORTANTE", "Força cortante (modelo I)", Norm with { Item = "17.4.2.2" }, shearAt.Combination, shearAt.F.X, uShear,
            Step("CORTANTE", "Compressão das bielas e estribos", "VSd ≤ VRd2", uShear,
                Sym("VSd", vd, "kN", "cortante de cálculo"), Sym("VRd2", shear.VRd2, "kN", "resistência das bielas"),
                Sym("Vc", shear.Vc, "kN", "parcela do concreto"), Sym("Asw/s", shear.AswPerS * 1e4, "cm²/m", "estribos (já com a mínima)"))));

        if (stations.Max(s => Math.Abs(s.F.Mz)) > 0.05 * Math.Max(md, 1e-9))
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "FLEXAO_OBLIQUA_VIGA", "A viga tem momento no plano de menor inércia: a flexão oblíqua de viga ainda não é verificada."));
        var twistAt = stations.MaxBy(s => Math.Abs(s.F.T));
        var tsd = Math.Abs(twistAt.F.T);
        if (tsd > 1e-3)
        {
            // 17.5.1 e 17.7.2.2: seção vazada equivalente, c1 até o eixo da barra do canto, cortante no mesmo ponto.
            var torsion = BeamTorsion.Design(b, h, edge, tsd, concrete);
            var vHere = Math.Abs(twistAt.F.Vz);
            var vRd2 = BeamShear.ModelI(b, d, vHere, concrete).VRd2;
            var uTorsion = BeamTorsion.StrutUtilization(vHere, vRd2, tsd, torsion.TRd2);
            checks.Add(new MemberCheck("TORCAO", "Torção com cortante", Norm with { Item = "17.5.1 e 17.7.2.2" }, twistAt.Combination, twistAt.F.X, uTorsion,
                Step("TORCAO", "Compressão das bielas com torção e cortante", "VSd/VRd2 + TSd/TRd2 ≤ 1", uTorsion,
                    Sym("TSd", tsd, "kN·m", "torção de cálculo"), Sym("VSd", vHere, "kN", "cortante no mesmo ponto"),
                    Sym("TRd2", torsion.TRd2, "kN·m", "resistência das bielas à torção"), Sym("VRd2", vRd2, "kN", "resistência das bielas à cortante"),
                    Sym("he", torsion.He, "m", "espessura da parede equivalente"), Sym("Ae", torsion.Ae, "m²", "área da parede equivalente"),
                    Sym("A90/s", torsion.A90PerS * 1e4, "cm²/m", "estribo de torção, um ramo (já com a mínima)"),
                    Sym("Asl", torsion.Asl * 1e4, "cm²", "armadura longitudinal de torção no perímetro (já com a mínima)"))));
        }

        if (stations.Max(s => Math.Abs(s.F.N)) > 0.1 * concrete.Fcd * b * h)
            notes.Add(new CriteriaIssue(CriteriaIssueKind.Note, "NORMAL_NA_VIGA", "Força normal acima de 10 % de fcd·Ac: marque a barra como pilar para a flexo-compressão."));
        return new MemberCheckResult(m.Id, null, checks, notes);
    }

    private static MemberCheckResult Column(Member m, MemberDesign design, double b, double h, double edge, ConcreteDesignParameters concrete,
        IReadOnlyList<string> combinations, IDesignForces forces)
    {
        var ac = b * h;
        var (leY, leZ) = (Le(design.BucklingY, m.Length), Le(design.BucklingZ, m.Length));
        MemberCheck? worst = null;
        var notes = new List<CriteriaIssue>();
        foreach (var combination in combinations)
        {
            var s = forces.Stations(m.Id, combination);
            if (s.Count == 0)
                continue;
            var nd = -s.Min(f => f.N); // compressão positiva, a maior ao longo da barra
            double mx, my;
            string method;
            try
            {
                (mx, my, method) = nd > 0
                    ? (Total(h, b, leY, nd, s[^1].My, s[0].My, s.Max(f => Math.Abs(f.My)), concrete),
                       Total(b, h, leZ, nd, s[^1].Mz, s[0].Mz, s.Max(f => Math.Abs(f.Mz)), concrete),
                       "pilar-padrão com curvatura aproximada")
                    : (s.Max(f => Math.Abs(f.My)), s.Max(f => Math.Abs(f.Mz)), "sem 2ª ordem (tração)");
            }
            catch (ArgumentOutOfRangeException)
            {
                return Refuse(m, "PILAR_ESBELTO", "Pilar com λ > 90: use o pilar-padrão com M, N, 1/r ou o método geral (15.8.3), ainda fora desta tela.");
            }

            var required = RequiredSteel(b, h, edge, nd, mx, my, concrete, out var reached);
            var asMin = nd > 0 ? ColumnDetailing.MinimumSteel(nd, ac) : 0.004 * ac;
            var asReq = Math.Max(required, asMin);
            var u = reached ? asReq / (0.04 * ac) : double.PositiveInfinity;
            if (worst is null || u > worst.Utilization)
                worst = new MemberCheck("FLEXO_COMPRESSAO", "Flexo-compressão oblíqua", Norm with { Item = "17.2.5, 15.8.3.3 e 17.3.5.3" }, combination, 0, u,
                    Step("FLEXO_COMPRESSAO", "Armadura longitudinal (8 barras iguais)", "As ≤ 0,04·Ac", u,
                        Sym("Nd", nd, "kN", "compressão de cálculo"), Sym("Md,tot,y", mx, "kN·m", $"momento total em torno de y ({method})"),
                        Sym("Md,tot,z", my, "kN·m", $"momento total em torno de z ({method})"), Sym("b", b, "m", "lado em y"), Sym("h", h, "m", "lado em z"),
                        Sym("ℓe,y", leY, "m", "comprimento de flambagem em torno de y"), Sym("ℓe,z", leZ, "m", "comprimento de flambagem em torno de z"),
                        Sym("As,mín", asMin * 1e4, "cm²", "armadura mínima (17.3.5.3.1)"),
                        Sym("As", reached ? asReq * 1e4 : double.NaN, "cm²", reached ? "armadura necessária" : "não passa nem com 8 % de Ac"),
                        Sym("As,máx", 0.04 * ac * 1e4, "cm²", "4 % de Ac")));
        }

        return worst is null ? Refuse(m, "SEM_ESFORCOS", "O pilar não tem esforços nas combinações últimas.") : new MemberCheckResult(m.Id, null, [worst], notes);
    }

    private static double Le(BucklingAxis? axis, double length) => axis?.Length ?? (axis?.Factor ?? 1.0) * length;

    // Momento total numa direção: lado "side" na direção da flexão, "other" o outro.
    private static double Total(double side, double other, double le, double nd, double mTop, double mBottom, double mMax,
        ConcreteDesignParameters concrete)
    {
        var r = ColumnSecondOrder.Design(other, side, le, nd, mTop, mBottom, concrete);
        return Math.Max(r.MdTotal, mMax);
    }

    // Área total de 8 barras iguais para utilização ≤ 1, por bissecção até 8 % de Ac.
    private static double RequiredSteel(double b, double h, double edge, double nd, double mx, double my, ConcreteDesignParameters concrete, out bool reached)
    {
        RectangularColumnSection Section(double total)
        {
            var (x, y, a) = (b / 2 - edge, h / 2 - edge, total / 8);
            return new RectangularColumnSection(b, h,
                [new(-x, -y, a), new(x, -y, a), new(x, y, a), new(-x, y, a), new(0, -y, a), new(0, y, a), new(-x, 0, a), new(x, 0, a)], concrete);
        }

        double lo = 0, hi = 0.08 * b * h;
        reached = Section(hi).Utilization(nd, mx, my) <= 1;
        if (!reached)
            return hi;
        if (Section(1e-9).Utilization(nd, mx, my) <= 1)
            return 0;
        for (var i = 0; i < 18; i++)
        {
            var mid = (lo + hi) / 2;
            if (Section(mid).Utilization(nd, mx, my) <= 1) hi = mid; else lo = mid;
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
