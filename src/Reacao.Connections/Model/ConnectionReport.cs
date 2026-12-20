using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Tipo de peça nas listagens da ligação, como na tabela de aproveitamentos máximos do fluxo de referência.</summary>
public enum ReportPartKind
{
    /// <summary>A ligação inteira (análise que não chegou à carga).</summary>
    Connection,

    /// <summary>Trechos das barras.</summary>
    Members,

    /// <summary>Chapas.</summary>
    Plates,

    /// <summary>Parafusos.</summary>
    Bolts,

    /// <summary>Chumbadores.</summary>
    Anchors,

    /// <summary>Soldas.</summary>
    Welds,
}

/// <summary>Linha do resumo: o maior aproveitamento de um tipo de peça e a verificação que o dá.</summary>
public sealed record ReportSummaryRow(ReportPartKind Kind, double Utilization, string Title, int Part, bool Ok);

/// <summary>Forças num chumbador numa combinação (kN): tração (positiva) e cortante no plano da placa.</summary>
public sealed record AnchorForce(string Combination, int Operation, int Anchor, double Tension, double Shear);

/// <summary>
/// Listagens da ligação para o memorial (8.8e, ADR 0163; sem pranchas): o resumo pelos tipos de peça, as verificações
/// ponto a ponto (<see cref="ConnectionFem.Check"/>) e as forças em cada chumbador por combinação.
/// </summary>
public static class ConnectionReport
{
    /// <summary>
    /// Resumo: para cada tipo de peça que tem verificação, a de maior aproveitamento. O tipo sai do número da peça:
    /// 0 é a ligação, negativo é barra, positivo é a operação (chapa, parafusos, chumbadores ou solda).
    /// </summary>
    public static IReadOnlyList<ReportSummaryRow> Summary(GenericConnection c, IEnumerable<PartCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(checks);
        ReportPartKind Kind(int part) => part switch
        {
            0 => ReportPartKind.Connection,
            < 0 => ReportPartKind.Members,
            _ => c.Operations.FirstOrDefault(o => o.Id == part) switch
            {
                BoltOperation => ReportPartKind.Bolts,
                AnchorOperation => ReportPartKind.Anchors,
                WeldOperation => ReportPartKind.Welds,
                _ => ReportPartKind.Plates,
            },
        };
        return checks.GroupBy(x => Kind(x.Part))
            .Select(g => g.MaxBy(x => x.Utilization)!)
            .Select(x => new ReportSummaryRow(Kind(x.Part), x.Utilization, x.Title, x.Part, x.Ok))
            .OrderBy(x => x.Kind)
            .ToList();
    }

    /// <summary>Forças em cada chumbador, uma linha por combinação e chumbador, das análises de cada combinação.</summary>
    public static IReadOnlyList<AnchorForce> AnchorForces(GenericConnection c, IEnumerable<(string Combination, ConnectionFemResult Fem)> analyses)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(analyses);
        var anchors = c.Operations.OfType<AnchorOperation>().Select(a => a.Id).ToHashSet();
        return analyses.SelectMany(a => a.Fem.BoltLinks.Where(l => anchors.Contains(l.Operation)).Select(l =>
            {
                var f = a.Fem.Result.MemberEnd(l.Member);
                return new AnchorForce(a.Combination, l.Operation, l.Bolt, Math.Max(f.FxJ, 0), Math.Sqrt(f.FyJ * f.FyJ + f.FzJ * f.FzJ));
            }))
            .ToList();
    }
}
