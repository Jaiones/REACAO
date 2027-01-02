using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Placa de base de pilar tubular (m): placa <paramref name="Length"/> × <paramref name="Width"/> × <paramref name="Plate"/>
/// centrada no tubo, quatro chumbadores a <paramref name="Edge"/> das bordas, filete em volta do tubo e concreto de
/// f_ck <paramref name="Fck"/> (kN/m²). <paramref name="Length"/> vai na direção h do tubo (z local).
/// <paramref name="SupportArea"/> é A_2 de NBR 8800 6.6.5 (m²), a maior área do bloco homotética à placa; zero quando o
/// bloco não é conhecido, e então A_2 = A_1, sem ganho.
/// </summary>
public sealed record TubeBaseLayout(double Length, double Width, double Plate, double Anchor, double Edge, double WeldLeg, double Fck, double SupportArea = 0)
{
    /// <summary>
    /// A_2 do bloco a × b centrado na placa (m²): a maior área homotética à placa que cabe no bloco. Sem saber o giro do
    /// bloco, vale o menor dos dois alinhamentos; nunca menos que a área da placa.
    /// </summary>
    public static double HomotheticArea(double length, double width, double a, double b)
    {
        var k = Math.Min(Math.Min(a / length, b / width), Math.Min(b / length, a / width));
        return Math.Max(1, k * k) * length * width;
    }
}

/// <summary>Esforços da base: maior compressão, maior tração (positivas) e maior cortante resultante (kN).</summary>
/// <param name="Moments">Força axial (tração positiva) e momentos na base, por combinação; nulo ou vazio na base articulada.</param>
public sealed record BaseForces(string Combination, double Compression, double Tension, double Shear, IReadOnlyList<BaseMoment>? Moments = null);

/// <summary>Força axial (kN, tração positiva) e momentos (kN·m) em torno dos eixos locais y e z do pilar na base.</summary>
public sealed record BaseMoment(string Combination, double N, double My, double Mz);

/// <summary>
/// Base de pilar tubular (CHS ou RHS) pelo método da área efetiva do SCI P358 (2014) cap. 7, verificações 1 a
/// 4 (exemplos 3 e 4 do item 7), com as resistências da NBR 8800:2024: concreto pela pressão de contato (6.6.5, sem
/// contar o bloco: A₂ = A₁), espessura mínima com γ_a1, filete (6.2.5) e chumbadores à tração e ao corte (6.3.3). A
/// tração (arrancamento) vai toda para os chumbadores, passa à placa por flexão (<see cref="UpliftThickness"/>) e ao tubo
/// pelo filete; a ancoragem no concreto fica de fora. O momento da base engastada entra como força axial equivalente
/// (<see cref="Equivalent"/>).
/// </summary>
public static class TubeBaseDesign
{
    private const string Prefix = "ligacao.base-tubo";
    private const string AnchorSteel = "ASTM A36";

    /// <summary>
    /// Aba c da área efetiva em volta da parede (P358 7, verificação 2): sem sobreposição, CHS A = π·(d − t)·(t + 2c) e RHS
    /// A = P·(t + 2c), P = 2·(h + b − 2t); se c passar da metade do vão interno, a área fica cheia: CHS π·(d/2 + c)², RHS
    /// (h + 2c)·(b + 2c).
    /// </summary>
    public static double Outstand(BraceSection s, double area)
    {
        ArgumentNullException.ThrowIfNull(s);
        var t = s.Thickness;
        if (s.Shape == BraceShape.CircularTube)
        {
            var c = (area / (Math.PI * (s.Width - t)) - t) / 2;
            return c <= (s.Width - 2 * t) / 2 ? c : Math.Sqrt(area / Math.PI) - s.Width / 2;
        }

        var (h, b) = (s.Width, s.Depth);
        var open = (area / (2 * (h + b - 2 * t)) - t) / 2;
        if (open <= (Math.Min(h, b) - 2 * t) / 2)
        {
            return open;
        }

        // 4c² + 2(h + b)c + hb − A = 0
        var p = h + b;
        return (-2 * p + Math.Sqrt(4 * p * p - 16 * (h * b - area))) / 8;
    }

    /// <summary>Espessura mínima da placa (P358 7, verificação 3): c·√(3·f_jd·γ/f_y).</summary>
    public static double MinThickness(double c, double fjd, double fy, double gamma) => c * Math.Sqrt(3 * fjd * gamma / fy);

