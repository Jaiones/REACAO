using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Diagonal soldada direto no banzo de tubo retangular (m, kN): altura no plano da treliça <paramref name="H"/>, largura
/// <paramref name="B"/>, parede, ângulo com o banzo (rad), cosseno com sinal (posição do pé), maior tração e compressão e
/// perna do filete. Diagonal circular: <paramref name="Circular"/> com B = H = d.
/// </summary>
public sealed record RhsBrace(int Member, double H, double B, double Thickness, bool Circular, double Angle, double Lean, double Tension, double Compression, double WeldLeg);

/// <summary>
/// Nó soldado de treliça com banzo de tubo retangular (RHS) e diagonais RHS ou CHS, pela EN 1993-1-8:2005, 7.5: tabela
/// 7.8 (domínio de validade), 7.10 (nó K/N com afastamento: plastificação da face, cisalhamento do banzo, ruptura da
/// diagonal e punção) e 7.11 (nó T/Y com β ≤ 0,85: plastificação da face), com γ_a1 = 1,10 no lugar de γ_M5. Diagonal
/// circular: b_i = h_i = d_i e as resistências multiplicadas por π/4 (menos o cisalhamento do banzo).
/// </summary>
public static class RhsJointDesign
{
    private const string Prefix = "ligacao.no-tubo-ret";
    private static readonly NormReference Range = new("EN 1993-1-8", "2005", "7.5.1", "Tabela 7.8");
    private static readonly NormReference K = new("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.10");
    private static readonly NormReference T = new("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.11");

    /// <summary>k_n = 1,3 − 0,4·n/β ≤ 1 com o banzo comprimido (n &gt; 0); 1 tracionado.</summary>
    public static double Kn(double n, double beta) => n > 0 ? Math.Min(1, 1.3 - 0.4 * n / beta) : 1;

    /// <summary>Afastamento entre os pés de duas diagonais vizinhas, com os eixos cruzando o eixo do banzo.</summary>
    public static double Gap(double h0, RhsBrace a, RhsBrace b)
    {
        (double Lo, double Hi) Foot(RhsBrace x)
        {
            var sin = Math.Sin(x.Angle);
            var center = h0 / 2 * x.Lean / sin;
            return (center - x.H / (2 * sin), center + x.H / (2 * sin));
        }

        var (fa, fb) = (Foot(a), Foot(b));
        return fa.Lo + fa.Hi < fb.Lo + fb.Hi ? fb.Lo - fa.Hi : fa.Lo - fb.Hi;
    }

