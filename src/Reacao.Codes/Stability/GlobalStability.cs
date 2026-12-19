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
/// <param name="AxialLoad">Soma das forças axiais de compressão de cálculo de todos os pilares do andar, ΣN_Sd (kN).</param>
/// <param name="StoreyShear">Força cortante de cálculo no andar, ΣH_Sd (kN).</param>
/// <param name="MomentFramesOnly">Verdadeiro quando a estabilidade lateral vem só de pórticos rígidos (R_s = 0,85).</param>
public sealed record StoreyDrift(double Height, double Drift, double AxialLoad, double StoreyShear, bool MomentFramesOnly);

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
    /// <summary>Razão entre deslocamentos de 2ª e 1ª ordem até 1,1.</summary>
    Small,

    /// <summary>Razão acima de 1,1 e até 1,4.</summary>
    Medium,

    /// <summary>Razão acima de 1,4.</summary>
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
/// classificação de deslocabilidade da NBR 8800:2024 (4.9.4) pelo B2 de cada andar. Os dados de pavimento e andar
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

    /// <summary>
    /// B2 de cada andar, B2 = 1 / (1 − (1/R_s)·(Δh/h)·(ΣN_Sd/ΣH_Sd)), e a classificação pela maior razão entre os
    /// deslocamentos de 2ª e 1ª ordem, aproximada pelo maior B2 (NBR 8800, 4.9.4 e Anexo D).
    /// </summary>
    public static SwayResult Sway(IReadOnlyList<StoreyDrift> storeys)
    {
        ArgumentNullException.ThrowIfNull(storeys);
        if (storeys.Count == 0)
            throw new ArgumentException("Informe ao menos um andar.");
        var root = new CalcStep
        {
            Id = "nbr8800.deslocabilidade",
            Title = "Classificação quanto à deslocabilidade",
            Formula = "u_2/u_1 ≈ máx B2",
            Norm = Nbr8800.Ref("4.9.4"),
        };
        var b2 = new List<double>();
        foreach (var (s, i) in storeys.Select((s, i) => (s, i + 1)))
        {
            Nbr8800.Positive(s.Height, s.StoreyShear);
            if (s.Drift < 0 || s.AxialLoad < 0)
                throw new ArgumentException("Δh e ΣN_Sd não podem ser negativos (use os valores absolutos).");
            var rs = s.MomentFramesOnly ? 0.85 : 1.0;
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
                    S("R_s", rs, "", "0,85 só com pórticos rígidos; 1,0 nos demais"),
                },
                Value = value,
                Norm = Nbr8800.Ref("Anexo D"),
            });
        }

        var ratio = b2.Max();
        var cls = ratio <= 1.1 ? SwayClass.Small : ratio <= 1.4 ? SwayClass.Medium : SwayClass.Large;
        root.Value = ratio;
        root.Comment = cls switch
        {
            SwayClass.Small => "Até 1,1: pequena deslocabilidade.",
            SwayClass.Medium => "Acima de 1,1 e até 1,4: média deslocabilidade.",
            _ => "Acima de 1,4: grande deslocabilidade.",
        };
        return new SwayResult(b2, ratio, cls, root);
    }
}
