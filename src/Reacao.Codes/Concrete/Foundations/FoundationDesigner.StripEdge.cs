using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Slabs;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

// Sapata corrida com a parede rente à borda (divisa), sem ou com travessas.
public static partial class FoundationDesigner
{
    /// <summary>
    /// A carga da parede na borda levada ao centro da sapata. Sem travessas, o solo equilibra N·e sozinho. Com elas, a pressão fica uniforme
    /// na largura e a reação sobe ΔN = (N·e + |M|)/(ℓ − e), como na sapata de divisa com viga alavanca.
    /// </summary>
    private static FoundationLoad OnEdge(StripFooting f, FoundationLoad l)
    {
        if (f.Tie is { } tie)
            return l with { N = l.N > 0 ? l.N + Rise(f, tie, l) : l.N, Ma = -l.Ha * f.H };
        // O aterro fica todo do lado de dentro: conta só quando o centro dele soma ao momento.
        var m = l.Ma + l.N * f.Offset;
        var fill = -Math.Sign(f.Offset) * (f.WallThickness / 2) * (f.FillUnitWeight ?? DefaultFillUnitWeight) * (f.FillHeight ?? 0) * (f.B - f.WallThickness) * f.Length;
        return l with { Ma = m + (m * fill > 0 ? (l.Ultimate ? 1.4 : 1) * fill : 0) };
    }

    // Reação a mais no solo e alívio na fundação interna, no comprimento inteiro, kN. O momento da parede entra sempre contra.
    private static double Rise(StripFooting f, StripTie tie, FoundationLoad l) =>
        (l.N * Math.Abs(f.Offset) + Math.Abs(l.AtBase(f.H).Ma)) / (tie.Span - Math.Abs(f.Offset));

