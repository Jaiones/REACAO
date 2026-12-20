namespace Reacao.Codes.Concrete;

/// <summary>
/// Coeficiente de fluência φ(t∞, t0) pela Tabela 8.1 da ABNT NBR 6118:2023 (8.2.11), em função da umidade média
/// ambiente, da espessura fictícia 2·Ac/u e da idade t0 do carregamento. Entre os valores da tabela, interpolação
/// linear em cada entrada; fora dela vale a borda do lado da segurança (menos umidade, peça mais fina e carga mais
/// cedo dão φ maior).
/// </summary>
public static class ConcreteCreep
{
    private static readonly double[] Humidities = [40, 55, 75, 90];
    private static readonly double[] Thicknesses = [20, 60];
    private static readonly double[] Ages = [5, 30, 60];

    // [idade, umidade, espessura]
    private static readonly double[,,] UpToC45 =
    {
        { { 4.6, 3.8 }, { 3.9, 3.3 }, { 2.8, 2.4 }, { 2.0, 1.9 } },
        { { 3.4, 3.0 }, { 2.9, 2.6 }, { 2.2, 2.0 }, { 1.6, 1.5 } },
        { { 2.9, 2.7 }, { 2.5, 2.3 }, { 1.9, 1.8 }, { 1.4, 1.4 } },
    };

    private static readonly double[,,] C50Up =
    {
        { { 2.7, 2.4 }, { 2.4, 2.1 }, { 1.9, 1.8 }, { 1.6, 1.5 } },
        { { 2.0, 1.8 }, { 1.7, 1.6 }, { 1.4, 1.3 }, { 1.1, 1.1 } },
        { { 1.7, 1.6 }, { 1.5, 1.4 }, { 1.2, 1.2 }, { 1.0, 1.0 } },
    };

    /// <param name="fckMPa">Classe do concreto, 20 a 90 MPa (C20 a C45 e C50 a C90 têm linhas próprias).</param>
    /// <param name="humidity">Umidade média ambiente, %.</param>
    /// <param name="notionalThicknessCm">Espessura fictícia 2·Ac/u, cm (u = perímetro em contato com o ar).</param>
    /// <param name="loadingAgeDays">Idade t0 do concreto ao ser carregado, dias.</param>
    public static double Coefficient(double fckMPa, double humidity, double notionalThicknessCm, double loadingAgeDays)
    {
        if (!(fckMPa >= 20 && fckMPa <= 90)) throw new ArgumentOutOfRangeException(nameof(fckMPa), "A tabela vale de C20 a C90.");
        if (!(humidity > 0 && notionalThicknessCm > 0 && loadingAgeDays > 0)) throw new ArgumentException("Exige umidade, espessura e idade positivas.");
        var table = fckMPa <= 45 ? UpToC45 : C50Up;
        var (a0, a1, ta) = Bracket(Ages, loadingAgeDays);
        var (u0, u1, tu) = Bracket(Humidities, humidity);
        var (e0, e1, te) = Bracket(Thicknesses, notionalThicknessCm);
        double At(int a, int u) => table[a, u, e0] + (table[a, u, e1] - table[a, u, e0]) * te;
        double AtAge(int a) => At(a, u0) + (At(a, u1) - At(a, u0)) * tu;
        return AtAge(a0) + (AtAge(a1) - AtAge(a0)) * ta;
    }

    /// <summary>Espessura fictícia 2·Ac/u de uma seção retangular toda exposta, em cm.</summary>
    public static double RectangleNotionalThicknessCm(double b, double h) => 100 * 2 * b * h / (2 * (b + h));

    private static (int Low, int High, double T) Bracket(double[] axis, double value)
    {
        if (value <= axis[0]) return (0, 0, 0);
        if (value >= axis[^1]) return (axis.Length - 1, axis.Length - 1, 0);
        var i = 1;
        while (axis[i] < value) i++;
        return (i - 1, i, (value - axis[i - 1]) / (axis[i] - axis[i - 1]));
    }
}
