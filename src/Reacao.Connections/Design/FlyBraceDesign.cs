using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>Cantoneira e parafuso da mão-francesa: perfil de catálogo e diâmetro (m).</summary>
/// <param name="PurlinBolts">Parafusos na alma da terça, em linha no eixo da cantoneira; na chapa da tesoura vai um.</param>
/// <param name="End">Do último furo à ponta da cantoneira (m); nula = <c>1,5·d</c> arredondado a 5 mm acima.</param>
public sealed record FlyBraceLayout(string Angle, double Bolt, int PurlinBolts = 1, double? End = null)
{
    /// <summary>Espessura da chapa soldada na mesa inferior da tesoura (m).</summary>
    public const double Fin = 0.008;

    /// <summary>Altura do furo da chapa acima da face da mesa (m): a ponta da cantoneira não encosta na mesa.</summary>
    public const double FinHole = 0.055;

    /// <summary>Espaçamento dos parafusos na terça, 3·d.</summary>
    public double Pitch => 3 * Bolt;

    /// <summary>Do furo extremo à ponta da cantoneira.</summary>
    public double Edge => End ?? Math.Ceiling(1.5 * Bolt / 0.005 - 1e-9) * 0.005;
}

/// <summary>
/// Mão-francesa: cantoneira a 45° da alma da terça à mesa inferior da tesoura (viga I), aparafusada numa ponta na alma
/// da terça e na outra numa chapa soldada na mesa inferior. Trava de lado a mesa inferior no nó, que comprime onde o
/// momento é negativo (perto do joelho e na sucção do vento). Contenção de translação pela NBR 8800:2024, 4.12.3.3
/// (<see cref="Nbr8800.BeamBracing"/>): F_br = 0,02·M_Sd·C_d/h_o e S_br = 10·γ_r·M_Sd·C_d/(L_bb·h_o), γ_r = 1,35, C_d = 2
/// junto do ponto de inflexão e 1 no resto. A cantoneira leva F_br ao longo dela (F_br·L/a, a = projeção horizontal) e é verificada como
/// cantoneira comprimida ligada por uma aba (NBR 8800, 5.3.5.4.2); os parafusos ao corte (6.3.3.2) e à pressão de
/// contato na cantoneira e na alma da terça (6.3.3.3).
/// </summary>
public static class FlyBraceDesign
{
    private const string Prefix = "ligacao.maofrancesa";

    /// <summary>Cantoneiras tentadas, da menor para a maior.</summary>
    public static readonly IReadOnlyList<string> Angles = ["L 38,10 x 4,76", "L 50,80 x 4,76", "L 63,50 x 6,35", "L 76,20 x 6,35"];

    /// <summary>
    /// Verifica a mão-francesa de comprimento <paramref name="length"/> e projeção horizontal <paramref name="reach"/> (m),
    /// que trava a mesa inferior da tesoura de altura entre mesas <paramref name="h0"/> sob o maior momento negativo
    /// <paramref name="moment"/> (kN·m), com trecho destravado <paramref name="lbr"/> ao lado (m); alma da terça de
    /// espessura <paramref name="purlinWeb"/> e aço <paramref name="purlinSteel"/>.
    /// </summary>
    /// <param name="purlinDepth">Altura da terça: o parafuso fica a meia altura da alma, e a distância até a mesa de baixo, na
    /// direção da força, é o l_f do rasgamento na alma da terça; nula = a mesma borda da cantoneira.</param>
    /// <param name="cd">C_d (4.12.3.3): 2 na contenção mais próxima do ponto de inflexão, 1 nas outras.</param>
    /// <param name="finEdge">Do furo à borda da chapa da tesoura, na direção da força; nula = a mesma borda da cantoneira.</param>
    /// <param name="purlins">Rigidez E·I (kN·m²) e vão (m) da terça de cada lado com cantoneira; nula = terça rígida, um lado só.</param>
    public static CalcStep Check(FlyBraceLayout l, double length, double reach, double h0, double moment, double lbr, double purlinWeb, ConnectionSteel purlinSteel, int id = 0,
        double? purlinDepth = null, double cd = 1, double? finEdge = null, IReadOnlyList<(double Ei, double Span)>? purlins = null) => Check(l, length, reach, h0, moment, lbr, purlinWeb, purlinSteel, id, purlinDepth, cd, finEdge, purlins, floor: false);

