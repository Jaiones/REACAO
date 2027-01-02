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
/// diagonal, punção e normal do banzo no afastamento) e 7.11 (nó T/Y/X: plastificação da face até β = 0,85, parede lateral
/// em β = 1, com interpolação entre os dois, e ruptura da diagonal), com γ_a1 = 1,10 no lugar de γ_M5. Diagonal
/// circular: b_i = h_i = d_i e as resistências multiplicadas por π/4 (menos o cisalhamento do banzo).
/// </summary>
public static class RhsJointDesign
{
    private const string Prefix = "ligacao.no-tubo-ret";
    private static readonly NormReference Range = new("EN 1993-1-8", "2005", "7.5.1", "Tabela 7.8");
    private static readonly NormReference K = new("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.10");
    private static readonly NormReference T = new("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.11");

    /// <summary>Id do passo de aviso: resistência limitada por calibração própria, fora do texto da norma.</summary>
    public const string WarningId = Prefix + ".aviso";

    /// <summary>Id dos passos de resistência do nó (face, cisalhamento, ruptura da diagonal, punção).</summary>
    public const string StepId = Prefix + ".modo";

    /// <summary>k_n = 1,3 − 0,4·n/β ≤ 1 com o banzo comprimido (n &gt; 0); 1 tracionado.</summary>
    public static double Kn(double n, double beta) => n > 0 ? Math.Clamp(1.3 - 0.4 * n / beta, TubeJointDesign.MinimumChordFactor, 1) : 1;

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

    /// <summary>
    /// Afastamentos entre pés vizinhos ao longo do banzo de altura <paramref name="h0"/> (eixos cruzando o eixo dele): o pé
    /// fica em x = (h₀/2)·cotg α ± h_i/(2·sen α), α o ângulo com sinal entre a diagonal e o banzo.
    /// </summary>
    public static IReadOnlyList<double> Gaps(double h0, IReadOnlyList<RhsBrace> braces)
    {
        ArgumentNullException.ThrowIfNull(braces);
        var feet = braces.Select(b =>
        {
            var sin = Math.Sin(b.Angle);
            var center = h0 / 2 * b.Lean / sin;
            return (Lo: center - b.H / (2 * sin), Hi: center + b.H / (2 * sin));
        }).OrderBy(f => f.Lo + f.Hi).ToList();
        return feet.Zip(feet.Skip(1), (a, b) => b.Lo - a.Hi).ToList();
    }

    /// <summary>
    /// Nó K com sobreposição (EN 1993-1-8, 1.5(1)): com os eixos no eixo do banzo, a diagonal mais estreita (ou a mais fina)
    /// sobrepõe a outra em λ_ov = q/p, q = −g e p = h_i/sen θ_i. Nula se os pés não se sobrepõem ou se λ_ov sai de 25 % a 60 %.
    /// </summary>
    internal static (RhsBrace Over, RhsBrace Under, double Ratio)? Overlap(double h0, IReadOnlyList<RhsBrace> braces)
    {
        var g0 = Gaps(h0, braces)[0];
        if (g0 >= 0)
        {
            return null;
        }

        var over = braces.OrderBy(b => b.B).ThenBy(b => b.Thickness).First();
        var under = braces.First(b => b != over);
        var ratio = -g0 / (over.H / Math.Sin(over.Angle));
        return ratio is >= 0.25 and <= 0.60 ? (over, under, ratio) : null;
    }

