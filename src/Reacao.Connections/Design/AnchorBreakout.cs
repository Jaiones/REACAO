using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Grupo de chumbadores tracionados numa combinação: espaçamentos s₁ e s₂ entre os de fora (m), maior distância
/// de um deles ao eixo do pilar (m), tração total (kN) e excentricidade da tração em relação ao centro do grupo (m).</summary>
internal readonly record struct TensionGroup(double S1, double S2, double Reach, double Tension, double Eccentricity = 0);

/// <summary>
/// Arrancamento do cone de concreto dos chumbadores (ACI 318-19, 17.6.2), quando a fundação do apoio está no modelo.
/// A NBR 6118 e a NBR 8800 não tratam o cone; o ACI é a referência usual. Sem fundação no nó, a base sai com a
/// pendência (<see cref="ConnectionChecks.ConePending"/>).
/// </summary>
internal static class AnchorBreakout
{
    /// <summary>φ do arrancamento do concreto: chumbador concretado no lugar, sem armadura suplementar (17.5.3, condição B).</summary>
    public const double Phi = 0.70;

    /// <summary>Folga entre a ponta do chumbador e o fundo da fundação, além do cobrimento (m).</summary>
    // shortcut: o arquivo não grava o comprimento do chumbador; h_ef = H − cobrimento − 5 cm (até a malha de baixo), dito na trilha. Ler o comprimento quando o formato tiver o campo.
    public const double BottomGap = 0.05;

    /// <summary>A fundação em que o pilar do nó nasce, ou nula.</summary>
    public static Foundation? Under(StructuralModel model, int node) =>
        model.Foundations.FirstOrDefault(f => f.Columns.Any(c => c.Node == node));

    /// <summary>
    /// Distâncias do eixo do pilar às bordas do topo da fundação, nos eixos a e b dela (m), ou nulo sem fundação. Centro =
    /// primeiro pilar + Offset (em X e Y globais), eixo a girado de Rotation; na sapata piramidal, o topo plano (pilar mais
    /// TopMargin, nulo = 2,5 cm, de cada lado).
    /// </summary>
    public static (double A, double B)? Edges(StructuralModel model, int node)
    {
        var f = Under(model, node);
        var at = model.Nodes.FirstOrDefault(n => n.Id == node);
        var first = f is null ? null : model.Nodes.FirstOrDefault(n => n.Id == f.Columns[0].Node);
        if (f is null || at is null || first is null)
        {
            return null;
        }

        var (dx, dy) = (at.X - first.X - f.OffsetX, at.Y - first.Y - f.OffsetY);
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var (da, db) = (Math.Abs(dx * cos + dy * sin), Math.Abs(-dx * sin + dy * cos));
        var column = f.Columns.First(c => c.Node == node);
        var margin = f.TopMargin ?? 0.025;
        return f.Pedestal(model).Height > 0 ? (column.Ap / 2, column.Bp / 2)
            : f.EdgeHeight is null ? (f.A / 2 - da, f.B / 2 - db) : (column.Ap / 2 + margin, column.Bp / 2 + margin);
    }

    /// <summary>Aço da armadura de suspensão do pilarete (CA-50, MPa → kN/m²) e o φ do ACI 318-19, 17.5.3(a).</summary>
    public const double TieFy = 500_000, TiePhi = 0.75;

    /// <summary>
    /// A₂/A₁ de 6.6.5 para uma placa ℓ_x × ℓ_y centrada no pilar: a maior área homotética que cabe no topo da fundação,
    /// sem saber o giro da placa em relação à fundação (o maior lado contra a menor distância), até 4. Nulo sem fundação.
    /// </summary>
    public static double? AreaRatio(StructuralModel model, int node, double lx, double ly) =>
        Edges(model, node) is var (ha, hb) ? Math.Clamp(Math.Pow(Math.Min(ha, hb) / (Math.Max(lx, ly) / 2), 2), 1, 4) : null;

