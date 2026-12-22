using Reacao.Connections.Model;
using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Connections.Design;

/// <summary>
/// Uma diagonal de tubo circular soldada direto no banzo circular: diâmetro e espessura (m), ângulo com o banzo (rad),
/// maior tração e maior compressão (kN, positivas) e perna do filete em volta do tubo (m).
/// </summary>
public sealed record TubeBrace(int Member, double Diameter, double Thickness, double Angle, double Tension, double Compression, double WeldLeg);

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

    /// <summary>k_g = γ^0,2·(1 + 0,024·γ^1,2/(1 + exp(0,5·g/t₀ − 1,33))), γ = d₀/(2·t₀).</summary>
    public static double Kg(double gamma, double gap, double t0) =>
        Math.Pow(gamma, 0.2) * (1 + 0.024 * Math.Pow(gamma, 1.2) / (1 + Math.Exp(0.5 * gap / t0 - 1.33)));

    /// <summary>k_p = 1 − 0,3·n_p·(1 + n_p) ≤ 1 com o banzo comprimido (n_p &gt; 0); 1 tracionado.</summary>
    public static double Kp(double np) => np > 0 ? Math.Min(1, 1 - 0.3 * np * (1 + np)) : 1;

    /// <summary>
    /// Verifica o nó: banzo d₀ × t₀ de aço <paramref name="chordSteel"/>, maior compressão no banzo
    /// <paramref name="chordCompression"/> (kN) e as diagonais (uma: T/Y; duas do mesmo lado: K/N).
    /// </summary>
    public static CalcStep Check(double d0, double t0, double chordArea, string chordSteel, double chordCompression, IReadOnlyList<TubeBrace> braces,
        string braceSteel, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(braces);
        if (braces.Count is < 1 or > 2)
        {
            throw new ArgumentException("O nó de tubo aceita uma ou duas diagonais.");
        }

        var fy0 = ConnectionMaterials.Steel(chordSteel).Fy;
        var g = Nbr8800.GammaA1;
        var gamma = d0 / (2 * t0);
        var k = braces.Count == 2;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: nó soldado de tubo circular ({(k ? "K/N" : "T/Y")})" };

        // Domínio de validade (tabela 7.1).
        var gap = k ? Gap(d0, braces[0], braces[1]) : double.NaN;
        var limits = new List<(string Name, double Value, double Min, double Max)> { ("d₀/t₀", d0 / t0, 10, 50) };
        limits.AddRange(braces.Select(b => ($"d_{b.Member}/d₀", b.Diameter / d0, 0.2, 1.0d)));
        limits.AddRange(braces.Select(b => ($"θ_{b.Member} (°)", b.Angle * 180 / Math.PI, 30d, 90d)));
        if (k)
        {
            limits.Add(("g/(t₁ + t₂)", gap / (braces[0].Thickness + braces[1].Thickness), 1, double.PositiveInfinity));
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
            Comment = k && gap < braces[0].Thickness + braces[1].Thickness
                ? "As diagonais se sobrepõem no banzo: afaste os nós (excentricidade) ou use diagonais menores."
                : "Fora do domínio as equações da tabela 7.2 não valem.",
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
            }

            root.Add(new CalcStep
            {
                Id = Prefix + ".face",
                Title = $"Plastificação da face do banzo (barra {b.Member})",
                Formula = formula,
                Symbols = new[]
                {
                    new TrailSymbol("γ", gamma, "", "d₀/(2·t₀)"), new TrailSymbol("k_p", kp, "", $"n_p = {np:0.000}"),
                    new TrailSymbol("k_g", kg, "", k ? $"g = {gap * 1000:0.0} mm" : "só no nó K/N"), new TrailSymbol("N_Sd", demand, "kN", "diagonal"),
                },
                Value = face,
                Unit = "kN",
                Norm = En,
                Verdict = new TrailVerdict(demand <= face, demand / face),
            });

            // Punção: só se a diagonal cabe dentro do banzo (d_i ≤ d₀ − 2·t₀).
            if (b.Diameter <= d0 - 2 * t0)
            {
                var punch = fy0 * t0 * Math.PI * b.Diameter * (1 + sin) / (2 * sin * sin) / Math.Sqrt(3) / g;
                root.Add(new CalcStep
                {
                    Id = Prefix + ".puncao",
                    Title = $"Punção da parede do banzo (barra {b.Member})",
                    Formula = "N_i,Rd = f_y0·t₀·π·d_i·(1 + sen θ_i)/(2·sen² θ_i)/(√3·γ_a1)",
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

    /// <summary>Pernas do filete em volta da diagonal: 4 a 10 mm, até 1,5·t_i (a menor que passa; senão a maior).</summary>
    public static double WeldLeg(double diameter, double thickness, double force)
    {
        var legs = new[] { 0.004, 0.005, 0.006, 0.008, 0.010 }.Where(a => a <= Math.Max(0.004, 1.5 * thickness)).ToList();
        return legs.FirstOrDefault(a => Nbr8800Connections.FilletWeld(a, Math.PI * diameter, BracingDesign.Fw, force: force).Trail.Verdict!.Ok, legs[^1]);
    }
}