    /// <summary>Verifica o nó: banzo h₀ (no plano) × b₀ × t₀, maior compressão no banzo (kN) e uma ou duas diagonais do mesmo lado.</summary>
    public static CalcStep Check(double h0, double b0, double t0, double chordArea, string chordSteel, double chordCompression, IReadOnlyList<RhsBrace> braces,
        string braceSteel, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(braces);
        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var fyi = ConnectionMaterials.Steel(braceSteel).Fy;
        var g = Nbr8800.GammaA1;
        var k = braces.Count == 2;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado em tubo retangular ({(k ? "K/N" : braces.Count == 1 ? "T/Y" : "KT")})" };
        if (braces.Count is < 1 or > 2)
        {
            root.Add(new CalcStep
            {
                Id = Prefix + ".fora",
                Title = "Tipo de nó",
                Comment = "Nó com três ou mais diagonais do mesmo lado em banzo retangular ainda não é verificado pelo Reação.",
                Verdict = new TrailVerdict(false, 99),
            });
            return Parts.Close(root);
        }

        var beta = braces.Sum(b => b.B) / (braces.Count * b0);
        var gamma = b0 / (2 * t0);
        var gap = k ? Gap(h0, braces[0], braces[1]) : double.NaN;

        // Domínio de validade (tabela 7.8).
        var limits = new List<(string Name, double Value, double Min, double Max)>
        {
            ("b₀/t₀", b0 / t0, 0, 35), ("h₀/t₀", h0 / t0, 0, 35), ("h₀/b₀", h0 / b0, 0.5, 2.0),
        };
        foreach (var b in braces)
        {
            var bmin = k ? Math.Max(0.35, 0.1 + 0.01 * b0 / t0) : 0.25;
            limits.Add(($"b_{b.Member}/b₀", b.B / b0, bmin, 1.0));
            limits.Add(($"b_{b.Member}/t_{b.Member}", b.B / b.Thickness, 0, b.Circular ? 50 : 35));
            limits.Add(($"θ_{b.Member} (°)", b.Angle * 180 / Math.PI, 30, 90));
        }

        if (k)
        {
            limits.Add(("g/(t₁ + t₂)", gap / (braces[0].Thickness + braces[1].Thickness), 1, double.PositiveInfinity));
            limits.Add(("g/b₀", gap / b0, 0.5 * (1 - beta), 1.5 * (1 - beta)));
        }
        else
        {
            limits.Add(("β (só plastificação da face)", beta, 0, 0.85));
        }

        var worst = limits.Select(x => x.Value < x.Min ? (x.Value <= 0 ? 99 : x.Min / x.Value) : x.Value > x.Max ? x.Value / x.Max : 0).Max();
        root.Add(new CalcStep
        {
            Id = Prefix + ".validade",
            Title = "Domínio de validade do nó",
            Symbols = limits.Select(x => new TrailSymbol(x.Name, x.Value, "", double.IsPositiveInfinity(x.Max) ? $"≥ {x.Min:0.###}" : $"{x.Min:0.###} a {x.Max:0.###}")).ToArray(),
            Value = worst,
            Norm = Range,
            Comment = k && gap < braces[0].Thickness + braces[1].Thickness
                ? "As diagonais se sobrepõem no banzo: afaste os nós (excentricidade) ou use diagonais menores."
                : "Fora do domínio as equações das tabelas 7.10 e 7.11 não valem.",
            Verdict = new TrailVerdict(worst == 0, worst),
        });

        var n = chordCompression / chordArea / fy0;
        var kn = Kn(n, beta);
        foreach (var b in braces)
        {
            var sin = Math.Sin(b.Angle);
            var demand = Math.Max(b.Tension, b.Compression);
            var round = b.Circular ? Math.PI / 4 : 1;
            void Add(string title, string formula, double value, NormReference norm, params TrailSymbol[] symbols) => root.Add(new CalcStep
            {
                Id = Prefix + ".modo",
                Title = $"{title} (barra {b.Member})",
                Formula = formula,
                Symbols = symbols.Append(new TrailSymbol("N_Sd", demand, "kN", "diagonal")).ToArray(),
                Value = value,
                Unit = "kN",
                Norm = norm,
                Verdict = new TrailVerdict(demand <= value, demand / value),
            });

            if (k)
            {
                var face = round * 8.9 * kn * fy0 * t0 * t0 * Math.Sqrt(gamma) / sin * (braces.Sum(x => x.B + x.H) / (4 * b0)) / g;
                Add("Plastificação da face do banzo", "N_i,Rd = 8,9·k_n·f_y0·t₀²·√γ/sen θ_i·(b₁ + b₂ + h₁ + h₂)/(4·b₀)/γ_a1", face, K,
                    new TrailSymbol("k_n", kn, "", $"n = {n:0.000}"), new TrailSymbol("γ", gamma, "", "b₀/(2·t₀)"));

                // Cisalhamento do banzo no afastamento: A_v = (2·h₀ + α·b₀)·t₀, α = 1/√(1 + 4·g²/(3·t₀²)) (α = 0 com diagonal circular).
                var alpha = b.Circular ? 0 : 1 / Math.Sqrt(1 + 4 * gap * gap / (3 * t0 * t0));
                var av = (2 * h0 + alpha * b0) * t0;
                Add("Cisalhamento do banzo no afastamento", "N_i,Rd = f_y0·A_v/(√3·sen θ_i)/γ_a1", fy0 * av / (Math.Sqrt(3) * sin) / g, K,
                    new TrailSymbol("A_v", av, "m²", "(2·h₀ + α·b₀)·t₀"));

                var beff = Math.Min(b.B, 10 / (b0 / t0) * fy0 * t0 / (fyi * b.Thickness) * b.B);
                Add("Ruptura da diagonal", "N_i,Rd = f_yi·t_i·(2·h_i − 4·t_i + b_i + b_eff)/γ_a1",
                    round * fyi * b.Thickness * (2 * b.H - 4 * b.Thickness + b.B + beff) / g, K, new TrailSymbol("b_eff", beff, "m", "largura efetiva"));
            }
            else
            {
                var eta = b.H / b0;
                var face = round * kn * fy0 * t0 * t0 / ((1 - beta) * sin) * (2 * eta / sin + 4 * Math.Sqrt(1 - beta)) / g;
                Add("Plastificação da face do banzo", "N_1,Rd = k_n·f_y0·t₀²/((1 − β)·sen θ₁)·(2·η/sen θ₁ + 4·√(1 − β))/γ_a1", face, T,
                    new TrailSymbol("β", beta, "", "b₁/b₀"), new TrailSymbol("η", eta, "", "h₁/b₀"), new TrailSymbol("k_n", kn, "", $"n = {n:0.000}"));
            }

            // Punção, se a diagonal cabe dentro das paredes do banzo (β ≤ 1 − 1/γ).
            if (b.B / b0 <= 1 - 1 / gamma)
            {
                var bep = Math.Min(b.B, 10 / (b0 / t0) * b.B);
                Add("Punção da parede do banzo", "N_i,Rd = f_y0·t₀/(√3·sen θ_i)·(2·h_i/sen θ_i + b_i + b_e,p)/γ_a1",
                    round * fy0 * t0 / (Math.Sqrt(3) * sin) * (2 * b.H / sin + b.B + bep) / g, k ? K : T, new TrailSymbol("b_e,p", bep, "m", "largura efetiva à punção"));
            }

            // Filete em volta do pé: 2·h_i/sen θ_i + 2·b_i (π·d na circular).
            var length = b.Circular ? Math.PI * b.B : 2 * b.H / sin + 2 * b.B;
            root.Add(Nbr8800Connections.FilletWeld(b.WeldLeg, length, BracingDesign.Fw, force: demand).Trail.Titled($"Solda da barra {b.Member} no banzo"));
        }

        return Parts.Close(root);
    }
}
