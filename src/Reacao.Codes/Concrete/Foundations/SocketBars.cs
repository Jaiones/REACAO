using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>
/// Barras do colarinho do cálice (El Debs, Concreto pré-moldado, 2000, Fig. 4.83 e 4.90): quadros horizontais aos pares, um junto à face de fora e
/// outro junto à de dentro, e barras verticais nos cantos e ao longo das paredes. Medidas em m.
/// </summary>
/// <param name="TopPairs">Pares de quadros no terço de cima do embutimento.</param>
/// <param name="LowPairs">Pares de quadros abaixo dele.</param>
/// <param name="MainPerCorner">Barras verticais principais em cada canto.</param>
/// <param name="WallBars">Barras verticais entre os cantos em cada parede, somadas as duas faces.</param>
public sealed record SocketBars(double TopDiameter, int TopPairs, double TopSpacing, double LowDiameter, int LowPairs, double LowSpacing,
    double MainDiameter, int MainPerCorner, double WallDiameter, int WallBars, double WallSpacing)
{
    /// <summary>Maior distância entre estribos e entre barras verticais ao longo da parede (20 cm, dentro dos 15 a 30 da Fig. 4.90).</summary>
    private const double MaxSpacing = 0.20;

    private static double Area(double phi) => Math.PI * phi * phi / 4;

    /// <summary>
    /// Arranjo de menor aço que cobre <paramref name="r"/>; nulo quando não cabe na parede, com o cobrimento dado por fora e 1 cm a
    /// menos por dentro (NBR 9062, 7.7.5.6).
    /// </summary>
    public static SocketBars? Of(SocketResult r, double h, double b, double embedment, double wall, double gap, double cover, SocketInterface kind, double? collar = null)
    {
        ArgumentNullException.ThrowIfNull(r);
        var height = collar ?? embedment;
        var (zone, rest) = (embedment / 3, height - embedment / 3);
        if (rest <= 0)
            return null;
        // Na parede: quadro e barra vertical em cada face, com 2 cm livres entre as duas barras.
        bool Fits(double ring, double bar) => 2 * cover - 0.01 + 2 * (ring + bar) + Math.Max(0.02, bar) <= wall + 1e-9;

        // Pares de quadros numa altura: cada par põe dois ramos em cada parede.
        (double Phi, int Pairs, double Spacing)? Rings(double area, double length, double least) =>
            new[] { 0.0063, 0.008, 0.010, 0.0125, 0.016 }.Where(p => p >= least - 1e-9).Select(p => (Phi: p, Pairs: Math.Max((int)Math.Ceiling(area / (2 * Area(p)) - 1e-9), (int)Math.Ceiling(length / MaxSpacing - 1e-9))))
                .Select(c => (c.Phi, c.Pairs, Spacing: length / c.Pairs)).Where(c => c.Spacing >= c.Phi + Math.Max(0.03, c.Phi)).OrderBy(c => c.Pairs * c.Phi * c.Phi).ThenBy(c => c.Pairs)
                .Select(c => ((double, int, double)?)c).FirstOrDefault();

        if (Rings(r.HorizontalSteel, zone - cover, 0.008) is not var (top, topPairs, topSpacing) || Rings(r.HorizontalStirrups, rest, 0.0063) is not var (low, lowPairs, lowSpacing))
            return null;
        // Com chaves a armadura vertical é da parede transversal inteira: os dois cantos dela e as barras entre eles.
        var keyed = kind == SocketInterface.Keyed;
        var corner = keyed ? r.VerticalSteel / 2 : r.VerticalSteel;
        var main = (from phi in new[] { 0.010, 0.0125, 0.016, 0.020, 0.025 }
                    where Fits(top, phi)
                    let n = Math.Max(3, (int)Math.Ceiling(corner / Area(phi) - 1e-9))
                    where n <= 4 // as quatro posições do cruzamento das paredes
                    orderby n * phi * phi, n
                    select new { phi, n }).FirstOrDefault();
        if (main is null)
            return null;
        // Entre os cantos, nas quatro paredes: o vão livre é o de dentro do cálice, o mais comprido deles.
        var inner = Math.Max(h, b) + 2 * gap;
        var perFace = Math.Max(1, (int)Math.Ceiling(inner / MaxSpacing - 1e-9) - 1);
        var wallBar = new[] { 0.0063, 0.008, 0.010, 0.0125 }.Select(p => (Phi: p, PerFace: Math.Max(perFace, (int)Math.Ceiling(r.VerticalStirrups / (2 * Area(p)) - 1e-9))))
            .Where(c => inner / (c.PerFace + 1) >= 0.07).OrderBy(c => c.PerFace * c.Phi * c.Phi).ThenBy(c => c.PerFace).Select(c => ((double Phi, int PerFace)?)c).FirstOrDefault();
        return wallBar is not { } w ? null
            : new(top, topPairs, topSpacing, low, lowPairs, lowSpacing, main.phi, main.n, w.Phi, 2 * w.PerFace, inner / (w.PerFace + 1));
    }

    /// <summary>Ancoragem das barras principais dentro da fundação, com gancho e boa aderência (NBR 6118, 9.4.2.5).</summary>
    public double MainAnchorage(SocketResult r, ConcreteDesignParameters concrete, SocketInterface kind) =>
        Anchorage.Necessary(MainDiameter, concrete, kind == SocketInterface.Keyed ? r.VerticalSteel / 2 : r.VerticalSteel, MainPerCorner * Area(MainDiameter), AnchorageEnd.Hook);
}
