using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Terça formada a frio (U, U enrijecido, Z ou Z enrijecido) pelo perfil de catálogo (m).</summary>
/// <param name="Depth">Altura da alma, b_w.</param>
/// <param name="Thickness">Espessura, t.</param>
/// <param name="Eccentricity">Da face externa da alma ao centroide, na normal da alma.</param>
public sealed record PurlinSection(double Depth, double Thickness, double Eccentricity);

/// <summary>
/// Chapa de apoio (cleat) soldada na mesa superior da tesoura ou viga, com a alma da terça parafusada nela (m).
/// </summary>
/// <param name="Bolts">Parafusos por terça, numa linha vertical.</param>
/// <param name="Diameter">Diâmetro do parafuso.</param>
/// <param name="Pitch">Espaçamento vertical dos parafusos.</param>
/// <param name="EndDistance">Do furo à ponta da terça e do furo à borda da chapa, ao longo da terça.</param>
/// <param name="Cleat">Espessura da chapa de apoio.</param>
/// <param name="WeldLeg">Perna dos filetes da chapa na mesa (um de cada lado).</param>
public sealed record PurlinLayout(int Bolts, double Diameter, double Pitch, double EndDistance, double Cleat, double WeldLeg)
{
    /// <summary>Folga da ponta da terça ao eixo do apoio.</summary>
    public const double Gap = 0.010;

    /// <summary>Largura da chapa ao longo da terça: cobre as duas terças que chegam ao apoio.</summary>
    public double Width => 2 * (Gap + 2 * EndDistance);

    /// <summary>Altura do centro dos parafusos acima da mesa: meia altura da alma.</summary>
    public static double BoltHeight(PurlinSection s) => s.Depth / 2;

    /// <summary>Altura da chapa: até a borda acima do último parafuso.</summary>
    public double Height(PurlinSection s) => BoltHeight(s) + (Bolts - 1) * Pitch / 2 + EndDistance;
}

/// <summary>
/// Ligação da terça na chapa de apoio (ADR 0165, grupo 7 da lista do Revit). Parafusos e alma da terça pela NBR
/// 14762:2010 (item 10.3) até 4,75 mm, senão pela NBR 8800:2024 (6.3); chapa e solda pela NBR 8800.
/// </summary>
public static class PurlinDesign
{
    private const string Prefix = "ligacao.terca";

    /// <summary>Parafuso comum, como nas terças.</summary>
    public const string Grade = "ASTM A307";

    /// <summary>Aço da chapa de apoio.</summary>
    public const string Steel = "ASTM A36";

