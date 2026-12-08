using Reacao.Codes.Trail;
using static Reacao.Codes.Nbr.Nbr8800Compression;

namespace Reacao.Codes.Nbr;

/// <summary>Carregamento de torção da barra.</summary>
public enum TorsionLoad
{
    /// <summary>Momento de torção distribuído uniforme, m (kN·m/m).</summary>
    Uniform,

    /// <summary>Momento de torção concentrado no meio do vão, T (kN·m).</summary>
    Midspan,
}

/// <summary>Condição de empenamento nas extremidades (a rotação de torção é sempre impedida nos apoios).</summary>
public enum WarpingEnds
{
    /// <summary>Empenamento livre (θ'' = 0): apoio de garfo usual.</summary>
    Free,

    /// <summary>Empenamento impedido (θ' = 0).</summary>
    Fixed,
}

/// <summary>Resultado da torção com empenamento: máximos ao longo da barra.</summary>
/// <param name="Lambda">λ = √(G·J/(E·C_w)) (1/m).</param>
/// <param name="Rotation">Maior rotação θ (rad).</param>
/// <param name="WarpingNormal">Maior tensão normal de empenamento σ_w (kN/m²).</param>
/// <param name="SaintVenantShear">Maior tensão de cisalhamento de torção pura τ_t (kN/m²).</param>
/// <param name="WarpingShear">Maior tensão de cisalhamento de empenamento τ_w nas mesas (kN/m²).</param>
/// <param name="Trail">Trilha.</param>
public sealed record WarpingTorsionResult(double Lambda, double Rotation, double WarpingNormal, double SaintVenantShear, double WarpingShear, CalcStep Trail);

/// <summary>
/// Torção não uniforme (teoria de Vlasov) de perfil I duplamente simétrico, para a verificação por tensões de 5.5.2.3
/// da NBR 8800:2024: E·C_w·θ'''' − G·J·θ'' = m, com soluções fechadas para torção distribuída ou concentrada no meio do
/// vão e empenamento livre ou impedido nas extremidades (Seaburg e Carter, AISC Design Guide 9). Tensões:
/// σ_w = E·W_n·θ'', τ_t = G·t·θ' e τ_w = E·S_w·θ'''/t_f, com W_n = h_o·b_f/4 e S_w = h_o·b_f²·t_f/16. Unidades: kN e m.
/// </summary>
public static class WarpingTorsion
{
    /// <summary>Analisa a barra e devolve os máximos das tensões de torção.</summary>
    /// <param name="s">Perfil.</param>
    /// <param name="steel">Aço.</param>
    /// <param name="length">Vão L (m).</param>
    /// <param name="load">Tipo de carregamento.</param>
    /// <param name="torque">m (kN·m/m) ou T (kN·m), de cálculo.</param>
    /// <param name="ends">Empenamento nas extremidades.</param>
    public static WarpingTorsionResult ISection(ISection s, SteelGrade steel, double length, TorsionLoad load, double torque, WarpingEnds ends)
    {
        ArgumentNullException.ThrowIfNull(s);
        Nbr8800.Positive(length, s.J, s.Cw);
        var lambda = Math.Sqrt(steel.G * s.J / (steel.E * s.Cw));
        var wn = s.Ho * s.Bf / 4;
        var sw = s.Ho * s.Bf * s.Bf * s.Tf / 16;
        var t = Math.Max(s.Tf, s.Tw);
        double rot = 0, d2 = 0, d1 = 0, d3 = 0;
        const int n = 400;
        for (var i = 0; i <= n; i++)
        {
            var (th, a, b, c) = Derivatives(steel.G * s.J, lambda, length, load, torque, ends, length * i / n);
            rot = Math.Max(rot, Math.Abs(th));
            d1 = Math.Max(d1, Math.Abs(a));
            d2 = Math.Max(d2, Math.Abs(b));
            d3 = Math.Max(d3, Math.Abs(c));
        }

        var sigmaW = steel.E * wn * d2;
        var tauT = steel.G * t * d1;
        var tauW = steel.E * sw * d3 / s.Tf;
        var step = new CalcStep
        {
            Id = "torcao.empenamento",
            Title = "Torção não uniforme: tensões de empenamento",
            Formula = "E·C_w·θ'''' − G·J·θ'' = m; σ_w = E·W_n·θ'', τ_t = G·t·θ', τ_w = E·S_w·θ'''/t_f",
            Symbols = new[]
            {
                S("λ", lambda, "1/m", "√(G·J/(E·C_w))"), S("λ·L", lambda * length, "", "torção pura domina quando é grande"),
                S("W_n", wn, "m²", "h_o·b_f/4"), S("S_w", sw, "m⁴", "h_o·b_f²·t_f/16"), S("θ_max", rot, "rad", "rotação máxima"),
                S("σ_w", sigmaW, "kN/m²", "normal de empenamento"), S("τ_t", tauT, "kN/m²", "torção pura"), S("τ_w", tauW, "kN/m²", "cisalhamento de empenamento"),
            },
            Value = sigmaW,
            Unit = "kN/m²",
            Norm = Nbr8800.Ref("5.5.2.3"),
            Books = new[] { new BookReference("seaburg-carter-dg9", "capítulos 4 e 5 e apêndice B") },
            Comment = (load == TorsionLoad.Uniform ? "Torção distribuída" : "Torção concentrada no meio do vão") + (ends == WarpingEnds.Free ? ", empenamento livre nos apoios." : ", empenamento impedido nos apoios."),
        };
        return new WarpingTorsionResult(lambda, rot, sigmaW, tauT, tauW, step);
    }