    /// <summary>
    /// Espessura mínima da placa no arrancamento, t = √(4·M·γ_a1/(b·f_y)), a maior de duas linhas de flexão, sem efeito de
    /// alavanca nos chumbadores:
    /// <list type="bullet">
    /// <item>reta de borda a borda, como no caso T1 da NBR 8800 6.7.2.2 (base de perfil I), com os dois chumbadores do lado
    /// e a linha a 0,95·h do tubo retangular ou 0,80·d do circular;</item>
    /// <item>tangente ao tubo em frente a cada chumbador (a placa dobra no canto), com a carga dele espraiada a 45° até a
    /// linha, sem passar da borda da placa nem da faixa do chumbador vizinho.</item>
    /// </list>
    /// </summary>
    /// <param name="tension">Arrancamento total na base (kN), dividido pelos quatro chumbadores.</param>
    public static double UpliftThickness(BraceSection s, TubeBaseLayout l, double tension, double fy, double gamma)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        var each = tension / 4;
        var round = s.Shape == BraceShape.CircularTube;
        var (h, b) = round ? (s.Width, s.Width) : (s.Width, s.Depth);
        var (z, y) = (l.Length / 2 - l.Edge, l.Width / 2 - l.Edge);
        var line = round ? 0.80 : 0.95;
        double Thickness(double moment, double width) => Math.Sqrt(4 * moment * gamma / (width * fy));
        var straight = Math.Max(Thickness(2 * each * Math.Max(z - line * h / 2, 0), l.Width), Thickness(2 * each * Math.Max(y - line * b / 2, 0), l.Length));

        // Do ponto do tubo mais perto do chumbador até ele: distância e direção (nz, ny).
        var (dz, dy) = round ? (z, y) : (Math.Max(z - h / 2, 0), Math.Max(y - b / 2, 0));
        var norm = Math.Sqrt(dz * dz + dy * dy);
        var lever = round ? norm - s.Width / 2 : norm;
        if (lever <= 0)
        {
            return straight;
        }

