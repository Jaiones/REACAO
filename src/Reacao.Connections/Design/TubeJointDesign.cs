using Reacao.Connections.Model;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Connections.Design;

/// <summary>
/// Uma diagonal de tubo circular soldada direto no banzo circular: diâmetro e espessura (m), ângulo com o banzo (rad),
/// maior tração e maior compressão (kN, positivas) e perna do filete em volta do tubo (m).
/// </summary>
public sealed record TubeBrace(int Member, double Diameter, double Thickness, double Angle, double Tension, double Compression, double WeldLeg)
{
    /// <summary>Cosseno com sinal entre a diagonal e o sentido do banzo (o nó KT ordena os pés por ele, e o K/N
    /// vê se as duas se inclinam para o mesmo lado, como o montante a prumo num banzo inclinado).</summary>
    public double Lean { get; init; }

    /// <summary>Há outra diagonal do outro lado do banzo, no mesmo plano (nó X): a face também é limitada pela linha do nó X da tabela 7.2.</summary>
    public bool Crossed { get; init; }

    /// <summary>
    /// Fator μ do nó multiplano (EN 1993-1-8:2005, 7.4.3 e tabela 7.9): diagonais soldadas no mesmo banzo em outros planos
    /// reduzem a resistência deste plano (KK com afastamento 0,9; XX 1 + 0,33·N₂/N₁ com N₂/N₁ de sinal contrário). 1 no nó plano.
    /// </summary>
    public double Multiplanar { get; init; } = 1;
}

/// <summary>
/// Nó soldado de treliça em tubo circular (CHS): diagonais soldadas direto no banzo contínuo, sem chapa. Resistência pela
/// EN 1993-1-8:2005, 7.4 (tabela 7.1, domínio de validade; tabela 7.2, plastificação da face do banzo e punção), a mesma
/// formulação da NBR 16239, com γ_a1 = 1,10 no lugar de γ_M5. Uma diagonal: nó T ou Y. Duas do mesmo lado do banzo: nó
/// K ou N com afastamento g; com diagonais sobrepostas (g &lt; t₁ + t₂) o nó sai reprovado pelo domínio de validade.
/// </summary>
public static class TubeJointDesign
{
    private const string Prefix = "ligacao.no-tubo";
    private static readonly NormReference En = new("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.2");
    private static readonly NormReference Range = new("EN 1993-1-8", "2005", "7.4.1", "Tabela 7.1");

    /// <summary>
    /// Afastamento entre duas diagonais no nó com o eixo das diagonais cruzando o eixo do banzo (excentricidade nula):
    /// g = (d₀/2)·sen(θ₁ + θ₂)/(sen θ₁·sen θ₂) − d₁/(2·sen θ₁) − d₂/(2·sen θ₂).
    /// </summary>
    public static double Gap(double d0, TubeBrace a, TubeBrace b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var (s1, s2) = (Math.Sin(a.Angle), Math.Sin(b.Angle));
        return d0 / 2 * Math.Sin(a.Angle + b.Angle) / (s1 * s2) - a.Diameter / (2 * s1) - b.Diameter / (2 * s2);
    }

    /// <summary>
    /// Afastamentos entre pés vizinhos ao longo do banzo (eixos cruzando o eixo do banzo): o pé da diagonal fica em
    /// x = (d₀/2)·cotg α ± d_i/(2·sen α), α o ângulo com sinal entre a diagonal e o banzo.
    /// </summary>
    public static IReadOnlyList<double> Gaps(double d0, IReadOnlyList<TubeBrace> braces)
    {
        ArgumentNullException.ThrowIfNull(braces);
        var feet = braces.Select(b =>
        {
            var sin = Math.Sin(b.Angle);
            var center = d0 / 2 * b.Lean / sin;
            return (Lo: center - b.Diameter / (2 * sin), Hi: center + b.Diameter / (2 * sin));
        }).OrderBy(f => f.Lo + f.Hi).ToList();
        return feet.Zip(feet.Skip(1), (a, b) => b.Lo - a.Hi).ToList();
    }

