using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Verificação montada da chapa de extremidade (roteiro 8.2a, ADR 0160), só à força cortante, sobre as verificações por
/// componente de <see cref="Nbr8800Connections"/> (ADR 0055). A cortante passa da alma para a chapa pelos dois cordões
/// verticais da alma (como em Pfeil, 8. ed., problema resolvido 4.6.7) e da chapa para o apoio pelos parafusos, V/n em
/// cada um, em corte simples. A chapa trabalha em faixas, uma por coluna de parafusos, na altura do grupo; a distância do furo à borda
/// lateral sai da largura da chapa.
/// </summary>
public static class EndPlateDesign
{
    private const string Prefix = "ligacao.chapa-extremidade";

    /// <summary>
    /// Verifica a ligação para a reação de cálculo <paramref name="shear"/> (kN). Devolve a trilha: um passo por
    /// verificação, com o veredito; o passo raiz traz o maior aproveitamento.
    /// </summary>
    /// <param name="c">A ligação.</param>
    /// <param name="beamWeb">Espessura da alma da viga apoiada (m).</param>
    /// <param name="beamSteel">Aço da viga (nome do catálogo).</param>
    /// <param name="support">Espessura da parte do apoio onde a chapa se parafusa (m).</param>
    /// <param name="supportSteel">Aço do apoio (nome do catálogo).</param>
    /// <param name="shear">V_Sd (kN).</param>
    public static CalcStep Check(EndPlateConnection c, double beamWeb, ConnectionSteel beamSteel, double support, ConnectionSteel supportSteel, double shear)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (!(beamWeb > 0) || !(support > 0) || !(shear >= 0))
        {
            throw new ArgumentException("Espessuras precisam ser positivas e a cortante não pode ser negativa.");
        }

        var p = c.Plate;
        var plate = ConnectionMaterials.Steel(p.Steel);
        var side = (p.Width - (c.Bolts.Columns - 1) * c.Bolts.Gauge) / 2;
        if (!(side > 0))
        {
            throw new ArgumentException("Os parafusos não cabem na largura da chapa.");
        }

        var b = c.Bolts with { EndDistance = side };
        var each = shear / b.Count;
        var root = new CalcStep { Id = Prefix, Title = $"Ligação {c.Id}: chapa de extremidade" };
        root.Add(Nbr8800Connections.BoltShear(b.Diameter, ConnectionMaterials.Bolt(b.Grade), b.ThreadsInShearPlane, planes: 1, force: each).Trail
            .Titled("Parafuso, corte simples"));
        Parts.Spacing(root, b, p.Thickness, Prefix);
        root.Add(Parts.Bearing(b, p.Thickness, plate, each, "Pressão de contato na chapa", edge: true));
        root.Add(Parts.Bearing(b, support, ConnectionMaterials.Steel(supportSteel), each, "Pressão de contato no apoio", edge: false));
        // shortcut: a faixa vai só na altura do grupo (a favor da segurança na chapa mais alta que o grupo); trocar
        // quando o modelo disser onde o grupo fica na chapa.
        var strip = Math.Min(p.Height, (b.Rows - 1) * b.Pitch + 2 * b.EdgeDistance);
        Parts.Element(root, strip, p.Thickness, b with { Columns = 1 }, plate, shear / b.Columns, 0, "chapa, por coluna de parafusos", Prefix);

        var w = c.WebWeld;
        root.Add(Nbr8800Connections.FilletWeld(w.Leg, w.Length, w.ElectrodeStrength, force: shear / 2).Trail
            .Titled("Solda da alma na chapa, por cordão"));
        var web = w.Length * beamWeb;
        root.Add(Nbr8800Connections.ElementShear(web, web, ConnectionMaterials.Steel(beamSteel), shear).Trail
            .Titled("Cisalhamento da alma da viga junto à solda"));
        return Parts.Close(root);
    }
}