    /// <summary>
    /// O passo do cone no pior dos grupos, ou a pendência quando não há fundação no nó. <paramref name="perAnchor"/> é a
    /// maior tração num chumbador (só para a pendência).
    /// </summary>
    public static CalcStep Step(StructuralModel model, int node, double perAnchor, IEnumerable<TensionGroup> groups)
    {
        if (Under(model, node) is not { } f || Edges(model, node) is not var (ha, hb))
        {
            return ConnectionChecks.ConePending(perAnchor);
        }

        // Com pilarete (Foundation.Pedestal), a placa assenta nele: bordas nas faces dele, e o chumbador desce pela altura dele.
        var hp = f.Pedestal(model).Height;
        var hef = f.H - f.Cover - BottomGap + hp;
        var worst = groups.Select(g => (g, r: Resistance(f.Fck, hef, Math.Min(ha, hb) - g.Reach, g)))
            .MaxBy(x => x.g.Tension / Math.Max(x.r.Rd, 1e-9));
        if (worst.g.Tension <= 0 || hef <= 0)
        {
            return ConnectionChecks.ConePending(perAnchor);
        }

        var (g, r) = worst;
        if (hp > 0 && g.Tension > Phi * r.Rd)
        {
            return Suspension(model, f, hp, hef, g.Tension, Phi * r.Rd, 2 * ha, 2 * hb);
        }

        return new CalcStep
        {
            Id = "ligacao.chumbador.cone",
            Title = "Arrancamento do cone de concreto dos chumbadores",
            Formula = "φ·N_cbg = φ·(A_Nc/A_Nco)·ψ_ec,N·ψ_ed,N·ψ_c,N·N_b; N_b = k_c·√f'_c·h_ef^1,5",
            Symbols =
            [
                new TrailSymbol("N_Sd", g.Tension, "kN", "tração no grupo de chumbadores"),
                new TrailSymbol("h_ef", r.Hef, "m", $"profundidade adotada (fundação {f.Id}: H − cobrimento − {BottomGap:0.00} m)"),
                new TrailSymbol("c_a,mín", r.Edge, "m", "menor distância de um chumbador à borda da fundação"),
                new TrailSymbol("A_Nc/A_Nco", r.AreaRatio, "", "área projetada do grupo"),
                new TrailSymbol("ψ_ec,N", r.Ecc, "", "excentricidade da tração"),
                new TrailSymbol("ψ_ed,N", r.Edged, "", "borda"),
                new TrailSymbol("N_b", r.Nb, "kN", "k_c = 10, concreto fissurado (ψ_c,N = 1,0)"),
            ],
            Value = Phi * r.Rd,
            Unit = "kN",
            Norm = new NormReference("ACI 318", "2019", "17.6.2"),
            Comment = $"O chumbador precisa chegar a h_ef = {r.Hef:0.000} m abaixo do topo da fundação, com cabeça ou porca e arruela; arrancamento da cabeça e fendilhamento lateral não verificados.",
            Verdict = new TrailVerdict(g.Tension <= Phi * r.Rd + 1e-9, r.Rd > 1e-9 ? g.Tension / (Phi * r.Rd) : 99),
        };
    }