    /// <summary>
    /// Excentricidade do nó (m, positiva para o lado oposto às diagonais) com que o fabricante afasta os pés até o
    /// afastamento mínimo <paramref name="need"/>: os eixos das diagonais passam a cruzar a e do eixo do banzo. O
    /// afastamento cresce linearmente com e; <paramref name="gaps"/> dá os afastamentos para uma excentricidade. Zero se
    /// os pés já estão afastados o bastante ou se afastar o nó não os separa. Arredondada para cima ao milímetro.
    /// </summary>
    internal static double Offset(Func<double, IReadOnlyList<double>> gaps, double need)
    {
        var (g0, g1) = (gaps(0), gaps(1));
        var e = 0.0;
        for (var i = 0; i < g0.Count; i++)
        {
            if (g0[i] >= need)
            {
                continue;
            }

            var rate = g1[i] - g0[i];
            if (rate <= 1e-9)
            {
                return 0;
            }

            e = Math.Max(e, (need - g0[i]) / rate);
        }

        return Math.Ceiling(e / 0.001 - 1e-9) * 0.001;
    }

    /// <summary>
    /// Nó K com sobreposição (EN 1993-1-8, 1.5(1) e tabela 7.1): com os eixos no eixo do banzo, a diagonal menor (ou a mais fina)
    /// sobrepõe a outra em λ_ov = q/p, q = −g e p = d_i/sen θ_i o comprimento do pé dela. Nula se os pés não se sobrepõem ou se
    /// λ_ov sai de 25 % a 60 %.
    /// </summary>
    internal static (TubeBrace Over, TubeBrace Under, double Ratio)? Overlap(double d0, IReadOnlyList<TubeBrace> braces)
    {
        var g0 = Gap(d0, braces[0], braces[1]);
        if (g0 >= 0 || braces[0].Lean * braces[1].Lean > 0) // as duas para o mesmo lado: a conta de pés opostos não vale
        {
            return null;
        }

        var over = braces.OrderBy(b => b.Diameter).ThenBy(b => b.Thickness).First();
        var under = braces.First(b => b != over);
        var ratio = -g0 / (over.Diameter / Math.Sin(over.Angle));
        return ratio is >= 0.25 and <= 0.60 ? (over, under, ratio) : null;
    }

    /// <summary>Passo do domínio de validade para a excentricidade: −0,55·d₀ ≤ e ≤ 0,25·d₀ (EN 1993-1-8, 5.1.5(5)).</summary>
    internal static (string Name, double Value, double Min, double Max) EccentricityLimit(double e, double d0, string symbol) => ($"e/{symbol}", e / d0, -0.55, 0.25);

    /// <summary>Comentário do domínio de validade: sobreposição, excentricidade escolhida ou o texto padrão.</summary>
    internal static string OffsetComment(double e, double d0, double gap, bool overlap, string fallback, string symbol = "d₀") =>
        overlap ? "As diagonais se sobrepõem no banzo: afaste os nós (excentricidade) ou use diagonais menores."
        : e > 0.25 * d0 ? $"As diagonais se sobrepõem com os eixos no eixo do banzo; afastá-las exigiria excentricidade de {e * 1000:0} mm, acima de 0,25·{symbol}: use diagonais menores ou banzo maior."
        : e > 0 ? $"{fallback} Nó com afastamento g = {gap * 1000:0.0} mm: os eixos das diagonais cruzam {e * 1000:0} mm além do eixo do banzo; dentro de −0,55·{symbol} ≤ e ≤ 0,25·{symbol} o momento da excentricidade fica fora do nó (EN 1993-1-8, 5.1.5(5)), mas o banzo comprimido o recebe na verificação da barra."
        : fallback;

    /// <summary>
    /// Emenda de topo do banzo no nó, com solda de penetração total: pela NBR 8800:2024, 6.2.5.1 (Tabela 9), a solda resiste
    /// como o metal-base, e a emenda como a seção bruta do banzo, N_Rd = A_g·f_y/γ_a1.
    /// </summary>
    public static CalcStep ButtSplice(double area, ConnectionSteel steel, double force, int member)
    {
        var resist = area * ConnectionMaterials.Steel(steel).Fy / Nbr8800.GammaA1;
        return new CalcStep
        {
            Id = Prefix + ".emenda",
            Title = $"Emenda do banzo (barra {member}), solda de penetração total",
            Formula = "N_Rd = A_g·f_y/γ_a1",
            Symbols = new[] { new TrailSymbol("A_g", area, "m²", "banzo"), new TrailSymbol("N_Sd", force, "kN", "maior tração ou compressão") },
            Value = resist,
            Unit = "kN",
            Norm = Nbr8800.Ref("6.2.5.1", "Tabela 9"),
            Comment = "Solda de penetração total: resiste como o metal-base.",
            Verdict = new TrailVerdict(force <= resist, force / resist),
        };
    }

