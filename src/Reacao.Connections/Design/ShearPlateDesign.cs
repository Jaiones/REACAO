using Reacao.Codes;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Verificação montada da chapa de cisalhamento (roteiro 8.2a, ADR 0160), à força cortante e à normal da viga, sobre as verificações por
/// componente de <see cref="Nbr8800Connections"/> (ADR 0055). A chapa é soldada no apoio (dois cordões) e parafusada na
/// alma da viga em corte simples. Os parafusos levam V com a excentricidade e, da face do apoio ao centro do grupo, pelo
/// método elástico (Pfeil, 8. ed., item 3.4.2); a solda leva só V, metade em cada cordão.
/// </summary>
public static class ShearPlateDesign
{
    private const string Prefix = "ligacao.chapa-cisalhamento";

    /// <summary>Garganta mínima sobre a espessura da chapa (SCI P358, Check 8): 0,5 até f_y 275 MPa, 0,6 acima.</summary>
    private static double ThroatRatio(ConnectionPlate p) => ConnectionMaterials.Steel(p.Steel).Fy > 300e3 ? 0.6 : 0.5;

    /// <summary>Menor perna de solda (m, em milímetros inteiros) cuja garganta 0,7·s atende <see cref="ThroatRatio"/>.</summary>
    internal static double MinLeg(ConnectionPlate p, double throat = 1) => Math.Ceiling(ThroatRatio(p) * p.Thickness / 0.7 / throat * 1000 - 1e-6) / 1000;

    /// <summary>Da face do apoio à primeira coluna de parafusos (m): acima de 3 1/2" a chapa é longa (AISC, Manual, 15. ed., parte 10).</summary>
    private const double LongReach = 0.0889;

    private static BookReference Tamboli(string where) => new("tamboli-2017", where);

