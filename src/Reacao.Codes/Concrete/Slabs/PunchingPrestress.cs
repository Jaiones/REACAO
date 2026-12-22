namespace Reacao.Codes.Concrete.Slabs;

public static partial class Punching
{
    /// <summary>
    /// Parcela dos cabos inclinados que atravessam o contorno: τPd·u·d = Σ Pk,inf,i·sen αi (ABNT NBR 6118:2023, 19.5.5),
    /// com αi a inclinação do cabo em relação ao plano da laje no contorno. A verificação usa τSd,ef = τSd − τPd, o que
    /// equivale a tirar essa força de FSd no mesmo contorno. Cada travessia do contorno conta uma vez.
    /// </summary>
    public static double TendonLift(IEnumerable<(double Force, double Inclination)> crossings) =>
        crossings.Sum(c => Math.Max(0, c.Force) * Math.Abs(Math.Sin(c.Inclination)));

    /// <summary>
    /// Pk,inf a partir da força média depois das perdas: igual a ela, ou 0,95 dela quando a perda máxima passa de
    /// 0,35·Pi (ABNT NBR 6118:2023, 9.6.1.3).
    /// </summary>
    public static double CharacteristicInferior(double mean, double lossFraction) => lossFraction > 0.35 ? 0.95 * mean : mean;
}
