using Reacao.Codes.Trail;

namespace Reacao.Codes.Timber;

/// <summary>Espécie para o k_90 do embutimento inclinado (6.2.5).</summary>
public enum TimberSpecies
{
    /// <summary>Folhosa (dicotiledônea): k_90 = 0,90 + 0,015·d.</summary>
    Hardwood,

    /// <summary>Conífera: k_90 = 1,35 + 0,015·d.</summary>
    Softwood,

    /// <summary>Painel de LVL: k_90 = 1,30 + 0,015·d.</summary>
    Lvl,
}

/// <summary>Resistência característica de um pino por seção de corte (7.2): o menor modo de falha.</summary>
/// <param name="Value">F_v,Rk (kN).</param>
/// <param name="Mode">Modo que governa, numerado como nas Tabelas 18 (corte simples, 1 a 6) e 19 (corte duplo, 1 a 4).</param>
/// <param name="Modes">Todos os modos (kN), na ordem da tabela.</param>
public sealed record DowelResistance(double Value, int Mode, IReadOnlyList<double> Modes);

/// <summary>
/// Ligações de madeira pela NBR 7190-1:2022: pinos metálicos (pregos e parafusos passantes) entre peças de madeira
/// (6.2.5, 7.1.2, 7.1.4, 7.1.7 e 7.2, Tabelas 18 e 19) e o entalhe (dente) de nó de treliça pela compressão inclinada
/// (6.2.8) e pelo cisalhamento na ligação (6.4.1). Unidades de entrada e saída em kN e m; as expressões da norma, em
/// N e mm, são convertidas aqui dentro. O efeito de confinamento F_ax,Rk/4 é desprezado, a favor da segurança (a norma
/// recomenda considerá-lo só com investigação experimental).
/// </summary>
public static class Nbr7190Connections
{
    /// <summary>γ das ligações (7.1.2).</summary>
    public const double GammaConnection = 1.4;

    /// <summary>Densidade característica a partir da média: ρ_k = ρ_med/1,2 (6.2.5).</summary>
    public static double CharacteristicDensity(double meanDensity) => meanDensity / 1.2;

    /// <summary>
    /// Resistência de embutimento do prego com d &lt; 8 mm (6.2.5), em kN/m²: sem pré-furação f_e,k = 0,082·ρ_k·d^−0,3;
    /// com pré-furação f_e,k = 0,082·(1 − 0,01·d)·ρ_k (d em mm, ρ_k em kg/m³, f em N/mm²).
    /// </summary>
    public static double NailEmbedment(double characteristicDensity, double diameter, bool predrilled)
    {
        var d = Mm(diameter);
        if (d >= 8)
            throw new ArgumentOutOfRangeException(nameof(diameter), "Prego com d ≥ 8 mm segue a expressão dos parafusos (6.2.5).");
        var f = predrilled ? 0.082 * (1 - 0.01 * d) * characteristicDensity : 0.082 * characteristicDensity * Math.Pow(d, -0.3);
        return f * 1000;
    }

    /// <summary>
    /// Resistência de embutimento do parafuso (até 30 mm) ou do prego com d &gt; 8 mm, a um ângulo α das fibras (6.2.5),
    /// em kN/m²: f_e0,k = 0,082·(1 − 0,01·d)·ρ_k e f_eα,k = f_e0,k/(k_90·sen²α + cos²α).
    /// </summary>
    public static double BoltEmbedment(double characteristicDensity, double diameter, double angle, TimberSpecies species)
    {
        var d = Mm(diameter);
        if (d > 30)
            throw new ArgumentOutOfRangeException(nameof(diameter), "Parafuso com d > 30 mm fora de 6.2.5.");
        var k90 = species switch
        {
            TimberSpecies.Softwood => 1.35 + 0.015 * d,
            TimberSpecies.Lvl => 1.30 + 0.015 * d,
            _ => 0.90 + 0.015 * d,
        };
        var fe0 = 0.082 * (1 - 0.01 * d) * characteristicDensity;
        var (s, c) = (Math.Sin(angle), Math.Cos(angle));
        return fe0 / (k90 * s * s + c * c) * 1000;
    }

    /// <summary>Momento resistente característico do pino (7.1.4), M_yR,k = 0,3·f_u,k·d^2,6 (N·mm, MPa, mm), devolvido em kN·m.</summary>
    public static double PinMoment(double ultimateStrength, double diameter) =>
        0.3 * (ultimateStrength / 1000) * Math.Pow(Mm(diameter), 2.6) * 1e-6;