    /// <summary>
    /// O que a chapa longa pede a mais (Tamboli, 3. ed., item 2.4.6, com a formulação do AISC Manual, 15. ed., parte 10): a
    /// chapa escoa antes de romper os parafusos, a flambagem dela entre o apoio e os parafusos, com V, M e N juntos, e a
    /// torção pela excentricidade entre a chapa e a alma.
    /// </summary>
    /// <remarks>
    /// shortcut: a chapa resiste à torção sozinha, sem a parcela da mesa da viga apoiada na laje, que pede saber se há laje.
    /// </remarks>
    private static void Long(CalcStep root, ShearPlateConnection c, Codes.Nbr.SteelGrade plate, double beamWeb, double shear, double reach, double axial)
    {
        var (p, b) = (c.Plate, c.Bolts);
        var bolt = ConnectionMaterials.Bolt(b.Grade);
        var thin = b.Diameter / 2 + 0.0016;
        // Uma coluna: basta a chapa ou a alma até d_b/2 + 1,6 mm; duas ou mais: as duas.
        var exempt = b.Columns == 1 ? Math.Min(p.Thickness, beamWeb) <= thin + 1e-9 : Math.Max(p.Thickness, beamWeb) <= thin + 1e-9;
        if (!exempt)
        {
            // Resistência nominal sem os 10 % da ligação longa (0,90): o que se quer é a chapa ceder antes.
            var single = Nbr8800Connections.BoltShear(b.Diameter, bolt, b.ThreadsInShearPlane).Resistance * Nbr8800.GammaA2 / 0.9;
            var group = single * Parts.PureMomentArm(b);
            var yield = plate.Fy * p.Thickness * p.Height * p.Height / 6;
            root.Add(new CalcStep
            {
                Id = Prefix + ".longa.espessura",
                Title = "Chapa longa: escoa antes de romper os parafusos",
                Formula = "f_yp·t_p·h²/6 ≤ M_máx = (F_v/0,90)·C'",
                Symbols = new[]
                {
                    new TrailSymbol("t_p", p.Thickness, "m", "espessura da chapa"), new TrailSymbol("F_v", single * 0.9, "kN", "corte nominal de um parafuso"),
                    new TrailSymbol("C'", group / single, "m", "braço do grupo só com momento, centro instantâneo"),
                    new TrailSymbol("t_máx", 6 * group / (plate.Fy * p.Height * p.Height), "m", "maior espessura"),
                },
                Value = group,
                Unit = "kN·m",
                Books = new[] { Tamboli("item 2.4.6") },
                Comment = "Dispensada com a chapa ou a alma até d_b/2 + 1,6 mm (as duas, com mais de uma coluna de parafusos).",
                Verdict = new TrailVerdict(yield <= group, yield / group),
            });
        }

        var moment = shear * reach;
        var flexure = Nbr8800FlexureShapes.SolidRectangle(p.Thickness, p.Height, plate, reach).Resistance;
        var web = 0.6 * plate.Fy * p.Height * p.Thickness / Nbr8800.GammaA1;
        // K = 1,2: a ponta da viga pode andar de lado sem laje.
        var slenderness = 1.2 * reach / (p.Thickness / Math.Sqrt(12)) / Math.PI * Math.Sqrt(plate.Fy / plate.E);
        var normal = Nbr8800Compression.Chi(slenderness) * p.Height * p.Thickness * plate.Fy / Nbr8800.GammaA1;
        var use = Math.Pow(shear / web, 2) + Math.Pow(moment / flexure + axial / normal, 2);
        root.Add(new CalcStep
        {
            Id = Prefix + ".longa.flambagem",
            Title = "Chapa longa: flambagem com cortante, momento e normal",
            Formula = "(V/V_Rd)² + (V·a/M_Rd + N/N_c,Rd)² ≤ 1",
            Symbols = new[]
            {
                new TrailSymbol("a", reach, "m", "do apoio à primeira coluna de parafusos"), new TrailSymbol("V", shear, "kN", "cortante de cálculo"), new TrailSymbol("N", axial, "kN", "força normal de cálculo"),
                new TrailSymbol("V_Rd", web, "kN", "0,60·f_y·A_g/γ_a1"), new TrailSymbol("M_Rd", flexure, "kN·m", "FLT da chapa com L_b = a e C_b = 1"),
                new TrailSymbol("N_c,Rd", normal, "kN", "compressão com K = 1,2"),
            },
            Value = use,
            Norm = Nbr8800.Ref("5.3.3", "Tabela D.1"),
            Books = new[] { Tamboli("itens 2.4.6 e 2.5.3") },
            Verdict = new TrailVerdict(use <= 1, use),
        });

        var twist = shear * (p.Thickness + beamWeb) / 2;
        var free = 0.6 * plate.Fy / Nbr8800.GammaA1 - shear / (p.Height * p.Thickness);
        var torsion = Math.Max(0, free) * p.Height * p.Thickness * p.Thickness / 2;
        root.Add(new CalcStep
        {
            Id = Prefix + ".longa.torcao",
            Title = "Chapa longa: torção pela excentricidade entre a chapa e a alma",
            Formula = "V·(t_p + t_w)/2 ≤ (0,60·f_yp/γ_a1 − V/(h·t_p))·h·t_p²/2",
            Symbols = new[] { new TrailSymbol("V", shear, "kN", "cortante de cálculo"), new TrailSymbol("t_w", beamWeb, "m", "alma da viga"), new TrailSymbol("t_p", p.Thickness, "m", "chapa") },
            Value = torsion,
            Unit = "kN·m",
            Books = new[] { Tamboli("item 2.4.6") },
            Comment = "Só a chapa, sem contar com a laje sobre a mesa da viga.",
            Verdict = new TrailVerdict(twist <= torsion, torsion > 0 ? twist / torsion : double.PositiveInfinity),
        });
    }