    /// <summary>
    /// Verifica o nó: banzo h₀ (no plano) × b₀ × t₀, maior compressão no banzo (kN) e de uma a três diagonais do mesmo
    /// lado (T/Y, K/N, KT). Diagonais sobrepostas no eixo do banzo: o nó é afastado até o afastamento mínimo
    /// (<see cref="TubeJointDesign.Offset"/>) e a excentricidade entra no domínio de validade; se ela passaria de 0,25·h₀,
    /// o nó K/N fica com sobreposição (<see cref="Overlap"/>). <paramref name="chordGap"/>: maior normal do banzo no afastamento,
    /// em módulo (sem ela, vale a compressão). <paramref name="crossed"/>: há outra diagonal do lado oposto do banzo (nó X).
    /// </summary>
    public static CalcStep Check(double h0, double b0, double t0, double chordArea, ConnectionSteel chordSteel, double chordCompression, IReadOnlyList<RhsBrace> braces,
        ConnectionSteel braceSteel, int id = 0, double? chordGap = null, bool crossed = false)
    {
        ArgumentNullException.ThrowIfNull(braces);
        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var fyi = ConnectionMaterials.Steel(braceSteel).Fy;
        var g = Nbr8800.GammaA1;
        var k = braces.Count >= 2;
        var kt = braces.Count == 3;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado em tubo retangular ({(kt ? "KT" : k ? "K/N" : "T/Y")})" };
        if (braces.Count is < 1 or > 3)
        {
            root.Add(new CalcStep
            {
                Id = Prefix + ".fora",
                Title = "Tipo de nó",
                Comment = "Nó com quatro ou mais diagonais do mesmo lado em banzo retangular ainda não é verificado pelo Reação.",
                Verdict = new TrailVerdict(false, 99),
            });
            return Parts.Close(root);
        }

        var beta = braces.Sum(b => b.B) / (braces.Count * b0);
        var gamma = b0 / (2 * t0);
        // Afastamento mínimo entre pés vizinhos: t_i + t_j (o maior par) e 0,5·(1 − β)·b₀; o fabricante afasta o nó até ele.
        var touch = kt ? 2 * braces.Max(b => b.Thickness) : braces.Sum(b => b.Thickness);
        var need = Math.Max(touch, 0.5 * (1 - beta) * b0);
        var e = k ? TubeJointDesign.Offset(x => Gaps(h0 + 2 * x, braces), need) : 0;
        // Afastar não cabe (excentricidade acima de 0,25·h₀): com os eixos no eixo do banzo, pés sobrepostos de 25 % a 60 %
        // ficam como nó K com sobreposição (tabela 7.10, só ruptura da diagonal; a de baixo pela razão A·f_y).
        var lap = k && !kt && (e > 0.25 * h0 || (e == 0 && Gaps(h0, braces)[0] < need)) ? Overlap(h0, braces) : null;
        if (lap is not null)
        {
            e = 0;
        }

        var gaps = k ? Gaps(h0 + 2 * e, braces) : [];
        // KT: o maior afastamento entra nas fórmulas (cisalhamento do banzo a favor da segurança).
        var gap = k ? gaps.Max() : double.NaN;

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
            if (!b.Circular)
            {
                limits.Add(($"h_{b.Member}/t_{b.Member}", b.H / b.Thickness, 0, 35));
                limits.Add(($"h_{b.Member}/b_{b.Member}", b.H / b.B, 0.5, 2.0));
            }

            limits.Add(($"θ_{b.Member} (°)", b.Angle * 180 / Math.PI, 30, 90));
        }

        if (lap is { } ov)
        {
            limits.Add(("λ_ov (%)", ov.Ratio * 100, 25, 60));
            limits.Add(($"b_{ov.Over.Member}/b_{ov.Under.Member}", ov.Over.B / ov.Under.B, 0.75, 1));
            limits.Add(($"t_{ov.Over.Member}/t_{ov.Under.Member}", ov.Over.Thickness / ov.Under.Thickness, 0, 1));
        }
        else if (k)
        {
            foreach (var (x, i) in gaps.Select((x, i) => (x, i)))
            {
                var tag = kt ? $"g_{i + 1}" : "g";
                limits.Add((kt ? $"{tag}/(2·t_máx)" : "g/(t₁ + t₂)", x / touch, 1, double.PositiveInfinity));
                limits.Add(($"{tag}/b₀", x / b0, 0.5 * (1 - beta), 1.5 * (1 - beta)));
            }

            limits.Add(TubeJointDesign.EccentricityLimit(e, h0, "h₀"));
        }
        else
        {
            limits.Add(("β", beta, 0, 1));
        }

