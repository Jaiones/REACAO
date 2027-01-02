using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

/// <summary>Cálice de fundação com colarinho, num plano de flexão (kN, m, m², kN/m²).</summary>
/// <param name="Eccentricity">Md/(Nd·h).</param>
/// <param name="MinimumEmbedment">Embutimento mínimo da Tabela 15, e 40 cm.</param>
/// <param name="Front">Hsfd, resultante das pressões no alto da parede frontal, com γn.</param>
/// <param name="Rear">Hspd, na parede posterior (só com chaves), com γn.</param>
/// <param name="Base">Força que chega à fundação sob o pilar, Nbd; com chaves, a normal toda, pela área de fora do colarinho.</param>
/// <param name="HorizontalSteel">Armadura horizontal principal em cada parede (soma dos dois ramos), no terço de cima.</param>
/// <param name="VerticalSteel">Armadura vertical principal em cada canto do colarinho; com chaves, em cada parede transversal.</param>
/// <param name="HorizontalStirrups">Estribos horizontais em cada parede, nos dois terços de baixo.</param>
/// <param name="VerticalStirrups">Estribos verticais em cada parede longitudinal, entre os cantos.</param>
/// <param name="WallStress">Compressão do pilar na parede frontal em 0,2·Lemb (7.7.3.6); com chaves, a da parede comprimida.</param>
/// <param name="StrutStress">Biela da parede longitudinal (0 com chaves).</param>
/// <param name="TanBeta">Inclinação da biela da parede longitudinal (0 com chaves).</param>
/// <param name="Anchorage">Comprimento que sobra para ancorar a armadura do pilar (lisa ou rugosa) ou para a emenda dela com a do colarinho.</param>
public sealed record SocketResult(double Eccentricity, double MinimumEmbedment, double Front, double Rear, double Base, double HorizontalSteel, double VerticalSteel,
    double HorizontalStirrups, double VerticalStirrups, double WallStress, double WallLimit, double StrutStress, double StrutLimit, double TanBeta, double Anchorage)
{
    public bool WallOk => WallStress <= WallLimit;

    public bool StrutOk => StrutStress <= StrutLimit;

    /// <summary>Acima de tg β = 2 a parede longitudinal é viga em balanço, e não consolo.</summary>
    public bool AngleOk => TanBeta <= 2 + 1e-9;
}

/// <summary>
/// Cálice de fundação com colarinho (ABNT NBR 9062:2017, 7.7) num plano de flexão. Interface lisa ou rugosa: equilíbrio do
/// trecho embutido com atrito nas duas paredes e na base (7.7.3.1), com enb = h/4, a = Lemb/10 e μ de 0,3 ou 0,6 na grande
/// excentricidade (Md/(Nd·h) ≥ 2), enb = 0, a = Lemb/6 e μ de 0 ou 0,3 na pequena (≤ 0,15) e interpolação entre elas. Hsfd
/// vai às paredes longitudinais pela armadura horizontal (7.7.3.5), e cada uma é um consolo engastado na fundação: tirante no
/// canto e biela até 0,15 da medida de fora (El Debs, Concreto pré-moldado, 2000, p. 177-178). Com chaves: seção vazada
/// do colarinho com Md + Vd·Lemb e as resultantes de 7.7.4.3.
/// shortcut: um plano por vez; na flexão oblíqua, some as armaduras dos dois (El Debs, p. 177).
/// </summary>
public static class SocketFoundation
{
    /// <summary>γn do colarinho com pilares engastados e vigas articuladas (7.7.1.2).</summary>
    public const double AdditionalFactor = 1.2;

    /// <summary>Embutimento mínimo do pilar comprimido (Tabela 15, com interpolação, e 7.7.2.4).</summary>
    public static double MinimumEmbedment(double eccentricity, double h, SocketInterface kind)
    {
        var t = Share(eccentricity);
        return Math.Max(0.40, (kind == SocketInterface.Keyed ? 1.2 + 0.4 * t : 1.5 + 0.5 * t) * h);
    }

    // 0 na pequena excentricidade, 1 na grande.
    private static double Share(double eccentricity) => Math.Clamp((eccentricity - 0.15) / (2 - 0.15), 0, 1);