    /// <summary>
    /// Verifica a ligação para a reação de cálculo <paramref name="shear"/> (kN). Devolve a trilha: um passo por
    /// verificação, com o veredito; o passo raiz traz o maior aproveitamento.
    /// </summary>
    /// <param name="c">A ligação.</param>
    /// <param name="beamWeb">Espessura da alma da viga apoiada (m).</param>
    /// <param name="beamSteel">Aço da viga (nome do catálogo).</param>
    /// <param name="shear">V_Sd (kN).</param>
    /// <param name="beamDepth">Altura da viga apoiada (m); zero pula o cisalhamento da alma dela.</param>
    /// <param name="supportThickness">Espessura da alma (ou mesa) do apoio onde a chapa é soldada (m); zero pula as
    /// verificações do apoio.</param>
    /// <param name="supportSteel">Aço do apoio.</param>
    /// <param name="axial">|N_Sd| da viga na ligação (kN): soma ao parafuso, à solda e confere a chapa e a alma à tração
    /// (SCI P358, amarração da chapa de cisalhamento).</param>
    /// <param name="tube">O apoio é a parede de um pilar tubular, que leva as contas da alma (SCI P358, Check 10).</param>
    /// <param name="skew">Viga esconsa: a ponta recua mais que a folga e a garganta do filete diminui.</param>
    /// <param name="slope">Viga inclinada: a ponta fica mais perto de uma das filas de parafusos, e o apoio leva a parcela vertical da normal.</param>
    /// <param name="thin">Alma formada a frio até 4,75 mm: os furos dela vão pela NBR 14762:2010 (10.3.4, 10.3.5 e 10.4).</param>
    public static CalcStep Check(ShearPlateConnection c, double beamWeb, ConnectionSteel beamSteel, double shear, double beamDepth = 0,
        double supportThickness = 0, ConnectionSteel? supportSteel = null, double axial = 0, bool tube = false, BeamSkew? skew = null, bool thin = false, BeamSlope? slope = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!(beamWeb > 0) || !(shear >= 0))
        {
            throw new ArgumentException("A espessura precisa ser positiva e a cortante não pode ser negativa.");
        }

        var p = c.Plate;
        var b = c.Bolts;
        var plate = ConnectionMaterials.Steel(p.Steel);
        var e = p.Width - b.EndDistance - (b.Columns - 1) * b.Gauge / 2;
        if (!(e >= 0))
        {
            throw new ArgumentException("Os parafusos não cabem na largura da chapa.");
        }

        axial = Math.Abs(axial);
        var force = Parts.EccentricBoltForce(b, shear, e, axial: axial);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: chapa de cisalhamento" };
        root.Add(new CalcStep
        {
            Id = Prefix + ".forca-parafuso",
            Title = "Força no parafuso mais solicitado",
            Formula = axial > 0 ? "F = √[(V/n + V·e·x/Σr²)² + (N/n + V·e·y/Σr²)²]" : "F = √[(V/n + V·e·x/Σr²)² + (V·e·y/Σr²)²]",
            Symbols = new[]
            {
                new TrailSymbol("V", shear, "kN", "cortante de cálculo"),
                new TrailSymbol("N", axial, "kN", "força normal de cálculo"),
                new TrailSymbol("n", b.Count, "", "parafusos"),
                new TrailSymbol("e", e, "m", "da face do apoio ao centro do grupo"),
            },
            Value = force,
            Unit = "kN",
            Books = new[] { new BookReference("pfeil-2009", "item 3.4.2 e problema resolvido 3.5.6") },
            Comment = "Método elástico: a cortante se divide igualmente e o momento gira o grupo em torno do centro.",
        });
        root.Add(Nbr8800Connections.BoltShear(b.Diameter, ConnectionMaterials.Bolt(b.Grade), b.ThreadsInShearPlane, planes: 1, force: force).Trail
            .Titled("Parafuso, corte simples"));
        Parts.Spacing(root, b, p.Thickness, Prefix);
        root.Add(Parts.Bearing(b, p.Thickness, plate, force, "Pressão de contato na chapa", edge: true));
        // O momento do grupo empurra o parafuso para a ponta da viga, que fica na folga além da face do apoio (SCI P358,
        // Check 2, apoio da alma da viga na horizontal).
        var gap = skew?.Gap ?? ConnectionTemplates.Gap;
        var beamEnd = p.Width - b.EndDistance - (b.Columns - 1) * b.Gauge - (slope?.Retreat(b, gap) ?? gap);
        if (!(beamEnd > Nbr8800Connections.Hole(b.Diameter, HoleKind.Standard).Width / 2))
        {
            throw new ArgumentException("a chapa é curta: a ponta da viga não alcança os parafusos; refaça a ligação.");
        }

