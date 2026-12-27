using System.Collections.Concurrent;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Catalog;

/// <summary>Uma variante do galpão para o estudo: nome (módulo e tipo de cobertura), documento gerado com as cargas e área coberta (m²).</summary>
public sealed record ShedCandidate(string Label, ModelDocument Document, double Area);

/// <summary>
/// Variante que fechou: documento com os perfis da troca pelo mais leve e as ligações geradas, massa das barras (kg), a
/// parte delas que é contraventamento (X e escoras), massa das ligações (chapas e solda, kg) e o resultado da troca.
/// </summary>
public sealed record ShedOption(string Label, ModelDocument Document, double Mass, double Area, OptimizeResult Result,
    double BracingMass = 0, double ConnectionMass = 0)
{
    /// <summary>Taxa de aço com as ligações (kg/m²): é a que ordena as variantes.</summary>
    public double Rate => (Mass + ConnectionMass) / Area;
}

/// <summary>
/// Estudo do galpão inteiro: cada variante (módulo entre pórticos, alma cheia ou tesoura) passa pela troca pelo mais leve
/// (<see cref="GroupOptimizer"/>, deslocamento do topo H/300) e é verificada de novo com os perfis escolhidos. Ficam só as
/// variantes em que todas as barras atendem e todas as ligações geradas (como "Gerar ligações" faria) atendem, da menor
/// taxa de aço (barras e ligações) para a maior.
/// </summary>
public static class ShedStudy
{
    public static IReadOnlyList<ShedOption> Run(IReadOnlyList<ShedCandidate> candidates, int keep = 3, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // As variantes não dependem umas das outras, e cada uma sozinha usa menos de dois núcleos. Três por vez, no máximo:
            // cada uma guarda o resultado inteiro do galpão dela.
            return Partitioner.Create(candidates, EnumerablePartitionerOptions.NoBuffering).AsParallel().AsOrdered()
                .WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount - 1, 1, 3)).WithCancellation(cancellationToken)
                .Select(c =>
                {
                    progress?.Report(c.Label);
                    return Close(c, cancellationToken);
                }).OfType<ShedOption>().OrderBy(o => o.Rate).Take(keep).ToList();
        }
        catch (AggregateException e)
        {
            // A falha sai como sairia de uma variante por vez.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerExceptions[0]);
            throw;
        }
    }

    /// <summary>Troca pelo mais leve e verificação final de uma variante; nulo quando alguma barra não atende.</summary>
    public static ShedOption? Close(ShedCandidate candidate, CancellationToken cancellationToken = default)
    {
        var doc = candidate.Document;
        var secondOrder = doc.Analysis.PDelta.Enabled;
        // Duas voltas: a ligação gerada fura a barra e muda o C_t (terça na chapa de apoio, NBR 14762 9.6.2 e 9.9); a barra que
        // reprova com ela volta à troca já com as ligações no modelo.
        for (var round = 0; round < 2; round++)
        {
            var r = GroupOptimizer.Run(doc, GroupOptimizer.ByRole(doc), maxAnalyses: secondOrder ? 12 : 8, driftRatio: 300,
                cancellationToken: cancellationToken, secondOrder: secondOrder);
            if (!r.Groups.All(g => g.Ok))
                return null;
            var after = r.Edit.Apply(doc) with { Connections = [] };
            // A troca para quando nenhum grupo muda; a verificação final, com os esforços dos perfis escolhidos, é a que vale.
            if (GroupOptimizer.Analyze(after, secondOrder) is not { } forces)
                return null;
            var model = ModelBridge.ToModel(after);
            if (MemberFails(model, after, forces, cancellationToken))
                return null;

            // Ligações como "Gerar ligações" faria (pontas do cálculo, parafusadas), dimensionadas e verificadas com os esforços
            // finais: a variante mais leve que não fecha nas ligações não serve.
            var made = ConnectionGenerator.GeneratePreferred(model, new ConnectionPreference(), forces).Connections;
            var joined = model.WithConnections(made);
            if (ConnectionChecks.Run(joined, forces).Any(Fails))
                return null;
            after = ConnectionEdits.AddAll(made).Apply(after);
            if (MemberFails(joined, after, forces, cancellationToken))
            {
                doc = after;
                continue;
            }

            return Option(candidate, after, r, joined);
        }

        return null;
    }

    private static bool MemberFails(StructuralModel model, ModelDocument doc, IDesignForces forces, CancellationToken cancellationToken)
    {
        using (ProfileScope.For(doc))
            return GroupOptimizer.Steel(model).Check(model, forces, doc.Members.Keys.ToList(), cancellationToken).Any(x => x.Status == CheckStatus.Fails);
    }

    private static ShedOption Option(ShedCandidate candidate, ModelDocument after, OptimizeResult r, StructuralModel joined)
    {
        var mass = Catalogs.Quantities.Quantities.Of(after.Members.Values).Sum(l => l.Mass);
        var braced = after.BracingPairs.SelectMany(p => new[] { p.MemberA, p.MemberB }).ToHashSet();
        // Contraventamento: os X e as barras de travamento entre pórticos (escoras, travamento do banzo); as diagonais da
        // tesoura também têm o papel Brace, mas ficam no plano do pórtico (y constante).
        var bracing = Catalogs.Quantities.Quantities.Of(after.Members.Values.Where(m => braced.Contains(m.Id)
            || m.Design?.Role == MemberRole.Brace && Math.Abs(m.Start.Y - m.End.Y) > 1e-6)).Sum(l => l.Mass);
        return new ShedOption(candidate.Label, after, mass, candidate.Area, r, bracing, ConnectionQuantities.Of(joined).SteelMass);
    }

    /// <summary>
    /// Ligação que não atende ou não pôde ser montada. O nó de tubo em vários planos fora das tabelas da EN 1993-1-8 é
    /// pendência, não reprovação, quando é o único passo que reprova (como na verificação das ligações).
    /// </summary>
    private static bool Fails(ConnectionCheckResult r)
    {
        if (r.Problem is not null || r.Trail is not { } t)
            return true;
        if (t.Verdict?.Ok == true)
            return false;
        var failing = t.All().Where(x => x.Verdict is { Ok: false } && x.Steps.Count == 0).ToList();
        return failing.Count == 0 || failing.Any(x => x.Id != BracingDesign.MultiplanarId);
    }
}
