namespace Reacao.Codes.Timber;

/// <summary>Conector para o módulo de deslizamento (7.1.12, Tabela 17).</summary>
public enum SlipConnector
{
    /// <summary>Parafuso com porca e arruela, parafuso autoatarraxante ou prego com pré-furação: ρ_med^1,5·d/23.</summary>
    Dowel,

    /// <summary>Prego sem pré-furação: ρ_med^1,5·d^0,8/30.</summary>
    NailWithoutPredrilling,
}

/// <summary>Elemento de uma viga composta T, I ou caixão (6.7.2): E (kN/m²), b e h (m); s (m) e K (kN/m) na interface com a alma.</summary>
public sealed record CompositeLayer(double E, double B, double H, double Spacing = 0, double Slip = 0)
{
    /// <summary>Área (m²).</summary>
    public double A => B * H;

    /// <summary>Inércia própria (m⁴).</summary>
    public double I => B * H * H * H / 12;
}

/// <summary>Viga composta pelo método γ (6.7.2): rigidez efetiva, posição dos elementos e fatores γ.</summary>
/// <param name="Stiffness">(EI)_ef (kN·m²).</param>
/// <param name="Gamma">γ_1, γ_2 = 1, γ_3.</param>
/// <param name="Distance">a_1, a_2, a_3 (m): centroide de cada elemento à linha neutra.</param>
public sealed record CompositeBeam(CompositeLayer Top, CompositeLayer Web, CompositeLayer? Bottom, double Stiffness, double[] Gamma, double[] Distance)
{
    /// <summary>Tensão normal máxima de cada elemento, σ_i + σ_m,i (kN/m²), para o momento M (kN·m).</summary>
    public double[] MaxStress(double moment) =>
        Layers().Select((l, i) => l is null ? 0 : (Gamma[i] * l.E * Math.Abs(Distance[i]) + 0.5 * l.E * l.H) * Math.Abs(moment) / Stiffness).ToArray();

    /// <summary>
    /// Máxima tensão de cisalhamento na alma (kN/m²) para a cortante V (kN), na linha neutra:
    /// τ_2,máx = (γ_3·E_3·A_3·a_3 + 0,5·E_2·b_2·h²)·V/(b_2·(EI)_ef), com h = h_2/2 + a_2 a altura da alma abaixo da linha neutra.
    /// </summary>
    public double WebShear(double shear)
    {
        var h = Web.H / 2 + Distance[1];
        var flange = Bottom is { } b ? Gamma[2] * b.E * b.A * Distance[2] : 0;
        return (flange + 0.5 * Web.E * Web.B * h * h) * Math.Abs(shear) / (Web.B * Stiffness);
    }

    /// <summary>Força num conector da interface do elemento i (1 ou 3), F_i = γ_i·E_i·A_i·a_i·s_i·V/(EI)_ef (kN).</summary>
    public double ConnectorForce(int element, double shear)
    {
        var l = element == 1 ? Top : element == 3 ? Bottom ?? throw new ArgumentException("Seção T: sem elemento 3.") : throw new ArgumentOutOfRangeException(nameof(element));
        var i = element - 1;
        return Gamma[i] * l.E * l.A * Math.Abs(Distance[i]) * l.Spacing * Math.Abs(shear) / Stiffness;
    }

    private CompositeLayer?[] Layers() => [Top, Web, Bottom];
}

/// <summary>Pilar composto por espaçadores ou chapas laterais (6.8.2): esbeltez efetiva em y e força nos espaçadores.</summary>
/// <param name="Lambda">λ da seção total em torno de y.</param>
/// <param name="Lambda1">λ_1 = √12·L_1/b_1 do elemento entre espaçadores.</param>
/// <param name="Effective">λ_ef,y = √(λ² + η·(n/2)·λ_1²).</param>
/// <param name="LocalExempt">Trechos L_1 dispensados da estabilidade local (9b_1 ≤ L_1 ≤ 18b_1 e a ≤ 3b_1 ou 6b_1).</param>
public sealed record SpacedColumn(double Lambda, double Lambda1, double Effective, bool LocalExempt);

/// <summary>
/// Peças compostas de madeira pela NBR 7190-1:2022: viga T, I ou caixão pregada pelo método γ (6.7.2), com o
/// módulo de deslizamento de 7.1.12 (Tabela 17), e pilar com espaçadores ou chapas laterais (6.8.2, Tabela 12).
/// Unidades: kN e m (o K da Tabela 17 em N/mm é numericamente igual em kN/m).
/// </summary>
public static class Nbr7190Composite
{
    /// <summary>K_ser de uma seção de corte (Tabela 17), em kN/m; ρ_med em kg/m³ e d em m.</summary>
    public static double SlipModulus(double meanDensity, double diameter, SlipConnector connector)
    {
        var d = diameter * 1000;
        return connector == SlipConnector.Dowel ? Math.Pow(meanDensity, 1.5) * d / 23 : Math.Pow(meanDensity, 1.5) * Math.Pow(d, 0.8) / 30;
    }

    /// <summary>K_u = 2/3·K_ser (7.1.12), para os estados-limite últimos.</summary>
    public static double UltimateSlip(double serviceSlip) => 2.0 / 3 * serviceSlip;