    /// <summary>
    /// 17.5.2.1(a): sem o cone, as barras verticais do pilarete junto aos chumbadores levam a tração inteira, A_s = N/(φ·f_y),
    /// se ancoram dos dois lados do cone. A barra mais afastada que conta fica a 0,5·h_ef do chumbador e cruza o cone
    /// (1,5 : 1) a 2/3·h_ef do topo: acima, ℓ_b,nec reta até o topo menos o cobrimento; abaixo, ℓ_b,nec com gancho até o
    /// pé da barra, na malha da sapata (NBR 6118:2023, 9.4.2.5). Daí sai a faixa de h_ef do chumbador. Barras do pilarete
    /// pela mínima de <see cref="FoundationDesigner.PedestalBars"/>, como no pacote de barras; conta só a face com menos barras.
    /// </summary>
    internal static CalcStep Suspension(StructuralModel model, Foundation f, double hp, double hef, double tension, double cone, double ap, double bp)
    {
        var bars = FoundationDesigner.PedestalBars(ap, bp, f.Cover, []).Bars;
        var phi = bars.Diameter;
        var face = 2 + Math.Min(bars.AlongA, bars.AlongB);
        var provided = face * Math.PI * phi * phi / 4;
        var steel = tension / (TiePhi * TieFy);
        var mesh = (f.Bars ?? []).Where(b => b.Position is "a" or "b").Sum(b => b.Diameter);
        var foot = hp + f.H - f.Cover - mesh - phi / 2;
        var concrete = new ConcreteDesignParameters(f.Fck / 1000);
        var ratio = Math.Min(steel, provided);
        var (top, bottom) = (Anchorage.Necessary(phi, concrete, ratio, provided), Anchorage.Necessary(phi, concrete, ratio, provided, AnchorageEnd.Hook));
        var (lo, hi) = (1.5 * (top + f.Cover), 1.5 * (foot - bottom));
        var depth = Math.Clamp(hef, lo, Math.Max(lo, hi));
        var ok = steel <= provided + 1e-12 && lo <= hi + 1e-9;
        return new CalcStep
        {
            Id = "ligacao.chumbador.cone",
            Title = "Armadura de suspensão no pilarete (o cone de concreto sozinho não basta)",
            Formula = "A_s = N_Sd/(φ·f_y) ≤ A_s,face; 1,5·(ℓ_b,nec + c) ≤ h_ef ≤ 1,5·(z_pé − ℓ_b,nec,gancho)",
            Symbols =
            [
                new TrailSymbol("N_Sd", tension, "kN", "tração no grupo de chumbadores"),
                new TrailSymbol("φ·N_cbg", cone, "kN", $"cone sem armadura, bordas do pilarete {ap:0.00} × {bp:0.00} m"),
                new TrailSymbol("A_s", steel * 1e4, "cm²", "φ = 0,75, CA-50"),
                new TrailSymbol("A_s,face", provided * 1e4, "cm²", $"{face} φ{phi * 1000:0.#} na face com menos barras"),
                new TrailSymbol("ℓ_b,nec", top, "m", "acima do cone, reta"),
                new TrailSymbol("ℓ_b,nec,gancho", bottom, "m", "abaixo do cone, com gancho"),
                new TrailSymbol("z_pé", foot, "m", "do topo do pilarete ao pé da barra, na malha da sapata"),
            ],
            Value = steel * 1e4,
            Unit = "cm²",
            Norm = new NormReference("ACI 318", "2019", "17.5.2.1"),
            Comment = ok
                ? $"Chumbador com h_ef entre {lo:0.00} e {hi:0.00} m (adotado {depth:0.00} m): as barras do pilarete ancoram dos dois lados do cone."
                : steel > provided ? "As barras da face do pilarete não bastam: aumente a bitola ou o pilarete."
                : "Não há h_ef em que as barras ancorem dos dois lados do cone: aumente a altura da sapata ou use gancho em cima.",
            Verdict = new TrailVerdict(ok, Math.Max(steel / provided, lo > hi ? lo / hi : 0)),
        };
    }

    /// <summary>N_cbg (kN, sem φ) de um grupo pelo ACI 318-19 17.6.2, com <paramref name="edge"/> = c_a,mín (m) igual nos quatro lados, a favor da segurança.</summary>
    internal static (double Rd, double Hef, double Edge, double AreaRatio, double Ecc, double Edged, double Nb) Resistance(double fck, double hef, double edge, TensionGroup g)
    {
        edge = Math.Max(edge, 0);
        // 17.6.2.1.2: com as bordas a menos de 1,5·h_ef dos dois lados, h_ef do cálculo cai para max(c_a,máx/1,5, s/3).
        if (edge < 1.5 * hef)
        {
            hef = Math.Min(hef, Math.Max(edge / 1.5, Math.Max(g.S1, g.S2) / 3));
        }

        var reach = Math.Min(1.5 * hef, edge);
        var anc = (g.S1 + 2 * reach) * (g.S2 + 2 * reach);
        var anco = 9 * hef * hef;
        var ecc = 1 / (1 + g.Eccentricity / (1.5 * hef));
        var edged = edge >= 1.5 * hef ? 1 : 0.7 + 0.3 * edge / (1.5 * hef);
        // 17.6.2.2.1 (SI): N_b = 10·λ_a·√f'_c·h_ef^1,5 em N, f'_c em MPa e h_ef em mm; f'_c tomado como f_ck.
        var nb = 10 * Math.Sqrt(fck / 1000) * Math.Pow(hef * 1000, 1.5) / 1000;
        return (anc / anco * ecc * edged * nb, hef, edge, anc / anco, ecc, edged, nb);
    }
}
