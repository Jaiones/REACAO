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

    /// <summary>
    /// Armadura do pilarete de ap × bp (m) com cobrimento <paramref name="cover"/>: a mínima de pilar, 0,4 % Ac e
    /// 0,15·Nd/fyd (17.3.5.3.1), e, em cada face, a tração dos chumbadores e do momento na base, T = M/z − N/2, com z
    /// entre as faces (CA-50). Barras de 10 a 20 mm (a de menor área de aço), φt ≥ 5 mm e φ/4, s ≤ 20 cm, menor lado e 12φ (18.4.2 e 18.4.3).
    /// </summary>
    /// <param name="loads">Esforços na base do pilarete (ver <see cref="BelowPedestal"/>); só os do ELU contam.</param>
    public static (PedestalRebar Bars, double Minimum, double TensionA, double TensionB, string Combination) PedestalBars(
        double ap, double bp, double cover, IEnumerable<FoundationLoad> loads)
    {
        var ultimate = loads.Where(l => l.Ultimate).ToList();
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
                if (bars.Area >= minimum && (2 + bars.AlongB) * one * PedestalFyd >= ta.T && (2 + bars.AlongA) * one * PedestalFyd >= tb.T
                    && za / (bars.AlongA + 1) <= gap && zb / (bars.AlongB + 1) <= gap)
                {
                    // A menor área de aço; no empate, a bitola menor (vem primeiro).
                    if (best is null || bars.Area < best.Value.Bars.Area - 1e-12)
                        best = (bars, minimum, Math.Max(ta.T, 0), Math.Max(tb.T, 0), ta.T >= tb.T ? ta.Combination : tb.Combination);
                    break;
                }
            }
        }

        // Nada coube: devolve o maior arranjo, e a verificação sai reprovada.
        return best ?? (new PedestalRebar(0.020, 4, 4, 0.0063, Math.Min(0.20, Math.Min(ap, bp))), minimum, double.PositiveInfinity, double.PositiveInfinity, "");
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
        var (bars, minimum, ta, tb, combination) = PedestalBars(c.Ap, c.Bp, f.Cover,
            [.. loads.Select(l => l with { N = l.N + FavorableWeight * l.PedestalWeight })]);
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
        return result with { Checks = [.. result.Checks, check, PedestalAnchorage(f, bars, ta, tb, combination)] };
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