        var worst = limits.Select(x => x.Value < x.Min - 1e-9 ? (x.Value <= 0 ? 99 : x.Min / x.Value) : x.Value > x.Max + 1e-9 ? x.Value / x.Max : 0).Max();
        root.Add(new CalcStep
        {
            Id = Prefix + ".validade",
            Title = "Domínio de validade do nó",
            Symbols = limits.Select(x => new TrailSymbol(x.Name, x.Value, "", double.IsPositiveInfinity(x.Max) ? $"≥ {x.Min:0.###}" : $"{x.Min:0.###} a {x.Max:0.###}")).ToArray(),
            Value = worst,
            Norm = Range,
            Comment = lap is { } o
                ? $"Nó com sobreposição: a barra {o.Over.Member} apoia na {o.Under.Member} (λ_ov = {o.Ratio * 100:0} %), com os eixos no eixo do banzo; a costura escondida da que fica por baixo não precisa de solda até 60 %."
                : TubeJointDesign.OffsetComment(e, h0, k ? gaps.Min() : 0, k && gaps.Min() < touch, "Fora do domínio as equações das tabelas 7.10 e 7.11 não valem.", "h₀"),
            Verdict = new TrailVerdict(worst == 0, worst),
        });

        // Cisalhamento do banzo no afastamento: A_v = (2·h₀ + α·b₀)·t₀, α = 1/√(1 + 4·g²/(3·t₀²)) (α = 0 com diagonal circular).
        double Av(bool circular) => (2 * h0 + (circular || !k ? 0 : 1 / Math.Sqrt(1 + 4 * gap * gap / (3 * t0 * t0))) * b0) * t0;

        if (lap is { } over)
        {
            // Tabela 7.10, nó com sobreposição: ruptura da diagonal que sobrepõe (i); a sobreposta (j) com N_j,Rd = N_i,Rd·A_j·f_yj/(A_i·f_yi).
            var (bi, bj) = (over.Over, over.Under);
            var roundI = bi.Circular ? Math.PI / 4 : 1;
            var beffI = Math.Min(bi.B, 10 / (b0 / t0) * fy0 * t0 / (fyi * bi.Thickness) * bi.B);
            var beov = Math.Min(bi.B, 10 / (bj.B / bj.Thickness) * bj.Thickness / bi.Thickness * bi.B);
            var lov = over.Ratio * 100;
            var ni = roundI * fyi * bi.Thickness * (beffI + beov + (lov < 50 ? 2 * bi.H * lov / 50 : 2 * bi.H) - 4 * bi.Thickness) / g;
            static double Area(RhsBrace x) => x.Circular ? Math.PI * (x.B - x.Thickness) * x.Thickness : 2 * x.Thickness * (x.B + x.H - 2 * x.Thickness);
            var nj = ni * Area(bj) / Area(bi);
            foreach (var (b, value, formula) in new[]
            {
                (bi, ni, lov < 50 ? "N_i,Rd = f_yi·t_i·(b_eff + b_e,ov + 2·h_i·λ_ov/50 − 4·t_i)/γ_a1" : "N_i,Rd = f_yi·t_i·(b_eff + b_e,ov + 2·h_i − 4·t_i)/γ_a1"),
                (bj, nj, "N_j,Rd = N_i,Rd·A_j·f_yj/(A_i·f_yi)"),
            })
            {
                var demand = Math.Max(b.Tension, b.Compression);
                root.Add(new CalcStep
                {
                    Id = Prefix + ".modo",
                    Title = $"Ruptura da diagonal, nó com sobreposição (barra {b.Member})",
                    Formula = formula,
                    Symbols = new[]
                    {
                        new TrailSymbol("λ_ov", lov, "%", "sobreposição"), new TrailSymbol("b_eff", beffI, "m", "na face do banzo"),
                        new TrailSymbol("b_e,ov", beov, "m", "na diagonal sobreposta"), new TrailSymbol("N_Sd", demand, "kN", "diagonal"),
                    },
                    Value = value,
                    Unit = "kN",
                    Norm = K,
                    Verdict = new TrailVerdict(demand <= value, demand / value),
                });
                var length = b.Circular ? Math.PI * b.B : 2 * b.H / Math.Sin(b.Angle) + 2 * b.B;
                root.Add(Nbr8800Connections.FilletWeld(b.WeldLeg, length, BracingDesign.Fw, force: demand).Trail.Titled($"Solda da barra {b.Member} no banzo"));
            }

            return Parts.Close(root);
        }

