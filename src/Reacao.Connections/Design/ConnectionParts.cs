using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>Um passo com veredito atribuído a uma peça da ligação.</summary>
/// <param name="Part">
/// Peça, no mesmo número das <see cref="Model.PartSolid"/>: id da operação em <see cref="Model.ConnectionTemplates.ToGeneric"/>
/// (chapa, grupo de parafusos ou chumbadores, solda) ou −id da barra.
/// </param>
/// <param name="Title">Título do passo.</param>
/// <param name="Utilization">Aproveitamento do passo.</param>
/// <param name="Ok">Atende.</param>
public sealed record PartCheck(int Part, string Title, double Utilization, bool Ok);

/// <summary>
/// Resultado por peça (ADR 0161, como no CYPE Connect): cada passo com veredito da trilha vai para a peça que ele confere,
/// para a janela mostrar o aproveitamento de cada chapa, parafuso, solda e barra e pintar a peça na vista 3D.
/// </summary>
public static class ConnectionParts
{
    /// <summary>
    /// Os passos com veredito de <paramref name="trail"/> (de <see cref="ConnectionChecks"/>, <see cref="SpliceDesign"/> ou
    /// <see cref="ColumnBaseDesign"/>) com a peça de cada um. Peças simétricas (as duas cantoneiras, as duas talas) recebem o
    /// mesmo passo. Ligação genérica ainda não tem verificação: lista vazia.
    /// </summary>
    public static IReadOnlyList<PartCheck> ByPart(SteelConnection c, CalcStep trail)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(trail);
        var result = new List<PartCheck>();
        Walk(trail, null);
        return result;

        void Walk(CalcStep step, string? side)
        {
            if (step.Verdict is { } v && step != trail)
            {
                foreach (var part in Parts(c, step, side))
                {
                    result.Add(new PartCheck(part, step.Title, v.Utilization, v.Ok));
                }
            }

            foreach (var child in step.Steps)
            {
                Walk(child, side ?? (child.Id is "ligacao.cantoneiras.viga" or "ligacao.cantoneiras.apoio" ? child.Id : null));
            }
        }
    }

    // Títulos e ids são os das próprias classes de verificação desta pasta; um teste confere que todo passo com veredito
    // cai numa peça que existe na genérica equivalente.
    private static int[] Parts(SteelConnection c, CalcStep step, string? side)
    {
        var t = step.Title.ToLowerInvariant();
        var bolt = t.Contains("parafuso") || step.Id.EndsWith(".espacamento") || step.Id.EndsWith(".gabarito") || step.Id.EndsWith(".borda") || step.Id.EndsWith(".borda-max");
        var (beam, support) = (-c.SupportedMember, -c.SupportingMember);
        return c switch
        {
            ShearPlateConnection => bolt ? [3] : t.Contains("solda") ? [4] : t.Contains("alma da viga") ? [beam] : t.Contains("apoio") ? [support] : [2],
            EndPlateConnection => bolt ? [3] : t.Contains("solda da alma") ? [5] : t.Contains("solda") ? [4]
                : t.Contains("alma da viga") ? [beam] : t.Contains("apoio") ? [support] : [2],
            DoubleAngleConnection when side == "ligacao.cantoneiras.apoio" => bolt ? [4, 7] : t.Contains("apoio") && !t.Contains("aba") ? [support] : [3, 6],
            DoubleAngleConnection => bolt ? [8] : t.Contains("alma da viga") ? [beam] : [2, 5],
            SpliceConnection s => (t.Contains("mesa") || step.Id.Contains(".mesa"), bolt, t.Contains("tala")) switch
            {
                (true, true, _) => [2, 3, 5, 6],
                (true, _, true) => [1, 4],
                (false, true, _) => [9, 10],
                (false, _, true) => [7, 8],
                _ => [-s.MemberA, -s.MemberB],
            },
            // shortcut: o chumbador não tem passo próprio na trilha da base (só entra no veredito geral); separar quando a
            // NBR 8800 6.7 ganhar passo do chumbador em Codes.
            ColumnBaseConnection b => b.ShearLug is not null && t.StartsWith("placa de cisalhamento") ? [4] : [1],
            _ => [],
        };
    }
}