        var (nz, ny) = (dz / norm, dy / norm);
        var (footZ, footY) = (z - lever * nz, y - lever * ny);
        // Ao longo da linha, até a borda da placa de um lado e do outro.
        double ToEdge(double uz, double uy) => Math.Min(uz > 1e-9 ? (l.Length / 2 - footZ) / uz : double.MaxValue, uy > 1e-9 ? (l.Width / 2 - footY) / uy : double.MaxValue);
        var reach = Math.Min(lever, round ? s.Width / 2 : Math.Min(h, b) / Math.Sqrt(2));
        var width = Math.Min(reach, ToEdge(-ny, nz)) + Math.Min(reach, ToEdge(ny, -nz));
        return Math.Max(straight, Thickness(each * lever, width));
    }

    /// <summary>
    /// Forças axiais equivalentes a N e aos momentos de uma combinação (N e M em módulo, tração positiva):
    /// <list type="bullet">
    /// <item>concreto e solda: a tensão na fibra extrema da parede fina, σ·A = N ± M·(A/W), no contorno inteiro; no tubo
    /// circular A/W = 4/d e no retangular A/W = 2·(h + b)/(h²/3 + b·h);</item>
    /// <item>chumbadores: quatro vezes a força do mais tracionado. Com e ≤ a/2 as duas linhas puxam (N/4 + M/(2a), a =
    /// distância entre as linhas); acima disso, o equilíbrio em torno da linha de flexão do lado comprimido
    /// (0,95·h ou 0,80·d, a mesma de <see cref="UpliftThickness"/>), com braço (a + 0,95·h)/2. A compressão alivia uma vez
    /// só quando há momento nos dois eixos.</item>
    /// </list>
    /// </summary>
    public static (double Compression, double Anchors, double Weld) Equivalent(BraceSection s, TubeBaseLayout l, double n, double my, double mz)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        var round = s.Shape == BraceShape.CircularTube;
        var (h, b) = round ? (s.Width, s.Width) : (s.Width, s.Depth);
        var (m, k) = (Math.Abs(my), Math.Abs(mz));
        double Ratio(double along, double across) => 2 * (along + across) / (along * along / 3 + along * across);
        var bending = round ? 4 / h * Math.Sqrt(m * m + k * k) : m * Ratio(h, b) + k * Ratio(b, h);
        var (az, ay) = (l.Length - 2 * l.Edge, l.Width - 2 * l.Edge);
        var (cz, cy) = round ? (0.80 * h, 0.80 * b) : (0.95 * h, 0.95 * b);
        var (sz, sy) = (cz / (2 * (az + cz)), cy / (2 * (ay + cy)));
        var pry = m / (az + cz) + k / (ay + cy) + n * (n < 0 ? Math.Min(sz, sy) : Math.Max(sz, sy));
        var both = n > 0 ? n / 4 + m / (2 * az) + k / (2 * ay) : 0;
        return (Math.Max(bending - n, 0), 4 * Math.Max(Math.Max(pry, both), 0), Math.Max(bending + n, 0));
    }

    /// <summary>Verifica a base com a reação de cada combinação, inclusive os momentos da base engastada.</summary>
    public static CalcStep Check(BraceSection s, TubeBaseLayout l, BaseForces f, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(f);
        if (f.Moments is not { Count: > 0 } moments)
        {
            return Check(s, l, f.Compression, f.Tension, f.Shear, id);
        }

        var all = moments.Select(x => (M: x, E: Equivalent(s, l, x.N, x.My, x.Mz))).ToList();
        var compression = all.MaxBy(x => x.E.Compression);
        var anchors = all.MaxBy(x => x.E.Anchors);
        var weld = all.Max(x => x.E.Weld);
        var governing = (anchors.E.Anchors > 0 ? anchors : compression).M;
        return Check(s, l, Math.Max(f.Compression, compression.E.Compression), Math.Max(f.Tension, anchors.E.Anchors), f.Shear, id, Math.Max(f.Tension, weld), new CalcStep
        {
            Id = Prefix + ".momento",
            Title = "Momento na base: forças axiais equivalentes",
            Formula = "concreto e solda: |N| + M·A/W; chumbadores: 4·[M/(a + h_c) + N·h_c/(2·(a + h_c))], ou N + 2·M/a com as duas linhas tracionadas",
            Symbols = new[]
            {
                new TrailSymbol("N", governing.N, "kN", $"tração positiva, {governing.Combination}"),
                new TrailSymbol("M_y", governing.My, "kN·m", governing.Combination), new TrailSymbol("M_z", governing.Mz, "kN·m", governing.Combination),
                new TrailSymbol("C_eq", compression.E.Compression, "kN", $"compressão equivalente, {compression.M.Combination}"),
                new TrailSymbol("T_eq", anchors.E.Anchors, "kN", $"tração equivalente nos quatro chumbadores, {anchors.M.Combination}"),
                new TrailSymbol("T_solda", weld, "kN", "tração equivalente na solda"),
            },
            Value = anchors.E.Anchors,
            Unit = "kN",
        });
    }

    /// <summary>Verifica a base para os esforços dados.</summary>
    public static CalcStep Check(BraceSection s, TubeBaseLayout l, double compression, double tension, double shear, int id = 0) =>
        Check(s, l, compression, tension, shear, id, tension, null);

    private static CalcStep Check(BraceSection s, TubeBaseLayout l, double compression, double tension, double shear, int id, double weldTension, CalcStep? moment)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (!s.Tube)
        {
            throw new ArgumentException("A base de tubo é só para CHS ou RHS.");
        }

        var plate = ConnectionMaterials.Steel(BracingDesign.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: placa de base de tubo" };
        var books = new[] { new BookReference("sci-p358", "item 7, exemplos 3 e 4") };

        if (moment is not null)
        {
            root.Add(moment);
        }

        // 1. Área necessária pela pressão de contato do concreto.
        var a1 = l.Length * l.Width;
        var bearing = Nbr8800Connections.ConcreteBearing(l.Fck, a1, Math.Max(a1, l.SupportArea));
        root.Add(bearing.Trail);
        var fjd = bearing.Resistance;
        var required = Math.Max(compression, 1e-6) / fjd;
        var c = Outstand(s, required);
        var (h, b) = s.Shape == BraceShape.CircularTube ? (s.Width, s.Width) : (s.Width, s.Depth);
        var fits = Math.Max((h + 2 * c) / l.Length, (b + 2 * c) / l.Width);
        root.Add(new CalcStep
        {
            Id = Prefix + ".area-efetiva",
            Title = "Área efetiva em volta do tubo",
            Formula = s.Shape == BraceShape.CircularTube ? "A_ef = π·(d − t)·(t + 2c) = N_Sd/σ_c,Rd" : "A_ef = 2·(h + b − 2t)·(t + 2c) = N_Sd/σ_c,Rd",
            Symbols = new[] { new TrailSymbol("A_ef", required, "m²", "área necessária"), new TrailSymbol("c", c, "m", "aba em volta da parede") },
            Value = c,
            Unit = "m",
            Books = books,
            Comment = "A área efetiva precisa caber na placa.",
            Verdict = new TrailVerdict(fits <= 1, fits),
        });

        // 3. Espessura da placa.
        var tmin = MinThickness(c, fjd, plate.Fy, Nbr8800.GammaA1);
        root.Add(new CalcStep
        {
            Id = Prefix + ".espessura",
            Title = "Espessura da placa",
            Formula = "t_p ≥ c·√(3·σ_c,Rd·γ_a1/f_y)",
            Symbols = new[] { new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel) },
            Value = tmin,
            Unit = "m",
            Books = books,
            Verdict = new TrailVerdict(l.Plate >= tmin - 1e-9, tmin / l.Plate),
        });

        if (tension > 0)
        {
            var uplift = UpliftThickness(s, l, tension, plate.Fy, Nbr8800.GammaA1);
            root.Add(new CalcStep
            {
                Id = Prefix + ".espessura-arrancamento",
                Title = "Espessura da placa no arrancamento",
                Formula = "t_p ≥ √(4·M_Sd·γ_a1/(b·f_y)), a maior entre a linha reta (caso T1) e a tangente ao tubo em cada chumbador (45°)",
                Symbols = new[] { new TrailSymbol("T_Sd", tension, "kN", "arrancamento nos quatro chumbadores"), new TrailSymbol("t_p", l.Plate, "m", "placa"), new TrailSymbol("f_y", plate.Fy, "kN/m²", BracingDesign.Steel) },
                Value = uplift,
                Unit = "m",
                Norm = Nbr8800.Ref("6.7.2.2"),
                Verdict = new TrailVerdict(l.Plate >= uplift - 1e-9, uplift / l.Plate),
            });
        }

        // 4. Solda: a cortante num quarto do contorno de cada lado (CHS) ou nos dois lados b (RHS), como no P358.
        var weld = s.Shape == BraceShape.CircularTube ? 2 * Math.PI * s.Width / 4 : 2 * (b - 2 * l.WeldLeg);
        // O arrancamento se reparte no contorno todo; no trecho da cortante, a resultante dos dois.
        var perimeter = s.Shape == BraceShape.CircularTube ? Math.PI * s.Width : 2 * (h + b);
        var pull = weldTension * weld / perimeter;
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, weld, BracingDesign.Fw, force: Math.Sqrt(shear * shear + pull * pull)).Trail
            .Titled(weldTension > 0 ? "Solda do tubo na placa, à cortante e ao arrancamento" : "Solda do tubo na placa, à cortante"));

        // Chumbadores: tração dividida pelos quatro; cortante também.
        var rod = BoltMaterial.Rod(ConnectionMaterials.Steel(AnchorSteel));
        var pulled = Nbr8800Connections.BoltTension(l.Anchor, rod, anchorRod: true, force: tension / 4);
        var sheared = Nbr8800Connections.BoltShear(l.Anchor, rod, force: shear / 4);
        root.Add(pulled.Trail.Titled("Chumbador à tração"));
        if (tension / 4 > 1e-6)
            root.Add(ConnectionChecks.ConePending(tension / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        root.Add(ConnectionChecks.AnchorShear(sheared.Trail, shear / 4, l.Length - 2 * l.Edge, l.Width - 2 * l.Edge, l.Anchor));
        if (tension > 0 && shear > 0)
        {
            root.Add(Nbr8800Connections.BoltInteraction(tension / 4, pulled.Resistance, shear / 4, sheared.Resistance).Titled("Chumbador à tração e ao corte"));
        }

        return Parts.Close(root);
    }

    /// <summary>
    /// Escada: placa com 100 a 250 mm além do tubo de cada lado, espessura de 12,5 a 50 mm e chumbadores de 16 a 32 mm,
    /// nessa ordem de prioridade (primeiro a espessura, depois o chumbador, por último o tamanho da placa).
    /// </summary>
    /// <param name="weldLeg">Perna do filete do tubo na placa.</param>
    public static IEnumerable<TubeBaseLayout> Ladder(BraceSection s, double fck = 25e3, double weldLeg = 0.006)
    {
        ArgumentNullException.ThrowIfNull(s);
        var (h, b) = s.Shape == BraceShape.CircularTube ? (s.Width, s.Width) : (s.Width, s.Depth);
        foreach (var margin in new[] { 0.10, 0.15, 0.20, 0.25 })
        {
            double Round(double x) => Math.Ceiling(x / 0.05 - 1e-9) * 0.05;
            foreach (var d in new[] { 0.016, 0.019, 0.022, 0.025, 0.032 })
            {
                foreach (var t in new[] { 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375, 0.0445, 0.050 })
                {
                    yield return new TubeBaseLayout(Round(h + 2 * margin), Round(b + 2 * margin), t, d, Math.Max(0.05, 2 * d), weldLeg, fck);
                }
            }
        }
    }

    /// <summary>
    /// O primeiro degrau que passa, com filete de 6 mm e, se nenhum passar, de 8 a 16 mm; se nem assim, o de menor
    /// aproveitamento.
    /// </summary>
    public static TubeBaseLayout Size(BraceSection s, BaseForces f)
    {
        ArgumentNullException.ThrowIfNull(f);
        TubeBaseLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in new[] { 0.006, 0.008, 0.010, 0.012, 0.014, 0.016 }.SelectMany(leg => Ladder(s, weldLeg: leg)))
        {
            var v = Check(s, l, f).Verdict!;
            if (v.Ok)
            {
                return l;
            }

            if (v.Utilization < lowest)
            {
                (best, lowest) = (l, v.Utilization);
            }
        }

        return best!;
    }

    /// <summary>
    /// Os esforços que a placa de base de <paramref name="column"/> passa ao apoio: a soma das forças de todas as barras do
    /// nó (a diagonal presa no pé do pilar entra), no eixo do pilar e na perpendicular, e os momentos do apoio engastado, nas
    /// combinações últimas.
    /// </summary>
    public static BaseForces AtSupport(StructuralModel model, IDesignForces forces, Member column, int node)
    {
        var (name, max) = ("", -1.0);
        double compression = 0, tension = 0, shear = 0;
        var moments = new List<BaseMoment>();
        foreach (var e in ConnectionForces.AtSupport(model, forces, column, node))
        {
            var (n, v) = (e.Forces.N, Math.Sqrt(e.Forces.Vy * e.Forces.Vy + e.Forces.Vz * e.Forces.Vz));
            (compression, tension, shear) = (Math.Max(compression, -n), Math.Max(tension, n), Math.Max(shear, v));
            if (Math.Abs(e.Forces.My) + Math.Abs(e.Forces.Mz) > 1e-6)
            {
                moments.Add(new BaseMoment(e.Combination, n, e.Forces.My, e.Forces.Mz));
            }

            if (Math.Abs(n) + v > max)
            {
                (name, max) = (e.Combination, Math.Abs(n) + v);
            }
        }

        return new BaseForces(name, compression, tension, shear, moments);
    }

    /// <summary>Maior compressão, tração e cortante resultante na ponta do pilar no nó, nas combinações últimas.</summary>
    public static BaseForces Governing(IDesignForces forces, Member column, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(column);
        var (name, max) = ("", -1.0);
        double compression = 0, tension = 0, shear = 0;
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(column.Id, c.Name);
            if (s.Count == 0)
            {
                continue;
            }

            var f = column.Start.Id == node ? s[0] : s[^1];
            var v = Math.Sqrt(f.Vy * f.Vy + f.Vz * f.Vz);
            (compression, tension, shear) = (Math.Max(compression, -f.N), Math.Max(tension, f.N), Math.Max(shear, v));
            if (Math.Abs(f.N) + v > max)
            {
                (name, max) = (c.Name, Math.Abs(f.N) + v);
            }
        }

        return new BaseForces(name, compression, tension, shear);
    }
}