    /// <param name="nd">Normal de cálculo, kN (compressão).</param>
    /// <param name="md">Momento de cálculo no topo do colarinho, com a 2ª ordem, kN·m.</param>
    /// <param name="vd">Cortante de cálculo no topo do colarinho, no sentido que aumenta o momento, kN.</param>
    /// <param name="h">Lado do pilar no plano do momento, m.</param>
    /// <param name="b">O outro lado, m.</param>
    /// <param name="embedment">Embutimento Lemb, m.</param>
    /// <param name="wall">Espessura do colarinho, m (15 cm no mínimo).</param>
    /// <param name="gap">Folga entre o pilar e o colarinho, m.</param>
    /// <param name="concrete">O mais fraco entre o pilar, o enchimento e o colarinho (7.7.3.6).</param>
    /// <param name="collar">Altura do colarinho acima da fundação, m; nula, igual ao embutimento.</param>
    /// <param name="minimum">Falso deixa as armaduras como calculadas, sem estribos, para somar os dois planos antes de <see cref="WithMinimum"/>.</param>
    public static SocketResult Design(double nd, double md, double vd, double h, double b, double embedment, double wall, double gap, SocketInterface kind,
        ConcreteDesignParameters concrete, double fyk = 500_000, double gammaN = AdditionalFactor, double? collar = null, bool minimum = true)
    {
        if (!(nd > 0))
            throw new ArgumentException("O pilar tracionado não é calculado: a norma pede embutimento de 2·h e interface que não seja lisa (NBR 9062, 7.7.2.2).");
        var height = collar ?? embedment;
        if (!(md >= 0 && vd >= 0 && h > 0 && b > 0 && embedment > 0 && gap >= 0 && height > 0 && height <= embedment + 1e-9 && gammaN >= 1))
            throw new ArgumentException("Exige Md e Vd não negativos, medidas maiores que zero, colarinho até a altura do embutimento e γn de 1 ou mais.");
        if (wall < 0.15 - 1e-9)
            throw new ArgumentException("A parede do colarinho tem no mínimo 15 cm (NBR 9062, 7.7.5.1).");
        var (outerH, outerB) = (h + 2 * (gap + wall), b + 2 * (gap + wall));
        var (e, fyd) = (md / (nd * h), Nbr6118.Fyd(fyk));
        var t = Share(e);
        var strutLimit = StrutAndTie.StrutStrength(StrutNode.Ccc, concrete);
        double front, rear = 0, bottom, vertical, stress, limit, strut = 0, tan = 0;
        if (kind == SocketInterface.Keyed)
        {
            var dc = outerH - wall;
            var moment = md + vd * embedment;
            front = gammaN * (moment + nd * 0.5 * dc) / (2.60 * dc);
            rear = gammaN * Math.Max(0, (moment - nd * 0.4 * dc) / (0.63 * dc));
            bottom = nd;
            // Seção vazada com a compressão na parede frontal e o tirante na posterior; γn não alivia pela normal.
            vertical = Math.Max(0, gammaN * moment / dc - nd / 2) / fyd;
            (stress, limit) = ((gammaN * moment / dc + gammaN * nd / 2) / (outerB * wall), concrete.RectangleStress());
        }
        else
        {
            var large = Embedded(nd, md, vd, h, embedment, kind == SocketInterface.Smooth ? 0.3 : 0.6, h / 4, embedment / 10);
            var small = Embedded(nd, md, vd, h, embedment, kind == SocketInterface.Smooth ? 0 : 0.3, 0, embedment / 6);
            double Between(double s, double l) => s + (l - s) * t;
            front = gammaN * Between(small.Front, large.Front);
            bottom = Between(small.Base, large.Base);
            // Consolo de cada parede longitudinal: Hsfd/2 a (altura − a) da fundação.
            var lever = 0.85 * outerH - wall / 2;
            var (tanSmall, tanLarge) = ((height - embedment / 6) / lever, (height - embedment / 10) / lever);
            if (!(tanSmall > 0))
                throw new ArgumentException("O colarinho é baixo demais para o embutimento: aumente a altura dele.");
            tan = tanLarge;
            var tie = gammaN * Between(small.Front * tanSmall, large.Front * tanLarge) / 2;
            vertical = tie / fyd;
            if (tan <= 0.5) // muito curto: atrito-cisalhamento (7.3.5.4), μ = 1,4 monolítico
                vertical = Math.Max(vertical, 0.8 * front / 2 / (1.4 * fyd));
            var beta = Math.Atan(tan);
            strut = front / 2 / Math.Cos(beta) / (0.15 * outerH * Math.Sin(beta) * wall);
            (stress, limit) = (front / (0.2 * embedment * b), 0.4 * concrete.Fcd);
        }

        var result = new SocketResult(e, MinimumEmbedment(e, h, kind), front, rear, bottom, Math.Max(front, rear) / (2 * fyd), vertical, 0, 0, stress, limit, strut, strutLimit, tan,
            kind == SocketInterface.Keyed ? embedment : embedment / 2);
        return minimum ? WithMinimum(result, wall, kind) : result;
    }