    /// <summary>Espaçamento efetivo dos pregos (6.7.2): s_ef = 0,75·s_mín + 0,25·s_máx, com s_máx ≤ 4·s_mín.</summary>
    public static double EffectiveSpacing(double min, double max) =>
        max > 4 * min + 1e-12 ? throw new ArgumentOutOfRangeException(nameof(max), "s_máx > 4·s_mín (6.7.2).") : 0.75 * min + 0.25 * max;

    /// <summary>
    /// Método γ (6.7.2): γ_i = 1/(1 + π²·E_i·A_i·s_i/(K_i·L_ef²)) nas mesas, γ_2 = 1 na alma; a_2 pela posição da linha
    /// neutra e (EI)_ef = Σ(E_i·I_i + γ_i·E_i·A_i·a_i²). Seção T sem o elemento 3.
    /// </summary>
    /// <param name="span">L_ef (m): L biapoiada, 0,8·L contínua, 2·L balanço.</param>
    public static CompositeBeam GammaMethod(CompositeLayer top, CompositeLayer web, CompositeLayer? bottom, double span)
    {
        double G(CompositeLayer l) => 1 / (1 + Math.PI * Math.PI * l.E * l.A * l.Spacing / (l.Slip * span * span));
        var g1 = G(top);
        var g3 = bottom is null ? 0 : G(bottom);
        double h1 = top.H, h2 = web.H, h3 = bottom?.H ?? 0;
        var e3 = bottom is null ? 0 : g3 * bottom.E * bottom.A;
        var sum = g1 * top.E * top.A + web.E * web.A + e3;
        var a2 = (g1 * top.E * top.A * (h1 + h2) - e3 * (h2 + h3)) / (2 * sum);
        var a1 = (h1 + h2) / 2 - a2;
        var a3 = (h2 + h3) / 2 + a2;
        var ei = top.E * top.I + g1 * top.E * top.A * a1 * a1 + web.E * web.I + web.E * web.A * a2 * a2
            + (bottom is null ? 0 : bottom.E * bottom.I + e3 * a3 * a3);
        return new CompositeBeam(top, web, bottom, ei, [g1, 1, g3], [a1, a2, a3]);
    }

    /// <summary>Fator η da Tabela 12.</summary>
    /// <param name="interposed">Espaçadores interpostos (true) ou chapas laterais (false).</param>
    /// <param name="fastening">"colado", "pregado" ou "parafusado" (este só com espaçadores interpostos).</param>
    /// <param name="longTerm">Permanente ou longa duração (true); média ou curta (false).</param>
    public static double Eta(bool interposed, string fastening, bool longTerm) => (interposed, fastening, longTerm) switch
    {
        (true, "colado", _) => 1,
        (true, "pregado", true) => 4,
        (true, "pregado", false) => 3,
        (true, "parafusado", true) => 3.5,
        (true, "parafusado", false) => 2.5,
        (false, "colado", true) => 3,
        (false, "colado", false) => 2,
        (false, "pregado", true) => 6,
        (false, "pregado", false) => 4.5,
        _ => throw new ArgumentOutOfRangeException(nameof(fastening), "Combinação fora da Tabela 12."),
    };

    /// <summary>
    /// Pilar de n = 2 ou 3 elementos b_1 × h_1 afastados de a (6.8.2): A_tot, I_tot em y, λ = L·√(A_tot/I_tot),
    /// λ_1 = √12·L_1/b_1 e λ_ef,y = √(λ² + η·(n/2)·λ_1²). Em x vale a soma dos elementos.
    /// </summary>
    public static SpacedColumn Spaced(int n, double b1, double h1, double gap, double length, double l1, double eta, bool interposed = true)
    {
        var (a, i) = n switch
        {
            2 => (2 * b1 * h1, h1 * (Math.Pow(2 * b1 + gap, 3) - Math.Pow(gap, 3)) / 12),
            3 => (3 * b1 * h1, h1 * (Math.Pow(3 * b1 + 2 * gap, 3) - Math.Pow(b1 + 2 * gap, 3) + Math.Pow(b1, 3)) / 12),
            _ => throw new ArgumentOutOfRangeException(nameof(n), "6.8.2 trata dois ou três elementos."),
        };
        var lambda = length * Math.Sqrt(a / i);
        var lambda1 = Math.Sqrt(12) * l1 / b1;
        var ef = Math.Sqrt(lambda * lambda + eta * n / 2.0 * lambda1 * lambda1);
        var exempt = l1 >= 9 * b1 - 1e-12 && l1 <= 18 * b1 + 1e-12 && gap <= (interposed ? 3 : 6) * b1 + 1e-12;
        return new SpacedColumn(lambda, lambda1, ef, exempt);
    }

    /// <summary>
    /// Força convencional nos espaçadores (6.8.2): F_v,d = V_d·L_1/a_1, com V_d = N_c,d/(120·k_cy) para λ_ef &lt; 30,
    /// N_c,d·λ_ef/(3 600·k_cy) entre 30 e 60 e N_c,d/(60·k_cy) a partir de 60; a_1 conforme a Figura 15.
    /// </summary>
    public static double SpacerForce(double compression, double kcy, double effectiveSlenderness, double l1, double a1)
    {
        var n = Math.Abs(compression);
        var vd = effectiveSlenderness < 30 ? n / (120 * kcy) : effectiveSlenderness < 60 ? n * effectiveSlenderness / (3_600 * kcy) : n / (60 * kcy);
        return vd * l1 / a1;
    }
}
