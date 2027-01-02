using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Stability;

/// <summary>
/// Um pavimento numa direção, com valores de cálculo de uma combinação última, tirados da análise linear (1ª ordem).
/// </summary>
/// <param name="Elevation">Altura do pavimento acima da base (m).</param>
/// <param name="VerticalLoad">Carga vertical de cálculo aplicada no pavimento, P_d (kN, positiva para baixo).</param>
/// <param name="HorizontalForce">Força horizontal de cálculo aplicada no pavimento, H_d (kN), na direção estudada.</param>
/// <param name="Displacement">Deslocamento horizontal de 1ª ordem do pavimento na mesma direção (m).</param>
public sealed record StoreyData(double Elevation, double VerticalLoad, double HorizontalForce, double Displacement);

/// <summary>Um andar (entre dois pavimentos) para o coeficiente B2 da NBR 8800.</summary>
/// <param name="Height">Altura do andar, h (m).</param>
/// <param name="Drift">Deslocamento horizontal relativo de 1ª ordem entre o topo e a base do andar, Δh (m).</param>
/// <param name="AxialLoad">Força gravitacional de cálculo total no andar, com toda a estrutura acima dele, ΣN_Sd (kN).</param>
/// <param name="StoreyShear">Força cortante de cálculo no andar, ΣH_Sd (kN).</param>
/// <param name="FrameAxialLoad">
/// Força gravitacional de cálculo que atua só nos pilares dos pórticos rígidos do andar, ΣN_pr (kN); zero quando nenhuma
/// subestrutura de contraventamento do andar é pórtico (R_s = 1).
/// </param>
/// <param name="SecondOrderDrift">
/// Deslocamento relativo do mesmo andar na análise de 2ª ordem da mesma combinação (m), quando ela foi feita (P-Delta);
/// nulo sem ela. Com ele, a classificação usa a razão medida u₂/u₁ (4.10.4.8) em vez da estimativa pelo B2.
/// </param>
public sealed record StoreyDrift(double Height, double Drift, double AxialLoad, double StoreyShear, double FrameAxialLoad = 0, double? SecondOrderDrift = null);

/// <summary>Classificação da estrutura pelo γz (NBR 6118).</summary>
public enum GammaZClass
{
    /// <summary>γz ≤ 1,1: nós fixos, efeitos globais de 2ª ordem desprezáveis.</summary>
    FixedNodes,

    /// <summary>1,1 &lt; γz ≤ 1,3: nós móveis; vale o processo aproximado de majorar as ações horizontais por 0,95·γz.</summary>
    Approximate,

    /// <summary>γz &gt; 1,3: nós móveis; pede análise de 2ª ordem (P-Delta).</summary>
    SecondOrderAnalysis,
}

/// <summary>Classificação da estrutura quanto à deslocabilidade (NBR 8800).</summary>
public enum SwayClass
{
    /// <summary>Razão entre deslocamentos de 2ª e 1ª ordem até 1,10 (1,13 com a rigidez reduzida a 80 %).</summary>
    Small,

    /// <summary>Razão acima de 1,10 e até 1,40 (1,13 e 1,55 com a rigidez reduzida a 80 %).</summary>
    Medium,

    /// <summary>Razão acima de 1,40 (1,55 com as imperfeições iniciais no modelo).</summary>
    Large,
}

/// <summary>Como a estrutura é contraventada, para o limite α1 da NBR 6118.</summary>
public enum BracingSystem
{
    /// <summary>Associações de pilares-parede com pórticos, ou só pórticos com pilares-parede (α1 = 0,6 com n ≥ 4).</summary>
    Mixed,

    /// <summary>Só pilares-parede (α1 = 0,7 com n ≥ 4).</summary>
    WallsOnly,

    /// <summary>Só pórticos (α1 = 0,5 com n ≥ 4).</summary>
    FramesOnly,
}

/// <summary>Resultado do γz.</summary>
public sealed record GammaZResult(double GammaZ, GammaZClass Class, double HorizontalFactor, CalcStep Trail);

/// <summary>Resultado do parâmetro de instabilidade α.</summary>
public sealed record AlphaResult(double Alpha, double Limit, bool FixedNodes, CalcStep Trail);

/// <summary>Resultado do B2 por andar e da classificação de deslocabilidade.</summary>
public sealed record SwayResult(IReadOnlyList<double> B2, double Ratio, SwayClass Class, CalcStep Trail);

