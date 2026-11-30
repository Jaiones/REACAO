using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Etapa de construção: barras que entram, barras que saem e cargas aplicadas na etapa (as cargas das etapas
/// anteriores continuam atuando).
/// </summary>
public sealed record ConstructionStage(string Name)
{
    public IReadOnlyList<Member> Add { get; init; } = Array.Empty<Member>();
    public IReadOnlyList<Member> Remove { get; init; } = Array.Empty<Member>();
    public LoadCase? Loads { get; init; }
}

/// <summary>
/// Construção em etapas (análise incremental linear): cada etapa é resolvida na estrutura que existe naquele
/// momento e os resultados se acumulam. Uma barra entra sem esforço, na posição deformada dos seus nós; ao sair,
/// as forças que ela recebia dos nós passam para o resto da estrutura. Barras que nunca entraram não existem.
/// Referência: princípio da superposição aplicado por etapas (Martha, Métodos Básicos da Análise de Estruturas,
/// cap. 4); validado pelo Exemplo 1-027 do manual de verificação do SAP2000.
/// </summary>
public static class StagedConstructionAnalysis
{
    /// <summary>Devolve o estado acumulado ao fim de cada etapa.</summary>
    public static IReadOnlyList<CombinedResult> Run(StructuralModel model, IReadOnlyList<ConstructionStage> stages)
    {
        var inactive = model.Members.Select(m => m.Id).ToHashSet();
        var parts = new List<(AnalysisResult, double, IReadOnlySet<int>)>();
        var results = new List<CombinedResult>();
        foreach (var stage in stages)
        {
            var before = new CombinedResult(stage.Name, parts.ToList(), new HashSet<int>(inactive), Array.Empty<string>());
            var loadCase = new LoadCase(stage.Name, stage.Loads?.IncludeSelfWeight ?? false);
            if (stage.Loads is not null)
            {
                CopyLoads(stage.Loads, loadCase);
            }

            foreach (var m in stage.Remove)
            {
                if (inactive.Contains(m.Id))
                {
                    throw new ArgumentException($"A etapa \"{stage.Name}\" remove a barra {m.Id}, que não está na estrutura.");
                }

                // O que os nós entregavam à barra passa a carregar o resto da estrutura.
                var f = before.NodeForces(m.Id);
                loadCase.Add(new NodalLoad(m.Start, f[0], f[1], f[2], f[3], f[4], f[5]));
                loadCase.Add(new NodalLoad(m.End, f[6], f[7], f[8], f[9], f[10], f[11]));
                inactive.Add(m.Id);
            }

            foreach (var m in stage.Add)
            {
                inactive.Remove(m.Id);
            }

            var active = new HashSet<int>(inactive);
            var increment = LinearStaticAnalysis.RunOnce(
                model, loadCase, new LinearStaticAnalysis.SolveOptions { Inactive = active }, out _);
            parts.Add((increment, 1.0, active));
            results.Add(new CombinedResult(stage.Name, parts.ToList(), active, increment.Notes));
        }

        return results;
    }

    private static void CopyLoads(LoadCase source, LoadCase target)
    {
        foreach (var l in source.NodalLoads) target.Add(l);
        foreach (var l in source.UniformLoads) target.Add(l);
        foreach (var l in source.DistributedLoads) target.Add(l);
        foreach (var l in source.PointLoads) target.Add(l);
        foreach (var l in source.PointMoments) target.Add(l);
        foreach (var l in source.DistributedMoments) target.Add(l);
        foreach (var l in source.TemperatureLoads) target.Add(l);
        foreach (var l in source.Elongations) target.Add(l);
        foreach (var l in source.SupportDisplacements) target.Add(l);
    }
}