    /// <summary>As armaduras de <paramref name="r"/> com as mínimas de 7.7.5.7, lidas como de cada parede (0,25 cm² por cm de espessura), e os estribos delas.</summary>
    public static SocketResult WithMinimum(SocketResult r, double wall, SocketInterface kind)
    {
        ArgumentNullException.ThrowIfNull(r);
        var least = 0.25e-2 * wall;
        var vertical = Math.Max(r.VerticalSteel, kind == SocketInterface.Keyed ? least : least / 2);
        return r with { HorizontalSteel = Math.Max(r.HorizontalSteel, least), VerticalSteel = vertical, HorizontalStirrups = 0.25 * vertical, VerticalStirrups = 0.40 * vertical };
    }

    /// <summary>Taxa da armadura de flexão da sapata sem outra informada: a mínima de laje (NBR 6118, Tabelas 17.3 e 19.1).</summary>
    public const double LeastSlabSteel = 0.0015;

    /// <summary>
    /// Punção da sapata no fundo do cálice, com a reação do solo de dentro do contorno descontada e o contorno de maior
    /// aproveitamento até 2·d (<see cref="FoundationDesigner.FlexiblePunching"/>; NBR 6118, 19.5). A normal toda e o momento na
    /// base, na área de fora do colarinho (NBR 9062, 7.7.4.6), e, na interface lisa ou rugosa, também <see cref="SocketResult.Base"/> na
    /// área do pilar, centrada, porque o momento sai pelas paredes; vale o pior.
    /// </summary>
    /// <param name="bottom">Espessura da sapata sob o pilar, m (20 cm no mínimo, 7.7.5.1).</param>
    /// <param name="cover">Cobrimento da armadura de baixo, m.</param>
    /// <param name="rho">Taxa da armadura de flexão da sapata nas duas direções (média geométrica).</param>
    /// <param name="across">Momento na base da sapata no outro plano, kN·m.</param>
    /// <returns>Aproveitamento, distância do contorno à face (m), força (kN), τSd e τRd (kN/m²).</returns>
    public static (double Utilization, double Distance, double Force, double TauSd, double TauRd) Punching(SocketResult r, double nd, double md, double vd, double h, double b, double embedment, double wall,
        double gap, SocketInterface kind, double footingA, double footingB, double bottom, double cover, double rho, ConcreteDesignParameters concrete, double across = 0)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (!(bottom >= 0.20 - 1e-9 && bottom - cover > 0.01 && rho >= 0))
            throw new ArgumentException("A sapata precisa de 20 cm ou mais sob o pilar (NBR 9062, 7.7.5.1).");
        (double Utilization, double Distance, double Perimeter, double Force, double TauSd, double TauRd) Around(double n, double m, double other, double around)
        {
            var footing = new FootingData(footingA, footingB, bottom, h + around, b + around, cover, concrete.FckMPa, 1);
            return footingA >= footing.Ap && footingB >= footing.Bp ? FoundationDesigner.FlexiblePunching(n, m, other, footing, rho, rho, concrete)
                : throw new ArgumentException("A sapata precisa ser maior que o colarinho em planta.");
        }

        var p = Around(nd, md + vd * (embedment + bottom), across, 2 * (gap + wall));
        if (kind != SocketInterface.Keyed && Around(r.Base, 0, 0, 0) is var column && column.Utilization > p.Utilization)
            p = column;
        return (p.Utilization, p.Distance, p.Force, p.TauSd, p.TauRd);
    }

    /// <summary>
    /// Equilíbrio do trecho embutido: Hsf a <paramref name="a"/> do topo, a reação de trás a a da base, Nb a enb do eixo e atrito μ
    /// nas três faces. Com enb = h/4 e a = Lemb/10 é a equação de 7.7.3.1.
    /// </summary>
    public static (double Front, double Base) Embedded(double nd, double md, double vd, double h, double embedment, double friction, double enb, double a)
    {
        var nb = (nd - friction * vd) / (1 + friction * friction);
        var front = (md + vd * (embedment - a + friction * h / 2) - nb * (enb + friction * a - friction * friction * h / 2)) / (embedment - 2 * a + friction * h);
        return (Math.Max(0, front), nb);
    }
}