    /// <summary>Número efetivo de pinos em linha (7.1.7): até 8, todos; acima, n_ef = 8 + 2/3·(n − 8).</summary>
    public static double EffectiveCount(int pins) =>
        pins <= 0 ? throw new ArgumentOutOfRangeException(nameof(pins)) : pins <= 8 ? pins : 8 + 2.0 / 3 * (pins - 8);

    /// <summary>Corte simples (Tabela 18), F_ax,Rk = 0. Peça 1 de espessura t_1 e embutimento f_e1; peça 2, t_2 e f_e2.</summary>
    public static DowelResistance SingleShear(double fe1, double fe2, double t1, double t2, double diameter, double pinMoment)
    {
        var (f1, d, a, b, my, beta) = Prepare(fe1, fe2, t1, t2, diameter, pinMoment);
        var r = b / a;
        double[] modes =
        [
            f1 * a * d,
            f1 * b * d * beta,
            f1 * a * d / (1 + beta) * (Math.Sqrt(beta + 2 * beta * beta * (1 + r + r * r) + beta * beta * beta * r * r) - beta * (1 + r)),
            1.05 * f1 * a * d / (2 + beta) * (Math.Sqrt(2 * beta * (1 + beta) + 4 * beta * (2 + beta) * my / (f1 * d * a * a)) - beta),
            1.05 * f1 * b * d / (1 + 2 * beta) * (Math.Sqrt(2 * beta * beta * (1 + beta) + 4 * beta * (1 + 2 * beta) * my / (f1 * d * b * b)) - beta),
            1.15 * Math.Sqrt(2 * beta / (1 + beta)) * Math.Sqrt(2 * my * f1 * d),
        ];
        return Result(modes);
    }

    /// <summary>
    /// Corte duplo (Tabela 19), F_ax,Rk = 0, por seção de corte. Peças laterais de espessura t_1 e embutimento f_e1;
    /// peça central, t_2 e f_e2.
    /// </summary>
    public static DowelResistance DoubleShear(double fe1, double fe2, double t1, double t2, double diameter, double pinMoment)
    {
        var (f1, d, a, b, my, beta) = Prepare(fe1, fe2, t1, t2, diameter, pinMoment);
        double[] modes =
        [
            f1 * a * d,
            0.5 * f1 * b * d * beta,
            1.05 * f1 * a * d / (2 + beta) * (Math.Sqrt(2 * beta * (1 + beta) + 4 * beta * (2 + beta) * my / (f1 * d * a * a)) - beta),
            1.15 * Math.Sqrt(2 * beta / (1 + beta)) * Math.Sqrt(2 * my * f1 * d),
        ];
        return Result(modes);
    }

    /// <summary>
    /// Ligação com n pinos iguais (7.1.2 e 7.2): R_d = k_mod1·k_mod2·F_v,Rk·n_sp·n_ef/γ_lig, com k_mod1 ≤ 1 nos
    /// conectores de aço. Verifica a força S_d (kN) e as espessuras mínimas de 7.2 a) e b).
    /// </summary>
    /// <param name="pin">F_v,Rk por seção de corte.</param>
    /// <param name="shearPlanes">Seções de corte por pino, n_sp.</param>
    /// <param name="pins">Pinos em linha na direção do esforço.</param>
    /// <param name="kmod1">k_mod1 (5.8.4), limitado a 1.</param>
    /// <param name="kmod2">k_mod2 (5.8.4).</param>
    /// <param name="force">S_d (kN).</param>
    /// <param name="diameter">d (m), para a espessura mínima.</param>
    /// <param name="thinnest">Menor espessura das peças de madeira (m).</param>
    /// <param name="nail">Prego (d ≤ t/5, ou t/4 com pré-furação); senão parafuso passante (d ≤ t/2).</param>
    /// <param name="predrilled">Prego com pré-furação.</param>
    public static CalcStep Joint(DowelResistance pin, int shearPlanes, int pins, double kmod1, double kmod2, double force,
        double diameter, double thinnest, bool nail = false, bool predrilled = false)
    {
        var nef = EffectiveCount(pins);
        var rd = Math.Min(kmod1, 1.0) * kmod2 * pin.Value * shearPlanes * nef / GammaConnection;
        var limit = nail ? thinnest / (predrilled ? 4 : 5) : thinnest / 2;
        var fits = diameter <= limit + 1e-12;
        var u = force / rd;
        return new CalcStep
        {
            Id = "nbr7190.ligacao.pinos",
            Title = nail ? "Ligação pregada" : "Ligação parafusada",
            Formula = "S_d ≤ R_d = k_mod1·k_mod2·F_v,Rk·n_sp·n_ef/γ_lig",
            Symbols =
            [
                new("F_v,Rk", pin.Value, "kN", $"resistência de um pino por seção de corte (modo {pin.Mode})"),
                new("n_sp", shearPlanes, "", "seções de corte por pino"),
                new("n_ef", nef, "", "pinos efetivos (7.1.7)"),
                new("k_mod", Math.Min(kmod1, 1.0) * kmod2, "", "k_mod1 ≤ 1 nos conectores de aço"),
                new("γ_lig", GammaConnection, "", "coeficiente da ligação"),
                new("R_d", rd, "kN", "resistência de cálculo"),
                new("d", diameter, "m", fits ? "diâmetro dentro do limite de 7.2" : $"diâmetro acima de {limit:0.####} m (7.2 a ou b): ligação não resistente"),
            ],
            Value = u,
            Unit = "",
            Norm = Nbr7190.Ref("7.2"),
            Verdict = new TrailVerdict(fits && u <= 1 + 1e-12, fits ? u : double.PositiveInfinity),
        };
    }

