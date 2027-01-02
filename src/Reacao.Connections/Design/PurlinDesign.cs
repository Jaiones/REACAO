using Reacao.Catalogs.Profiles;
using Reacao.Codes;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Terça formada a frio (U, U enrijecido, Z ou Z enrijecido) ou U laminado, pelo perfil de catálogo (m).</summary>
/// <param name="Depth">Altura da alma, b_w (no laminado, d).</param>
/// <param name="Thickness">Espessura da alma, t (no laminado, t_w).</param>
/// <param name="Eccentricity">Da face externa da alma ao centroide, na normal da alma.</param>
/// <param name="HotRolled">Laminado: a alma vai pela NBR 8800 qualquer que seja a espessura.</param>
public sealed record PurlinSection(double Depth, double Thickness, double Eccentricity, bool HotRolled = false)
{
    /// <summary>Alma verificada pela NBR 14762 (formado a frio até 4,75 mm); senão pela NBR 8800.</summary>
    public bool ThinWall => !HotRolled && Thickness <= 0.00475 + 1e-12;

    /// <summary>Área bruta do perfil (m²); nula quando não se sabe, e a tração na linha dos furos não é verificada.</summary>
    public double? Area { get; init; }
}

/// <summary>
/// Chapa de apoio (cleat) soldada na mesa superior da tesoura ou viga, com a alma da terça parafusada nela (m).
/// </summary>
/// <param name="Bolts">Parafusos por terça, numa linha vertical.</param>
/// <param name="Diameter">Diâmetro do parafuso.</param>
/// <param name="Pitch">Espaçamento vertical dos parafusos.</param>
/// <param name="EndDistance">Do furo à ponta da terça e do furo à borda da chapa, ao longo da terça.</param>
/// <param name="Cleat">Espessura da chapa de apoio.</param>
/// <param name="WeldLeg">Perna dos filetes da chapa na mesa (um de cada lado); sem uso no apoio parafusado.</param>
/// <param name="Seat">Chapa soldada na mesa, ou cantoneira/chapa dobrada parafusada nela.</param>
/// <param name="Leg">Aba deitada da cantoneira ou da chapa dobrada, da face de trás da aba em pé à borda (m).</param>
public sealed record PurlinLayout(int Bolts, double Diameter, double Pitch, double EndDistance, double Cleat, double WeldLeg,
    PurlinSeat Seat = PurlinSeat.Welded, double Leg = 0)
{
    /// <summary>Cantoneira ou chapa dobrada parafusada na mesa (dois parafusos numa linha ao longo da terça).</summary>
    public bool BoltedSeat => Seat is PurlinSeat.Angle or PurlinSeat.Folded;

    /// <summary>Tê soldado na mesa: a alma é a chapa de apoio, a mesa (largura 2·Leg) é soldada pelas duas bordas.</summary>
    public bool Tee => Seat == PurlinSeat.Tee;

    /// <summary>Do centro dos parafusos da mesa à face da aba em pé: meia aba livre.</summary>
    public double SeatGauge => (Leg - Cleat) / 2;

    /// <summary>Folga da ponta da terça ao eixo do apoio.</summary>
    public const double Gap = 0.010;

    /// <summary>Colunas de parafusos ao longo da terça (1 ou mais), a <see cref="Gauge"/> uma da outra.</summary>
    public int Columns { get; init; } = 1;

    /// <summary>Distância entre as colunas de parafusos (m); zero com uma coluna.</summary>
    public double Gauge { get; init; }

    /// <summary>Do eixo do apoio ao centro dos parafusos de uma terça.</summary>
    public double Lever => Gap + EndDistance + (Columns - 1) * Gauge / 2;

    /// <summary>Largura da chapa ao longo da terça: cobre as duas terças que chegam ao apoio.</summary>
    public double Width => 2 * (Gap + 2 * EndDistance + (Columns - 1) * Gauge);

    /// <summary>Altura do centro dos parafusos acima da mesa: meia altura da alma.</summary>
    public static double BoltHeight(PurlinSection s) => s.Depth / 2;

    /// <summary>Altura da chapa: até a borda acima do último parafuso; soldada, a alma inteira.</summary>
    public double Height(PurlinSection s) => Welded ? s.Depth : BoltHeight(s) + (Bolts - 1) * Pitch / 2 + EndDistance;

    /// <summary>Terça soldada na chapa (sem parafusos): filete na ponta da alma, com perna igual à espessura da terça.</summary>
    public bool Welded => Bolts == 0;

    /// <summary>Comprimento do filete na ponta da alma da terça soldada: a parte plana da alma.</summary>
    public static double WebWeld(PurlinSection s) => s.Depth - 2 * s.Thickness;
}

/// <summary>Como a chapa de apoio da terça se prende na mesa da tesoura ou da viga.</summary>
public enum PurlinSeat
{
    /// <summary>Chapa soldada na mesa ("Single purlin plate" do Revit).</summary>
    Welded,

    /// <summary>Cantoneira parafusada na mesa ("Single purlin angle").</summary>
    Angle,

    /// <summary>Chapa dobrada em L parafusada na mesa ("Single purlin folded plate").</summary>
    Folded,

    /// <summary>
    /// Tê soldado na mesa ("Single purlin tee"): a alma do tê recebe a terça e a mesa do tê, de largura 2·Leg ao longo da
    /// tesoura, é soldada na mesa da tesoura pelas duas bordas. A captura do Revit não mostra parafusos na mesa (leitura).
    /// </summary>
    Tee,
}

/// <summary>
/// Emenda de terça por chapa na alma, parafusada dos dois lados (m): em cada terça, <paramref name="Rows"/> linhas
/// verticais por duas colunas.
/// </summary>
/// <param name="Rows">Parafusos em cada coluna (na altura).</param>
/// <param name="Diameter">Diâmetro do parafuso.</param>
/// <param name="Pitch">Espaçamento vertical e entre as duas colunas.</param>
/// <param name="EndDistance">Do furo à ponta da terça e à borda da chapa.</param>
/// <param name="Plate">Espessura da chapa de emenda.</param>
public sealed record PurlinSpliceLayout(int Rows, double Diameter, double Pitch, double EndDistance, double Plate)
{
    /// <summary>Altura da chapa.</summary>
    public double Height => (Rows - 1) * Pitch + 2 * EndDistance;

