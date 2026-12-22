namespace Reacao.Codes.Concrete.Beams;

/// <summary>Momentos no apoio extremo de viga contínua com os pilares (kN·m).</summary>
/// <param name="Beam">Momento na viga, Meng·(rinf + rsup)/(rvig + rinf + rsup).</param>
/// <param name="UpperColumn">Momento no tramo superior do pilar, Meng·rsup/(rvig + rinf + rsup).</param>
/// <param name="LowerColumn">Momento no tramo inferior do pilar, Meng·rinf/(rvig + rinf + rsup).</param>
public sealed record EndSupportMoments(double Beam, double UpperColumn, double LowerColumn);

/// <summary>
/// Correções do modelo clássico de viga contínua simplesmente apoiada nos pilares (ABNT NBR 6118:2023, 14.6.6.1):
/// momento no apoio extremo pela rigidez dos pilares (alínea c, Figura 14.8: r = I/ℓ, com metade da altura de cada
/// tramo de pilar) e os pisos das alíneas a e b pelo engastamento perfeito.
/// </summary>
public static class ContinuousBeam
{
    /// <param name="fixedEndMoment">Momento de engastamento perfeito da viga no apoio extremo.</param>
    /// <param name="beamInertia">Inércia da viga; <paramref name="beamSpan"/> o vão do tramo extremo.</param>
    /// <param name="lowerInertia">Inércia do tramo inferior do pilar (0 se não houver); <paramref name="lowerHeight"/> a altura dele.</param>
    /// <param name="upperInertia">Inércia do tramo superior (0 se não houver); <paramref name="upperHeight"/> a altura dele.</param>
    public static EndSupportMoments EndSupport(double fixedEndMoment, double beamInertia, double beamSpan, double lowerInertia, double lowerHeight,
        double upperInertia = 0, double upperHeight = 1)
    {
        if (!(beamInertia > 0 && beamSpan > 0 && lowerInertia >= 0 && upperInertia >= 0 && lowerHeight > 0 && upperHeight > 0))
            throw new ArgumentException("Exige inércia e vão da viga maiores que zero, alturas dos pilares maiores que zero e inércias não negativas.");
        var rVig = beamInertia / beamSpan;
        var rInf = lowerInertia / (lowerHeight / 2);
        var rSup = upperInertia / (upperHeight / 2);
        var sum = rVig + rInf + rSup;
        return new EndSupportMoments(fixedEndMoment * (rInf + rSup) / sum, fixedEndMoment * rSup / sum, fixedEndMoment * rInf / sum);
    }

    /// <summary>Momento positivo do tramo: não menor que o do tramo engastado nos apoios internos (alínea a).</summary>
    public static double PositiveMoment(double fromModel, double withFixedInteriorSupports) => Math.Max(fromModel, withFixedInteriorSupports);

    /// <summary>
    /// Momento negativo (em valor absoluto) em apoio interno solidário ao pilar: não menor que o de engastamento perfeito
    /// quando a largura do apoio na direção da viga passa de um quarto da altura do pilar (alínea b).
    /// </summary>
    public static double InteriorNegativeMoment(double fromModel, double fixedEndMoment, double supportWidth, double columnHeight) =>
        supportWidth > columnHeight / 4 ? Math.Max(Math.Abs(fromModel), Math.Abs(fixedEndMoment)) : Math.Abs(fromModel);
}
