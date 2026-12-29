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
    internal static double MinLeg(ConnectionPlate p) => Math.Ceiling(ThroatRatio(p) * p.Thickness / 0.7 * 1000 - 1e-6) / 1000;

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
    public static CalcStep Check(ShearPlateConnection c, double beamWeb, ConnectionSteel beamSteel, double shear, double beamDepth = 0,
        double supportThickness = 0, ConnectionSteel? supportSteel = null, double axial = 0)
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
        var beamEnd = p.Width - b.EndDistance - (b.Columns - 1) * b.Gauge - ConnectionTemplates.Gap;
        var beamSteelGrade = ConnectionMaterials.Steel(beamSteel);
        root.Add(Parts.Bearing(b, beamWeb, beamSteelGrade, force, "Pressão de contato na alma da viga", edge: false, end: beamEnd));
        Parts.Element(root, p.Height, p.Thickness, b, plate, shear, e, "chapa", Prefix, axial);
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
            root.Add(Parts.EndBlock(b, b.EndDistance + columns, p.Height, p.Thickness, plate, axial, "Colapso por rasgamento da chapa, força normal"));
            root.Add(Parts.EndBlock(b, beamEnd + columns, beamDepth > 0 ? beamDepth : p.Height, beamWeb, beamSteelGrade, axial, "Colapso por rasgamento da alma da viga, força normal"));
        }

        var w = c.Weld;
        root.Add(Nbr8800Connections.FilletWeld(w.Leg, w.Length, w.ElectrodeStrength, force: Math.Sqrt(shear * shear + axial * axial) / 2).Trail
            .Titled("Solda da chapa no apoio, por cordão"));
        // Ductilidade: a solda não pode ser a peça mais fraca (SCI P358, Check 8: a ≥ 0,5·t_p até f_y 275 MPa, 0,6·t_p acima).
        var ratio = ThroatRatio(p);
        root.Add(new CalcStep
        {
            Id = Prefix + ".garganta",
            Title = "Garganta da solda pela espessura da chapa",
            Formula = $"a = 0,7·s ≥ {ratio.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))}·t_p",
            Symbols = new[] { new TrailSymbol("t_p", p.Thickness, "m", "espessura da chapa"), new TrailSymbol("s", w.Leg, "m", "perna da solda") },
            Value = 0.7 * w.Leg,
            Unit = "m",
            Books = new[] { new BookReference("sci-p358", "chapa de cisalhamento, Check 8") },
            Verdict = new TrailVerdict(0.7 * w.Leg >= ratio * p.Thickness - 1e-9, ratio * p.Thickness / (0.7 * w.Leg)),
        });

        if (supportThickness > 0 && c.Face != SupportFace.ColumnFlange)
        {
            // Alma do apoio: cisalhamento local nos dois lados da chapa e punção (SCI P358, Check 10, uma viga apoiada).
            var support = ConnectionMaterials.Steel(supportSteel ?? beamSteel);
            var area = p.Height * supportThickness;
            root.Add(Nbr8800Connections.ElementShear(area, area, support, shear / 2).Trail.Titled("Cisalhamento local da alma do apoio"));
            var punching = supportThickness * support.Fu / (plate.Fy * Nbr8800.GammaA2);
            root.Add(new CalcStep
            {
                Id = Prefix + ".puncao",
                Title = "Punção da alma do apoio pela chapa",
                Formula = "t_p ≤ t_2·f_u2/(f_yp·γ_a2)",
                Symbols = new[] { new TrailSymbol("t_2", supportThickness, "m", "alma do apoio"), new TrailSymbol("t_p", p.Thickness, "m", "chapa") },
                Value = p.Thickness,
                Unit = "m",
                Books = new[] { new BookReference("sci-p358", "chapa de cisalhamento, Check 10") },
                Verdict = new TrailVerdict(p.Thickness <= punching + 1e-9, p.Thickness / punching),
            });
        }

        return Parts.Close(root);
    }
}