    // floor: a ligação vale pelos 45 kN mesmo com momento de ruído (escolha da cantoneira).
    private static CalcStep Check(FlyBraceLayout l, double length, double reach, double h0, double moment, double lbr, double purlinWeb, ConnectionSteel purlinSteel, int id,
        double? purlinDepth, double cd, double? finEdge, IReadOnlyList<(double Ei, double Span)>? purlins, bool floor)
    {
        ArgumentNullException.ThrowIfNull(l);
        if (!(length > 0) || !(reach > 0) || !(h0 > 0) || !(lbr > 0) || !(purlinWeb > 0))
        {
            throw new ArgumentException("A mão-francesa precisa de comprimento, projeção, altura da tesoura, trecho destravado e alma da terça.");
        }

        var profile = Profile(l.Angle);
        var q = profile.Properties;
        var a = (Reacao.Catalogs.Sections.AngleSection)profile.Section;
        var steel = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: mão-francesa {l.Angle}" };
        var mr = Math.Abs(moment);
        // Momento nulo não pede travamento (BeamBracing exige momento positivo).
        var (pbr, required) = mr > 0 && Nbr8800.BeamBracing(mr, h0, lbr, cd) is var need ? (need.Force, need.Stiffness) : (0, 0);
        var analysis = pbr * length / reach;
        var force = analysis > MinimumForce.Noise || floor ? Math.Max(analysis, MinimumForce.Value) : analysis;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.forca",
            Title = "Força do travamento nodal",
            Formula = "F_br = 0,02·M_Sd·C_d/h_o; N = F_br·L/a",
            Symbols = [new("M_Sd", mr, "kN·m", "maior momento negativo da tesoura no nó"), new("C_d", cd, "", "2 junto do ponto de inflexão"), new("h_o", h0, "m", "distância entre os centros das mesas"),
                new("F_br", pbr, "kN", "força do travamento"), new("L/a", length / reach, "", "comprimento sobre a projeção horizontal")],
            Value = analysis,
            Unit = "kN",
            Norm = Nbr8800.Ref("4.12.3.3"),
        });
        if (force > analysis)
        {
            root.Add(MinimumForce.Step(id, analysis));
        }

        var bar = steel.E * q.Area / length * Math.Pow(reach / length, 2);
        // A componente vertical da cantoneira flete a terça no ponto a = reach do apoio, com a outra ponta rotulada: a tesoura
        // gira em volta da terça, que sobe de um lado e desce do outro, e os dois lados somam.
        double Bending((double Ei, double Span) p) => p.Span > reach ? 3 * p.Ei * p.Span / Math.Pow(reach * (p.Span - reach), 2) : double.PositiveInfinity;
        var provided = purlins is { Count: > 0 } ? purlins.Sum(p => 1 / (1 / bar + 1 / Bending(p))) : bar;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.rigidez",
            Title = "Rigidez do travamento nodal",
            Formula = "S_br = 10·γ_r·M_Sd·C_d/(L_bb·h_o) ≤ Σ 1/(1/k_c + 1/k_t); k_c = E·A/L·(a/L)²; k_t = 3·E·I·L_t/[a²·(L_t − a)²]",
            Symbols = [new("S_br", required, "kN/m", "rigidez exigida, γ_r = 1,35"), new("L_bb", lbr, "m", "trecho destravado ao lado do nó"),
                new("k_c", bar, "kN/m", "rigidez axial da cantoneira na direção do travamento"),
                .. purlins?.SelectMany((p, i) => new TrailSymbol[] { new($"k_t,{i + 1}", Bending(p), "kN/m", "flexão da terça onde a cantoneira chega"), new($"L_t,{i + 1}", p.Span, "m", "vão da terça desse lado") }) ?? []],
            Value = provided,
            Unit = "kN/m",
            Norm = Nbr8800.Ref("4.12.3.3"),
            Comment = "Soma dos lados com cantoneira, cada um com a terça rotulada na outra ponta; sem a flexibilidade das chapas.",
            Verdict = new TrailVerdict(provided >= required, required / provided),
        });

        var shortVertical = a.A <= a.B;
        var angle = shortVertical
            ? new BuiltUpSections.Angle(q.Area, q.Ix, q.Iy, q.CentroidX, q.CentroidY, q.J, a.A, a.B, a.T, q.Rmin)
            : new BuiltUpSections.Angle(q.Area, q.Iy, q.Ix, q.CentroidY, q.CentroidX, q.J, a.B, a.A, a.T, q.Rmin);
        root.Add(Nbr8800Compression.SingleAngle(angle, length, steel, axialForce: analysis).Trail.Titled("Cantoneira comprimida"));
        // A força do travamento troca de sentido; tracionada, a cantoneira presa por um parafuso numa aba (5.2.3 e 5.2.5).
        // shortcut: C_t = 0,60 (AISC 360-22, Tab. D3.1, caso 8, o menor tabelado; a NBR não dá valor para um parafuso),
        // trocar se a mão-francesa passar a ter dois parafusos.
        var net = q.Area - Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width) * a.T;
        root.Add(Nbr8800Connections.ElementTension(q.Area, 0.60 * net, steel, force: force).Trail.Titled("Cantoneira tracionada"));
        var bolt = ConnectionMaterials.Bolt(BracingDesign.Grade);
        root.Add(Nbr8800Connections.BoltShear(l.Bolt, bolt, true, 1, force: force).Trail.Titled("Parafuso, corte simples"));
        var clear = l.Edge - Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width / 2;
        root.Add(Nbr8800Connections.Bearing(clear, l.Bolt, a.T, steel, force: force).Trail.Titled("Pressão de contato na cantoneira"));
        var hole = Nbr8800Connections.Hole(l.Bolt, HoleKind.Standard).Width;
        var web = purlinDepth is { } pd ? pd / 2 - (l.PurlinBolts - 1) * l.Pitch / Math.Sqrt(2) - hole / 2 : clear;
        if (l.PurlinBolts > 1)
        {
            web = Math.Min(web, l.Pitch - hole);
        }

        root.Add(Nbr8800Connections.Bearing(web, l.Bolt, purlinWeb, ConnectionMaterials.Steel(purlinSteel), force: force / l.PurlinBolts).Trail.Titled("Pressão de contato na alma da terça"));
        root.Add(Nbr8800Connections.Bearing((finEdge ?? l.Edge) - hole / 2, l.Bolt, FlyBraceLayout.Fin, steel, force: force).Trail.Titled("Pressão de contato na chapa da mesa inferior"));
        return Parts.Close(root);
    }

    /// <summary>
    /// A menor cantoneira que passa, com dois parafusos de 16 mm na terça e um na chapa da tesoura (com um só na terça, a alma
    /// fina não chega à força mínima de 45 kN de 6.1.5.2); a maior, se nenhuma passar. Escolhe sempre para os 45 kN: com momento
    /// quase nulo na análise da escolha, a L 38,10 (44 kN na seção líquida) passava e reprovava assim que o momento crescia.
    /// </summary>
    public static FlyBraceLayout Size(double length, double reach, double h0, double moment, double lbr, double purlinWeb, ConnectionSteel purlinSteel, double? purlinDepth = null, double cd = 1, double? finEdge = null, IReadOnlyList<(double Ei, double Span)>? purlins = null)
    {
        FlyBraceLayout? last = null;
        foreach (var angle in Angles)
        {
            last = new FlyBraceLayout(angle, 0.016, 2, 0.040);
            if (Check(last, length, reach, h0, moment, lbr, purlinWeb, purlinSteel, 0, purlinDepth, cd, finEdge, purlins, floor: true).Verdict!.Ok)
            {
                return last;
            }
        }

        return last!;
    }

    /// <summary>
    /// Maior momento negativo (mesa inferior comprimida) da barra <paramref name="m"/> na ponta do nó, nas combinações
    /// últimas: a combinação, o momento (kN·m, ≤ 0; zero se a mesa inferior não comprime ali) e o C_d de 4.12.3.3, que é 2
    /// quando o momento troca de sinal num dos trechos da tesoura ao lado do nó. Vale a combinação de maior M·C_d.
    /// </summary>
    public static (string Combination, double Moment, double Cd) Hogging(StructuralModel model, IDesignForces forces, Member m, int node)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(m);
        var axis = BracingTemplates.Away(m, node);
        var sides = model.Members.Where(x => x.Id == m.Id || (x.Start.Id == node || x.End.Id == node) && x.Section.Name == m.Section.Name
            && Math.Abs(Vector3.Dot(BracingTemplates.Away(x, node), axis)) > 0.9).ToList();
        var worst = (Combination: "", Moment: 0.0, Cd: 1.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var stations = forces.Stations(m.Id, c.Name);
            if (stations.Count == 0)
            {
                continue;
            }

            var end = m.Start.Id == node ? stations.MinBy(s => s.X)! : stations.MaxBy(s => s.X)!;
            var cd = sides.Any(s => forces.Stations(s.Id, c.Name).Any(x => x.My > 1e-6)) ? 2.0 : 1.0;
            if (end.My * cd < worst.Moment * worst.Cd)
            {
                worst = (c.Name, end.My, cd);
            }
        }

        return worst;
    }

    /// <summary>E·I no eixo forte (kN·m²) e vão (m) de cada terça da mão-francesa: do nó até a próxima viga ou pilar que a apoia.</summary>
    internal static IReadOnlyList<(double Ei, double Span)> Purlins(StructuralModel model, IEnumerable<Member> purlins, int node) => purlins.Select(p =>
    {
        var (span, at, last) = (0.0, node, p);
        var seen = new HashSet<int>();
        while (seen.Add(last.Id))
        {
            span += last.Length;
            at = last.Start.Id == at ? last.End.Id : last.Start.Id;
            var here = model.Members.Where(m => m.Start.Id == at || m.End.Id == at).ToList();
            var axis = BracingTemplates.Away(last, at);
            if (here.Any(m => m.Design?.Role is MemberRole.Beam or MemberRole.Column)
                || here.FirstOrDefault(m => !seen.Contains(m.Id) && m.Section.Name == p.Section.Name && Vector3.Dot(BracingTemplates.Away(m, at), axis) < -0.99) is not { } next)
            {
                break;
            }

            last = next;
        }

        return (p.Material.ElasticModulus * Math.Max(p.Section.InertiaY, p.Section.InertiaZ), span);
    }).ToList();

    /// <summary>
    /// Flexão da terça pela componente vertical da cantoneira, igual a F_br a 45°: carga concentrada a <paramref name="reach"/> do apoio,
    /// com a outra ponta rotulada, M = P·a·(L_t − a)/L_t, para cima e para baixo, com os critérios da própria terça. Com cantoneira
    /// dos dois lados, a força se divide pela rigidez de cada um, como em <see cref="Check(FlyBraceLayout, double, double, double, double, double, double, ConnectionSteel, int, double?, double, double?, IReadOnlyList{ValueTuple{double, double}}?)"/>.
    /// Não se soma às outras ações da terça (NBR 8800:2024, 4.12.1.1).
    /// </summary>
    internal static IEnumerable<CalcStep> PurlinBending(StructuralModel model, IReadOnlyList<Member> purlins, int node, double force, double reach)
    {
        var spans = Purlins(model, purlins, node);
        double K((double Ei, double Span) p) => p.Span > reach ? p.Ei * p.Span / Math.Pow(p.Span - reach, 2) : 0;
        var total = spans.Sum(K);
        foreach (var (purlin, side) in purlins.Zip(spans))
        {
            var load = total > 0 ? force * K(side) / total : 0;
            if (load <= MinimumForce.Noise)
            {
                continue;
            }

            var peak = load * reach * (side.Span - reach) / side.Span;
            MemberCheck? worst;
            try
            {
                worst = new SteelMemberDesigner().Check(model, new PointLoad(purlin, purlin.Start.Id == node, load, peak, reach, side.Span), [purlin.Id]).Single().Checks
                    .Where(c => c.Id.Contains("flexao", StringComparison.Ordinal) || c.Id.Contains("interacao", StringComparison.Ordinal)).MaxBy(c => c.Utilization);
            }
            catch (NotSupportedException)
            {
                continue;
            }

            if (worst is null)
            {
                continue;
            }

            var step = new CalcStep
            {
                Id = $"{Prefix}.terca-{purlin.Id}",
                Title = $"Flexão da terça {purlin.Id} pela cantoneira",
                Formula = "M = P·a·(L_t − a)/L_t",
                Symbols = [new("P", load, "kN", "parcela vertical da cantoneira deste lado"), new("a", reach, "m", "do apoio à cantoneira"), new("L_t", side.Span, "m", "vão da terça")],
                Value = peak,
                Unit = "kN·m",
                Norm = Nbr8800.Ref("4.12.1.1"),
                Comment = "Não se soma às outras ações da terça. Se não atende, use uma terça mais pesada neste trecho.",
                Verdict = new TrailVerdict(worst.Utilization <= 1, worst.Utilization),
            };
            step.Add(worst.Trail);
            yield return step;
        }
    }

    /// <summary>Carga concentrada na terça perto do nó, nos dois sentidos.</summary>
    private sealed class PointLoad(Member purlin, bool fromStart, double load, double peak, double reach, double span) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new("cantoneira empurrando a terça", true), new("cantoneira puxando a terça", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            memberId != purlin.Id ? [] : new[] { 0, Math.Min(reach, purlin.Length), purlin.Length }.Select(x => fromStart ? x : purlin.Length - x).Distinct().Order()
                .Select(x => ForcesAt(memberId, combination, x)!).ToList();

        public SectionForces? ForcesAt(int memberId, string combination, double x)
        {
            if (memberId != purlin.Id)
            {
                return null;
            }

            var (sign, at) = (combination == Combinations[0].Name ? -1 : 1, fromStart ? x : purlin.Length - x);
            var (v, m) = at <= reach ? (load * (span - reach) / span, peak * at / reach) : (-load * reach / span, peak * (span - at) / (span - reach));
            (v, m) = (sign * v * (fromStart ? 1 : -1), sign * m);
            return purlin.Section.AxisOnLocalY == SectionAxis.Y ? new(x, 0, v, 0, 0, 0, m) : new(x, 0, 0, v, 0, m, 0);
        }
    }

    internal static CatalogProfile Profile(string designation) =>
        ProfileCatalogs.FindAll(designation).FirstOrDefault() ?? throw new ArgumentException($"Cantoneira {designation} fora do catálogo.");
}
