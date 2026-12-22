using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Verificações por peça comuns às ligações montadas (8.2a): grupo de parafusos excêntrico, espaçamentos, pressão de
/// contato e a chapa (ou aba) parafusada à cortante.
/// </summary>
internal static class Parts
{
    /// <summary>
    /// Maior força num parafuso do grupo, pelo método elástico: <paramref name="force"/> dividida igualmente, mais o
    /// momento force·e com a força proporcional à distância ao centro do grupo (Pfeil, 8. ed., item 3.4.2).
    /// </summary>
    /// <param name="moment">Momento a mais no grupo, somado a force·e (emenda: parcela da alma).</param>
    /// <param name="axial">Força ao longo das colunas, dividida igualmente (emenda: parcela axial da alma).</param>
    internal static double EccentricBoltForce(BoltGroup g, double force, double eccentricity, double moment = 0, double axial = 0)
    {
        var bolts = Positions(g).ToList();
        var polar = bolts.Sum(p => p.X * p.X + p.Y * p.Y);
        moment += force * eccentricity;
        return bolts.Max(p =>
        {
            var fx = Math.Abs(axial) / bolts.Count + (polar > 0 ? Math.Abs(moment * p.Y) / polar : 0);
            var fy = force / bolts.Count + (polar > 0 ? moment * p.X / polar : 0);
            return Math.Sqrt(fx * fx + fy * fy);
        });
    }

    private static IEnumerable<(double X, double Y)> Positions(BoltGroup g)
    {
        for (var i = 0; i < g.Rows; i++)
        {
            for (var j = 0; j < g.Columns; j++)
            {
                yield return ((j - (g.Columns - 1) / 2.0) * g.Gauge, (i - (g.Rows - 1) / 2.0) * g.Pitch);
            }
        }
    }

    internal static void Spacing(CalcStep side, BoltGroup g, double thickness, string prefix)
    {
        var minS = Nbr8800Connections.MinSpacing(g.Diameter);
        var minE = Nbr8800Connections.MinEdgeDistance(g.Diameter);
        var maxE = Nbr8800Connections.MaxEdgeDistance(thickness);
        if (g.Rows > 1)
        {
            side.Add(Geometry(prefix, "espacamento", "Espaçamento entre furos", "s ≥ 2,7·d_b", g.Pitch, minS, true, "6.3.9"));
        }

        if (g.Columns > 1)
        {
            side.Add(Geometry(prefix, "gabarito", "Espaçamento entre colunas de furos", "g ≥ 2,7·d_b", g.Gauge, minS, true, "6.3.9"));
        }

        side.Add(Geometry(prefix, "borda", "Distância do furo à borda", "e ≥ e_mín (Tabela 16)", Math.Min(g.EdgeDistance, g.EndDistance), minE, true, "6.3.11"));
        side.Add(Geometry(prefix, "borda-max", "Distância máxima à borda", "e ≤ min(12·t; 150 mm)", Math.Max(g.EdgeDistance, g.EndDistance), maxE, false, "6.3.12"));
    }

    internal static CalcStep Geometry(string prefix, string id, string title, string formula, double value, double limit, bool minimum, string item) => new()
    {
        Id = prefix + "." + id,
        Title = title,
        Formula = formula,
        Symbols = new[] { new TrailSymbol(minimum ? "mínimo" : "máximo", limit, "m", "limite") },
        Value = value,
        Unit = "m",
        Norm = Nbr8800.Ref(item),
        Verdict = new TrailVerdict(minimum ? value >= limit - 1e-9 : value <= limit + 1e-9, minimum ? limit / value : value / limit),
    };

    /// <summary>Pressão de contato e rasgamento por furo, com ℓ_f na direção da cortante.</summary>
    /// <param name="end">Do centro do furo à ponta da peça na direção da barra (m), quando o momento do grupo empurra o
    /// parafuso para ela (alma da viga na chapa de cisalhamento); infinito, sem essa borda.</param>
    internal static CalcStep Bearing(BoltGroup g, double thickness, Codes.Nbr.SteelGrade steel, double force, string title, bool edge,
        double end = double.PositiveInfinity)
    {
        var hole = Nbr8800Connections.Hole(g.Diameter, HoleKind.Standard).Width;
        var clear = g.Rows > 1 ? g.Pitch - hole : double.PositiveInfinity;
        if (edge || g.Rows == 1)
        {
            clear = Math.Min(clear, g.EdgeDistance - hole / 2);
        }

        clear = Math.Min(clear, end - hole / 2);

        return Nbr8800Connections.Bearing(clear, g.Diameter, thickness, steel, force: force).Trail.Titled(title);
    }

    /// <summary>
    /// Chapa ou aba parafusada de altura <paramref name="length"/>: cisalhamento (bruto e líquido), colapso por
    /// rasgamento (da borda de cima até o furo de baixo e da coluna de furos à borda livre, a EndDistance) e, com
    /// excentricidade, flexão na seção líquida.
    /// </summary>
    internal static void Element(CalcStep side, double length, double t, BoltGroup g, Codes.Nbr.SteelGrade steel, double force, double e, string name, string prefix)
    {
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(g.Diameter, HoleKind.Standard).Width);
        var gross = length * t;
        var net = (length - g.Rows * hole) * t;
        side.Add(Nbr8800Connections.ElementShear(gross, net, steel, force).Trail.Titled($"Cisalhamento da {name}"));

        var top = length - g.EdgeDistance;
        var gv = top * t;
        var nv = (top - (g.Rows - 0.5) * hole) * t;
        var nt = (g.EndDistance + (g.Columns - 1) * g.Gauge - (g.Columns - 0.5) * hole) * t;
        side.Add(Nbr8800Connections.BlockShear(gv, nv, nt, steel, uniformTension: g.Columns == 1, force: force).Trail
            .Titled($"Colapso por rasgamento da {name}"));

        if (e > 0)
        {
            var inertia = t * Math.Pow(length, 3) / 12;
            for (var i = 0; i < g.Rows; i++)
            {
                var y = (i - (g.Rows - 1) / 2.0) * g.Pitch;
                inertia -= hole * t * y * y + t * Math.Pow(hole, 3) / 12;
            }

            var modulus = inertia / (length / 2);
            var moment = force * e;
            var rd = modulus * steel.Fy / Nbr8800.GammaA1;
            side.Add(new CalcStep
            {
                Id = prefix + ".flexao",
                Title = $"Flexão da {name} na seção líquida",
                Formula = "M_Rd = W_n·f_y/γ_a1, W_n da seção descontados os furos",
                Symbols = new[]
                {
                    new TrailSymbol("W_n", modulus, "m³", "módulo elástico líquido"),
                    new TrailSymbol("M_Sd", moment, "kN·m", "força · excentricidade"),
                },
                Value = rd,
                Unit = "kN·m",
                Books = new[] { new BookReference("pfeil-2009", "item 3.3.8 e problema resolvido 9.10.2") },
                Verdict = new TrailVerdict(moment <= rd, moment / rd),
            });
        }
    }

    /// <summary>Põe no passo raiz o veredito do conjunto: atende se todos atendem, com o maior aproveitamento.</summary>
    internal static CalcStep Close(CalcStep root)
    {
        var all = root.All().Select(x => x.Verdict).OfType<TrailVerdict>().ToList();
        root.Verdict = new TrailVerdict(all.All(v => v.Ok), all.Count == 0 ? 0 : all.Max(v => v.Utilization));
        return root;
    }

    internal static CalcStep Titled(this CalcStep step, string title)
    {
        step.Title = title;
        return step;
    }
}