/// <summary>
/// Estabilidade global a partir dos resultados lineares (roteiro 4.4a): γz e α da NBR 6118:2023 (15.5) e a
/// classificação de deslocabilidade da NBR 8800:2024 (4.10.4) pelo B2 de cada andar (C.2.3). Os dados de pavimento e andar
/// vêm da análise (a interface os monta); aqui não se chama o motor. Unidades: kN e m.
/// </summary>
public static class GlobalStability
{
    private static readonly NormReference Nbr6118 = new("ABNT NBR 6118", "2023");

    private static NormReference Ref6118(string item) => Nbr6118 with { Item = item };

    private static TrailSymbol S(string name, double value, string unit, string meaning) => new(name, value, unit, meaning);

    /// <summary>
    /// γz = 1 / (1 − ΔM_tot,d / M_1,tot,d), com ΔM = Σ P_d·u (cargas verticais vezes os deslocamentos de 1ª ordem) e
    /// M_1 = Σ H_d·z (momento das forças horizontais em relação à base) (NBR 6118, 15.5.3). Um γz por combinação e
    /// por direção.
    /// </summary>
    public static GammaZResult GammaZ(IReadOnlyList<StoreyData> storeys)
    {
        ArgumentNullException.ThrowIfNull(storeys);
        if (storeys.Count == 0 || storeys.Any(s => s.Elevation <= 0))
            throw new ArgumentException("Informe ao menos um pavimento, com altura acima da base maior que zero.");
        var m1 = storeys.Sum(s => s.HorizontalForce * s.Elevation);
        var dm = storeys.Sum(s => s.VerticalLoad * s.Displacement);
        if (m1 <= 0)
            throw new ArgumentException("O momento de tombamento das forças horizontais precisa ser maior que zero.");
        if (dm >= m1)
            throw new ArgumentException("ΔM não é menor que M_1: a estrutura é instável para esta combinação.");
        // ΔM < 0 dá γz < 1, que a 15.5.3 não prevê: o deslocamento está contra as forças horizontais (a carga vertical
        // domina o deslocamento de 1ª ordem). Classificar como nós fixos seria contra a segurança.
        if (dm < 0)
            throw new ArgumentException("ΔM negativo: os deslocamentos horizontais de 1ª ordem estão contra as forças horizontais, e o γz não se aplica. Confira as cargas verticais e use a análise de 2ª ordem (P-Delta).");
        var gz = 1.0 / (1.0 - dm / m1);
        var cls = gz <= 1.1 ? GammaZClass.FixedNodes : gz <= 1.3 ? GammaZClass.Approximate : GammaZClass.SecondOrderAnalysis;
        var factor = cls == GammaZClass.Approximate ? 0.95 * gz : 1.0;
        var root = new CalcStep
        {
            Id = "nbr6118.gamaz",
            Title = "Coeficiente γz",
            Formula = "γz = 1 / (1 − ΔM_tot,d / M_1,tot,d)",
            Symbols = new[]
            {
                S("ΔM_tot,d", dm, "kN·m", "Σ P_d · u: cargas verticais vezes os deslocamentos horizontais de 1ª ordem"),
                S("M_1,tot,d", m1, "kN·m", "Σ H_d · z: momento das forças horizontais em relação à base"),
            },
            Value = gz,
            Norm = Ref6118("15.5.3"),
            Comment = cls switch
            {
                GammaZClass.FixedNodes => "γz ≤ 1,1: estrutura de nós fixos.",
                GammaZClass.Approximate => "1,1 < γz ≤ 1,3: nós móveis; os esforços finais podem sair da majoração das ações horizontais por 0,95·γz (15.7.2).",
                _ => "γz > 1,3: nós móveis; use a análise de 2ª ordem (P-Delta).",
            },
        };
        if (cls == GammaZClass.Approximate)
        {
            root.Add(new CalcStep
            {
                Id = "nbr6118.gamaz.majoracao",
                Title = "Majoração das ações horizontais",
                Formula = "f = 0,95 · γz",
                Value = factor,
                Norm = Ref6118("15.7.2"),
            });
        }

        return new GammaZResult(gz, cls, factor, root);
    }

    /// <summary>
    /// Rigidez do pilar equivalente engastado na base e livre no topo, com a mesma altura e o mesmo deslocamento do
    /// topo sob carga horizontal uniforme (NBR 6118, 15.5.2): EI = F·H³ / (8·a).
    /// </summary>
    /// <param name="totalForce">Força horizontal total F, distribuída uniformemente na altura (kN).</param>
    /// <param name="height">Altura total H (m).</param>
    /// <param name="topDisplacement">Deslocamento do topo a na análise linear sob essa força (m).</param>
    public static double EquivalentStiffness(double totalForce, double height, double topDisplacement)
    {
        Nbr8800.Positive(totalForce, height, topDisplacement);
        return totalForce * Math.Pow(height, 3) / (8.0 * topDisplacement);
    }

