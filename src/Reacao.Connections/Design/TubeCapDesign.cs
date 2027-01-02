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
/// Montante sobre pilar mais baixo (montante de ponta de tesoura): a tração e a cortante vão pelos filetes (NBR 8800,
/// 6.2.5) e a tração rasga a chapa em volta do montante, pelo cisalhamento do elemento de ligação (6.5.5). A tração e a
/// compressão passam da parede do montante à do pilar pela flexão da chapa (<see cref="TransferResistance"/>).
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

    private sealed record Wall(double X1, double Y1, double X2, double Y2, double Thickness, int Group)
    {
        public double Length => double.Hypot(X2 - X1, Y2 - Y1);
    }

    /// <summary>Paredes da seção pela linha média, com a origem no centroide (o tubo circular vira um polígono de 72 lados).</summary>
    private static List<Wall> Walls(BraceSection s, bool turned)
    {
        var (w, d, t) = (s.Width, s.Depth, s.Thickness);
        List<Wall> walls;
        switch (s.Shape)
        {
            case BraceShape.CircularTube:
                var radius = (w - t) / 2;
                (double X, double Y) At(int k) => (radius * Math.Cos(k * Math.PI / 36), radius * Math.Sin(k * Math.PI / 36));
                walls = [.. Enumerable.Range(0, 72).Select(k => new Wall(At(k).X, At(k).Y, At(k + 1).X, At(k + 1).Y, t, 0))];
                break;
            case BraceShape.ISection:
                var (y, tf) = ((w - s.Flange) / 2, s.Flange);
                walls = [new(-d / 2, y, d / 2, y, tf, 0), new(-d / 2, -y, d / 2, -y, tf, 1), new(0, -y, 0, y, t, 2)];
                break;
            case BraceShape.Angle or BraceShape.DoubleAngle:
                var (x0, e) = (s.Shape == BraceShape.Angle ? -s.Eccentricity + t / 2 : 0, -s.Eccentricity + t / 2);
                walls = [new(x0, e, x0, e + w - t / 2, s.Shape == BraceShape.Angle ? t : 2 * t, 0), new(x0, e, x0 + d - t / 2, e, t, 1)];
                if (s.Shape == BraceShape.DoubleAngle)
                    walls.Add(new(0, e, -(d - t / 2), e, t, 1));
                break;
            default:
                var (a, b) = ((d - t) / 2, (w - t) / 2);
                walls = [new(-a, -b, a, -b, t, 0), new(a, -b, a, b, t, 1), new(a, b, -a, b, t, 2), new(-a, b, -a, -b, t, 3)];
                break;
        }

        return turned ? [.. walls.Select(v => v with { X1 = -v.Y1, Y1 = v.X1, X2 = -v.Y2, Y2 = v.X2 })] : walls;
    }

    /// <summary>
    /// Força que a chapa leva das paredes do montante às do pilar (kN), pelo método estático das faixas: cada trecho da parede
    /// do montante vai à parede mais próxima do pilar por uma faixa engastada nas duas, q = t_p²·f_y/(2·m) com m a distância
    /// livre entre elas (duas rótulas plásticas, M_pl = t_p²·f_y/4), até 0,6·t_p·f_y e o escoamento da parede; cada parede do
    /// pilar recebe até o escoamento no comprimento carregado mais 2,5·t_p de cada lado (o espraiamento de 1:2,5 de 5.7.3).
    /// Vale o pior entre o montante alinhado e girado de 90°. f_y da chapa em tudo, a favor da segurança.
    /// </summary>
    public static double TransferResistance(BraceSection column, BraceSection post, double plate)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(post);
        var fy = ConnectionMaterials.Steel(BracingDesign.Steel).Fy;
        var support = Walls(column, false);
        double Total(bool turned)
        {
            var received = new Dictionary<int, (double Force, double From, double To, double Run)>();
            foreach (var w in Walls(post, turned))
            {
                var n = Math.Max(1, (int)Math.Ceiling(w.Length / 0.0025));
                var ds = w.Length / n;
                for (var i = 0; i < n; i++)
                {
                    var (x, y) = (w.X1 + (w.X2 - w.X1) * (i + 0.5) / n, w.Y1 + (w.Y2 - w.Y1) * (i + 0.5) / n);
                    var (gap, along, group) = support.Select(c =>
                    {
                        var (ux, uy) = ((c.X2 - c.X1) / c.Length, (c.Y2 - c.Y1) / c.Length);
                        var at = Math.Clamp((x - c.X1) * ux + (y - c.Y1) * uy, 0, c.Length);
                        return (Gap: double.Hypot(x - c.X1 - at * ux, y - c.Y1 - at * uy) - (c.Thickness + w.Thickness) / 2, Along: at, c.Group);
                    }).MinBy(c => c.Gap);
                    var q = w.Thickness * fy;
                    if (gap > 1e-6)
                        q = Math.Min(q, Math.Min(0.6 * plate * fy, plate * plate * fy / (2 * gap)));
                    var old = received.GetValueOrDefault(group, (0, double.MaxValue, double.MinValue, 0));
                    received[group] = (old.Force + q * ds, Math.Min(old.From, along), Math.Max(old.To, along), old.Run + ds);
                }
            }

            return received.Sum(g =>
            {
                var walls = support.Where(c => c.Group == g.Key).ToList();
                var loaded = Math.Min(walls.Sum(c => c.Length), (walls.Count > 1 ? g.Value.Run : g.Value.To - g.Value.From) + 5 * plate);
                return Math.Min(g.Value.Force, loaded * walls[0].Thickness * fy);
            });
        }

        return Math.Min(Total(false), Total(true)) / Nbr8800.GammaA1;
    }

    /// <summary>Verifica a chapa de topo para a maior tração, a maior compressão e a maior cortante no montante (kN).</summary>
    public static CalcStep Check(BraceSection column, BraceSection post, TubeCapLayout l, double tension, double compression, double shear, int id = 0)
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
            Comment = "Regra prática.",
            Verdict = new TrailVerdict(l.Plate >= thick - 1e-9, thick / l.Plate),
        });
        var (axial, transfer) = (Math.Max(tension, compression), TransferResistance(column, post, l.Plate));
        root.Add(new CalcStep
        {
            Id = "ligacao.chapa-topo-tubo.flexao",
            Title = "Flexão da chapa entre as paredes do montante e do pilar",
            Formula = "N_Rd = Σ min(t_p²·f_y/(2·m); 0,6·t_p·f_y; t_w·f_y)·Δs/γ_a1, até o escoamento da parede do pilar",
            Symbols = [new("N_Sd", axial, "kN", "maior entre a tração e a compressão do montante"), new("t_p", l.Plate, "m", "espessura da chapa")],
            Value = transfer,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.7.3"),
            Comment = "Faixas engastadas da parede do montante à parede mais próxima do pilar, à distância livre m (análise plástica, limite inferior); carga espraiada a 1:2,5 na parede do pilar.",
            Verdict = new TrailVerdict(axial <= transfer, axial / transfer),
        });
        return Parts.Close(root);
    }

    /// <summary>
    /// Escada: chapa 15 mm além do maior perfil de cada lado, de 12,5 a 25 mm, e filetes de 5 a 8 mm; o primeiro que passa.
    /// Rente ao pilar, o filete de fora não tinha onde apoiar (só a borda da chapa no prolongamento da parede).
    /// </summary>
    public static TubeCapLayout Size(BraceSection column, BraceSection post, double tension, double compression, double shear)
    {
        var width = Math.Max(Math.Max(column.Width, column.Depth), Math.Max(post.Width, post.Depth)) + 0.030;
        var ladder = (from t in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025 }
                      from a in new[] { 0.005, 0.006, 0.008 }
                      select new TubeCapLayout(width, t, a, a)).ToList();
        return ladder.FirstOrDefault(l => Check(column, post, l, tension, compression, shear).Verdict!.Ok) ?? ladder[^1];
    }
}
