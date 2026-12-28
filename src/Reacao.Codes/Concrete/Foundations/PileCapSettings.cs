namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Escolhas do projeto para os blocos sobre estacas. Medidas em m, ângulos em graus.</summary>
public sealed record PileCapSettings
{
    public static readonly PileCapSettings Default = new();

    /// <summary>Menor ângulo da biela com a horizontal; 0 = o da norma (tg θ = 0,57, 22.3.1).</summary>
    public double MinAngle { get; init; }

    /// <summary>Maior ângulo da biela; 0 = o da norma (tg θ = 2).</summary>
    public double MaxAngle { get; init; }

    /// <summary>Faixa que vale: a do projeto, sem sair da norma.</summary>
    public (double Low, double High) AngleRange
    {
        get
        {
            static double Degrees(double tan) => Math.Atan(tan) * 180 / Math.PI;
            var (low, high) = (Degrees(0.57), Degrees(2));
            return (Math.Max(low, MinAngle), MaxAngle > 0 ? Math.Min(high, MaxAngle) : high);
        }
    }

    /// <summary>Menor distância entre eixos de estacas, em diâmetros; 0 = sem conferir.</summary>
    public double MinSpacing { get; init; }

    /// <summary>Carga admissível da estaca à tração, como fração da de compressão; 0 = estaca tracionada em serviço reprova.</summary>
    public double UpliftRatio { get; init; }

    /// <summary>Da face da estaca à do bloco, na troca do tipo de fundação (prática).</summary>
    public double EdgeDistance { get; init; } = 0.15;

    /// <summary>Armadura lateral do bloco com as estacas em linha (22.7.4.1.5): bitola e espaçamento.</summary>
    public double SideDiameter { get; init; } = 0.008;

    public double SideSpacing { get; init; } = 0.20;

    /// <summary>Armadura superior do bloco com as estacas em linha (22.7.4.1.5): bitola e fração da área do tirante.</summary>
    public double TopDiameter { get; init; } = 0.010;

    public double TopRatio { get; init; } = 0.20;
}