        var beamSteelGrade = ConnectionMaterials.Steel(beamSteel);
        if (thin)
        {
            var near = Math.Min(beamEnd, b.Rows > 1 ? b.Pitch - Nbr14762Connections.Hole(b.Diameter, HoleKind.Standard).Width / 2 : double.PositiveInfinity);
            root.Add(Nbr14762Connections.Bearing(b.Diameter, beamWeb, beamSteelGrade, force).Trail.Titled("Esmagamento da alma da viga"));
            root.Add(Nbr14762Connections.TearOut(beamWeb, near, beamSteelGrade, force).Trail.Titled("Rasgamento da alma até a ponta da viga ou o furo vizinho"));
        }
        else
        {
            root.Add(Parts.Bearing(b, beamWeb, beamSteelGrade, force, "Pressão de contato na alma da viga", edge: false, end: beamEnd));
        }

        Parts.Element(root, p.Height, p.Thickness, b, plate, shear, e, "chapa", Prefix, axial);
        var shearBlock = root.Steps.Last(s => s.Id == "nbr8800.ligacao.rasgamento");
        var reach = p.Width - b.EndDistance - (b.Columns - 1) * b.Gauge;
        if (reach > LongReach + 1e-9)
        {
            Long(root, c, plate, beamWeb, shear, reach, axial);
        }