        // Ponte OpenSees (25/12): dentro do domínio da tabela 7.8, com β < 0,6 e b₀/t₀ > 15 o modelo de cascas colapsou (3% de
        // b₀) a até 0,76 da tabela 7.10. Decisão do João (25/12): a face fica limitada também por 1/3 da tabela 7.10 + 2/3 da 7.11.
        var calibrated = k && beta < 0.6 && b0 / t0 > 15;
        if (calibrated)
        {
            root.Add(new CalcStep
            {
                Id = WarningId,
                Title = "Face do banzo limitada por 1/3 da tabela 7.10 e 2/3 da 7.11 (calibração do Reação)",
                Symbols = new[] { new TrailSymbol("β", beta, "", "< 0,6"), new TrailSymbol("b₀/t₀", b0 / t0, "", "> 15") },
                Norm = K,
                Comment = "Nó K/N dentro do domínio da tabela 7.8, mas na faixa β < 0,6 com b₀/t₀ > 15 a conferência com elementos finitos de casca "
                    + "(OpenSees, colapso a 3% de b₀) achou a tabela 7.10 acima do colapso (até 1/0,76). Nessa faixa a plastificação da face é o "
                    + "menor entre a tabela 7.10 e (N_7.10 + 2·N_7.11)/3, com a do nó T/Y da tabela 7.11 (colapso/resistência de 0,97 ou mais em todos os casos conferidos, inclusive os de canto). "
                    + "Essa limitação é calibração do Reação, não é da norma.",
            });
        }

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
                var face = round * 8.9 * kn * fy0 * t0 * t0 * Math.Sqrt(gamma) / sin * (braces.Sum(x => x.B + x.H) / (2 * braces.Count * b0)) / g;
                var tee = round * kn * fy0 * t0 * t0 / ((1 - beta) * sin) * (2 * (b.H / b0) / sin + 4 * Math.Sqrt(1 - beta)) / g;
                if (calibrated)
                {
                    face = Math.Min(face, (face + 2 * tee) / 3);
                }
                if (kt)
                {
                    // KT (tabela 7.13): as componentes normais das diagonais de mesmo sinal somam contra a da barra i,
                    // com (b₁ + b₂ + b₃ + h₁ + h₂ + h₃)/(6·b₀); as envoltórias juntam todas as trações e todas as compressões.
                    var sum = Math.Max(braces.Sum(x => x.Tension * Math.Sin(x.Angle)), braces.Sum(x => x.Compression * Math.Sin(x.Angle)));
                    root.Add(new CalcStep
                    {
                        Id = Prefix + ".modo",
                        Title = $"Plastificação da face do banzo, soma das diagonais (barra {b.Member})",
                        Formula = "Σ N_j·sen θ_j/sen θ_i ≤ 8,9·k_n·f_y0·t₀²·√γ/sen θ_i·Σ(b_j + h_j)/(6·b₀)/γ_a1",
                        Symbols = new[] { new TrailSymbol("k_n", kn, "", $"n = {n:0.000}"), new TrailSymbol("Σ N·sen θ", sum, "kN", "mesmo sinal") },
                        Value = face,
                        Unit = "kN",
                        Norm = new NormReference("EN 1993-1-8", "2005", "7.5.2.1", "Tabela 7.13"),
                        Verdict = new TrailVerdict(sum / sin <= face, sum / sin / face),
                    });
                }
                else
                {
                    Add("Plastificação da face do banzo", calibrated
                            ? "N_i,Rd = mín(N_7.10; (N_7.10 + 2·N_7.11)/3), N_7.10 = 8,9·k_n·f_y0·t₀²·√γ/sen θ_i·(b₁ + b₂ + h₁ + h₂)/(4·b₀)/γ_a1"
                            : "N_i,Rd = 8,9·k_n·f_y0·t₀²·√γ/sen θ_i·(b₁ + b₂ + h₁ + h₂)/(4·b₀)/γ_a1", face, K,
                        new TrailSymbol("k_n", kn, "", $"n = {n:0.000}"), new TrailSymbol("γ", gamma, "", "b₀/(2·t₀)"));
                }

