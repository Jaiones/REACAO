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
    private const string Prefix = "ligacao.cantoneiras";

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
    /// <param name="beamDepth">Altura d da viga (m); zero não verifica a alma da viga na linha dos parafusos.</param>
    public static CalcStep Check(DoubleAngleConnection c, double beamWeb, ConnectionSteel beamSteel, double support, ConnectionSteel supportSteel, double shear, double beamDepth = 0)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!(beamWeb > 0) || !(support > 0) || !(shear >= 0))
        {
            throw new ArgumentException("Espessuras precisam ser positivas e a cortante não pode ser negativa.");
        }

        var a = c.Angles;
        var angle = ConnectionMaterials.Steel(a.Steel);
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: duas cantoneiras de alma" };

        // Lado da viga.
        var b = c.BeamBolts;
        var boltB = ConnectionMaterials.Bolt(b.Grade);
        var e2 = a.LegOnBeam - b.EndDistance - (b.Columns - 1) * b.Gauge / 2;
        var perPlane = Parts.EccentricBoltForce(b, shear / 2, e2);
        var side = root.Add(new CalcStep { Id = "ligacao.cantoneiras.viga", Title = "Lado da viga" });
        side.Add(Bolts(b, e2, shear, perPlane));
        side.Add(Nbr8800Connections.BoltShear(b.Diameter, boltB, b.ThreadsInShearPlane, planes: 1, force: perPlane).Trail
            .Titled("Parafuso, por plano de corte"));
        Parts.Spacing(side, b, a.Thickness, Prefix);
        side.Add(Parts.Bearing(b, a.Thickness, angle, perPlane, "Pressão de contato na cantoneira", edge: true));
        side.Add(Parts.Bearing(b, beamWeb, ConnectionMaterials.Steel(beamSteel), 2 * perPlane, "Pressão de contato na alma da viga", edge: false));
        Parts.Element(side, a.Length, a.Thickness, b, angle, shear / 2, e2, "aba na viga", Prefix);
        if (beamDepth > 0)
        {
            // Alma da viga na linha dos parafusos, bruta d·t_w e líquida sem os furos (6.5.5), como na chapa de cisalhamento;
            // faltava nas cantoneiras (revisão dos modos de falha, 26/12).
            var hole = Nbr8800Tension.HoleWidth(Nbr8800Connections.Hole(b.Diameter, HoleKind.Standard).Width);
            side.Add(Nbr8800Connections.ElementShear(beamDepth * beamWeb, (beamDepth - b.Rows * hole) * beamWeb, ConnectionMaterials.Steel(beamSteel), shear).Trail
                .Titled("Cisalhamento da alma da viga"));
        }

        // Lado do apoio.
        var s = c.SupportBolts;
        var boltS = ConnectionMaterials.Bolt(s.Grade);
        var each = shear / (2 * s.Count);
        side = root.Add(new CalcStep { Id = "ligacao.cantoneiras.apoio", Title = "Lado do apoio" });
        side.Add(Nbr8800Connections.BoltShear(s.Diameter, boltS, s.ThreadsInShearPlane, planes: 1, force: each).Trail
            .Titled("Parafuso, corte simples"));
        Parts.Spacing(side, s, a.Thickness, Prefix);
        side.Add(Parts.Bearing(s, a.Thickness, angle, each, "Pressão de contato na cantoneira", edge: true));
        side.Add(Parts.Bearing(s, support, ConnectionMaterials.Steel(supportSteel), each, "Pressão de contato no apoio", edge: false));
        Parts.Element(side, a.Length, a.Thickness, s, angle, shear / 2, 0, "aba no apoio", Prefix);

        return Parts.Close(root);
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
}