    /// <summary>Comprimento da chapa: cobre as duas terças.</summary>
    public double Length => 2 * (PurlinLayout.Gap + 2 * EndDistance + Pitch);

    /// <summary>Do centro da emenda ao centro do grupo de uma terça.</summary>
    public double Lever => PurlinLayout.Gap + EndDistance + Pitch / 2;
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
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var p))
        {
            return null;
        }

        double D(string n) => p.Dimensions.TryGetValue(n, out var v) ? v / 1000 : double.NaN;
        var (d, t) = (D("bw"), D("t"));
        var bf = double.IsNaN(D("bf")) ? D("bfs") : D("bf");
        PurlinSection? found = p.Shape switch
        {
            // shortcut: centroide do U sem os enrijecedores de borda; somar D quando o desenho da chapa pedir precisão.
            ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel =>
                new(d, t, (d * t * t / 2 + 2 * (bf - t) * t * (t + (bf - t) / 2)) / (d * t + 2 * (bf - t) * t)),
            ProfileShape.ColdFormedZ or ProfileShape.ColdFormedLippedZ => new(d, t, t / 2),
            // U laminado: alma e abas como retângulos (t_f médio), sem os raios.
            ProfileShape.TaperedFlangeChannel when (D("d"), D("tw"), D("tf")) is var (h, tw, tf) =>
                new(h, tw, (h * tw * tw / 2 + 2 * (bf - tw) * tf * (tw + (bf - tw) / 2)) / (h * tw + 2 * (bf - tw) * tf), true),
            _ => null,
        };
        return found is null ? null : found with { Area = m.Section.Area };
    }

    /// <summary>
    /// Furos da terça na chapa de apoio, para a área líquida da tração (NBR 14762:2010, 9.6.2). Uma coluna: todos os parafusos
    /// numa seção transversal, chapa equivalente; duas ou mais: ℓ_c entre a primeira e a última, com só a alma ligada.
    /// </summary>
    public static NetSectionData Net(PurlinSection s, int rows, int columns, double diameter, double pitch, double gauge)
    {
        ArgumentNullException.ThrowIfNull(s);
        var hole = Nbr14762Connections.Hole(diameter, HoleKind.Standard).Width;
        NetChain[] chains = [new(Enumerable.Repeat(s.Thickness, rows).ToList(), [])];
        return columns > 1
            ? new NetSectionData(hole, chains, (columns - 1) * gauge, s.Eccentricity) { BoltDiameter = diameter }
            : new NetSectionData(hole, chains) { BoltDiameter = diameter, Gauge = rows > 1 ? pitch : null };
    }

    /// <summary>
    /// Verifica a ligação de uma terça para os esforços na ponta (kN): normal <paramref name="n"/>, cortante no plano
    /// da alma <paramref name="vWeb"/> e cortante perpendicular à alma <paramref name="vLat"/> (valores absolutos).
    /// Parafusos: cortante resultante de N e V_alma dividida igualmente, tração V_lat/n (sem alavanca). Chapa:
    /// flexão fora do plano por V_lat na altura dos parafusos. Solda: dois filetes ao longo da chapa, com o binário
    /// do momento entre eles (braço igual à espessura da chapa).
    /// </summary>
    /// <param name="seat">Largura do apoio sob a chapa, ao longo da terça (mesa estreita do banzo U ou da cantoneira): a solda e
    /// a seção engastada da chapa ficam só nela.</param>
    /// <param name="tension">Maior tração na ponta da terça (kN), para a ruptura dela na linha dos furos.</param>
    public static CalcStep Check(PurlinSection s, PurlinLayout l, ConnectionSteel purlinSteel, double n, double vWeb, double vLat, int id = 0, double seat = double.PositiveInfinity,
        double tension = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (l.Bolts < 0 || (!l.Welded && !(l.Diameter > 0)) || !(l.EndDistance > 0) || !(l.Cleat > 0) || (!l.BoltedSeat && !(l.WeldLeg > 0)) || (l.BoltedSeat && (l.Welded || !(l.Leg > 2 * l.Cleat))) || (l.Tee && !(l.Leg > l.Cleat)) || (l.Bolts > 1 && !(l.Pitch > 0)) || l.Columns < 1 || (l.Columns > 1 && !(l.Gauge > 0)))
        {
            throw new ArgumentException("Ligação da terça com medida inválida.");
        }

        (n, vWeb, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(vLat));
        var steel = ConnectionMaterials.Steel(purlinSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var bolt = ConnectionMaterials.Bolt(Grade);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {id}: terça na chapa de apoio" };
        // Terça soldada: filete na ponta da alma com a resultante (conservador: como solicitação paralela, 10.2.3-a).
        if (l.Welded)
        {
            var f = Math.Sqrt(n * n + vWeb * vWeb + vLat * vLat);
            var lw = PurlinLayout.WebWeld(s);
            root.Add((s.ThinWall
                    ? Nbr14762Connections.FilletWeld(lw, s.Thickness, steel, BracingDesign.Fw, s.Thickness, true, f)
                    : Nbr8800Connections.FilletWeld(s.Thickness, lw, BracingDesign.Fw, force: f)).Trail
                .Titled("Solda da terça na chapa de apoio"));
        }

        var count = l.Bolts * l.Columns;
        var shear = l.Welded ? 0 : Math.Sqrt(n * n + vWeb * vWeb) / count;
        var pull = l.Welded ? 0 : vLat / count;
        // Mais de uma coluna: o grupo resiste ao momento da cortante até o eixo do apoio, pelo método elástico.
        if (l.Columns > 1)
        {
            double Squares(int k, double step) => step * step * k * (k * k - 1) / 12.0;
            var ip = l.Columns * Squares(l.Bolts, l.Pitch) + l.Bolts * Squares(l.Columns, l.Gauge);
            var mt = vWeb * l.Lever;
            var (x, y) = ((l.Columns - 1) * l.Gauge / 2, (l.Bolts - 1) * l.Pitch / 2);
            shear = Math.Sqrt(Math.Pow(n / count + mt * y / ip, 2) + Math.Pow(vWeb / count + mt * x / ip, 2));
            root.Add(new CalcStep
            {
                Id = $"{Prefix}.grupo",
                Title = "Força no parafuso mais solicitado (método elástico)",
                Formula = "F = √[(N/n + V·e·y/I_p)² + (V/n + V·e·x/I_p)²]",
                Value = shear,
                Unit = "kN",
                Symbols = new[]
                {
                    new TrailSymbol("e", l.Lever, "m", "eixo do apoio ao centro dos parafusos"), new TrailSymbol("I_p", ip, "m²", "Σ(x² + y²)"), new TrailSymbol("n", count, "", "parafusos da terça"),
                },
            });
        }

        // Parafusos e alma da terça.
        if (!l.Welded && s.ThinWall)
        {
            var vRd = Nbr14762Connections.BoltShear(l.Diameter, bolt.Fub, true, 1, shear);
            root.Add(vRd.Trail.Titled("Parafuso ao corte (NBR 14762)"));
            if (pull > 0)
            {
                var tRd = Nbr14762Connections.BoltTension(l.Diameter, bolt.Fub, pull);
                root.Add(tRd.Trail.Titled("Parafuso à tração (NBR 14762)"));
                root.Add(Nbr14762Connections.BoltInteraction(pull, tRd.Resistance, shear, vRd.Resistance, structuralBolt: false));
            }

            root.Add(Nbr14762Connections.Bearing(l.Diameter, s.Thickness, steel, shear).Trail.Titled("Esmagamento da alma da terça"));
            root.Add(Nbr14762Connections.TearOut(s.Thickness, l.EndDistance, steel, n / count).Trail.Titled("Rasgamento da alma até a ponta da terça"));
            if (tension > 0 && s.Area is { } area)
            {
                var (an, ct) = Net(s, l.Bolts, l.Columns, l.Diameter, l.Pitch, l.Gauge).ColdFormed(area, s.Thickness, false);
                // C_t nulo (colunas perto demais para a excentricidade da alma): sem resistência pela linha dos furos.
                root.Add(Nbr14762Members.Tension(area, an, an, Math.Max(ct, 1e-6), steel, tension).Titled("Terça tracionada na linha dos furos"));
            }
        }
        else if (!l.Welded)
        {
            var vRd = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1, force: shear);
            root.Add(vRd.Trail.Titled("Parafuso ao corte"));
            if (pull > 0)
            {
                var tRd = Nbr8800Connections.BoltTension(l.Diameter, bolt, force: pull);
                root.Add(tRd.Trail.Titled("Parafuso à tração"));
                root.Add(Nbr8800Connections.BoltInteraction(pull, tRd.Resistance, shear, vRd.Resistance));
            }

            var std = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            root.Add(Nbr8800Connections.Bearing(l.EndDistance - std / 2, l.Diameter, s.Thickness, steel, force: shear).Trail.Titled("Pressão de contato na alma da terça"));
        }

        if (!l.Welded)
        {
            var hole = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            root.Add(Nbr8800Connections.Bearing(l.EndDistance - hole / 2, l.Diameter, l.Cleat, plate, force: shear).Trail.Titled("Pressão de contato na chapa de apoio"));
        }

        // Chapa engastada na mesa, fletida fora do plano por V_lat na altura dos parafusos (Z = b·t²/4, γ_a1 = 1,10).
        var m = vLat * PurlinLayout.BoltHeight(s);
        var b = Math.Min(l.Width, seat);
        var z = b * l.Cleat * l.Cleat / 4;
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
                new TrailSymbol("M_Sd", m, "kN·m", "V_lat × altura dos parafusos"), new TrailSymbol("b", b, "m", b < l.Width ? "largura do apoio sob a chapa" : "largura da chapa"),
                new TrailSymbol("t", l.Cleat, "m", "espessura da chapa"),
            },
            Verdict = new TrailVerdict(m <= mRd, m / mRd),
        });

        if (l.BoltedSeat)
        {
            Seat(root, l, plate, bolt, n, vWeb, vLat, m);
            return Parts.Close(root);
        }

        if (l.Tee)
        {
            TeeSeat(root, l, plate, n, vWeb, m, b);
            return Parts.Close(root);
        }

        // Solda: dois filetes de comprimento b; o momento vira binário entre eles.
        var cord = Math.Sqrt(Math.Pow(n / 2, 2) + Math.Pow(vWeb / 2 + m / l.Cleat, 2));
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, Nbr8800Connections.FilletEffectiveLength(b, l.WeldLeg), BracingDesign.Fw, force: cord).Trail
            .Titled("Solda da chapa de apoio na mesa, por cordão"));
        return Parts.Close(root);
    }

    /// <summary>
    /// Aba deitada da cantoneira (ou da chapa dobrada) parafusada na mesa, com dois parafusos numa linha ao longo da terça.
    /// O momento V_lat·h vira tração na aba em pé com braço até a linha dos parafusos (a menor distância, a favor da
    /// segurança), somada à cortante da alma tomada como arrancamento. A aba vai pelo T equivalente da cantoneira de
    /// mesa da EN 1993-1-8 (6.2.6.6: ℓ_eff = 0,5·b_a; modos da Tabela 6.2, método 1), com m da Figura 6.13 tomando
    /// r = t; os parafusos, pela NBR 8800 (6.3.3.1, 6.3.3.2, 6.3.3.4 e 6.3.3.3 para a pressão de contato).
    /// </summary>
    // shortcut: a interação tração-corte do parafuso usa a tração sem a alavanca (a alavanca fica no modo 2 do T equivalente); somar Q se aparecer parafuso no limite.
    private static void Seat(CalcStep root, PurlinLayout l, SteelGrade plate, BoltMaterial bolt, double n, double vWeb, double vLat, double moment)
    {
        var t = l.Cleat;
        var g = l.SeatGauge;
        var mm = g - 0.8 * t;
        var nn = Math.Min(g, 1.25 * mm);
        var f = moment / g + vWeb;
        var tRd = Nbr8800Connections.BoltTension(l.Diameter, bolt, force: f / 2);
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.aba.tracao",
            Title = "Tração na aba em pé, sobre a mesa",
            Formula = "F = V_lat·h/g + V",
            Value = f,
            Unit = "kN",
            Symbols = new[]
            {
                new TrailSymbol("M", moment, "kN·m", "V_lat × altura dos parafusos"), new TrailSymbol("g", g, "m", "dos parafusos da mesa à aba em pé"),
                new TrailSymbol("V", vWeb, "kN", "cortante da alma, como arrancamento"),
            },
        });
        var leff = 0.5 * l.Width;
        var mpl = 0.25 * leff * t * t * plate.Fy / Nbr8800.GammaA1;
        var sum = 2 * tRd.Resistance;
        var f1 = 4 * mpl / mm;
        var f2 = (2 * mpl + nn * sum) / (mm + nn);
        var fRd = Math.Min(f1, Math.Min(f2, sum));
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.aba.t-equivalente",
            Title = l.Seat == PurlinSeat.Folded ? "Aba da chapa dobrada à flexão (T equivalente)" : "Aba da cantoneira à flexão (T equivalente)",
            Formula = "F_Rd = mín(4·M_pl/m; (2·M_pl + n·ΣF_t,Rd)/(m + n); ΣF_t,Rd), M_pl = 0,25·ℓ_eff·t²·f_y/γ",
            Value = fRd,
            Unit = "kN",
            Norm = new NormReference("EN 1993-1-8", "2005", "6.2.6.6", "Tabela 6.2"),
            Symbols = new[]
            {
                new TrailSymbol("F", f, "kN", "tração na aba em pé"), new TrailSymbol("ℓ_eff", leff, "m", "0,5 × comprimento da aba"),
                new TrailSymbol("t", t, "m", "espessura"), new TrailSymbol("m", mm, "m", "g − 0,8·r, r = t"), new TrailSymbol("n", nn, "m", "mín(borda; 1,25·m)"),
                new TrailSymbol("F_1", f1, "kN", "modo 1"), new TrailSymbol("F_2", f2, "kN", "modo 2"), new TrailSymbol("F_3", sum, "kN", "modo 3"),
            },
            Verdict = new TrailVerdict(f <= fRd, f / fRd),
        });
        var shear = Math.Sqrt(n * n + vLat * vLat) / 2;
        var vRd = Nbr8800Connections.BoltShear(l.Diameter, bolt, true, 1, force: shear);
        root.Add(vRd.Trail.Titled("Parafuso da mesa ao corte"));
        root.Add(tRd.Trail.Titled("Parafuso da mesa à tração"));
        root.Add(Nbr8800Connections.BoltInteraction(f / 2, tRd.Resistance, shear, vRd.Resistance));
        var hole = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        root.Add(Nbr8800Connections.Bearing(Math.Min(l.EndDistance, g) - hole / 2, l.Diameter, t, plate, force: shear).Trail.Titled("Pressão de contato na aba deitada"));
    }

    /// <summary>
    /// Mesa do tê soldada na mesa da tesoura pelas duas bordas (largura B = 2·Leg): o momento V_lat·h da alma vira o binário
    /// M/B entre as bordas, somado à metade da cortante da alma; N corre ao longo dos filetes. A mesa do tê, engastada na alma,
    /// leva a força da borda com braço até a face da alma (Z = b·t²/4). Filete pela NBR 8800 (6.2.5), chapa por 5.4.2.2.
    /// </summary>
    private static void TeeSeat(CalcStep root, PurlinLayout l, SteelGrade plate, double n, double vWeb, double moment, double b)
    {
        var width = 2 * l.Leg;
        var edge = moment / width + vWeb / 2;
        var cord = Math.Sqrt(Math.Pow(n / 2, 2) + edge * edge);
        root.Add(Nbr8800Connections.FilletWeld(l.WeldLeg, Nbr8800Connections.FilletEffectiveLength(b, l.WeldLeg), BracingDesign.Fw, force: cord).Trail
            .Titled("Solda da mesa do tê na mesa da tesoura, por borda"));
        var arm = l.Leg - l.Cleat / 2;
        var mf = moment / width * arm;
        var mRd = b * l.Cleat * l.Cleat / 4 * plate.Fy / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.te.mesa",
            Title = "Mesa do tê à flexão, junto à alma",
            Formula = "M_Sd = (M/B)·(B/2 − t/2), M_Rd = b·t²/4·f_y/γ_a1",
            Value = mRd,
            Unit = "kN·m",
            Norm = Nbr8800.Ref("5.4.2.2"),
            Symbols = new[]
            {
                new TrailSymbol("M", moment, "kN·m", "V_lat × altura dos parafusos"), new TrailSymbol("B", width, "m", "largura da mesa do tê"),
                new TrailSymbol("M_Sd", mf, "kN·m", "força da borda × braço até a alma"), new TrailSymbol("t", l.Cleat, "m", "espessura da mesa do tê"),
            },
            Verdict = new TrailVerdict(mf <= mRd, mf / mRd),
        });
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
    /// Parede do banzo de tubo circular sob a chapa de apoio em pé, de través no banzo: chapa transversal da EN 1993-1-8:2005 (7.4.2,
    /// tabela 7.5), N_Rd = k_p·f_y0·t₀²·(4 + 20·β²)/γ_a1 com β = b₁/d₀ ≤ 1 e d₀/t₀ ≤ 50; no plano do banzo (a cortante lateral da
    /// terça tomba a chapa) M_ip,Rd = t₁·N_Rd, e fora dele (a normal que só uma das terças leva) M_op,Rd = 0,5·b₁·N_Rd (Tata Steel,
    /// Design of welded joints, 2013, 5.1.6). Tubo retangular: <see cref="BoxWall"/>. Em cada combinação somam-se os apoios das duas
    /// terças. Sem efeito em outro apoio.
    /// </summary>
    internal static CalcStep WithWall(StructuralModel model, IDesignForces forces, GenericConnection c, IReadOnlyList<Member> purlins, PurlinLayout l, double height, CalcStep trail) =>
        model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is { } chord ? WithWall(model, forces, chord, c.Node, purlins, (l.Cleat, l.Width, height, height), trail) : trail;

    /// <summary>O mesmo para uma chapa de espessura e largura dadas, com os braços da cortante lateral e da normal até a parede.</summary>
    internal static CalcStep WithWall(StructuralModel model, IDesignForces forces, Member chord, int node, IReadOnlyList<Member> purlins,
        (double Thickness, double Width, double LatArm, double AxialArm) plate, CalcStep trail, double factor = 1)
    {
        if (BracingDesign.Section(chord) is not { Tube: true } tube)
        {
            return trail;
        }

        var circular = tube.Shape == BraceShape.CircularTube;
        var t0 = tube.Thickness;
        var d0 = circular ? tube.Width : Math.Min(PurlinTemplates.SeatWidth(model, node, purlins[0], chord), Math.Max(tube.Width, tube.Depth));
        var b1 = Math.Min(plate.Width, d0);
        var fy0 = ConnectionMaterials.Steel(chord.Material).Fy;
        var ratio = BracingDesign.ChordCompression(model, forces, chord, node, tube, BracingTemplates.Kink) / tube.Area / fy0;
        var kp = circular ? TubeJointDesign.Kp(ratio) : Math.Min(1, 1.3 * (1 - ratio));
        var nRd = kp * (circular ? fy0 * t0 * t0 * (4 + 20 * Math.Pow(b1 / d0, 2)) / Nbr8800.GammaA1
            : BoxWall(d0, tube.Width + tube.Depth - d0, t0, b1, plate.Thickness, chord.Material));
        // No retangular, sem conta publicada para o momento na chapa, um binário a favor da segurança: no plano do banzo, metade de N_Rd em
        // cada face da chapa; fora dele, metade em cada meia largura.
        var (ipRd, opRd) = circular ? (plate.Thickness * nRd, 0.5 * b1 * nRd) : (plate.Thickness / 2 * nRd, b1 / 4 * nRd);
        var (u, nSd, ip, op, combination) = (0.0, 0.0, 0.0, 0.0, "");
        foreach (var (name, web, lat, axial) in Together(forces, purlins, node))
        {
            var (n, mip, mop) = (factor * web, factor * lat * plate.LatArm, factor * axial * plate.AxialArm);
            var x = n / nRd + mip / ipRd + mop / opRd;
            if (x > u)
            {
                (u, nSd, ip, op, combination) = (x, n, mip, mop, name);
            }
        }

        var (slender, limit) = (d0 / t0, circular ? 50 : 35);
        u = Math.Max(u, slender > limit ? slender / limit : 0);
        trail.Add(new CalcStep
        {
            Id = $"{Prefix}.parede-banzo",
            Title = $"Parede do tubo sob a chapa de apoio (barra {chord.Id})",
            Formula = (circular ? "N_Rd = k_p·f_y0·t₀²·(4 + 20·β²)/γ_a1; M_ip,Rd = t₁·N_Rd; M_op,Rd = 0,5·b₁·N_Rd"
                : "N_Rd = k_m·mín(face: 4·f_y0·t₀²/√(1 − β)/γ_a1, com β ≤ 0,85; largura efetiva: 9,5·f_y0·t₀²·β; punção: 0,57·f_y0·t₀·(2·t₁ + 20·t₀·β), com b₁ ≤ b₀ − 2·t₀; paredes laterais: f_b·t₀·(2·t₁ + 10·t₀)/γ_a1, com β > 0,85); "
                + "M_ip,Rd = t₁/2·N_Rd; M_op,Rd = b₁/4·N_Rd") + "; N/N_Rd + M_ip/M_ip,Rd + M_op/M_op,Rd ≤ 1",
            Symbols = new[]
            {
                new TrailSymbol("β", b1 / d0, "", $"largura da chapa / {(circular ? "d₀" : "b₀")}, até 1"), new TrailSymbol(circular ? "d₀/t₀" : "b₀/t₀", slender, "", $"até {limit}"), new TrailSymbol(circular ? "k_p" : "k_m", kp, "", "compressão no banzo"),
                new TrailSymbol("N", nSd, "kN", combination), new TrailSymbol("N_Rd", nRd, "kN", ""), new TrailSymbol("M_ip", ip, "kN·m", "V_lat × altura dos parafusos"),
                new TrailSymbol("M_ip,Rd", ipRd, "kN·m", ""), new TrailSymbol("M_op", op, "kN·m", "normal não equilibrada × altura"), new TrailSymbol("M_op,Rd", opRd, "kN·m", ""),
            },
            Value = u,
            Norm = circular ? new NormReference("EN 1993-1-8", "2005", "7.4.2", "Tabela 7.5") : new NormReference("AISC 360", "2010", "K1", "Tabela K1.2"),
            Books = circular ? [] : [new BookReference("packer-sti-2015-transversal", "chapa transversal em tubo retangular")],
            Comment = slender > limit ? "Banzo esbelto demais para receber chapa: fora do domínio da tabela." : null,
            Verdict = new TrailVerdict(u <= 1, u),
        });
        return Parts.Close(trail);
    }

    /// <summary>
    /// N_Rd (kN) da chapa transversal de largura <paramref name="b1"/> e espessura <paramref name="t1"/> na face b₀ do tubo retangular, sem a
    /// compressão do banzo (Packer, Transverse plate-to-square/rectangular HSS connections, Steel Tube Institute, 2015, com as
    /// equações da AISC 360-10, tabela K1.2, e φ = 0,95): a charneira plástica da face, sem a parcela da espessura da chapa, a largura efetiva da chapa junto à
    /// parede e a punção (b_ep = 10·b₁/(b₀/t₀)); na chapa quase da largura do tubo, as paredes laterais pela tabela 7.11 da EN 1993-1-8.
    /// </summary>
    internal static double BoxWall(double b0, double h0, double t0, double b1, double t1, Material material)
    {
        var fy0 = ConnectionMaterials.Steel(material).Fy;
        var beta = b1 / b0;
        var resistance = 0.95 * 10 * fy0 * t0 * t0 * beta;
        resistance = Math.Min(resistance, beta <= 0.85 ? 4 * fy0 * t0 * t0 / Math.Sqrt(1 - beta) / Nbr8800.GammaA1
            : BracingDesign.SideWall(h0, t0, material) * t0 * (2 * t1 + 10 * t0) / Nbr8800.GammaA1);
        return b1 <= b0 - 2 * t0 ? Math.Min(resistance, 0.95 * 0.6 * fy0 * t0 * (2 * t1 + 2 * Math.Min(b1, 10 * b1 * t0 / b0))) : resistance;
    }

    /// <summary>
    /// A chapa de apoio engrossada até a parede do banzo de tubo passar (M_ip,Rd cresce com a espessura dela); se nem a de 25 mm basta, ela, e a
    /// verificação mostra o que falta. Em outro apoio, a mesma chapa.
    /// </summary>
    internal static PurlinLayout ForWall(StructuralModel model, IDesignForces forces, Member chord, int node, IReadOnlyList<Member> purlins, PurlinSection s, PurlinLayout l, double factor)
    {
        foreach (var t in new[] { 0.0063, 0.008, 0.0095, 0.0125, 0.016, 0.019, 0.0222, 0.0254 }.Where(t => t > l.Cleat + 1e-9).Prepend(l.Cleat))
        {
            l = l with { Cleat = t, WeldLeg = Math.Max(l.WeldLeg, Nbr8800Connections.MinFilletLeg(t)) };
            var h = PurlinLayout.BoltHeight(s);
            if (WithWall(model, forces, chord, node, purlins, (t, l.Width, h, h), new CalcStep { Id = Prefix, Title = "" }, factor).Verdict is not { Ok: false })
            {
                break;
            }
        }

        return l;
    }

    /// <summary>Em cada combinação última, a soma do apoio e da cortante lateral das terças do nó (em valor absoluto) e a normal que elas não equilibram.</summary>
    internal static IEnumerable<(string Combination, double Web, double Lat, double Axial)> Together(IDesignForces forces, IReadOnlyList<Member> purlins, int node)
    {
        foreach (var k in forces.Combinations.Where(k => k.Ultimate))
        {
            var (web, lat, axial) = (0.0, 0.0, 0.0);
            foreach (var (p, i) in purlins.Select((p, i) => (p, i)))
            {
                if (forces.Stations(p.Id, k.Name) is not { Count: > 0 } s)
                {
                    continue;
                }

                var f = p.Start.Id == node ? s[0] : s[^1];
                var webOnY = p.Section.AxisOnLocalY == SectionAxis.Y;
                web += Math.Abs(webOnY ? f.Vy : f.Vz);
                lat += Math.Abs(webOnY ? f.Vz : f.Vy);
                axial += i == 0 ? f.N : -f.N;
            }

            yield return (k.Name, web, lat, Math.Abs(axial));
        }
    }

    /// <summary>Maior tração na ponta da terça nas combinações últimas (kN); zero quando ela só é comprimida.</summary>
    public static double Tension(IDesignForces forces, Member m, int node) =>
        SpliceForces(forces, m, node).Select(f => f.N).Append(0).Max();

    /// <summary>
    /// Escada: parafusos de 12 e 16 mm, dois ou três numa linha que caiba em 80 % da alma, chapa de 6,3 a 16 mm e
    /// filete de 5 a 8 mm (acima do mínimo da Tabela 11 para a mesa e a chapa). Por fim, os mesmos degraus com duas colunas de
    /// parafusos, para a terça que leva tração (escora do contraventamento): com uma coluna só, o C_t de 9.6.2 da NBR 14762
    /// deixa menos de um décimo da seção.
    /// </summary>
    public static IEnumerable<PurlinLayout> Ladder(PurlinSection s, bool welded = false, PurlinSeat seat = PurlinSeat.Welded)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (seat == PurlinSeat.Tee)
        {
            // Mesa do tê de 100 ou 150 mm, da mesma chapa da alma, com os filetes da chapa soldada.
            foreach (var l in Ladder(s))
            {
                foreach (var leg in new[] { 0.050, 0.075 })
                {
                    yield return l with { Seat = seat, Leg = leg };
                }
            }

            yield break;
        }

        if (seat != PurlinSeat.Welded)
        {
            // Aba deitada de 75 mm (parafuso de 12) ou 90 mm (16): borda livre ≥ 1,5·d com a chapa mais grossa.
            foreach (var l in Ladder(s).Where(x => x.Cleat <= 0.0125 + 1e-9).DistinctBy(x => (x.Bolts, x.Diameter, x.Cleat)))
            {
                yield return l with { WeldLeg = 0, Seat = seat, Leg = l.Diameter < 0.014 ? 0.075 : 0.090 };
            }

            yield break;
        }

        if (welded)
        {
            // Chapa 20 mm além da ponta de cada terça, para o filete assentar.
            foreach (var t in new[] { 0.0063, 0.008, 0.0095, 0.0125, 0.016 })
            {
                foreach (var leg in new[] { 0.005, 0.006, 0.008 }.Where(x => x >= Nbr8800Connections.MinFilletLeg(t) - 1e-9 && x <= t + 1e-9))
                {
                    yield return new PurlinLayout(0, 0, 0, 0.010, t, leg);
                }
            }

            yield break;
        }

        foreach (var (gauge, d) in new[] { 0, 0.060, 0.080, 0.120 }.SelectMany(g => new[] { 0.012, 0.016 }.Select(x => (g, x))))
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
                        yield return new PurlinLayout(bolts, d, pitch, end, t, leg) { Columns = gauge > 0 ? 2 : 1, Gauge = gauge };
                    }
                }
            }
        }
    }

    /// <summary>
    /// Verifica a emenda para os esforços no nó (kN, kN·m): normal, cortante na alma, momento no plano da alma e
    /// cortante lateral. Grupo de cada lado pelo método elástico: M_t = M + V·e, com e do centro da emenda ao
    /// centro do grupo, e a maior força no parafuso do canto. Chapa na seção da emenda: N/N_Rd + M/M_Rd ≤ 1 com
    /// Z = t·h²/4 (NBR 8800:2024, 5.5.1.2) e cortante 0,6·f_y·A/γ_a1 (5.4.3).
    /// </summary>
    public static CalcStep CheckSplice(PurlinSection s, PurlinSpliceLayout l, ConnectionSteel purlinSteel, double n, double vWeb, double m, double vLat, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(l);
        if (l.Rows < 1 || !(l.Diameter > 0) || !(l.Pitch > 0) || !(l.EndDistance > 0) || !(l.Plate > 0))
        {
            throw new ArgumentException("Emenda de terça com medida inválida.");
        }

        (n, vWeb, m, vLat) = (Math.Abs(n), Math.Abs(vWeb), Math.Abs(m), Math.Abs(vLat));
        var steel = ConnectionMaterials.Steel(purlinSteel);
        var plate = ConnectionMaterials.Steel(Steel);
        var bolt = ConnectionMaterials.Bolt(Grade);
        var root = new CalcStep { Id = $"{Prefix}.emenda", Title = $"Ligação {id}: emenda de terça por chapa na alma" };
        var count = 2 * l.Rows;
        var (x, y) = (l.Pitch / 2, (l.Rows - 1) * l.Pitch / 2);
        var ip = count * x * x + 2 * Enumerable.Range(0, l.Rows).Sum(i => Math.Pow(i * l.Pitch - y, 2));
        var mt = m + vWeb * l.Lever;
        var force = Math.Sqrt(Math.Pow(n / count + mt * y / ip, 2) + Math.Pow(vWeb / count + mt * x / ip, 2));
        var tension = vLat / count;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.emenda.grupo",
            Title = "Força no parafuso mais solicitado (método elástico)",
            Formula = "F = √[(N/n + M_t·y/I_p)² + (V/n + M_t·x/I_p)²], M_t = M + V·e",
            Value = force,
            Unit = "kN",
            Symbols = new[]
            {
                new TrailSymbol("M_t", mt, "kN·m", "momento no centro do grupo"), new TrailSymbol("e", l.Lever, "m", "centro da emenda ao grupo"),
                new TrailSymbol("I_p", ip, "m²", "Σ(x² + y²)"), new TrailSymbol("n", count, "", "parafusos de um lado"),
            },
        });

        var vRd = Nbr14762Connections.BoltShear(l.Diameter, bolt.Fub, true, 1, force);
        root.Add(vRd.Trail.Titled("Parafuso ao corte (NBR 14762)"));
        if (tension > 0)
        {
            var tRd = Nbr14762Connections.BoltTension(l.Diameter, bolt.Fub, tension);
            root.Add(tRd.Trail.Titled("Parafuso à tração (NBR 14762)"));
            root.Add(Nbr14762Connections.BoltInteraction(tension, tRd.Resistance, force, vRd.Resistance, structuralBolt: false));
        }

        if (s.ThinWall)
        {
            root.Add(Nbr14762Connections.Bearing(l.Diameter, s.Thickness, steel, force).Trail.Titled("Esmagamento da alma da terça"));
            root.Add(Nbr14762Connections.TearOut(s.Thickness, l.EndDistance, steel, force).Trail.Titled("Rasgamento da alma até a ponta da terça"));
        }
        else
        {
            var std = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            root.Add(Nbr8800Connections.Bearing(l.EndDistance - std / 2, l.Diameter, s.Thickness, steel, force: force).Trail.Titled("Pressão de contato na alma da terça"));
        }

        var hole = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
        root.Add(Nbr8800Connections.Bearing(l.EndDistance - hole / 2, l.Diameter, l.Plate, plate, force: force).Trail.Titled("Pressão de contato na chapa de emenda"));

        var (h, t) = (l.Height, l.Plate);
        var nRd = h * t * plate.Fy / Nbr8800.GammaA1;
        var mRd = t * h * h / 4 * plate.Fy / Nbr8800.GammaA1;
        var u = n / nRd + m / mRd;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.emenda.chapa",
            Title = "Chapa de emenda à força normal e ao momento",
            Formula = "N/N_Rd + M/M_Rd ≤ 1, N_Rd = h·t·f_y/γ_a1, M_Rd = t·h²/4·f_y/γ_a1",
            Value = u,
            Norm = Nbr8800.Ref("5.5.1.2"),
            Symbols = new[] { new TrailSymbol("N_Rd", nRd, "kN", ""), new TrailSymbol("M_Rd", mRd, "kN·m", ""), new TrailSymbol("h", h, "m", "altura da chapa") },
            Verdict = new TrailVerdict(u <= 1, u),
        });
        var shearRd = 0.6 * plate.Fy * h * t / Nbr8800.GammaA1;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.emenda.cortante",
            Title = "Chapa de emenda à cortante",
            Formula = "V_Rd = 0,6·f_y·h·t/γ_a1",
            Value = shearRd,
            Unit = "kN",
            Norm = Nbr8800.Ref("5.4.3"),
            Verdict = new TrailVerdict(vWeb <= shearRd, vWeb / shearRd),
        });
        return Parts.Close(root);
    }

    /// <summary>Esforços na ponta da terça em cada combinação última: N, V na alma, M no plano da alma e V lateral.</summary>
    public static IEnumerable<(string Combination, double N, double VWeb, double M, double VLat)> SpliceForces(IDesignForces forces, Member m, int node)
    {
        ArgumentNullException.ThrowIfNull(forces);
        ArgumentNullException.ThrowIfNull(m);
        var webOnY = m.Section.AxisOnLocalY == SectionAxis.Y;
        foreach (var c in forces.Combinations.Where(c => c.Ultimate))
        {
            var s = forces.Stations(m.Id, c.Name);
            if (s.Count > 0)
            {
                var f = m.Start.Id == node ? s[0] : s[^1];
                // Alma em y: cortante V_y e momento M_z no plano dela.
                yield return webOnY ? (c.Name, f.N, f.Vy, f.Mz, f.Vz) : (c.Name, f.N, f.Vz, f.My, f.Vy);
            }
        }
    }

    /// <summary>Escada da emenda: parafusos de 12 e 16 mm, 2 a 4 por coluna (em 80 % da alma), chapa de 4,75 a 12,5 mm.</summary>
    public static IEnumerable<PurlinSpliceLayout> SpliceLadder(PurlinSection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        foreach (var d in new[] { 0.012, 0.016 })
        {
            var pitch = Math.Ceiling(3 * d / 0.005) * 0.005;
            var end = Math.Ceiling(2 * d / 0.005) * 0.005;
            for (var rows = 2; rows <= 4 && (rows - 1) * pitch + 2 * end <= 0.8 * s.Depth + 1e-9; rows++)
            {
                foreach (var t in new[] { 0.00475, 0.0063, 0.008, 0.0095, 0.0125 })
                {
                    yield return new PurlinSpliceLayout(rows, d, pitch, end, t);
                }
            }
        }
    }

    /// <summary>O primeiro degrau que passa em todas as combinações; senão o de menor aproveitamento máximo.</summary>
    public static PurlinSpliceLayout SizeSplice(PurlinSection s, ConnectionSteel purlinSteel, IReadOnlyList<(string Combination, double N, double VWeb, double M, double VLat)> cases)
    {
        ArgumentNullException.ThrowIfNull(cases);
        PurlinSpliceLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in SpliceLadder(s))
        {
            var worst = cases.Count == 0 ? 0 : cases.Max(f => CheckSplice(s, l, purlinSteel, f.N, f.VWeb, f.M, f.VLat).Verdict!.Utilization);
            if (worst <= 1)
            {
                return l;
            }

            if (worst < lowest)
            {
                (best, lowest) = (l, worst);
            }
        }

        return best ?? throw new ArgumentException("A alma da terça é baixa demais para dois parafusos por coluna.");
    }

    /// <summary>
    /// Transpasse das duas terças sobre o apoio: a chapa de apoio como em <see cref="Check"/> e, em cada ponta do
    /// transpasse, <paramref name="endBolts"/> parafusos ligando as duas almas. O momento de continuidade no apoio vira
    /// binário entre as pontas: F = M/(L − 2·e)/n_ponta, em corte simples, com esmagamento e rasgamento da alma.
    /// </summary>
    /// <param name="lap">Comprimento do transpasse (L), centrado no apoio.</param>
    public static CalcStep CheckLap(PurlinSection s, PurlinLayout l, double lap, int endBolts, ConnectionSteel purlinSteel, double n, double vWeb, double vLat, double m, int id = 0)
    {
        ArgumentNullException.ThrowIfNull(l);
        var lever = lap - 2 * l.EndDistance;
        if (endBolts < 1 || !(lever > l.Width))
        {
            throw new ArgumentException("Transpasse curto: as pontas precisam ficar fora da chapa de apoio.");
        }

        var root = new CalcStep { Id = $"{Prefix}.transpasse", Title = $"Ligação {id}: terças transpassadas sobre o apoio" };
        var cleat = Check(s, l, purlinSteel, n, vWeb, vLat, id);
        cleat.Title = "Chapa de apoio";
        root.Add(cleat);
        var steel = ConnectionMaterials.Steel(purlinSteel);
        var bolt = ConnectionMaterials.Bolt(Grade);
        var force = Math.Abs(m) / lever / endBolts;
        root.Add(new CalcStep
        {
            Id = $"{Prefix}.transpasse.binario",
            Title = "Força no parafuso da ponta do transpasse",
            Formula = "F = M/(L − 2·e)/n",
            Value = force,
            Unit = "kN",
            Symbols = new[] { new TrailSymbol("M", Math.Abs(m), "kN·m", "momento no apoio"), new TrailSymbol("L", lap, "m", "transpasse"), new TrailSymbol("n", endBolts, "", "parafusos por ponta") },
        });
        root.Add(Nbr14762Connections.BoltShear(l.Diameter, bolt.Fub, true, 1, force).Trail.Titled("Parafuso da ponta ao corte (NBR 14762)"));
        if (s.ThinWall)
        {
            root.Add(Nbr14762Connections.Bearing(l.Diameter, s.Thickness, steel, force).Trail.Titled("Esmagamento da alma na ponta"));
            root.Add(Nbr14762Connections.TearOut(s.Thickness, l.EndDistance, steel, force).Trail.Titled("Rasgamento da alma até a ponta"));
        }
        else
        {
            var std = Nbr14762Connections.Hole(l.Diameter, HoleKind.Standard).Width;
            root.Add(Nbr8800Connections.Bearing(l.EndDistance - std / 2, l.Diameter, s.Thickness, steel, force: force).Trail.Titled("Pressão de contato na alma na ponta"));
        }

        return Parts.Close(root);
    }

    /// <summary>Comprimentos de transpasse tentados (m), do menor para o maior.</summary>
    public static IReadOnlyList<double> Laps { get; } = new[] { 0.3, 0.45, 0.6, 0.9, 1.2 };

    /// <summary>Transpasse: a chapa de <see cref="Size"/> e o menor comprimento (e 2 ou 3 parafusos por ponta) que passa.</summary>
    public static (PurlinLayout Cleat, double Lap, int EndBolts) SizeLap(PurlinSection s, ConnectionSteel purlinSteel, double n, double vWeb, double vLat, double m)
    {
        var cleat = Size(s, purlinSteel, n, vWeb, vLat);
        var tries = Laps.SelectMany(lap => new[] { 2, 3 }.Select(b => (Lap: lap, Bolts: b))).Where(x => x.Lap - 2 * cleat.EndDistance > cleat.Width).ToList();
        foreach (var (lap, bolts) in tries)
        {
            if (CheckLap(s, cleat, lap, bolts, purlinSteel, n, vWeb, vLat, m).Verdict!.Ok)
            {
                return (cleat, lap, bolts);
            }
        }

        return (cleat, tries[^1].Lap, tries[^1].Bolts);
    }

    /// <summary>O primeiro degrau da escada que passa; se nenhum passar, o de menor aproveitamento.</summary>
    public static PurlinLayout Size(PurlinSection s, ConnectionSteel purlinSteel, double n, double vWeb, double vLat, bool welded = false, PurlinSeat seat = PurlinSeat.Welded,
        double width = double.PositiveInfinity, double tension = 0)
    {
        PurlinLayout? best = null;
        var lowest = double.MaxValue;
        foreach (var l in Ladder(s, welded, seat))
        {
            var v = Check(s, l, purlinSteel, n, vWeb, vLat, seat: width, tension: tension).Verdict!;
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
