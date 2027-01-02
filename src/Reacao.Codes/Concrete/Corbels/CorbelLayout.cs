using Reacao.Codes.Concrete.Detailing;

namespace Reacao.Codes.Concrete.Corbels;

/// <summary>
/// Arranjo das barras do consolo ou do dente Gerber e as medidas que ele pede (ABNT NBR 9062:2017, 7.3.3, 7.3.6 e 7.3.7;
/// no dente Gerber, por 7.4.4.1 e 7.4.5). Medidas em m e m².
/// </summary>
/// <param name="Diameter">φ do tirante, em alças horizontais.</param>
/// <param name="Count">Barras do tirante (duas por alça).</param>
/// <param name="Spacing">Distância entre eixos das barras do tirante em planta.</param>
/// <param name="EffectiveDepth">Altura útil do arranjo, com as camadas dele.</param>
/// <param name="EdgeDistance">a2 mínimo, da face de fora do aparelho de apoio à ponta do consolo (7.3.3.4).</param>
/// <param name="Length">Comprimento mínimo do consolo: a + ℓp/2 + a2.</param>
/// <param name="TipHeight">h1 mínimo, altura da face externa (7.3.3.1).</param>
/// <param name="StitchDiameter">φ dos estribos horizontais de dois ramos da costura.</param>
/// <param name="StitchCount">Estribos da costura, em 2/3·d junto ao tirante.</param>
/// <param name="VerticalSteel">Estribos verticais construtivos: 0,15 % de b·h (7.3.7.2).</param>
public sealed record CorbelLayout(double Diameter, int Count, int Layers, double Spacing, double EffectiveDepth, double EdgeDistance,
    double Length, double TipHeight, double StitchDiameter, int StitchCount, double VerticalSteel)
{
    private static readonly double[] TieDiameters = [0.010, 0.0125, 0.016, 0.020, 0.025];
    private static readonly double[] StitchDiameters = [0.005, 0.0063, 0.008, 0.010, 0.0125, 0.016];

    /// <summary>
    /// Comprimento de ancoragem do tirante em má aderência (7.3.5.5 e 7.4.4.2): no pilar, a partir da face; na viga do dente, a
    /// partir de (dvig − d) depois do primeiro estribo de suspensão.
    /// </summary>
    /// <param name="hook">Gancho com 3 φ de cobrimento ao lado dele (NBR 6118, 9.4.2.5).</param>
    public double TieAnchorage(CorbelResult result, ConcreteDesignParameters concrete, bool hook) =>
        Anchorage.Necessary(Diameter, concrete, result.TieSteel, Count * Area(Diameter), hook ? AnchorageEnd.Hook : AnchorageEnd.Straight, goodBond: false);

    /// <summary>Quanto os estribos horizontais do dente entram na viga: 1,5 vez o comprimento de ancoragem (7.4.5.1).</summary>
    public double StitchPenetration(ConcreteDesignParameters concrete) => 1.5 * Anchorage.Basic(StitchDiameter, concrete, goodBond: false);

    private static double Area(double phi) => Math.PI * phi * phi / 4;

    /// <summary>
    /// Arranjo de menor aço: tirante em alças horizontais, com φ até 1/8 da menor dimensão e 25 mm, espaçamento até 15 φ ou d
    /// (7.3.3.6) e todas as barras no quinto da altura junto à borda tracionada (7.3.3.11), em até duas camadas, por dentro de
    /// um estribo vertical de 6,3 mm; costura com φ até 1/15 da menor dimensão e a cada 10 cm ou a, no máximo (7.3.3.12).
    /// Nulo se nada cabe na largura.
    /// shortcut: só o tirante em alças horizontais; a barra transversal soldada (7.3.3.7) aceita φ maior e a2 menor.
    /// </summary>
    /// <param name="a">Distância da carga à face do apoio, m.</param>
    /// <param name="anchor">Concreto e comprimento que o pilar tem para ancorar o tirante com gancho: vale o arranjo de menor aço que cabe nele, com até três alças a mais; se nenhum cabe, o de menor aço.</param>
    public static CorbelLayout? Of(CorbelResult result, double a, double b, double h, double d, double bearing, double cover,
        (ConcreteDesignParameters Concrete, double Room)? anchor = null)
    {
        const double stirrup = 0.0063;
        var side = Math.Min(b, h);
        var tie = (from phi in TieDiameters
                   where phi <= Math.Min(side / 8, 0.025) + 1e-9
                   from layers in new[] { 1, 2 }
                   from more in Enumerable.Range(0, anchor is null ? 1 : 4)
                   let loops = Math.Max(1, (int)Math.Ceiling(result.TieSteel / (2 * layers * Area(phi)) - 1e-9)) + more
                   let gap = Math.Max(0.02, phi)
                   let perLayer = 2 * loops
                   let pitch = (b - 2 * (cover + stirrup) - phi) / (perLayer - 1)
                   where pitch >= phi + gap - 1e-9 && pitch <= Math.Min(15 * phi, d) + 1e-9
                   let depth = cover + stirrup + layers * phi + (layers - 1) * gap
                   where depth <= h / 5 + 1e-9
                   let held = anchor is not { } at || Anchorage.Necessary(phi, at.Concrete, result.TieSteel, perLayer * layers * Area(phi), AnchorageEnd.Hook, goodBond: false) <= at.Room + 1e-9
                   orderby held ? 0 : 1, held ? 0 : more, perLayer * layers * phi * phi, layers, phi
                   select new { phi, layers, count = perLayer * layers, pitch, own = h - (cover + stirrup + depth) / 2 }).FirstOrDefault();
        var zone = 2 * d / 3;
        var stitch = (from phi in StitchDiameters
                      where phi <= side / 15 + 1e-9
                      let n = Math.Max((int)Math.Ceiling(result.Stitching / (2 * Area(phi)) - 1e-9), (int)Math.Ceiling(zone / Math.Min(0.10, a) - 1e-9))
                      where zone / n >= phi + 0.02
                      orderby n * phi * phi, n
                      select new { phi, n }).FirstOrDefault();
        if (tie is null || stitch is null)
            return null;
        var edge = cover + (tie.phi < 0.020 - 1e-9 ? 3.5 : 5) * tie.phi;
        return new(tie.phi, tie.count, tie.layers, tie.pitch, tie.own, edge, a + bearing / 2 + edge, Math.Max(0, h / 2 - edge), stitch.phi, stitch.n, 0.0015 * b * h);
    }
}