    /// <summary>
    /// Verificação por tensões (5.5.2.3) somando às de flexão e cortante as de torção: σ = σ_b + σ_w e τ = τ_v + τ_t + τ_w,
    /// a favor da segurança (máximos em seções e pontos que podem não coincidir).
    /// </summary>
    public static CalcStep Combined(WarpingTorsionResult r, double bendingStress, double shearStress, SteelGrade steel, double? criticalNormal = null, double? criticalShear = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        var step = Nbr8800Torsion.Stresses(Math.Abs(bendingStress) + r.WarpingNormal, Math.Abs(shearStress) + r.SaintVenantShear + r.WarpingShear, steel, criticalNormal, criticalShear);
        step.Add(r.Trail);
        step.Comment = "Soma dos máximos de flexão, cortante e torção, a favor da segurança.";
        return step;
    }

    /// <summary>θ, θ', θ'' e θ''' na posição z (soluções fechadas da equação de Vlasov).</summary>
    internal static (double Theta, double D1, double D2, double D3) Derivatives(double gj, double lambda, double length, TorsionLoad load, double torque, WarpingEnds ends, double z)
    {
        var half = length / 2;
        var l = lambda;
        if (load == TorsionLoad.Uniform)
        {
            var m = torque;
            var u = z - half;
            var cHalf = Math.Cosh(l * half);
            if (ends == WarpingEnds.Free)
            {
                return (m / (2 * gj) * (half * half - u * u) + m / (gj * l * l) * (Math.Cosh(l * u) / cHalf - 1),
                    -m * u / gj + m / (gj * l) * Math.Sinh(l * u) / cHalf,
                    -m / gj + m / gj * Math.Cosh(l * u) / cHalf,
                    m * l / gj * Math.Sinh(l * u) / cHalf);
            }

            var c = m * length / (2 * gj * l * Math.Sinh(l * half));
            return (m / (2 * gj) * (half * half - u * u) + c * (Math.Cosh(l * u) - cHalf),
                -m * u / gj + c * l * Math.Sinh(l * u),
                -m / gj + c * l * l * Math.Cosh(l * u),
                c * l * l * l * Math.Sinh(l * u));
        }

        // Concentrado no meio: simétrico; calcula-se na metade esquerda e espelha (derivadas ímpares trocam de sinal).
        var mirror = z > half;
        var x = mirror ? length - z : z;
        var k = torque / (2 * gj);
        double th, d1, d2, d3;
        if (ends == WarpingEnds.Free)
        {
            var ch = Math.Cosh(l * half);
            th = k * (x - Math.Sinh(l * x) / (l * ch));
            d1 = k * (1 - Math.Cosh(l * x) / ch);
            d2 = -k * l * Math.Sinh(l * x) / ch;
            d3 = -k * l * l * Math.Cosh(l * x) / ch;
        }
        else
        {
            var a = (Math.Cosh(l * half) - 1) / (l * Math.Sinh(l * half));
            th = k * (x + a * (Math.Cosh(l * x) - 1) - Math.Sinh(l * x) / l);
            d1 = k * (1 + a * l * Math.Sinh(l * x) - Math.Cosh(l * x));
            d2 = k * (a * l * l * Math.Cosh(l * x) - l * Math.Sinh(l * x));
            d3 = k * (a * l * l * l * Math.Sinh(l * x) - l * l * Math.Cosh(l * x));
        }

        return mirror ? (th, -d1, d2, -d3) : (th, d1, d2, d3);
    }
}