    /// <summary>A seção da terça pelo perfil de catálogo; nula fora de U, U enrijecido, Z e Z enrijecido formados a frio.</summary>
    public static PurlinSection? Section(Member m)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (m.Section.Profile is not { } reference
            || ProfileCatalogs.All.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var p))
        {
            return null;
        }

        double D(string n) => p.Dimensions.TryGetValue(n, out var v) ? v / 1000 : double.NaN;
        var (d, t) = (D("bw"), D("t"));
        var bf = double.IsNaN(D("bf")) ? D("bfs") : D("bf");
        return p.Shape switch
        {
            // shortcut: centroide do U sem os enrijecedores de borda; somar D quando o desenho da chapa pedir precisão.
            ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel =>
                new(d, t, (d * t * t / 2 + 2 * (bf - t) * t * (t + (bf - t) / 2)) / (d * t + 2 * (bf - t) * t)),
            ProfileShape.ColdFormedZ or ProfileShape.ColdFormedLippedZ => new(d, t, t / 2),
            _ => null,
        };
    }

    /// <summary>
    /// Verifica a ligação de uma terça para os esforços na ponta (kN): normal <paramref name="n"/>, cortante no plano
    /// da alma <paramref name="vWeb"/> e cortante perpendicular à alma <paramref name="vLat"/> (valores absolutos).
    /// Parafusos: cortante resultante de N e V_alma dividida igualmente, tração V_lat/n (sem alavanca). Chapa:
    /// flexão fora do plano por V_lat na altura dos parafusos. Solda: dois filetes ao longo da chapa, com o binário
    /// do momento entre eles (braço igual à espessura da chapa).
    /// </summary>
    public static CalcStep Check(PurlinSection s, PurlinLayout l, string purlinSteel, double n, double vWeb, double vLat, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (l.Bolts < 1 || !(l.Diameter > 0) || !(l.EndDistance > 0) || !(l.Cleat > 0) || !(l.WeldLeg > 0) || (l.Bolts > 1 && !(l.Pitch > 0)))
        {
            throw new ArgumentException("Ligação da terça com medida inválida.");
        }

        (n, vWeb, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(vLat));
        var steel = ConnectionMaterials.Steel(purlinSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var bolt = ConnectionMaterials.Bolt(Grade);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: terça na chapa de apoio" };
        var shear = Math.Sqrt(n * n + vWeb * vWeb) / l.Bolts;
        var tension = vLat / l.Bolts;

        // Parafusos e alma da terça.
        if (s.Thickness <= 0.00475 + 1e-12)
        {
            var vRd = Nbr14762Connections.BoltShear(l.Diameter, bolt.Fub, true, 1, shear);
            root.Add(vRd.Trail.Titled("Parafuso ao corte (NBR 14762)"));
            if (tension > 0)
            {
                var tRd = Nbr14762Connections.BoltTension(l.Diameter, bolt.Fub, tension);
                root.Add(tRd.Trail.Titled("Parafuso à tração (NBR 14762)"));
                root.Add(Nbr14762Connections.BoltInteraction(tension, tRd.Resistance, shear, vRd.Resistance, structuralBolt: false));
            }

            root.Add(Nbr14762Connections.Bearing(l.Diameter, s.Thickness, steel, shear).Trail.Titled("Esmagamento da alma da terça"));
            root.Add(Nbr14762Connections.TearOut(s.Thickness, l.EndDistance, steel, n / l.Bolts).Trail.Titled("Rasgamento da alma até a ponta da terça"));
        }
        else
        {
            var vRd = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1, force: shear);
            root.Add(vRd.Trail.Titled("Parafuso ao corte"));
            if (tension > 0)
            {
                var tRd = Nbr8800Connections.BoltTension(l.Diameter, bolt, force: tension);
                root.Add(tRd.Trail.Titled("Parafuso à tração"));
                root.Add(Nbr8800Connections.BoltInteraction(tension, tRd.Resistance, shear, vRd.Resistance));
            }

            var std = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            root.Add(Nbr8800Connections.Bearing(l.EndDistance - std / 2, l.Diameter, s.Thickness, steel, force: shear).Trail.Titled("Pressão de contato na alma da terça"));
        }

        var hole = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        root.Add(Nbr8800Connections.Bearing(l.EndDistance - hole / 2, l.Diameter, l.Cleat, plate, force: shear).Trail.Titled("Pressão de contato na chapa de apoio"));

        // Chapa engastada na mesa, fletida fora do plano por V_lat na altura dos parafusos (Z = b·t²/4, γ_a1 = 1,10).
        var m = vLat * PurlinLayout.BoltHeight(s);
        var z = l.Width * l.Cleat * l.Cleat / 4;
        var mRd = z * plate.Fy / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.chapa.flexao",
            Title = "Chapa de apoio à flexão fora do plano",
            Formula = "M_Rd = b·t²/4·f_y/γ_a1",
            Value = mRd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[]
            {
                new TrailSymbol("M_Sd", m, "kN·m", "V_lat × altura dos parafusos"), new TrailSymbol("b", l.Width, "m", "largura da chapa"),
                new TrailSymbol("t", l.Cleat, "m", "espessura da chapa"),
            },
            Verdict = new TrailVerdict(m <= mRd, m / mRd),
        });

        // Solda: dois filetes de comprimento b; o momento vira binário entre eles.
        var cord = Math.Sqrt(Math.Pow(n / 2, 2) + Math.Pow(vWeb / 2 + m / l.Cleat, 2));
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, Nbr8800Connections.FilletEffectiveLength(l.Width, l.WeldLeg), BracingDesign.Fw, force: cord).Trail
            .Titled("Solda da chapa de apoio na mesa, por cordão"));
        return Parts.Close(root);
    }

    /// <summary>Os maiores N, V na alma e V lateral na ponta da terça, nas combinações últimas, e a combinação da maior resultante.</summary>
    public static (string Combination, double N, double VWeb, double VLat) Governing(IDesignForces forces, Member m, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(m);
        var webOnY = m.Section.AxisOnLocalY == SectionAxis.Y;
        var (name, n, web, lat, max) = ("", 0.0, 0.0, 0.0, -1.0);
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(m.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var f = m.Start.Id == node ? s[0] : s[^1];
            var (fw, fl) = webOnY ? (f.Vy, f.Vz) : (f.Vz, f.Vy);
            (n, web, lat) = (Math.Max(n, Math.Abs(f.N)), Math.Max(web, Math.Abs(fw)), Math.Max(lat, Math.Abs(fl)));
            var r = f.N * f.N + fw * fw + fl * fl;
            if (r > max)
            {
                (name, max) = (c.Name, r);
            }
        }

        return (name, n, web, lat);
    }

    /// <summary>
    /// Escada: parafusos de 12 e 16 mm, dois ou três numa linha que caiba em 80 % da alma, chapa de 6,3 a 16 mm e
    /// filete de 5 a 8 mm (acima do mínimo da Tabela 11 para a mesa e a chapa).
    /// </summary>
    public static IEnumerable<PurlinLayout> Ladder(PurlinSection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        foreach (var d in new[] { 0.012, 0.016 })
        {
            var pitch = Math.Ceiling(3 * d / 0.005) * 0.005;
            var end = Math.Ceiling(2 * d / 0.005) * 0.005;
            for (var bolts = 2; bolts <= 3; bolts++)
            {
                if ((bolts - 1) * pitch + 2 * end > 0.8 * s.Depth + 1e-9 && bolts > 2)
                {
                    break;
                }

                foreach (var t in new[] { 0.0063, 0.008, 0.0095, 0.0125, 0.016 })
                {
                    foreach (var leg in new[] { 0.005, 0.006, 0.008 }.Where(x => x >= Nbr8800Connections.MinFilletLeg(t) - 1e-9 && x <= t + 1e-9))
                    {
                        yield return new PurlinLayout(bolts, d, pitch, end, t, leg);
                    }
                }
            }
        }
    }

    /// <summary>O primeiro degrau da escada que passa; se nenhum passar, o de menor aproveitamento.</summary>
    public static PurlinLayout Size(PurlinSection s, string purlinSteel, double n, double vWeb, double vLat)
    {
        PurlinLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in Ladder(s))
        {
            var v = Check(s, l, purlinSteel, n, vWeb, vLat).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best ?? throw new ArgumentException("Escada da terça vazia.");
    }
}