    /// <summary>
    /// O que as travessas de <paramref name="f"/> fazem, somadas, na fundação interna, kN: o maior alívio e a maior carga a mais, com o momento
    /// da parede nos dois sentidos, como em <see cref="LeverReaction"/>. Zero sem travessas.
    /// </summary>
    public static (double Relief, double Push) TieReaction(StripFooting f, FoundationLoad l)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(l);
        if (f.Tie is not { } tie)
            return default;
        var (e, m) = (Math.Abs(f.Offset), Math.Abs(l.AtBase(f.H).Ma));
        return (Math.Max(Rise(f, tie, l), 0), Math.Max((m - l.N * e) / (tie.Span - e), 0));
    }

    /// <summary>A travessa como viga alavanca de uma sapata de divisa com o comprimento de um espaçamento.</summary>
    private static Foundation TieBeam(StripFooting f) =>
        new(f.Id, FoundationKind.EdgeFooting, [new FoundationColumn(1, f.WallThickness, f.Tie!.Spacing) { LeverSupport = f.WallThickness }], f.B, f.Tie.Spacing, f.H, f.Cover, f.Fck)
        {
            SoilPressure = f.SoilPressure, LeverNode = 2, OffsetX = Math.Abs(f.Offset), LeverBeam = new(f.Tie.Width, f.Tie.Height), Bars = f.Tie.Bars,
        };

    /// <summary>
    /// Aba de um lado só, por metro: momento na seção a 0,15·b da face para dentro da parede e cortantes na face e a d/2 dela, com a pressão do
    /// solo na posição (triangular com descolamento) menos o peso. Negativo = a aba pesa mais que o solo, com tração em cima.
    /// </summary>
    private static (double Moment, double Face, double Half) Overhang(StripFooting f, FoundationLoad l, double weight)
    {
        var (ma, mb) = l.AtBase(f.H);
        var n = l.N + weight;
        if (!(n > 0) || SpreadFooting.SoilPressureUniaxial(n, ma, f.B, f.Length) is not { } p || SpreadFooting.SoilPressureBiaxial(n, ma, mb, f.B, f.Length) is not { } worst)
            return default;
        // O momento no plano da parede aumenta a pressão por igual na largura.
        var (max, e, w) = (worst.Max, Math.Abs(ma) / n, weight / (f.B * f.Length));
        double Sigma(double t) => p.ContactLength < f.B - 1e-12 ? Math.Max(0, max * (1 - t / p.ContactLength)) : max * (1 - 12 * e / f.B / (1 + 6 * e / f.B) * t / f.B);
        var inwards = ma * f.Offset >= 0; // mais comprimida do lado da parede
        var (c, d) = (f.B - f.WallThickness, f.H - f.Cover - 0.01);
        var section = c + 0.15 * f.WallThickness;
        var (moment, face, half) = (0.0, 0.0, 0.0);
        const int steps = 400;
        for (var i = 0; i < steps; i++)
        {
            var s = (i + 0.5) * section / steps; // da ponta da aba
            var q = (Sigma(inwards ? f.B - s : s) - w) * section / steps;
            moment += q * (section - s);
            face += s <= c ? q : 0;
            half += s <= c - d / 2 ? q : 0;
        }

        return (moment, face, half);
    }

    /// <summary>
    /// Concreto da sapata com a parede na borda (22.6): a aba em balanço, T = M/(0,85·d) na rígida, com d até 1,5 vez a aba (CEB-70, em Bastos,
    /// "Sapatas de fundação", UNESP, 2023), ou flexão e cortante de laje na flexível. Com travessas, a sapata ainda leva o momento torçor e a
    /// carga ΔN de uma à outra (17.5 e 17.4), em estribo fechado, e a travessa é verificada como viga alavanca.
    /// </summary>
    /// <param name="loads">Cargas no centro da sapata (<see cref="OnEdge"/>).</param>
    /// <param name="applied">As mesmas, no eixo da parede.</param>
    private static List<MemberCheck> EdgeConcrete(StripFooting f, List<FoundationLoad> loads, List<FoundationLoad> applied, ConcreteDesignParameters concrete,
        double weight, bool seismic, ConcreteCriteria criteria, List<CriteriaIssue> notes)
    {
        var checks = new List<MemberCheck>();
        var (c, d) = (f.B - f.WallThickness, f.H - f.Cover - 0.01);
        var rigid = f.H >= c / 1.5 - 1e-9;
        var states = loads.Select(l => (Load: l, Flap: Overhang(f, l, 0.9 * weight))).ToList();
        var (bending, shear) = (states.MaxBy(x => x.Flap.Moment), states.MaxBy(x => x.Flap.Face));
        var moment = Math.Max(bending.Flap.Moment, 0);

        var (force, x) = (0.0, 0.0);
        if (rigid)
            force = moment / (0.85 * Math.Min(d, 1.5 * c)) / Nbr6118.Fyd(500_000);
        else
        {
            try
            {
                var r = RectangularBeamFlexure.DesignSingly(1, f.H, d, moment, concrete);
                (force, x) = (r.AsRequired, r.X / r.XLimit);
            }
            catch (ArgumentException) { (force, x) = (double.PositiveInfinity, double.PositiveInfinity); }
        }

        var (hoop, leg, along, torsion) = f.Tie is { } tie ? BetweenTies(f, tie, applied, d, concrete) : (0, 0, 0, null);
        var minimum = SlabMinimumSteel.PerMeter(rigid ? SlabSteelPosition.PositiveTwoWay : SlabSteelPosition.PositiveOneWayMain, f.H, d, concrete);
        var main = Math.Max(Math.Max(force, minimum), Math.Max(force + hoop, leg));
        var distribution = !double.IsFinite(main) ? double.PositiveInfinity
            : Math.Max(rigid ? Math.Max(0.2 * main, 0.9e-4) : SlabMinimumSteel.PerMeter(SlabSteelPosition.PositiveOneWaySecondary, f.H, d, concrete, mainSteel: main), f.Tie is null ? 0 : along);

        var (tau, tauRd2) = (Math.Max(shear.Flap.Face, 0) / d, Punching.TauRd2(concrete));
        var u = double.IsFinite(main) ? tau / tauRd2 : double.PositiveInfinity;
        checks.Add(new("BIELA_PAREDE", rigid ? "Aba de divisa: bielas e tirante" : "Aba de divisa: compressão diagonal junto à parede", Norm with { Item = "22.6.2.2 e 22.6.3" }, shear.Load.Combination, 0, u,
            Step("BIELA_PAREDE", "Parede rente à borda: toda a aba de um lado", "τSd ≤ τRd2", u,
                Sym("B − b", c, "m", "aba"), Sym("Vd", shear.Flap.Face, "kN/m", "solo menos 0,9·W na aba"), Sym("d", d, "m", "altura útil"), Sym("τSd", tau, "kPa", "tensão na face da parede"),
                Sym("τRd2", tauRd2, "kPa", "resistência da biela (19.5.3.1)"), Sym("Md", moment, "kN·m/m", "momento a 0,15·b da face, dentro da parede"),
                Sym("As,princ", double.IsFinite(main) ? main * 1e4 : double.NaN, "cm²/m", f.Tie is null ? "armadura principal, na largura, com a mínima" : "ramo do estribo fechado: flexão da aba mais torção, com as mínimas"),
                Sym("As,distr", double.IsFinite(distribution) ? distribution * 1e4 : double.NaN, "cm²/m", f.Tie is null ? "distribuição, ao longo da parede" : "ao longo da parede, nas quatro faces"))));
        if (!rigid)
        {
            checks.Add(new("FLEXAO_SAPATA", "Flexão da sapata corrida flexível", Norm with { Item = "22.6.2.3 e 17.2.2" }, bending.Load.Combination, 0, x,
                Step("FLEXAO_SAPATA", "Momento da aba", "x ≤ x,lim", x, Sym("Md", moment, "kN·m/m", "a 0,15·b da face, dentro da parede"), Sym("d", d, "m", "altura útil"))));
            var v = Math.Max(states.Max(y => y.Flap.Half), 0);
            var rd = SlabShear.VRd1(1, d, f.Main is { } bar ? Area(bar.Diameter) / bar.Spacing : double.IsFinite(main) ? main : 0, concrete);
            checks.Add(new("CORTANTE_SAPATA", "Força cortante da sapata corrida flexível", Norm with { Item = "19.4.1" }, shear.Load.Combination, 0, v / rd,
                Step("CORTANTE_SAPATA", "Seção a d/2 da face da parede, sem estribos", "VSd ≤ VRd1", v / rd, Sym("VSd", v, "kN/m", "cortante de cálculo"), Sym("VRd1", rd, "kN/m", "resistência sem armadura transversal"))));
        }

        checks.AddRange(StripBarChecks(f, main, distribution, f.Tie is null ? Math.Min(2 * f.H, 0.20) : Math.Min(0.6 * d, 0.20), f.Tie is null ? 0.33 : 0.20, bending.Load.Combination));
        if (f.Main is { } laid && f.Tie is null && double.IsFinite(force))
        {
            // Junto à divisa a barra só tem a espessura da parede para ancorar; a aba curta que passa sem armadura não depende dela.
            var ratio = Math.Min(force / (Area(laid.Diameter) / laid.Spacing), 1);
            var (need, room, plain) = (Anchorage.Necessary(laid.Diameter, concrete, ratio, 1, AnchorageEnd.Hook), Math.Min(c, 0.85 * f.WallThickness) - f.Cover, PlainMoment(f, concrete, seismic));
            var ua = Math.Min(room > 0 ? need / room : double.PositiveInfinity, plain > 0 ? moment / plain : double.PositiveInfinity);
            checks.Add(new("ANCORAGEM_SAPATA", "Ancoragem das barras principais na divisa", Norm with { Item = "22.6.4.1.1, 9.4.2.5 e 24.5.2" }, bending.Load.Combination, 0, ua,
                Step("ANCORAGEM_SAPATA", "Da seção do momento à ponta com gancho, ou a aba sem armadura", "ℓb,nec ≤ ℓb,disp ou Md ≤ MRd do concreto simples", ua,
                    Sym("φ", laid.Diameter * 1000, "mm", "bitola"), Sym("ℓb,nec", need, "m", "com o mínimo de 9.4.2.5"), Sym("ℓb,disp", room, "m", "sob a parede, menos o cobrimento"),
                    Sym("Md", moment, "kN·m/m", "momento da aba"), Sym("MRd,simples", plain, "kN·m/m", "seção sem armadura"))));
        }

        if (torsion is not null)
        {
            checks.Add(torsion);
            if (f is { Main: { } hoops, Distribution: { } longitudinal } && longitudinal.Diameter < hoops.Diameter - 1e-9)
                notes.Add(new(CriteriaIssueKind.Error, "TORCAO_BARRAS", "Com travessas, as barras ao longo da parede não podem ser mais finas que o estribo da sapata.", Norm with { Item = "17.5.1.5" }));
            TieChecks(f, applied, criteria, checks, notes);
        }
        else if (checks.Count > 0)
            notes.Add(new(CriteriaIssueKind.Note, "DIVISA_SEM_TRAVESSA", "Parede na borda sem travessas: o solo e o peso da sapata equilibram sozinhos a carga fora do centro. Com travessas até uma fundação interna, a sapata costuma ser bem menor."));
        return checks;
    }

    /// <summary>
    /// A sapata de uma travessa à outra: torçor (N·e + |M|)·s/2, cortante e flexão de ΔN. Devolve o ramo do estribo pela torção e o mínimo
    /// (17.5.1.2), m²/m, as longitudinais por metro de contorno, com as da flexão, e a verificação.
    /// </summary>
    private static (double Hoop, double Least, double Along, MemberCheck Check) BetweenTies(StripFooting f, StripTie tie, List<FoundationLoad> applied, double d, ConcreteDesignParameters concrete)
    {
        var l = applied.MaxBy(y => Rise(f, tie, y))!;
        var (rise, c1) = (Rise(f, tie, l) / f.Length, f.Cover + 0.015);
        var (tsd, v, m) = (rise * (tie.Span - Math.Abs(f.Offset)) * tie.Spacing / 2, rise * tie.Spacing / 2, rise * tie.Spacing * tie.Spacing / 8);
        var fits = 2 * c1 < Math.Min(f.B, f.H) - 0.02;
        var t = fits ? BeamTorsion.Design(f.B, f.H, c1, tsd, concrete) : null;
        // A cortante fica com o concreto: o estribo é só da torção.
        var (vRd1, vRd2) = (SlabShear.VRd1(f.B, d, 0, concrete), BeamShear.ModelI(f.B, d, v, concrete).VRd2);
        var along = t is null ? double.PositiveInfinity : t.Asl / t.Ue + m / (0.9 * d * Nbr6118.Fyd(500_000)) / (f.B - 2 * c1);
        var u = t is null ? double.PositiveInfinity : Math.Max(BeamTorsion.StrutUtilization(v, vRd2, tsd, t.TRd2), v / vRd1);
        return (t?.A90PerS ?? double.PositiveInfinity, 0.2 * concrete.Fctm / 500_000 * f.B / 2, along,
            new("TORCAO_SAPATA", "Torção e cortante da sapata entre travessas", Norm with { Item = "17.5.1, 17.7.2 e 19.4.1" }, l.Combination, 0, u,
                Step("TORCAO_SAPATA", "A sapata leva até as travessas o momento da parede fora do centro", "VSd/VRd2 + TSd/TRd2 ≤ 1 e VSd ≤ VRd1", u,
                    Sym("e", Math.Abs(f.Offset), "m", "do eixo da parede ao centro da sapata"), Sym("s", tie.Spacing, "m", "entre travessas"), Sym("TSd", tsd, "kN·m", "(Nd·e + |Md|)·s/2"),
                    Sym("TRd2", t?.TRd2 ?? 0, "kN·m", "bielas, a 45°; zero = altura pequena demais para o estribo"), Sym("VSd", v, "kN", "ΔNd·s/2"), Sym("VRd1", vRd1, "kN", "resistência à cortante sem estribos"),
                    Sym("VRd2", vRd2, "kN", "bielas da cortante"), Sym("Md,long", m, "kN·m", "ΔNd·s²/8, ao longo da parede"),
                    Sym("A90/s", (t?.A90PerS ?? double.NaN) * 1e4, "cm²/m", "um ramo do estribo fechado"), Sym("As,long", along * 1e4, "cm²/m", "longitudinais por metro de contorno, com a flexão"))));
    }

    private static void TieChecks(StripFooting f, List<FoundationLoad> applied, ConcreteCriteria criteria, List<MemberCheck> checks, List<CriteriaIssue> notes)
    {
        var (tie, beam) = (f.Tie!, TieBeam(f));
        var levers = applied.Select(l =>
        {
            var v = AssociatedFootings.LeverForces(l.N * tie.Spacing / f.Length, Math.Abs(l.AtBase(f.H).Ma) * tie.Spacing / f.Length, tie.Span, f.B, f.WallThickness, 0);
            return new LeverLoad(l.Combination, v.EdgeShear, v.SpanShear, v.Moment, v.X, f.WallThickness / 2 + tie.Span);
        }).ToList();
        var (own, pending) = LeverChecks(beam, levers, [], criteria.Aggregate);
        checks.AddRange(own.Select(c => c with { Title = c.Title.Replace("Viga alavanca", "Travessa", StringComparison.Ordinal) }));
        if (pending is not null)
            notes.Add(pending with { Kind = CriteriaIssueKind.Error, Id = "TRAVESSA", Message = "As travessas estão sem barras: use Dimensionar." });
        var pull = string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), $"{levers.Max(l => l.SpanShear):0.#} kN");
        notes.Add(tie.Held
            ? new(CriteriaIssueKind.Note, "TRAVESSA_APOIO", $"Cada travessa puxa para cima com até {pull} de cálculo {(tie.InnerStrip is { } strip ? $"a sapata corrida {strip}" : $"as fundações dos nós {string.Join(", ", tie.InnerNodes!)}")}, e a verificação dessa fundação já conta esse alívio. Confira à mão a flecha da travessa.")
            : new(CriteriaIssueKind.Note, "TRAVESSA_REACAO", $"Fundação interna não verificada: cada travessa a puxa para cima com até {pull} de cálculo, e a carga permanente dela tem que segurar. Informe qual é a fundação interna, ou confira à mão, com a flecha da travessa."));
    }

    // Estribo fechado no eixo da barra, com os dois ganchos, como em BeamDetailing.
    private static double HoopLength(double width, double height, double cover, double phi) =>
        2 * (width + height - 4 * cover - 2 * phi) + 2 * Math.Max(5 * phi, 0.05);

    private static int TieCount(StripFooting f, StripTie tie) => (int)Math.Ceiling(f.Length / tie.Spacing - 1e-6) + 1;

    /// <summary>Comprimento somado das travessas fora da sapata, até o eixo da fundação interna, m.</summary>
    public static double TieRun(StripFooting f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return f.Tie is { } tie ? TieCount(f, tie) * (tie.Span + f.WallThickness / 2 - f.B) : 0;
    }

    // Ferros das travessas: a primeira e a última nas pontas da sapata.
    private static IEnumerable<BarMark> TieSchedule(StripFooting f, StripTie tie)
    {
        var beams = TieCount(f, tie);
        var total = f.WallThickness + tie.Span; // da divisa à face de fora da fundação interna
        double Hook(double phi) => (8 + Math.PI / 2 * 3 - 3.5) * phi;
        foreach (var (b, i) in (tie.Bars ?? []).Select((b, i) => (b, i + 3)))
        {
            var mark = $"SC{f.Id}.{i}";
            if (b.Spacing is { } gap)
            {
                var run = b.Position == LeverPositions.EdgeStirrups ? f.B : total - f.B;
                yield return new(mark, b.Diameter, beams * ((int)Math.Ceiling(Math.Max(run - f.Cover, 0) / gap - 1e-6) + 1) * Math.Max(b.Count / 2, 1),
                    HoopLength(tie.Width, tie.Height, f.Cover, b.Diameter));
            }
            else
                yield return new(mark, b.Diameter, beams * b.Count * (b.Position == LeverPositions.Skin ? 2 : 1),
                    b.Length is { } cut ? cut - f.Cover + Hook(b.Diameter) : total - 2 * f.Cover + (b.Position == LeverPositions.Skin ? 0 : 2 * Hook(b.Diameter)));
        }
    }
}