    /// <summary>k_g = γ^0,2·(1 + 0,024·γ^1,2/(1 + exp(0,5·g/t₀ − 1,33))), γ = d₀/(2·t₀).</summary>
    public static double Kg(double gamma, double gap, double t0) =>
        Math.Pow(gamma, 0.2) * (1 + 0.024 * Math.Pow(gamma, 1.2) / (1 + Math.Exp(0.5 * gap / t0 - 1.33)));

    /// <summary>k_p = 1 − 0,3·n_p·(1 + n_p) ≤ 1 com o banzo comprimido (n_p &gt; 0); 1 tracionado.</summary>
    public static double Kp(double np) => np > 0 ? Math.Clamp(1 - 0.3 * np * (1 + np), MinimumChordFactor, 1) : 1;

    /// <summary>Piso de k_p e k_n: no banzo além do escoamento a expressão fica negativa, e a face com resistência negativa dava aproveitamento negativo.</summary>
    internal const double MinimumChordFactor = 1e-6;

    /// <summary>
    /// Verifica o nó: banzo d₀ × t₀ de aço <paramref name="chordSteel"/>, maior compressão no banzo
    /// <paramref name="chordCompression"/> (kN) e as diagonais (uma: T/Y; duas do mesmo lado: K/N).
    /// </summary>
    public static CalcStep Check(double d0, double t0, double chordArea, ConnectionSteel chordSteel, double chordCompression, IReadOnlyList<TubeBrace> braces,
        ConnectionSteel braceSteel, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(braces);
        if (braces.Count is < 1 or > 3)
        {
            throw new ArgumentException("O nó de tubo aceita de uma a três diagonais.");
        }

        if (braces.Count == 3)
        {
            return CheckKt(d0, t0, chordArea, chordSteel, chordCompression, braces, id);
        }

        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var g = Nbr8800.GammaA1;
        var gamma = d0 / (2 * t0);
        var k = braces.Count == 2;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado de tubo circular ({(k ? "K/N" : "T/Y")})" };

        // Domínio de validade (tabela 7.1). Pés sobrepostos: o fabricante afasta o nó (excentricidade até 0,25·d₀); se nem
        // assim, e os pés se sobrepõem de 25 % a 60 % com os eixos no eixo do banzo, fica nó com sobreposição (a diagonal menor
        // apoiada na maior, k_g com g negativo).
        double Between(double d) => braces[0].Lean * braces[1].Lean > 0 ? Gaps(d, braces)[0] : Gap(d, braces[0], braces[1]);
        var e = k ? Offset(x => [Between(d0 + 2 * x)], braces[0].Thickness + braces[1].Thickness) : 0;
        var lap = k && (e > 0.25 * d0 || (e == 0 && Between(d0) < braces[0].Thickness + braces[1].Thickness)) ? Overlap(d0, braces) : null;
        if (lap is not null)
        {
            e = 0;
        }

        var gap = k ? Between(d0 + 2 * e) : double.NaN;
        var limits = new List<(string Name, double Value, double Min, double Max)> { ("d₀/t₀", d0 / t0, 10, 50) };
        limits.AddRange(braces.Select(b => ($"d_{b.Member}/d₀", b.Diameter / d0, 0.2, 1.0d)));
        limits.AddRange(braces.Select(b => ($"θ_{b.Member} (°)", b.Angle * 180 / Math.PI, 30d, 90d)));
        if (lap is { } ov)
        {
            limits.Add(("λ_ov (%)", ov.Ratio * 100, 25, 60));
            limits.Add(($"t_{ov.Over.Member}/t_{ov.Under.Member}", ov.Over.Thickness / ov.Under.Thickness, 0, 1));
        }
        else if (k)
        {
            limits.Add(("g/(t₁ + t₂)", gap / (braces[0].Thickness + braces[1].Thickness), 1, double.PositiveInfinity));
            limits.Add(EccentricityLimit(e, d0, "d₀"));
        }

        // Aproveitamento: quanto o valor passa do limite (afastamento negativo = sobreposição, fora de qualquer razão).
        var worst = limits.Select(x => x.Value < x.Min ? (x.Value <= 0 ? 99 : x.Min / x.Value) : x.Value > x.Max ? x.Value / x.Max : 0).Max();
        root.Add(new CalcStep
        {
            Id = Prefix + ".validade",
            Title = "Domínio de validade do nó",
            Symbols = limits.Select(x => new TrailSymbol(x.Name, x.Value, "", double.IsPositiveInfinity(x.Max) ? $"≥ {x.Min}" : $"{x.Min} a {x.Max}")).ToArray(),
            Value = worst,
            Norm = Range,
            Comment = lap is { } o
                ? $"Nó com sobreposição: a barra {o.Over.Member} apoia na {o.Under.Member} (λ_ov = {o.Ratio * 100:0} %), com os eixos no eixo do banzo. A barra que sobrepõe é soldada na outra; a costura escondida da que fica por baixo não precisa de solda até 60 %."
                : OffsetComment(e, d0, gap, k && gap < braces[0].Thickness + braces[1].Thickness, "Fora do domínio as equações da tabela 7.2 não valem."),
            Verdict = new TrailVerdict(worst == 0, worst == 0 ? 0 : worst),
        });

        // k_p pela maior compressão no banzo (sem descontar as componentes das diagonais: a favor da segurança).
        // shortcut: o momento no banzo (M₀) fica fora de n_p; somar quando o banzo tiver flexão relevante.
        var np = chordCompression / chordArea / fy0;
        var kp = Kp(np);
        var kg = k ? Kg(gamma, gap, t0) : 0;
        foreach (var b in braces)
        {
            var sin = Math.Sin(b.Angle);
            var beta = b.Diameter / d0;
            var demand = Math.Max(b.Tension, b.Compression);
            double face;
            string formula;
            if (k)
            {
                // N₁: (1,8 + 10,2·d₁/d₀); a outra diagonal pela razão dos senos (N₂ = sen θ₁/sen θ₂·N₁).
                var other = braces.First(x => x != b);
                var n1 = kg * kp * fy0 * t0 * t0 / Math.Sin(other.Angle) * (1.8 + 10.2 * other.Diameter / d0) / g;
                var own = kg * kp * fy0 * t0 * t0 / sin * (1.8 + 10.2 * beta) / g;
                face = Math.Min(own, Math.Sin(other.Angle) / sin * n1);
                formula = "N_i,Rd = k_g·k_p·f_y0·t₀²/sen θ_i·(1,8 + 10,2·d_i/d₀)/γ_a1";
            }
            else
            {
                face = Math.Pow(gamma, 0.2) * kp * fy0 * t0 * t0 / sin * (2.8 + 14.2 * beta * beta) / g;
                formula = "N_1,Rd = γ^0,2·k_p·f_y0·t₀²/sen θ₁·(2,8 + 14,2·β²)/γ_a1";
                if (b.Crossed)
                {
                    // Nó X (diagonais dos dois lados do banzo): o menor entre o nó T/Y e o X, porque os sinais das duas não são casados.
                    face = Math.Min(face, kp * fy0 * t0 * t0 / sin * 5.2 / (1 - 0.81 * beta) / g);
                    formula = "N_1,Rd = mín(γ^0,2·(2,8 + 14,2·β²); 5,2/(1 − 0,81·β))·k_p·f_y0·t₀²/sen θ₁/γ_a1 (nó X)";
                }
            }

            // Nó multiplano: a resistência do plano vezes μ (tabela 7.9).
            var mu = b.Multiplanar;
            if (mu < 1)
            {
                face *= mu;
                formula += " × μ (nó multiplano, tabela 7.9)";
            }

            root.Add(new CalcStep
            {
                Id = Prefix + ".face",
                Title = $"Plastificação da face do banzo (barra {b.Member})",
                Formula = formula,
                Symbols = new[]
                {
                    new TrailSymbol("γ", gamma, "", "d₀/(2·t₀)"), new TrailSymbol("k_p", kp, "", $"n_p = {np:0.000}"),
                    new TrailSymbol("k_g", kg, "", k ? $"g = {gap * 1000:0.0} mm{(lap is null ? "" : " (sobreposição)")}" : "só no nó K/N"), new TrailSymbol("N_Sd", demand, "kN", "diagonal"),
                    new TrailSymbol("μ", mu, "", mu < 1 ? "nó multiplano (EN 1993-1-8, tabela 7.9)" : "nó plano"),
                },
                Value = face,
                Unit = "kN",
                Norm = En,
                Verdict = new TrailVerdict(demand <= face, demand / face),
            });

            // Punção: só se a diagonal cabe dentro do banzo (d_i ≤ d₀ − 2·t₀); a tabela 7.2 não a pede no nó com sobreposição.
            if (b.Diameter <= d0 - 2 * t0 && lap is null)
            {
                var punch = mu * fy0 * t0 * Math.PI * b.Diameter * (1 + sin) / (2 * sin * sin) / Math.Sqrt(3) / g;
                root.Add(new CalcStep
                {
                    Id = Prefix + ".puncao",
                    Title = $"Punção da parede do banzo (barra {b.Member})",
                    Formula = "N_i,Rd = μ·f_y0·t₀·π·d_i·(1 + sen θ_i)/(2·sen² θ_i)/(√3·γ_a1)",
                    Symbols = new[] { new TrailSymbol("d_i", b.Diameter, "m", "diagonal"), new TrailSymbol("N_Sd", demand, "kN", "diagonal") },
                    Value = punch,
                    Unit = "kN",
                    Norm = En,
                    Verdict = new TrailVerdict(demand <= punch, demand / punch),
                });
            }

            // Filete em volta da diagonal; comprimento π·d_i (menor que a sela real: a favor da segurança).
            root.Add(Nbr8800Connections.FilletWeld(b.WeldLeg, Math.PI * b.Diameter, BracingDesign.Fw, force: demand).Trail.Titled($"Solda da barra {b.Member} no banzo"));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Nó KT (três diagonais do mesmo lado; EN 1993-1-8, tabela 7.3): resistência do nó K com d₁/d₀ trocado pela média
    /// (d₁ + d₂ + d₃)/(3·d₀) e o maior afastamento; as componentes normais das diagonais de mesmo sinal somam, Σ N_i·sen θ_i
    /// ≤ N_1,Rd·sen θ₁ = k_g·k_p·f_y0·t₀²·(1,8 + 10,2·d_m/d₀)/γ_a1. Com as envoltórias de tração e de compressão de cada
    /// diagonal, a soma junta as trações e as compressões de todas (a favor da segurança).
    /// </summary>
    private static CalcStep CheckKt(double d0, double t0, double chordArea, ConnectionSteel chordSteel, double chordCompression, IReadOnlyList<TubeBrace> braces, int id)
    {
        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var g = Nbr8800.GammaA1;
        var gamma = d0 / (2 * t0);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado de tubo circular (KT)" };
        var tmax = braces.Max(b => b.Thickness);
        var e = Offset(x => Gaps(d0 + 2 * x, braces), 2 * tmax);
        var gaps = Gaps(d0 + 2 * e, braces);
        var limits = new List<(string Name, double Value, double Min, double Max)> { ("d₀/t₀", d0 / t0, 10d, 50d) };
        limits.AddRange(braces.Select(b => ($"d_{b.Member}/d₀", b.Diameter / d0, 0.2, 1.0)));
        limits.AddRange(braces.Select(b => ($"θ_{b.Member} (°)", b.Angle * 180 / Math.PI, 30d, 90d)));
        limits.AddRange(gaps.Select((x, i) => ($"g_{i + 1}/(2·t_máx)", x / (2 * tmax), 1d, double.PositiveInfinity)));
        limits.Add(EccentricityLimit(e, d0, "d₀"));
        var worst = limits.Select(x => x.Value < x.Min ? (x.Value <= 0 ? 99 : x.Min / x.Value) : x.Value > x.Max ? x.Value / x.Max : 0).Max();
        root.Add(new CalcStep
        {
            Id = Prefix + ".validade",
            Title = "Domínio de validade do nó",
            Symbols = limits.Select(x => new TrailSymbol(x.Name, x.Value, "", double.IsPositiveInfinity(x.Max) ? $"≥ {x.Min}" : $"{x.Min} a {x.Max}")).ToArray(),
            Value = worst,
            Norm = Range,
            Comment = OffsetComment(e, d0, gaps.Min(), gaps.Any(x => x < 2 * tmax), "Fora do domínio as equações não valem."),
            Verdict = new TrailVerdict(worst == 0, worst),
        });

        var gap = gaps.Max();
        var dm = braces.Average(b => b.Diameter);
        var kp = Kp(chordCompression / chordArea / fy0);
        var kg = Kg(gamma, gap, t0);
        // Nó multiplano: vezes μ (tabela 7.9), o menor das diagonais.
        var mu = braces.Min(b => b.Multiplanar);
        var resist = mu * kg * kp * fy0 * t0 * t0 * (1.8 + 10.2 * dm / d0) / g;
        foreach (var (name, sum) in new[]
        {
            ("compressões", braces.Sum(b => b.Compression * Math.Sin(b.Angle))),
            ("trações", braces.Sum(b => b.Tension * Math.Sin(b.Angle))),
        })
        {
            root.Add(new CalcStep
            {
                Id = Prefix + ".face",
                Title = $"Plastificação da face do banzo (soma das {name})",
                Formula = "Σ N_i·sen θ_i ≤ k_g·k_p·f_y0·t₀²·(1,8 + 10,2·d_m/d₀)/γ_a1",
                Symbols = new[]
                {
                    new TrailSymbol("d_m", dm, "m", "média das diagonais"), new TrailSymbol("k_g", kg, "", $"g = {gap * 1000:0.0} mm (o maior)"),
                    new TrailSymbol("k_p", kp, "", "compressão no banzo"), new TrailSymbol("Σ N·sen θ", sum, "kN", name),
                    new TrailSymbol("μ", mu, "", mu < 1 ? "nó multiplano (EN 1993-1-8, tabela 7.9)" : "nó plano"),
                },
                Value = resist,
                Unit = "kN",
                Norm = new NormReference("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.3"),
                Verdict = new TrailVerdict(sum <= resist, sum / resist),
            });
        }

        foreach (var b in braces)
        {
            var sin = Math.Sin(b.Angle);
            var demand = Math.Max(b.Tension, b.Compression);
            if (b.Diameter <= d0 - 2 * t0)
            {
                var punch = fy0 * t0 * Math.PI * b.Diameter * (1 + sin) / (2 * sin * sin) / Math.Sqrt(3) / g;
                root.Add(new CalcStep
                {
                    Id = Prefix + ".puncao",
                    Title = $"Punção da parede do banzo (barra {b.Member})",
                    Formula = "N_i,Rd = f_y0·t₀·π·d_i·(1 + sen θ_i)/(2·sen² θ_i)/(√3·γ_a1)",
                    Value = punch,
                    Unit = "kN",
                    Norm = En,
                    Verdict = new TrailVerdict(demand <= punch, demand / punch),
                });
            }

            root.Add(Nbr8800Connections.FilletWeld(b.WeldLeg, Math.PI * b.Diameter, BracingDesign.Fw, force: demand).Trail.Titled($"Solda da barra {b.Member} no banzo"));
        }

        return Parts.Close(root);
    }

    /// <summary>Pernas do filete de comprimento <paramref name="length"/> em volta da diagonal: 4 a 10 mm, até 1,5·t_i (a menor que passa; senão a maior).</summary>
    public static double WeldLeg(double length, double thickness, double force)
    {
        var legs = new[] { 0.004, 0.005, 0.006, 0.008, 0.010 }.Where(a => a <= Math.Max(0.004, 1.5 * thickness)).ToList();
        return legs.FirstOrDefault(a => Nbr8800Connections.FilletWeld(a, length, BracingDesign.Fw, force: force).Trail.Verdict!.Ok, legs[^1]);
    }
}
