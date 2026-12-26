using Reacao.Codes.Design;
using Reacao.Editor.Document;

namespace Reacao.Editor.Catalog;

/// <summary>Uma variante do galpão para o estudo: nome (módulo e tipo de cobertura), documento gerado com as cargas e área coberta (m²).</summary>
public sealed record ShedCandidate(string Label, ModelDocument Document, double Area);

/// <summary>
/// Variante que fechou: documento com os perfis da troca pelo mais leve, massa das barras (kg) e o resultado da troca
/// (grupos, deslocamento do topo).
/// </summary>
public sealed record ShedOption(string Label, ModelDocument Document, double Mass, double Area, OptimizeResult Result)
{
    /// <summary>Taxa de aço (kg/m²).</summary>
    public double Rate => Mass / Area;
}

/// <summary>
/// Estudo do galpão inteiro: cada variante (módulo entre pórticos, alma cheia ou tesoura) passa pela troca pelo mais leve
/// (<see cref="GroupOptimizer"/>, deslocamento do topo H/300) e é verificada de novo com os perfis escolhidos. Ficam só as
/// variantes em que todas as barras atendem, da menor taxa de aço para a maior.
/// </summary>
/// <remarks>Só as barras: as ligações não entram na comparação (a troca já avisa a ligação que deixa de atender).</remarks>
public static class ShedStudy
{
    public static IReadOnlyList<ShedOption> Run(IReadOnlyList<ShedCandidate> candidates, int keep = 3, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var options = new List<ShedOption>();
        foreach (var c in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(c.Label);
            if (Close(c, cancellationToken) is { } option)
                options.Add(option);
        }

        return options.OrderBy(o => o.Rate).Take(keep).ToList();
    }

    /// <summary>Troca pelo mais leve e verificação final de uma variante; nulo quando alguma barra não atende.</summary>
    public static ShedOption? Close(ShedCandidate candidate, CancellationToken cancellationToken = default)
    {
        var doc = candidate.Document;
        var secondOrder = doc.Analysis.PDelta.Enabled;
        var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: secondOrder ? 12 : 8, driftRatio: 300,
            cancellationToken: cancellationToken, secondOrder: secondOrder);
        if (!r.Groups.All(g => g.Ok))
            return null;
        var after = r.Edit.Apply(doc);
        // A troca para quando nenhum grupo muda; a verificação final, com os esforços dos perfis escolhidos, é a que vale.
        if (GroupOptimizer.Analyze(after, secondOrder) is not { } forces)
            return null;
        var model = ModelBridge.ToModel(after);
        using (ProfileScope.For(after))
        {
            var checks = GroupOptimizer.Steel(model).Check(model, forces, after.Members.Keys.ToList(), cancellationToken);
            if (checks.Any(x => x.Status == CheckStatus.Fails))
                return null;
        }

        var mass = Catalogs.Quantities.Quantities.Of(after.Members.Values).Sum(l => l.Mass);
        return new ShedOption(candidate.Label, after, mass, candidate.Area, r);
    }
}