    /// <summary>
    /// α = H_tot·√(N_k / (E_cs·I_c)) comparado com α1 (NBR 6118, 15.5.2): α1 = 0,2 + 0,1·n até 3 níveis de barras
    /// horizontais; acima disso 0,6, 0,7 ou 0,5 pelo sistema de contraventamento.
    /// </summary>
    /// <param name="height">Altura total H_tot, do topo da fundação (m).</param>
    /// <param name="axialLoad">Soma das cargas verticais características N_k (kN).</param>
    /// <param name="stiffness">E_cs·I_c do pilar equivalente (kN·m², <see cref="EquivalentStiffness"/>).</param>
    /// <param name="levels">Número de níveis de barras horizontais (andares) acima da fundação, n.</param>
    /// <param name="bracing">Sistema de contraventamento.</param>
    public static AlphaResult Alpha(double height, double axialLoad, double stiffness, int levels, BracingSystem bracing = BracingSystem.Mixed)
    {
        Nbr8800.Positive(height, axialLoad, stiffness);
        if (levels < 1)
            throw new ArgumentException("O número de níveis precisa ser ao menos 1.");
        var alpha = height * Math.Sqrt(axialLoad / stiffness);
        var limit = levels <= 3 ? 0.2 + 0.1 * levels : bracing switch
        {
            BracingSystem.WallsOnly => 0.7,
            BracingSystem.FramesOnly => 0.5,
            _ => 0.6,
        };
        var ok = alpha <= limit;
        var root = new CalcStep
        {
            Id = "nbr6118.alfa",
            Title = "Parâmetro de instabilidade α",
            Formula = "α = H_tot · √(N_k / (E_cs · I_c)) ≤ α1",
            Symbols = new[]
            {
                S("H_tot", height, "m", "altura total"),
                S("N_k", axialLoad, "kN", "soma das cargas verticais características"),
                S("E_cs·I_c", stiffness, "kN·m²", "rigidez do pilar equivalente"),
                S("n", levels, "", "níveis de barras horizontais"),
                S("α1", limit, "", "limite"),
            },
            Value = alpha,
            Norm = Ref6118("15.5.2"),
            Comment = ok ? "α ≤ α1: estrutura de nós fixos." : "α > α1: estrutura de nós móveis.",
        };
        return new AlphaResult(alpha, limit, ok, root);
    }

    /// <summary>Termo (Δh/h)·(ΣN_Sd/ΣH_Sd) até o qual o deslocamento contra a força não amplifica nada (B2 = 1).</summary>
    public const double NegligibleSway = 0.05;

