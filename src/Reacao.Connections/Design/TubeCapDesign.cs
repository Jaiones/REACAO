using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Chapa de topo entre um pilar tubular que termina no nó e o montante tubular que segue em linha com seção diferente (m):
/// chapa quadrada <paramref name="Width"/> × <paramref name="Plate"/> e filetes em volta do pilar e do montante.
/// </summary>
public sealed record TubeCapLayout(double Width, double Plate, double ColumnWeld, double PostWeld);

/// <summary>
/// Montante sobre pilar mais baixo (montante de ponta de tesoura): a compressão passa por contato pela chapa; a tração e a
/// cortante vão pelos filetes (NBR 8800, 6.2.5) e a tração rasga a chapa em volta do montante, pelo cisalhamento do
/// elemento de ligação (6.5.5). A flexão da chapa sob tração fica de fora: a chapa não é menor que a parede mais grossa.
/// </summary>
public static class TubeCapDesign
{
    /// <summary>
    /// Filete em volta da seção na chapa: π·d no tubo circular; no perfil I, as mesas por fora e por dentro e a alma dos
    /// dois lados; na cantoneira, as bordas das duas abas (2L: as duas); nos demais, o retângulo envolvente.
    /// </summary>
    internal static double Perimeter(BraceSection s) => s.Shape switch
    {
        BraceShape.CircularTube => Math.PI * s.Width,
        BraceShape.ISection => 2 * s.Depth + 2 * (s.Depth - s.Thickness) + 2 * (s.Width - 2 * s.Flange),
        BraceShape.Angle => 2 * (s.Width + s.Depth),
        BraceShape.DoubleAngle => 4 * (s.Width + s.Depth),
        _ => 2 * (s.Width + s.Depth),
    };

    /// <summary>Verifica a chapa de topo para a maior tração e a maior cortante no montante (kN).</summary>
    public static CalcStep Check(BraceSection column, BraceSection post, TubeCapLayout l, double tension, double shear, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(l);
        var root = new CalcStep { Id = "ligacao.chapa-topo-tubo", Title = $"Ligação {id}: montante sobre chapa de topo do pilar" };
        var force = Math.Sqrt(tension * tension + shear * shear);
        root.Add(Nbr8800Connections.FilletWeld(l.ColumnWeld, Perimeter(column), BracingDesign.Fw, force: force).Trail.Titled("Solda do pilar na chapa"));
        root.Add(Nbr8800Connections.FilletWeld(l.PostWeld, Perimeter(post), BracingDesign.Fw, force: force).Trail.Titled("Solda do montante na chapa"));
        var ring = l.Plate * Perimeter(post);
        root.Add(Nbr8800Connections.ElementShear(ring, ring, ConnectionMaterials.Steel(BracingDesign.Steel), force: tension).Trail.Titled("Chapa rasgada em volta do montante"));
        var thick = Math.Max(Math.Max(column.Thickness, column.Flange), post.Thickness);
        root.Add(new CalcStep
        {
            Id = "ligacao.chapa-topo-tubo.espessura",
            Title = "Espessura da chapa",
            Formula = "t_p ≥ máx(t_pilar, t_montante)",
            Value = thick,
            Unit = "m",
            Comment = "Regra prática no lugar da flexão da chapa sob tração.",
            Verdict = new TrailVerdict(l.Plate >= thick - 1e-9, thick / l.Plate),
        });
        return Parts.Close(root);
    }

    /// <summary>
    /// Escada: chapa 15 mm além do maior perfil de cada lado, de 12,5 a 25 mm, e filetes de 5 a 8 mm; o primeiro que passa.
    /// Rente ao pilar, o filete de fora não tinha onde apoiar (só a borda da chapa no prolongamento da parede).
    /// </summary>
    public static TubeCapLayout Size(BraceSection column, BraceSection post, double tension, double shear)
    {
        var width = Math.Max(Math.Max(column.Width, column.Depth), Math.Max(post.Width, post.Depth)) + 0.030;
        var ladder = (from t in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025 }
                      from a in new[] { 0.005, 0.006, 0.008 }
                      select new TubeCapLayout(width, t, a, a)).ToList();
        return ladder.FirstOrDefault(l => Check(column, post, l, tension, shear).Verdict!.Ok) ?? ladder[^1];
    }
}
