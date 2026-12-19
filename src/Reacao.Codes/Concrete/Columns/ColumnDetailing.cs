namespace Reacao.Codes.Concrete.Columns;

/// <summary>
/// Limites de armadura e de detalhamento de pilares pela ABNT NBR 6118:2023: armadura longitudinal mínima e máxima
/// (17.3.5.3), diâmetros e espaçamentos das barras (18.4.2) e dos estribos (18.4.3). Comprimentos em m, áreas em m²,
/// forças em kN e tensões em kN/m².
/// </summary>
public static class ColumnDetailing
{
    /// <summary>As,mín = 0,15·Nd/fyd ≥ 0,004·Ac (17.3.5.3.1).</summary>
    public static double MinimumSteel(double nd, double ac, double fyk = 500_000, DesignSituation situation = DesignSituation.Normal) =>
        Math.Max(0.15 * Math.Abs(nd) / Nbr6118.Fyd(fyk, situation), 0.004 * ac);

    /// <summary>As,máx = 0,08·Ac, já contando a sobreposição nas emendas (17.3.5.3.2).</summary>
    public static double MaximumSteel(double ac) => 0.08 * ac;

    /// <summary>Diâmetro da barra longitudinal entre 10 mm e 1/8 da menor dimensão da seção (18.4.2.1).</summary>
    public static (double Min, double Max) LongitudinalDiameter(double minDimension) => (0.010, minDimension / 8);

    /// <summary>Espaçamento livre mínimo entre faces das barras: o maior de 20 mm, φ (ou φn do feixe) e 1,2·dmáx (18.4.2.2).</summary>
    public static double MinClearSpacing(double diameter, double maxAggregate) => Math.Max(Math.Max(0.020, diameter), 1.2 * maxAggregate);

    /// <summary>Espaçamento máximo entre eixos das barras: 2 vezes a menor dimensão, até 400 mm (18.4.2.2).</summary>
    public static double MaxAxisSpacing(double minDimension) => Math.Min(2 * minDimension, 0.400);

    /// <summary>Diâmetro mínimo do estribo: 5 mm e φℓ/4 (18.4.3).</summary>
    public static double MinStirrupDiameter(double longitudinalDiameter) => Math.Max(0.005, longitudinalDiameter / 4);

    /// <summary>
    /// Espaçamento máximo dos estribos: o menor de 200 mm, a menor dimensão da seção e 24·φℓ para CA-25 ou 12·φℓ para
    /// CA-50 (18.4.3). Outras categorias usam 12·φℓ.
    /// </summary>
    public static double MaxStirrupSpacing(double minDimension, double longitudinalDiameter, double fyk = 500_000) =>
        Math.Min(Math.Min(0.200, minDimension), (fyk == 250_000 ? 24 : 12) * longitudinalDiameter);
}
