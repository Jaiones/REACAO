using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Verificação montada da chapa de cisalhamento (roteiro 8.2a, ADR 0160), só à força cortante, sobre as verificações por
/// componente de <see cref="Nbr8800Connections"/> (ADR 0055). A chapa é soldada no apoio (dois cordões) e parafusada na
/// alma da viga em corte simples. Os parafusos levam V com a excentricidade e, da face do apoio ao centro do grupo, pelo
/// método elástico (Pfeil, 8. ed., item 3.4.2); a solda leva só V, metade em cada cordão.
/// </summary>
public static class ShearPlateDesign
{
    private const string Prefix = "ligacao.chapa-cisalhamento";

    /// <summary>
    /// Verifica a ligação para a reação de cálculo <paramref name="shear"/> (kN). Devolve a trilha: um passo por
    /// verificação, com o veredito; o passo raiz traz o maior aproveitamento.
    /// </summary>
    /// <param name="c">A ligação.</param>
    /// <param name="beamWeb">Espessura da alma da viga apoiada (m).</param>
    /// <param name="beamSteel">Aço da viga (nome do catálogo).</param>
    /// <param name="shear">V_Sd (kN).</param>
    public static CalcStep Check(ShearPlateConnection c, double beamWeb, string beamSteel, double shear)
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

        var force = Parts.EccentricBoltForce(b, shear, e);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: chapa de cisalhamento" };
        root.Add(new CalcStep
        {
            Id = Prefix + ".forca-parafuso",
            Title = "Força no parafuso mais solicitado",
            Formula = "F = √[(V/n + V·e·x/Σr²)² + (V·e·y/Σr²)²]",
            Symbols = new[]
            {
                new TrailSymbol("V", shear, "kN", "cortante de cálculo"),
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
        root.Add(Parts.Bearing(b, beamWeb, ConnectionMaterials.Steel(beamSteel), force, "Pressão de contato na alma da viga", edge: false));
        Parts.Element(root, p.Height, p.Thickness, b, plate, shear, e, "chapa", Prefix);

        var w = c.Weld;
        root.Add(Nbr8800Connections.FilletWeld(w.Leg, w.Length, w.ElectrodeStrength, force: shear / 2).Trail
            .Titled("Solda da chapa no apoio, por cordão"));
        return Parts.Close(root);
    }
}