    /// <summary>
    /// B2 de cada andar, B2 = 1 / (1 − (1/R_s)·(Δh/h)·(ΣN_Sd/ΣH_Sd)) com R_s = 1 − 0,15·ΣN_pr/ΣN_Sd (Anexo C, C.2.3), e
    /// a classificação pela maior razão entre os deslocamentos de 2ª e 1ª ordem, aproximada pelo maior B2 (4.10.4.8).
    /// Os limites são 1,10 e 1,40, ou 1,13 e 1,55 quando os deslocamentos já incluem as imperfeições iniciais
    /// de material, com EI e EA a 80 % (4.10.4.5 e 4.10.7.1.2): 1/(1 − (1 − 1/1,1)/0,8) = 1,13 e 1/(1 − (1 − 1/1,4)/0,8) = 1,55. O
    /// desaprumo (imperfeição geométrica) não muda os limites.
    /// </summary>
    /// <param name="storeys">Andares, com valores de uma combinação última.</param>
    /// <param name="withReducedStiffness">Verdadeiro quando os deslocamentos saíram com a rigidez reduzida a 80 % (4.10.7.1.2).</param>
    public static SwayResult Sway(IReadOnlyList<StoreyDrift> storeys, bool withReducedStiffness = false)
    {
        ArgumentNullException.ThrowIfNull(storeys);
        if (storeys.Count == 0)
            throw new ArgumentException("Informe ao menos um andar.");
        var root = new CalcStep
        {
            Id = "nbr8800.deslocabilidade",
            Title = "Classificação quanto à deslocabilidade",
            Formula = "u_2/u_1 ≈ máx B2",
            Norm = Nbr8800.Ref("4.10.4"),
        };
        var b2 = new List<double>();
        foreach (var (given, i) in storeys.Select((s, i) => (s, i + 1)))
        {
            Nbr8800.Positive(given.Height, given.StoreyShear);
            // Com a 2ª ordem já calculada, vale a razão medida entre os deslocamentos do andar (4.10.4.8), que o B2 só estima.
            // O B2 supõe o Δh causado pela força horizontal: com o andar deslocado pela carga vertical (planta assimétrica)
            // e ΣH_Sd de poucos kN, a fórmula dá B2 de dezenas ou "instável" com u₂/u₁ medido de 1,02 a 1,09.
            if (given.SecondOrderDrift is { } d2 && Measured(given, d2) is { } measured)
            {
                b2.Add(measured);
                root.Add(new CalcStep
                {
                    Id = $"nbr8800.deslocabilidade.b2.{i}",
                    Title = $"u₂/u₁ do andar {i}",
                    Formula = "u₂/u₁ = Δh₂ / Δh₁",
                    Symbols = new[]
                    {
                        S("h", given.Height, "m", "altura do andar"),
                        S("Δh₁", given.Drift, "m", "deslocamento relativo de 1ª ordem"),
                        S("Δh₂", d2, "m", "deslocamento relativo de 2ª ordem (P-Delta)"),
                    },
                    Value = measured,
                    Norm = Nbr8800.Ref("4.10.4.8"),
                    Comment = "Razão medida na análise de 2ª ordem; dispensa a estimativa pelo B2 (C.2.3).",
                });
                continue;
            }

            // Deslocamento contra a força com (Δh/h)·(ΣN_Sd/ΣH_Sd) desprezível (até 0,05): não há amplificação, e o B2 é 1.
            // É o andar da altura da treliça na cobertura do galpão (Δh de centésimos de mm, ou ΣN_Sd = 0 na sucção);
            // recusar dava B2 infinito sem carga para instabilizar. Na instabilidade de 1ª ordem, o termo passa de 1.
            var s = given.Drift < 0 && given.Height > 0 && given.StoreyShear > 0
                && -given.Drift / given.Height * given.AxialLoad / given.StoreyShear <= NegligibleSway ? given with { Drift = 0 } : given;
            if (s.Drift < 0 && s.AxialLoad >= 0)
                throw new ArgumentException($"Andar {i}: o deslocamento de 1ª ordem está contra a força horizontal, e o B2 não se aplica. Confira as cargas verticais e use a análise de 2ª ordem (P-Delta).");
            if (s.Drift < 0 || s.AxialLoad < 0 || s.FrameAxialLoad < 0 || s.FrameAxialLoad > s.AxialLoad)
                throw new ArgumentException("Δh, ΣN_Sd e ΣN_pr não podem ser negativos, e ΣN_pr não passa de ΣN_Sd.");
            var rs = s.AxialLoad > 0 ? 1 - 0.15 * s.FrameAxialLoad / s.AxialLoad : 1.0;
            var term = s.Drift / s.Height * s.AxialLoad / s.StoreyShear / rs;
            if (term >= 1)
                throw new ArgumentException($"Andar {i}: B2 sem valor finito; a estrutura é instável para esta combinação.");
            var value = 1.0 / (1.0 - term);
            b2.Add(value);
            root.Add(new CalcStep
            {
                Id = $"nbr8800.deslocabilidade.b2.{i}",
                Title = $"B2 do andar {i}",
                Formula = "B2 = 1 / (1 − (1/R_s) · (Δh/h) · (ΣN_Sd/ΣH_Sd))",
                Symbols = new[]
                {
                    S("h", s.Height, "m", "altura do andar"),
                    S("Δh", s.Drift, "m", "deslocamento relativo de 1ª ordem"),
                    S("ΣN_Sd", s.AxialLoad, "kN", "compressão de cálculo nos pilares do andar"),
                    S("ΣH_Sd", s.StoreyShear, "kN", "cortante de cálculo do andar"),
                    S("ΣN_pr", s.FrameAxialLoad, "kN", "força gravitacional nos pilares dos pórticos rígidos"),
                    S("R_s", rs, "", "1 − 0,15·ΣN_pr/ΣN_Sd"),
                },
                Value = value,
                Norm = Nbr8800.Ref("C.2.3"),
            });
        }

        var ratio = b2.Max();
        var (small, medium) = withReducedStiffness ? (1.13, 1.55) : (1.10, 1.40);
        var cls = ratio <= small ? SwayClass.Small : ratio <= medium ? SwayClass.Medium : SwayClass.Large;
        root.Value = ratio;
        var (a, b) = withReducedStiffness ? ("1,13", "1,55") : ("1,10", "1,40");
        root.Comment = (cls switch
        {
            SwayClass.Small => $"Até {a}: pequena deslocabilidade.",
            SwayClass.Medium => $"Acima de {a} e até {b}: média deslocabilidade.",
            _ => $"Acima de {b}: grande deslocabilidade.",
        }) + (withReducedStiffness ? " Limites com as imperfeições iniciais de material (EI e EA a 80 %, 4.10.4.5)." : string.Empty);
        return new SwayResult(b2, ratio, cls, root);
    }