        if (beamDepth > 0)
        {
            // Alma da viga sem recorte na linha dos parafusos: bruta d·t_w e líquida sem os furos (SCI P358, Check 4).
            var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(b.Diameter, HoleKind.Standard).Width);
            root.Add(Nbr8800Connections.ElementShear(beamDepth * beamWeb, (beamDepth - b.Rows * hole) * beamWeb, beamSteelGrade, shear).Trail
                .Titled("Cisalhamento da alma da viga"));
        }

        if (axial > 0)
        {
            // Força normal: chapa e alma da viga na altura da chapa, brutas e sem os furos de uma coluna (6.5.4 com 5.2).
            var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(b.Diameter, HoleKind.Standard).Width);
            var net = p.Height - b.Rows * hole;
            root.Add(Nbr8800Connections.ElementTension(p.Height * p.Thickness, net * p.Thickness, plate, force: axial).Trail.Titled("Chapa à força normal"));
            root.Add(Nbr8800Connections.ElementTension(p.Height * beamWeb, net * beamWeb, beamSteelGrade, force: axial).Trail.Titled("Alma da viga à força normal, na altura da chapa"));
            // Bloco na direção da viga: da chapa pela borda livre, da alma pela ponta da viga. Faltava (Tamboli, cap. 2, 29/12).
            var columns = (b.Columns - 1) * b.Gauge;
            var axialBlock = Parts.EndBlock(b, b.EndDistance + columns, p.Height, p.Thickness, plate, axial, "Colapso por rasgamento da chapa, força normal");
            root.Add(axialBlock);
            var both = Math.Sqrt(Math.Pow(shearBlock.Verdict!.Utilization, 2) + Math.Pow(axialBlock.Verdict!.Utilization, 2));
            root.Add(new CalcStep
            {
                Id = Prefix + ".rasgamento-combinado",
                Title = "Colapso por rasgamento da chapa, cortante e normal juntas",
                Formula = "√[(V/V_r,Rd)² + (N/N_r,Rd)²] ≤ 1",
                Symbols = new[] { new TrailSymbol("V_r,Rd", shearBlock.Value, "kN", "rasgamento pela cortante"), new TrailSymbol("N_r,Rd", axialBlock.Value, "kN", "rasgamento pela normal") },
                Value = both,
                Books = new[] { Tamboli("item 2.5.3") },
                Verdict = new TrailVerdict(both <= 1, both),
            });
            root.Add(Parts.EndBlock(b, beamEnd + columns, beamDepth > 0 ? beamDepth : p.Height, beamWeb, beamSteelGrade, axial, "Colapso por rasgamento da alma da viga, força normal", thin));
        }

        var w = c.Weld;
        if (skew is not null)
        {
            // Filete obtuso: mesma perna, garganta menor; entra como a perna que daria essa garganta no esquadro.
            w = w with { Leg = w.Leg * skew.Throat };
            root.Add(new CalcStep
            {
                Id = Prefix + ".esconsa",
                Title = "Viga esconsa: filete do lado obtuso",
                Formula = "s_ef = s·cos[(90° + θ)/2]/cos 45°, com θ ≤ 30°",
                Symbols = new[]
                {
                    new TrailSymbol("θ", skew.Angle * 180 / Math.PI, "°", "da viga com a normal da face do apoio, em planta"), new TrailSymbol("s", c.Weld.Leg, "m", "perna da solda"),
                    new TrailSymbol("g", skew.Gap, "m", "da face do apoio à ponta da viga, ao longo dela"),
                },
                Value = w.Leg,
                Unit = "m",
                Norm = new NormReference("EN 1993-1-8", "2005", "4.3.2.1"),
                Comment = "A ponta da viga recua para a quina da mesa não encostar no apoio; a excentricidade dos parafusos cresce junto.",
            });
        }

        root.Add(Nbr8800Connections.FilletWeld(w.Leg, w.Length, w.ElectrodeStrength, force: Math.Sqrt(shear * shear + axial * axial) / 2).Trail
            .Titled("Solda da chapa no apoio, por cordão"));
        // Ductilidade: a solda não pode ser a peça mais fraca (SCI P358, Check 8: a ≥ 0,5·t_p até f_y 275 MPa, 0,6·t_p acima).
        var ratio = ThroatRatio(p);
        root.Add(new CalcStep
        {
            Id = Prefix + ".garganta",
            Title = "Garganta da solda pela espessura da chapa",
            Formula = $"a = 0,7·s ≥ {ratio.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}·t_p",
            Symbols = new[] { new TrailSymbol("t_p", p.Thickness, "m", "espessura da chapa"), new TrailSymbol("s", w.Leg, "m", "perna da solda, a efetiva na viga esconsa") },
            Value = 0.7 * w.Leg,
            Unit = "m",
            Books = new[] { new BookReference("sci-p358", "chapa de cisalhamento, Check 8") },
            Verdict = new TrailVerdict(0.7 * w.Leg >= ratio * p.Thickness - 1e-9, ratio * p.Thickness / (0.7 * w.Leg)),
        });

        if (supportThickness > 0 && (tube || c.Face != SupportFace.ColumnFlange))
        {
            SupportWall(root, p.Height, p.Thickness, plate, supportThickness, ConnectionMaterials.Steel(supportSteel ?? beamSteel), slope?.Along(shear, axial) ?? shear, tube);
        }

        return Parts.Close(root);
    }

    /// <summary>A chapa mais grossa que escoa antes de puncionar a parede (SCI P358, Check 10).</summary>
    internal static double MaxThickness(double wall, Codes.Nbr.SteelGrade support, Codes.Nbr.SteelGrade plate) => wall * support.Fu / (plate.Fy * Nbr8800.GammaA2);

    /// <summary>Alma do apoio, ou parede do pilar tubular: cisalhamento local nos dois lados da chapa e punção (SCI P358, Check 10, uma viga apoiada).</summary>
    internal static void SupportWall(CalcStep root, double height, double thickness, Codes.Nbr.SteelGrade plate, double wall, Codes.Nbr.SteelGrade support, double shear, bool tube)
    {
        var area = height * wall;
        root.Add(Nbr8800Connections.ElementShear(area, area, support, shear / 2).Trail.Titled($"Cisalhamento local da {(tube ? "parede do tubo" : "alma do apoio")}"));
        var punching = MaxThickness(wall, support, plate);
        root.Add(new CalcStep
        {
            Id = Prefix + ".puncao",
            Title = $"Punção da {(tube ? "parede do tubo" : "alma do apoio")} pela chapa",
            Formula = "t_p ≤ t_2·f_u2/(f_yp·γ_a2)",
            Symbols = new[] { new TrailSymbol("t_2", wall, "m", tube ? "parede do tubo" : "alma do apoio"), new TrailSymbol("t_p", thickness, "m", "chapa") },
            Value = thickness,
            Unit = "m",
            Books = new[] { new BookReference("sci-p358", "chapa de cisalhamento, Check 10") },
            Verdict = new TrailVerdict(thickness <= punching + 1e-9, thickness / punching),
        });
    }
}