                var av = Av(b.Circular);
                Add("Cisalhamento do banzo no afastamento", "N_i,Rd = f_y0·A_v/(√3·sen θ_i)/γ_a1", fy0 * av / (Math.Sqrt(3) * sin) / g, K,
                    new TrailSymbol("A_v", av, "m²", "(2·h₀ + α·b₀)·t₀"));

                var beff = Math.Min(b.B, 10 / (b0 / t0) * fy0 * t0 / (fyi * b.Thickness) * b.B);
                Add("Ruptura da diagonal", "N_i,Rd = f_yi·t_i·(2·h_i − 4·t_i + b_i + b_eff)/γ_a1",
                    round * fyi * b.Thickness * (2 * b.H - 4 * b.Thickness + b.B + beff) / g, K, new TrailSymbol("b_eff", beff, "m", "largura efetiva"));
            }
            else
            {
                // Acima de β = 0,85: interpolação linear entre a face (β = 0,85) e a parede lateral (β = 1).
                var eta = b.H / b0;
                var at = Math.Min(beta, 0.85);
                var knAt = Kn(n, at);
                var face = round * knAt * fy0 * t0 * t0 / ((1 - at) * sin) * (2 * eta / sin + 4 * Math.Sqrt(1 - at)) / g;
                if (beta <= 0.85)
                {
                    Add("Plastificação da face do banzo", "N_1,Rd = k_n·f_y0·t₀²/((1 − β)·sen θ₁)·(2·η/sen θ₁ + 4·√(1 − β))/γ_a1", face, T,
                        new TrailSymbol("β", beta, "", "b₁/b₀"), new TrailSymbol("η", eta, "", "h₁/b₀"), new TrailSymbol("k_n", knAt, "", $"n = {n:0.000}"));
                }
                else
                {
                    // Parede lateral: f_b = f_y0 na tração; na compressão, χ·f_y0 (curva c) no T/Y e 0,8·χ·f_y0·sen θ₁ no X.
                    var lambda = 3.46 * (h0 / t0 - 2) * Math.Sqrt(1 / sin) / (Math.PI * Math.Sqrt(ConnectionMaterials.Steel(chordSteel).E / fy0));
                    var phi = 0.5 * (1 + 0.49 * (lambda - 0.2) + lambda * lambda);
                    var chi = Math.Min(1, 1 / (phi + Math.Sqrt(Math.Max(0, phi * phi - lambda * lambda))));
                    foreach (var (force, fb, kind) in new[]
                    {
                        (b.Tension, fy0, "tração"),
                        (b.Compression, crossed ? 0.8 * chi * fy0 * sin : chi * fy0, "compressão"),
                    })
                    {
                        if (force <= 0)
                        {
                            continue;
                        }

                        var wall = round * fb * t0 / sin * (2 * b.H / sin + 10 * t0) / g;
                        var value = face + (wall - face) * (beta - 0.85) / 0.15;
                        root.Add(new CalcStep
                        {
                            Id = StepId,
                            Title = $"Parede lateral do banzo, {kind} (barra {b.Member})",
                            Formula = "N_1,Rd = N_face(β = 0,85) + (N_parede − N_face)·(β − 0,85)/0,15, N_parede = f_b·t₀/sen θ₁·(2·h₁/sen θ₁ + 10·t₀)/γ_a1",
                            Symbols = new[]
                            {
                                new TrailSymbol("β", beta, "", "b₁/b₀"), new TrailSymbol("f_b", fb, "kN/m²", crossed ? "nó X" : "nó T/Y"),
                                new TrailSymbol("N_face", face, "kN", "em β = 0,85"), new TrailSymbol("N_parede", wall, "kN", "em β = 1"),
                                new TrailSymbol("N_Sd", force, "kN", "diagonal"),
                            },
                            Value = value,
                            Unit = "kN",
                            Norm = T,
                            Verdict = new TrailVerdict(force <= value, force / value),
                        });
                    }

                    var beff = Math.Min(b.B, 10 / (b0 / t0) * fy0 * t0 / (fyi * b.Thickness) * b.B);
                    Add("Ruptura da diagonal", "N_1,Rd = f_y1·t₁·(2·h₁ − 4·t₁ + 2·b_eff)/γ_a1",
                        round * fyi * b.Thickness * (2 * b.H - 4 * b.Thickness + 2 * beff) / g, T, new TrailSymbol("b_eff", beff, "m", "largura efetiva"));
                }

                // Nó X com a diagonal deitada (cos θ₁ > h₁/h₀): os dois pés não se sobrepõem e o banzo cisalha entre eles.
                if (crossed && Math.Cos(b.Angle) > b.H / h0)
                {
                    Add("Cisalhamento do banzo entre os pés do nó X", "N_1,Rd = f_y0·A_v/(√3·sen θ₁)/γ_a1", fy0 * Av(true) / (Math.Sqrt(3) * sin) / g, T,
                        new TrailSymbol("A_v", Av(true), "m²", "2·h₀·t₀"));
                }
            }

            // Punção, se a diagonal cabe dentro das paredes do banzo (β ≤ 1 − 1/γ).
            if (b.B / b0 <= 1 - 1 / gamma)
            {
                var bep = Math.Min(b.B, 10 / (b0 / t0) * b.B);
                var wide = !k && beta >= 0.85; // tabela 7.11: as duas bordas transversais com a largura efetiva
                Add("Punção da parede do banzo", "N_i,Rd = f_y0·t₀/(√3·sen θ_i)·(2·h_i/sen θ_i + " + (wide ? "2·b_e,p" : "b_i + b_e,p") + ")/γ_a1",
                    round * fy0 * t0 / (Math.Sqrt(3) * sin) * (2 * b.H / sin + (wide ? bep : b.B) + bep) / g, k ? K : T, new TrailSymbol("b_e,p", bep, "m", "largura efetiva à punção"));
            }

            // Filete em volta do pé: 2·h_i/sen θ_i + 2·b_i (π·d na circular).
            var length = b.Circular ? Math.PI * b.B : 2 * b.H / sin + 2 * b.B;
            root.Add(Nbr8800Connections.FilletWeld(b.WeldLeg, length, BracingDesign.Fw, force: demand).Trail.Titled($"Solda da barra {b.Member} no banzo"));
        }

        if (k)
        {
            // Normal do banzo no afastamento, com a cortante que ele leva de uma diagonal à outra (tabela 7.10, N_0,gap,Rd).
            var av = Math.Min(Av(braces.Any(b => b.Circular)), chordArea);
            var vpl = av * fy0 / Math.Sqrt(3) / g;
            var v = braces.Max(b => Math.Max(b.Tension, b.Compression) * Math.Sin(b.Angle));
            var n0 = chordGap ?? chordCompression;
            var rd = ((chordArea - av) + av * Math.Sqrt(Math.Max(0, 1 - v / vpl * (v / vpl)))) * fy0 / g;
            root.Add(new CalcStep
            {
                Id = StepId,
                Title = "Normal do banzo no afastamento, com a cortante",
                Formula = "N_0,gap,Rd = [(A₀ − A_v)·f_y0 + A_v·f_y0·√(1 − (V_Sd/V_pl,Rd)²)]/γ_a1",
                Symbols = new[]
                {
                    new TrailSymbol("A_v", av, "m²", "(2·h₀ + α·b₀)·t₀"), new TrailSymbol("V_Sd", v, "kN", "maior N_i·sen θ_i"),
                    new TrailSymbol("V_pl,Rd", vpl, "kN", "A_v·f_y0/(√3·γ_a1)"), new TrailSymbol("N_0,gap", n0, "kN", "banzo"),
                },
                Value = rd,
                Unit = "kN",
                Norm = K,
                Verdict = rd > 0 ? new TrailVerdict(n0 <= rd, n0 / rd) : new TrailVerdict(n0 <= 0, n0 > 0 ? 99 : 0),
            });
        }

        return Parts.Close(root);
    }
}