    /// <summary>Hankinson (6.2.8): f_α = f_0·f_90/(f_0·sen²α + f_90·cos²α); até 6° vale f_0.</summary>
    public static double Hankinson(double f0, double f90, double angle)
    {
        if (Math.Abs(angle) <= 6 * Math.PI / 180)
            return f0;
        var (s, c) = (Math.Sin(angle), Math.Cos(angle));
        return f0 * f90 / (f0 * s * s + f90 * c * c);
    }

    /// <summary>
    /// Entalhe (dente simples) do nó de apoio da tesoura, com a face do dente perpendicular à perna. A perna, inclinada
    /// de α sobre o banzo, transmite N_d na face de área b·e/cos α (e = profundidade do dente, medida na altura do
    /// banzo): no banzo a tensão σ = N_d·cos α/(b·e) atua a α das fibras e vai contra f_cα,d de Hankinson (6.2.8), com
    /// f_c90,d = 0,25·f_c0,d (6.3.3, α_n = 1). A componente horizontal N_d·cos α cisalha o banzo no comprimento f
    /// à frente do dente: τ = N_d·cos α/(b·f) ≤ f_v0,d (6.4.1).
    /// </summary>
    /// <returns>Compressão no dente e cisalhamento à frente dele.</returns>
    public static (CalcStep Compression, CalcStep Shear) Notch(double force, double angle, double width, double depth, double heel, double fc0d, double fv0d)
    {
        var fca = Hankinson(fc0d, 0.25 * fc0d, angle);
        var h = force * Math.Cos(angle);
        var sigma = h / (width * depth);
        var tau = h / (width * heel);
        TrailSymbol[] common = [new("N_d", force, "kN", "força na perna"), new("α", angle * 180 / Math.PI, "°", "inclinação da perna"), new("b", width, "m", "largura")];
        var compression = Nbr7190.Stress("nbr7190.entalhe.compressao", "Entalhe: compressão inclinada no dente", "σ = N_d·cos α/(b·e) ≤ f_cα,d (Hankinson, f_c90,d = 0,25·f_c0,d)", "6.2.8",
            sigma, fca, "σ_cα,d", "f_cα,d", [.. common, new("e", depth, "m", "profundidade do dente")]);
        var shear = Nbr7190.Stress("nbr7190.entalhe.cisalhamento", "Entalhe: cisalhamento à frente do dente", "τ = N_d·cos α/(b·f) ≤ f_v0,d", "6.4.1",
            tau, fv0d, "τ_d", "f_v0,d", [.. common, new("f", heel, "m", "comprimento à frente do dente")]);
        return (compression, shear);
    }

    private static double Mm(double meters) => meters * 1000;

    /// <summary>Converte para N e mm: f_e1 (N/mm²), d, t_1, t_2 (mm), M_y (N·mm) e β = f_e2/f_e1.</summary>
    private static (double F1, double D, double T1, double T2, double My, double Beta) Prepare(double fe1, double fe2, double t1, double t2, double diameter, double pinMoment)
    {
        if (fe1 <= 0 || fe2 <= 0 || t1 <= 0 || t2 <= 0 || diameter <= 0 || pinMoment <= 0)
            throw new ArgumentOutOfRangeException(nameof(fe1), "Embutimento, espessuras, diâmetro e momento do pino precisam ser positivos.");
        return (fe1 / 1000, Mm(diameter), Mm(t1), Mm(t2), pinMoment * 1e6, fe2 / fe1);
    }

    private static DowelResistance Result(double[] modesN)
    {
        var modes = modesN.Select(f => f / 1000).ToArray();
        var i = Array.IndexOf(modes, modes.Min());
        return new DowelResistance(modes[i], i + 1, modes);
    }
}
