using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Columns;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Armadura do pilarete: barras verticais no contorno (4 nos cantos, <paramref name="AlongA"/> a mais em cada face
/// paralela a a e <paramref name="AlongB"/> em cada face paralela a b) e estribos fechados.
/// </summary>
public sealed record PedestalRebar(double Diameter, int AlongA, int AlongB, double StirrupDiameter, double StirrupSpacing)
{
    public int Count => 4 + 2 * AlongA + 2 * AlongB;
    public double Area => Count * Math.PI * Diameter * Diameter / 4;
}

public static partial class FoundationDesigner
{
    // CA-50: fyd = 500/1,15 MPa, em kN/m².
    private const double PedestalFyd = 500e3 / 1.15;

    /// <summary>
    /// Esforços no topo do pilarete levados ao topo da fundação: momentos mais H·hp e o peso do pilarete (25·ap·bp·hp)
    /// em <see cref="FoundationLoad.PedestalWeight"/>, que entra no peso da fundação (favorável ÷ 1,2 na estabilidade,
    /// NBR 6122:2019, 6.2.1.1.2) e com 1,4 nas bielas (<see cref="OnStruts"/>).
    /// </summary>
    internal static FoundationLoad BelowPedestal(FoundationLoad l, double ap, double bp, double hp)
    {
        var (ma, mb) = l.AtBase(hp);
        return l with { Ma = ma, Mb = mb, PedestalWeight = ConcreteUnitWeight * ap * bp * hp };
    }

    // Peso do pilarete das cargas (o mesmo em todas), kN.
    private static double Pedestal(IReadOnlyList<FoundationLoad> loads) => loads.Select(l => l.PedestalWeight).DefaultIfEmpty(0).Max();

    // Nas bielas e tirantes do ELU o peso do pilarete solicita: entra em N com 1,4.
    private static FoundationLoad OnStruts(FoundationLoad l) => l.PedestalWeight > 0 ? l with { N = l.N + 1.4 * l.PedestalWeight } : l;

    // Esforços na base do pilarete, no eixo do pilar: desfaz a passagem para o centro da sapata e soma o peso dele ÷ 1,2.
    private static List<FoundationLoad> OnPedestal(Foundation f, IEnumerable<FoundationLoad> below)
    {
        var (oa, ob) = f.Kind == FoundationKind.Footing ? OffsetAxes(f) : (0, 0);
        return [.. below.Where(l => l.Ultimate).Select(l => l with { N = l.N + FavorableWeight * l.PedestalWeight, Ma = l.Ma + oa * l.N, Mb = l.Mb + ob * l.N })];
    }

    /// <summary>Armadura do pilarete de <paramref name="f"/> com os esforços do topo dele: a mesma da verificação PILARETE, para o desenho e a lista de ferros.</summary>
    /// <param name="top">Os mesmos esforços de <see cref="Check"/>; vazio = a armadura mínima.</param>
    public static PedestalRebar PedestalBars(Foundation f, double height, IEnumerable<FoundationLoad> top)
    {
        ArgumentNullException.ThrowIfNull(f);
        var c = f.Columns[0];
        return PedestalBars(c.Ap, c.Bp, f.Cover, f.Fck, height, OnPedestal(f, top.Select(l => BelowPedestal(l, c.Ap, c.Bp, height)))).Bars;
    }

    /// <summary>
    /// Armadura do pilarete de ap × bp × altura (m) com cobrimento <paramref name="cover"/>: a mínima de pilar, 0,4 % Ac e
    /// 0,15·Nd/fyd (17.3.5.3.1), em cada face a tração dos chumbadores e do momento na base, T = M/z − N/2, com z
    /// entre as faces (CA-50), e a seção inteira à flexão composta oblíqua com 2ª ordem (<see cref="PedestalDemands"/>).
    /// Barras de 10 a 20 mm (a de menor área de aço), φt ≥ 5 mm e φ/4, s ≤ 20 cm, menor lado e 12φ (18.4.2 e 18.4.3), e o passo que a cortante pedir.
    /// </summary>
    /// <param name="loads">Esforços na base do pilarete (ver <see cref="BelowPedestal"/>); só os do ELU contam.</param>
    public static (PedestalRebar Bars, double Minimum, double TensionA, double TensionB, string Combination) PedestalBars(
        double ap, double bp, double cover, double fck, double height, IEnumerable<FoundationLoad> loads)
    {
        var ultimate = loads.Where(l => l.Ultimate).ToList();
        var concrete = new ConcreteDesignParameters(fck / 1000);
        var demands = PedestalDemands(ap, bp, height, ultimate, concrete);
        var nd = ultimate.Select(l => l.N).DefaultIfEmpty(0).Max();
        var minimum = Math.Max(0.004 * ap * bp, 0.15 * nd / PedestalFyd);
        (PedestalRebar Bars, double Minimum, double TensionA, double TensionB, string Combination)? best = null;
        foreach (var phi in new[] { 0.010, 0.0125, 0.016, 0.020 })
        {
            var phiT = phi / 4 > 0.005 + 1e-9 ? 0.0063 : 0.005;
            var spacing = Math.Floor(Math.Min(Math.Min(0.20, Math.Min(ap, bp)), 12 * phi) * 100 + 1e-9) / 100;
            var (za, zb) = (ap - 2 * (cover + phiT) - phi, bp - 2 * (cover + phiT) - phi);
            if (!(za > 0 && zb > 0))
                break;
            // Tração numa face: a do plano de a fica na face paralela a b, e vice-versa.
            (double T, string Combination) Tension(Func<FoundationLoad, double> m, double z) => ultimate
                .Select(l => (T: Math.Abs(m(l)) / z - l.N / 2, Combination: l.Combination)).DefaultIfEmpty((T: 0.0, Combination: "")).MaxBy(x => x.T);
            var (ta, tb) = (Tension(l => l.Ma, za), Tension(l => l.Mb, zb));
            var one = Math.PI * phi * phi / 4;
            // Espaçamento entre barras ≤ 40 cm e 2·menor lado (18.4.2.2).
            var gap = Math.Min(0.40, 2 * Math.Min(ap, bp));
            for (var extra = 0; extra <= 8; extra++)
            {
                var along = (int)Math.Round(extra * ap / (ap + bp));
                var bars = new PedestalRebar(phi, along, extra - along, phiT, spacing);
                // A menor área de aço; no empate, a bitola menor (vem primeiro).
                if (best is { } found && bars.Area >= found.Bars.Area - 1e-12)
                    break;
                if (bars.Area >= minimum && (2 + bars.AlongB) * one * PedestalFyd >= ta.T && (2 + bars.AlongA) * one * PedestalFyd >= tb.T
                    && za / (bars.AlongA + 1) <= gap && zb / (bars.AlongB + 1) <= gap
                    && PedestalSection(ap, bp, cover, bars, concrete) is var section && demands.All(x => section.Below(x.N, x.Mb, x.Ma, 1) || section.Utilization(x.N, x.Mb, x.Ma) <= 1))
                {
                    best = (WithShear(bars), minimum, Math.Max(ta.T, 0), Math.Max(tb.T, 0), ta.T >= tb.T ? ta.Combination : tb.Combination);
                    break;
                }
            }
        }

        // Nada coube: devolve o maior arranjo, e a verificação sai reprovada.
        return best ?? (WithShear(new PedestalRebar(0.020, 4, 4, 0.0063, Math.Min(0.20, Math.Min(ap, bp)))), minimum, double.PositiveInfinity, double.PositiveInfinity, "");

        // shortcut: só fecha o passo, até 7 cm, com dois ramos; bitola maior ou mais ramos quando algum pilarete real não couber.
        PedestalRebar WithShear(PedestalRebar bars)
        {
            var legs = Math.PI * bars.StirrupDiameter * bars.StirrupDiameter / 2;
            var need = PedestalShear(ap, bp, cover, bars, ultimate, concrete).Needed;
            return need > 0 && legs / need < bars.StirrupSpacing ? bars with { StirrupSpacing = Math.Max(0.07, Math.Floor(legs / need * 100 + 1e-9) / 100) } : bars;
        }
    }

    // Distância da face ao centro das barras do pilarete.
    private static double PedestalEdge(double cover, PedestalRebar bars) => cover + bars.StirrupDiameter + bars.Diameter / 2;

    // Seção do pilarete com X ao longo de a e Y ao longo de b: Ma é o My dela e Mb, o Mx.
    private static RectangularColumnSection PedestalSection(double ap, double bp, double cover, PedestalRebar bars, ConcreteDesignParameters concrete)
    {
        var edge = PedestalEdge(cover, bars);
        var (xa, yb, one) = (ap / 2 - edge, bp / 2 - edge, Math.PI * bars.Diameter * bars.Diameter / 4);
        IEnumerable<double> Between(double half, int count) => Enumerable.Range(1, count).Select(k => -half + 2 * half * k / (count + 1));
        return new(ap, bp, [new(-xa, -yb, one), new(xa, -yb, one), new(xa, yb, one), new(-xa, yb, one),
            .. Between(xa, bars.AlongA).SelectMany(x => new ReinforcingBar[] { new(x, -yb, one), new(x, yb, one) }),
            .. Between(yb, bars.AlongB).SelectMany(y => new ReinforcingBar[] { new(-xa, y, one), new(xa, y, one) })], concrete);
    }

    /// <summary>
    /// Solicitações da base do pilarete na flexão composta oblíqua (17.2.2): cada combinação com o peso dele a favor (÷ 1,2) e contra
    /// (× 1,4), como balanço (ℓe = 2·hp, αb = 1) com a 2ª ordem de 15.8.3.3.2 quando λ passa de λ1, e o momento mínimo de
    /// 11.3.3.4.3 em cada direção sozinha, com a maior normal. Com λ &gt; 90 (fora dos métodos aproximados sem a fluência), infinito.
    /// </summary>
    private static List<(string Combination, double N, double Ma, double Mb)> PedestalDemands(double ap, double bp, double height,
        IReadOnlyList<FoundationLoad> loads, ConcreteDesignParameters concrete)
    {
        var le = 2 * height;
        double Total(double width, double side, double n, double m, bool floor) => !(n > 0) ? Math.Abs(m)
            : !(le > 0) ? Math.Max(Math.Abs(m), floor ? ColumnSecondOrder.MinimumMoment(n, side) : 0)
            : le * Math.Sqrt(12) / side > 90 ? double.PositiveInfinity
            : ColumnSecondOrder.Design(width, side, le, n, 0, Math.Abs(m), concrete, alphaBIsOne: true, minimumFloor: floor).MdTotal;
        var list = loads.SelectMany(l => new[] { l.N, l.N + (1.4 - FavorableWeight) * l.PedestalWeight }.Distinct()
            .Select(n => (l.Combination, N: n, Total(bp, ap, n, l.Ma, false), Total(ap, bp, n, l.Mb, false)))).ToList();
        if (list.Count > 0 && list.MaxBy(x => x.N) is { N: > 0 } top)
            list.InsertRange(0, [(top.Combination, top.N, Total(bp, ap, top.N, 0, true), 0), (top.Combination, top.N, 0, Total(ap, bp, top.N, 0, true))]);
        return list;
    }

    /// <summary>
    /// Cortante do pilarete pelo modelo I (17.4.2.2), com as duas direções somadas nas bielas; Vc = 0 na seção toda tracionada.
    /// Devolve o pior aproveitamento das bielas e a maior armadura transversal pedida (m²/m, dois ramos), zero quando Vc basta.
    /// </summary>
    private static (double Strut, string Combination, double Va, double Vb, double Needed) PedestalShear(double ap, double bp, double cover,
        PedestalRebar bars, IReadOnlyList<FoundationLoad> loads, ConcreteDesignParameters concrete)
    {
        var edge = PedestalEdge(cover, bars);
        (double Strut, string Combination, double Va, double Vb, double Needed) worst = (0, "", 0, 0, 0);
        foreach (var l in loads)
        {
            (double Strut, double Needed) One(double width, double side, double v, double m)
            {
                v = Math.Abs(v);
                var r = BeamShear.Design(width, side - edge, v, concrete, null, BeamShear.FullTension(-l.N, m, width, side, side / 2 - edge, concrete) ? v : 0);
                return (v / r.VRd2, r.Required > 0 ? r.AswPerS : 0);
            }

            var (a, b) = (One(bp, ap, l.Ha, l.Ma), One(ap, bp, l.Hb, l.Mb));
            var needed = Math.Max(worst.Needed, Math.Max(a.Needed, b.Needed));
            worst = a.Strut + b.Strut > worst.Strut || Math.Max(a.Needed, b.Needed) > worst.Needed
                ? (Math.Max(worst.Strut, a.Strut + b.Strut), l.Combination, l.Ha, l.Hb, needed) : worst with { Needed = needed };
        }

        return worst;
    }

    // Verificação e notas do pilarete (ou da placa enterrada) sobre o resultado da fundação.
    private static MemberCheckResult WithPedestal(Foundation f, MemberCheckResult result, (double Height, bool PlateBuried) pedestal,
        IReadOnlyList<FoundationLoad> loads)
    {
        if (result.Checks.Count == 0)
            return result;
        if (pedestal.PlateBuried)
            return result with { Notes = [.. result.Notes, new(CriteriaIssueKind.Note, "PLACA_ENTERRADA",
                $"Pilar de aço com {f.FillHeight!.Value * 100:0} cm de aterro e ap × bp do tamanho do perfil: a placa de base e os chumbadores ficam enterrados. Informe ap × bp do pilarete (maior que a placa) ou zere o aterro.")] };
        if (!(pedestal.Height > 0))
            return result;
        var c = f.Columns[0];
        // Na tração por face o peso alivia (÷ 1,2); a mínima por Nd usa o mesmo N (0,15·Nd/fyd fica bem abaixo de 0,4 % Ac no pilarete).
        var at = OnPedestal(f, loads);
        var (bars, minimum, ta, tb, combination) = PedestalBars(c.Ap, c.Bp, f.Cover, f.Fck, pedestal.Height, at);
        var one = Math.PI * bars.Diameter * bars.Diameter / 4;
        var u = Math.Max(minimum / bars.Area, Math.Max(ta / ((2 + bars.AlongB) * one * PedestalFyd), tb / ((2 + bars.AlongA) * one * PedestalFyd)));
        var check = new MemberCheck("PILARETE", "Pilarete", Norm with { Item = "17.3.5.3.1 e 18.4" }, combination, 0, u,
            Step("PILARETE", $"Pilarete {c.Ap * 100:0}×{c.Bp * 100:0} cm, {pedestal.Height * 100:0} cm até a placa: {bars.Count} φ{bars.Diameter * 1000:0.#} e estribos φ{bars.StirrupDiameter * 1000:0.#} c/{bars.StirrupSpacing * 100:0}",
                "As ≥ máx(0,4 % Ac; 0,15·Nd/fyd) e, por face, As,face·fyd ≥ M/z − N/2", u,
                Sym("hp", pedestal.Height, "m", "altura do pilarete (aterro)"),
                Sym("As,mín", minimum * 1e4, "cm²", "armadura mínima de pilar"),
                Sym("Ta", ta, "kN", "tração na face paralela a b (momento no plano de a)"),
                Sym("Tb", tb, "kN", "tração na face paralela a a"),
                Sym("As", bars.Area * 1e4, "cm²", "armadura adotada")));
        return result with { Checks = [.. result.Checks, check, PedestalBending(f, c, bars, pedestal.Height, at), PedestalStirrups(f, c, bars, at), PedestalAnchorage(f, bars, ta, tb, combination)] };
    }

    private static MemberCheck PedestalBending(Foundation f, FoundationColumn c, PedestalRebar bars, double height, IReadOnlyList<FoundationLoad> at)
    {
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var section = PedestalSection(c.Ap, c.Bp, f.Cover, bars, concrete);
        ((string Combination, double N, double Ma, double Mb) At, double U) worst = (("", 0, 0, 0), 0);
        foreach (var x in PedestalDemands(c.Ap, c.Bp, height, at, concrete))
            if (!double.IsFinite(x.Ma + x.Mb))
                worst = (x, double.PositiveInfinity);
            else if (!section.Below(x.N, x.Mb, x.Ma, worst.U) && section.Utilization(x.N, x.Mb, x.Ma) is var u && u > worst.U)
                worst = (x, u);
        return new MemberCheck("FLEXAO_PILARETE", "Flexão composta do pilarete", Norm with { Item = "17.2.2, 11.3.3.4.3 e 15.8.3.3.2" }, worst.At.Combination, 0, worst.U,
            Step("FLEXAO_PILARETE", "Normal com os momentos nas duas direções, na base do pilarete, como balanço (ℓe = 2·hp)", "Md ≤ MRd(Nd), na direção do momento resultante", worst.U,
                Sym("Nd", worst.At.N, "kN", "normal de cálculo, compressão positiva, com o peso do pilarete"),
                Sym("Mad", worst.At.Ma, "kN·m", "momento no plano de a, com a 2ª ordem ou o mínimo"),
                Sym("Mbd", worst.At.Mb, "kN·m", "momento no plano de b, com a 2ª ordem ou o mínimo"),
                Sym("λ", 2 * height * Math.Sqrt(12) / Math.Min(c.Ap, c.Bp), "", "esbeltez no lado menor; acima de 90 não é verificado: aumente o lado"),
                Sym("As", bars.Area * 1e4, "cm²", "armadura adotada")));
    }

    private static MemberCheck PedestalStirrups(Foundation f, FoundationColumn c, PedestalRebar bars, IReadOnlyList<FoundationLoad> at)
    {
        var (strut, combination, va, vb, needed) = PedestalShear(c.Ap, c.Bp, f.Cover, bars, at, new ConcreteDesignParameters(f.Fck / 1000));
        var provided = Math.PI * bars.StirrupDiameter * bars.StirrupDiameter / 2 / bars.StirrupSpacing;
        var u = Math.Max(strut, needed / provided);
        return new MemberCheck("CORTANTE_PILARETE", "Cortante do pilarete", Norm with { Item = "17.4.2.2" }, combination, 0, u,
            Step("CORTANTE_PILARETE", $"Estribos φ{bars.StirrupDiameter * 1000:0.#} c/{bars.StirrupSpacing * 100:0} de dois ramos, modelo I", "VSd/VRd2 ≤ 1 (a soma das duas direções); Asw/s ≥ (VSd − Vc)/(0,9·d·fywd)", u,
                Sym("Vad", Math.Abs(va), "kN", "cortante na direção de a"),
                Sym("Vbd", Math.Abs(vb), "kN", "cortante na direção de b"),
                Sym("VSd/VRd2", strut, "", "bielas comprimidas"),
                Sym("Asw/s", needed * 1e4, "cm²/m", "estribos pedidos pela cortante; zero quando o concreto basta"),
                Sym("Asw/s,ef", provided * 1e4, "cm²/m", "estribos adotados")));
    }

    /// <summary>
    /// Barras do pilarete dentro da fundação (22.6.4.1.2 e 22.7.4.1.4): da malha ao topo, com o gancho de 90° do pé
    /// (α = 0,7, 9.4.2.5), ℓb,nec pela tração da face mais exigida, As,calc = T/fyd contra as barras dela; sem tração, o
    /// mínimo de 9.4.2.5. Malha pelas maiores bitolas gravadas em a e em b (2 cm sem malha gravada).
    /// </summary>
    private static MemberCheck PedestalAnchorage(Foundation f, PedestalRebar bars, double ta, double tb, string combination)
    {
        var one = Math.PI * bars.Diameter * bars.Diameter / 4;
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        double Need(double t, int faceBars) => Detailing.Anchorage.Necessary(bars.Diameter, concrete, Math.Max(t, 0) / PedestalFyd,
            faceBars * one, Detailing.AnchorageEnd.Hook);
        // Ta fica na face paralela a b (2 + AlongB barras), Tb na paralela a a.
        var need = Math.Max(Need(ta, 2 + bars.AlongB), Need(tb, 2 + bars.AlongA));
        var mesh = f.Bars is { Count: > 0 } laid ? laid.GroupBy(x => x.Position.Trim().ToLowerInvariant()).Sum(g => g.Max(x => x.Diameter)) : 0.02;
        var room = f.H - f.Cover - mesh;
        var u = room > 0 ? need / room : double.PositiveInfinity;
        return new MemberCheck("ANCORAGEM_PILARETE", "Ancoragem das barras do pilarete na fundação",
            Norm with { Item = f.Kind == FoundationKind.PileCap ? "22.7.4.1.4 e 9.4.2.5" : "22.6.4.1.2 e 9.4.2.5" }, combination, 0, u,
            Step("ANCORAGEM_PILARETE", $"φ{bars.Diameter * 1000:0.#} com gancho de 90° no pé, da malha ao topo da fundação", "ℓb,nec ≤ h − c − malhas", u,
                Sym("Tmáx", Math.Max(Math.Max(ta, tb), 0), "kN", "tração da face mais exigida"),
                Sym("ℓb,nec", need, "m", "α = 0,7 (gancho), As,calc/As,ef da face"),
                Sym("h − c − malhas", room, "m", "altura disponível na fundação")));
    }
}
