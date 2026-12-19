using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Verificação montada da ligação com duas cantoneiras de alma (roteiro 8.2a, ADR 0160), só à força cortante, sobre as
/// verificações por componente de <see cref="Nbr8800Connections"/> (ADR 0055).
/// <list type="bullet">
/// <item>Lado da viga: os parafusos atravessam as duas cantoneiras e a alma (dois planos de corte). Cada cantoneira
/// leva V/2 com a excentricidade e₂, do apoio à linha dos parafusos; a força no parafuso sai do método elástico
/// (cortante igual em todos, momento proporcional à distância ao centro do grupo), como em Pfeil, 8. ed., 9.10.2.</item>
/// <item>Lado do apoio: cada parafuso leva V/(2n), em corte simples, sem a excentricidade.</item>
/// </list>
/// Furos-padrão. O rasgamento é medido na direção da cortante.
/// </summary>
public static class DoubleAngleDesign
{
    /// <summary>
    /// Verifica a ligação para a reação de cálculo <paramref name="shear"/> (kN). Devolve a trilha: um passo por
    /// verificação, com o veredito; o passo raiz traz o maior aproveitamento.
    /// </summary>
    /// <param name="c">A ligação.</param>
    /// <param name="beamWeb">Espessura da alma da viga apoiada (m).</param>
    /// <param name="beamSteel">Aço da viga (nome do catálogo).</param>
    /// <param name="support">Espessura da parte do apoio onde as cantoneiras se parafusam (m).</param>
    /// <param name="supportSteel">Aço do apoio (nome do catálogo).</param>
    /// <param name="shear">V_Sd (kN).</param>
    public static CalcStep Check(DoubleAngleConnection c, double beamWeb, string beamSteel, double support, string supportSteel, double shear)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!(beamWeb > 0) || !(support > 0) || !(shear >= 0))
        {
            throw new ArgumentException("Espessuras precisam ser positivas e a cortante não pode ser negativa.");
        }

        var a = c.Angles;
        var angle = ConnectionMaterials.Steel(a.Steel);
        var root = new CalcStep { Id = "ligacao.cantoneiras", Title = $"Ligação {c.Id}: duas cantoneiras de alma" };

        // Lado da viga.
        var b = c.BeamBolts;
        var boltB = ConnectionMaterials.Bolt(b.Grade);
        var e2 = a.LegOnBeam - b.EndDistance - (b.Columns - 1) * b.Gauge / 2;
        var perPlane = EccentricBoltForce(b, shear / 2, e2);
        var side = root.Add(new CalcStep { Id = "ligacao.cantoneiras.viga", Title = "Lado da viga" });
        side.Add(Bolts(b, e2, shear, perPlane));
        side.Add(Nbr8800Connections.BoltShear(b.Diameter, boltB, b.ThreadsInShearPlane, planes: 1, force: perPlane).Trail
            .Titled("Parafuso, por plano de corte"));
        Spacing(side, b, a.Thickness);
        side.Add(Bearing(b, a.Thickness, angle, perPlane, "Pressão de contato na cantoneira", edge: true));
        side.Add(Bearing(b, beamWeb, ConnectionMaterials.Steel(beamSteel), 2 * perPlane, "Pressão de contato na alma da viga", edge: false));
        Leg(side, a, b, angle, shear / 2, e2, "aba na viga");

        // Lado do apoio.
        var s = c.SupportBolts;
        var boltS = ConnectionMaterials.Bolt(s.Grade);
        var each = shear / (2 * s.Count);
        side = root.Add(new CalcStep { Id = "ligacao.cantoneiras.apoio", Title = "Lado do apoio" });
        side.Add(Nbr8800Connections.BoltShear(s.Diameter, boltS, s.ThreadsInShearPlane, planes: 1, force: each).Trail
            .Titled("Parafuso, corte simples"));
        Spacing(side, s, a.Thickness);
        side.Add(Bearing(s, a.Thickness, angle, each, "Pressão de contato na cantoneira", edge: true));
        side.Add(Bearing(s, support, ConnectionMaterials.Steel(supportSteel), each, "Pressão de contato no apoio", edge: false));
        Leg(side, a, s, angle, shear / 2, 0, "aba no apoio");

        var worst = root.All().Select(x => x.Verdict).OfType<TrailVerdict>().ToList();
        root.Verdict = new TrailVerdict(worst.All(v => v.Ok), worst.Count == 0 ? 0 : worst.Max(v => v.Utilization));
        return root;
    }

    /// <summary>
    /// Maior força num parafuso do grupo de uma cantoneira, pelo método elástico: <paramref name="force"/> dividida
    /// igualmente, mais o momento force·e com a força proporcional à distância ao centro do grupo.
    /// </summary>
    internal static double EccentricBoltForce(BoltGroup g, double force, double eccentricity)
    {
        var bolts = Positions(g).ToList();
        var polar = bolts.Sum(p => p.X * p.X + p.Y * p.Y);
        var moment = force * eccentricity;
        return bolts.Max(p =>
        {
            var fx = polar > 0 ? moment * p.Y / polar : 0;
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

    private static CalcStep Bolts(BoltGroup b, double e2, double shear, double perPlane) => new()
    {
        Id = "ligacao.cantoneiras.forca-parafuso",
        Title = "Força no parafuso mais solicitado, por plano",
        Formula = "F = √[(V/(2n))² + (V/2·e₂·y_máx/Σr²)²]",
        Symbols = new[]
        {
            new TrailSymbol("V", shear, "kN", "cortante de cálculo"),
            new TrailSymbol("n", b.Count, "", "parafusos em cada cantoneira"),
            new TrailSymbol("e₂", e2, "m", "do apoio ao centro do grupo"),
        },
        Value = perPlane,
        Unit = "kN",
        Books = new[] { new BookReference("pfeil-2009", "problema resolvido 9.10.2") },
        Comment = "Método elástico: a cortante se divide igualmente e o momento gira o grupo em torno do centro.",
    };

    private static void Spacing(CalcStep side, BoltGroup g, double thickness)
    {
        var minS = Nbr8800Connections.MinSpacing(g.Diameter);
        var minE = Nbr8800Connections.MinEdgeDistance(g.Diameter);
        var maxE = Nbr8800Connections.MaxEdgeDistance(thickness);
        if (g.Rows > 1)
        {
            side.Add(Geometry("espacamento", "Espaçamento entre furos", "s ≥ 2,7·d_b", g.Pitch, minS, true, "6.3.9"));
        }

        side.Add(Geometry("borda", "Distância do furo à borda", "e ≥ e_mín (Tabela 16)", Math.Min(g.EdgeDistance, g.EndDistance), minE, true, "6.3.11"));
        side.Add(Geometry("borda-max", "Distância máxima à borda", "e ≤ min(12·t; 150 mm)", Math.Max(g.EdgeDistance, g.EndDistance), maxE, false, "6.3.12"));
    }

    private static CalcStep Geometry(string id, string title, string formula, double value, double limit, bool minimum, string item) => new()
    {
        Id = "ligacao.cantoneiras." + id,
        Title = title,
        Formula = formula,
        Symbols = new[] { new TrailSymbol(minimum ? "mínimo" : "máximo", limit, "m", "limite") },
        Value = value,
        Unit = "m",
        Norm = Nbr8800.Ref(item),
        Verdict = new TrailVerdict(minimum ? value >= limit - 1e-9 : value <= limit + 1e-9, minimum ? limit / value : value / limit),
    };

    /// <summary>Pressão de contato e rasgamento por furo, com ℓ_f na direção da cortante.</summary>
    private static CalcStep Bearing(BoltGroup g, double thickness, Codes.Nbr.SteelGrade steel, double force, string title, bool edge)
    {
        var hole = Nbr8800Connections.Hole(g.Diameter, HoleKind.Standard).Width;
        var clear = g.Rows > 1 ? g.Pitch - hole : double.PositiveInfinity;
        if (edge || g.Rows == 1)
        {
            clear = Math.Min(clear, g.EdgeDistance - hole / 2);
        }

        return Nbr8800Connections.Bearing(clear, g.Diameter, thickness, steel, force: force).Trail.Titled(title);
    }

    /// <summary>Aba da cantoneira: cisalhamento (bruto e líquido), colapso por rasgamento e flexão na seção líquida.</summary>
    private static void Leg(CalcStep side, AngleCleat a, BoltGroup g, Codes.Nbr.SteelGrade steel, double force, double e, string name)
    {
        var t = a.Thickness;
        var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(g.Diameter, HoleKind.Standard).Width);
        var gross = a.Length * t;
        var net = (a.Length - g.Rows * hole) * t;
        side.Add(Nbr8800Connections.ElementShear(gross, net, steel, force).Trail.Titled($"Cisalhamento da {name}"));

        // Rasgamento: da borda de cima até o furo de baixo (o grupo fica a EdgeDistance da borda de baixo), e da coluna
        // externa à borda livre da aba.
        var top = a.Length - g.EdgeDistance;
        var gv = top * t;
        var nv = (top - (g.Rows - 0.5) * hole) * t;
        var nt = (g.EndDistance + (g.Columns - 1) * g.Gauge - (g.Columns - 0.5) * hole) * t;
        side.Add(Nbr8800Connections.BlockShear(gv, nv, nt, steel, uniformTension: g.Columns == 1, force: force).Trail
            .Titled($"Colapso por rasgamento da {name}"));

        if (e > 0)
        {
            var inertia = t * Math.Pow(a.Length, 3) / 12;
            for (var i = 0; i < g.Rows; i++)
            {
                var y = (i - (g.Rows - 1) / 2.0) * g.Pitch;
                inertia -= hole * t * y * y + t * Math.Pow(hole, 3) / 12;
            }

            var modulus = inertia / (a.Length / 2);
            var moment = force * e;
            var rd = modulus * steel.Fy / Nbr8800.GammaA1;
            side.Add(new CalcStep
            {
                Id = "ligacao.cantoneiras.flexao",
                Title = $"Flexão da {name} na seção líquida",
                Formula = "M_Rd = W_n·f_y/γ_a1, W_n da seção da aba descontados os furos",
                Symbols = new[]
                {
                    new TrailSymbol("W_n", modulus, "m³", "módulo elástico líquido"),
                    new TrailSymbol("M_Sd", moment, "kN·m", "V/2·e₂"),
                },
                Value = rd,
                Unit = "kN·m",
                Books = new[] { new BookReference("pfeil-2009", "item 3.3.8 e problema resolvido 9.10.2") },
                Verdict = new TrailVerdict(moment <= rd, moment / rd),
            });
        }
    }

    private static CalcStep Titled(this CalcStep step, string title)
    {
        step.Title = title;
        return step;
    }
}