    // u₂/u₁ de um andar com os dois deslocamentos. Andar cujo momento P-Δ de 2ª ordem, ΣN_Sd·Δh₂, não passa de
    // NegligibleSway·ΣH_Sd·h não amplifica nada e fica com 1 (o de 1ª ordem de micrômetros, num andar que quase não anda, dava
    // razões de 3 a 10 sem efeito nos esforços). Nulo quando a razão não tem sentido (sinais opostos ou Δh₁ nulo), e aí vale o B2.
    private static double? Measured(StoreyDrift s, double second)
    {
        if (Math.Abs(second) / s.Height * Math.Max(0, s.AxialLoad) <= NegligibleSway * s.StoreyShear)
            return 1;
        return Math.Abs(s.Drift) > 1e-9 * s.Height && second / s.Drift > 0 ? second / s.Drift : null;
    }

    /// <summary>
    /// Vento contra desaprumo global (NBR 6118:2023, 11.3.3.4.1): θ1 = 1/(100·√H) até 1/200, θa = θ1·√((1 + 1/n)/2) sem o
    /// θ1,mín (a comparação dispensa o mínimo), e os momentos na base Σ H·z do vento e θa·Σ P·z do desaprumo, na mesma
    /// combinação. 30 % do vento acima do desaprumo: só o vento (a); vento abaixo de 30 % do desaprumo: só o desaprumo (b);
    /// senão os dois juntos (c).
    /// </summary>
    /// <param name="height">Altura total H da edificação (m).</param>
    /// <param name="columns">Número n de prumadas de pilares que contribuem para o desaprumo.</param>
    public static SwayComparison WindVersusSway(IReadOnlyList<StoreyData> storeys, double height, int columns)
    {
        ArgumentNullException.ThrowIfNull(storeys);
        if (!(height > 0) || columns < 1)
            throw new ArgumentException("Informe a altura total e ao menos uma prumada de pilares.");
        var theta1 = Math.Min(1 / (100 * Math.Sqrt(height)), 1.0 / 200);
        var thetaA = theta1 * Math.Sqrt((1 + 1.0 / columns) / 2);
        var wind = Math.Abs(storeys.Sum(s => s.HorizontalForce * s.Elevation));
        var sway = thetaA * storeys.Sum(s => s.VerticalLoad * s.Elevation);
        var rule = 0.3 * wind > sway ? SwayRule.WindOnly : wind < 0.3 * sway ? SwayRule.SwayOnly : SwayRule.Both;
        var step = new CalcStep
        {
            Id = "nbr6118.desaprumo",
            Title = "Vento contra desaprumo global",
            Formula = "θa = θ1·√((1 + 1/n)/2), θ1 = 1/(100·√H); M_desaprumo = θa·Σ P·z contra M_vento = Σ H·z",
            Symbols =
            [
                S("H", height, "m", "altura total"), S("n", columns, "", "prumadas de pilares"), S("θa", thetaA, "rad", "desaprumo global, sem o θ1,mín"),
                S("M_vento", wind, "kN·m", "momento do vento na base"), S("M_desaprumo", sway, "kN·m", "momento do desaprumo na base"),
            ],
            Value = sway > 0 ? wind / sway : double.PositiveInfinity,
            Norm = Ref6118("11.3.3.4.1"),
            Comment = rule switch
            {
                SwayRule.WindOnly => "30 % do vento é maior que o desaprumo: considera-se só o vento.",
                SwayRule.SwayOnly => "O vento é menor que 30 % do desaprumo: considera-se só o desaprumo, com θ1,mín.",
                _ => "Vento e desaprumo devem ser combinados.",
            },
        };
        return new SwayComparison(thetaA, wind, sway, rule, step);
    }
}

/// <summary>Qual ação horizontal considerar pela 11.3.3.4.1.</summary>
public enum SwayRule
{
    /// <summary>Só o vento (alínea a).</summary>
    WindOnly,

    /// <summary>Só o desaprumo, com θ1,mín (alínea b).</summary>
    SwayOnly,

    /// <summary>Vento e desaprumo combinados (alínea c).</summary>
    Both,
}

/// <summary>Resultado de <see cref="GlobalStability.WindVersusSway"/>: θa, os dois momentos na base (kN·m) e a regra.</summary>
public sealed record SwayComparison(double ThetaA, double WindMoment, double SwayMoment, SwayRule Rule, CalcStep Trail);
