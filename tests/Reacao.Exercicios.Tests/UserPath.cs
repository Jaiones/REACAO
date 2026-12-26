using System.Collections.Immutable;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Session;

namespace Reacao.Solver.Tests;

/// <summary>
/// Toma o lugar do <c>Reacao.Solver.LinearStaticAnalysis</c> nos exercícios de livro (o tipo do próprio namespace vence o
/// importado): em vez de chamar o motor direto, o modelo vira projeto, é salvo num <c>.reacao</c>, aberto de novo e
/// calculado pelo <see cref="AnalysisRunner"/>, como no botão Calcular, com o caso e uma combinação 1,0 × caso.
/// </summary>
internal static class LinearStaticAnalysis
{
    public static AnalysisResult Run(StructuralModel model, LoadCase loadCase)
    {
        if (!model.LoadCases.Contains(loadCase, ReferenceEqualityComparer.Instance))
            model.AddLoadCase(loadCase);
        var document = ModelBridge.FromModel(model);
        var entry = document.LoadCases[model.LoadCases.ToList().FindIndex(c => ReferenceEquals(c, loadCase))];
        document = document with
        {
            LoadCases = [entry],
            Combinations = [new CombinationEntry("1,0 × " + entry.Name, [new CombinationTerm(entry.Key, 1)])],
        };

        var set = Calculate(document);
        if (set.HasErrors)
        {
            // O programa recusa com mensagem o que o motor recusa com exceção: os testes de mecanismo e de modelo inválido esperam a dele.
            _ = Reacao.Solver.LinearStaticAnalysis.Run(model, loadCase);
            Assert.Fail(string.Join("\n", set.Messages.Where(m => m.Severity == MessageSeverity.Error).Select(m => $"{m.Code}: {m.Text}")));
        }

        var result = Assert.IsType<AnalysisResult>(set.States.Single(s => s.Kind == ResultKind.Case).State);
        SameAsCase(set.Model!, result, set.States.Single(s => s.Kind == ResultKind.Combination).State!);
        return result;
    }

    /// <summary>Salva o projeto, abre de novo e calcula, como o usuário.</summary>
    public static ResultSet Calculate(ModelDocument document)
    {
        var path = Path.Combine(Path.GetTempPath(), $"exercicio-{Guid.NewGuid():N}.reacao");
        try
        {
            var drawn = new DocumentSession();
            drawn.New(document.Space, _ => document);
            drawn.Save(path);
            var opened = new DocumentSession();
            opened.Open(path);
            return AnalysisRunner.Run(opened.Document, opened.History.Version);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A combinação 1,0 × caso tem de dar o próprio caso, nas reações, nos nós e no meio de cada barra.</summary>
    private static void SameAsCase(StructuralModel model, AnalysisResult result, IResultState combination)
    {
        static double[] U(NodeDisplacement d) => [d.Ux, d.Uy, d.Uz, d.Rx, d.Ry, d.Rz];
        static double[] R(SupportReaction r) => [r.Fx, r.Fy, r.Fz, r.Mx, r.My, r.Mz];
        static double[] F(InternalForces f) => [f.N, f.Vy, f.Vz, f.T, f.My, f.Mz];
        Same("deslocamento", model.Nodes.Select(n => (U(result.Displacement(n.Id)), U(combination.Displacement(n.Id)))));
        Same("reação", model.Supports.Select(s => (R(result.Reaction(s.Node.Id)), R(combination.Reaction(s.Node.Id)))));
        Same("esforço", model.Members.Select(m => (F(result.InternalForcesAt(m.Id, m.Length / 2)), F(combination.InternalForcesAt(m.Id, m.Length / 2)))));

        static void Same(string what, IEnumerable<(double[] Case, double[] Combination)> pairs)
        {
            var all = pairs.ToList();
            var scale = all.SelectMany(p => p.Case).Select(Math.Abs).DefaultIfEmpty(0).Max();
            Assert.All(all, p => Assert.All(p.Case.Zip(p.Combination), v =>
                Assert.True(Math.Abs(v.First - v.Second) <= 1e-6 * scale, $"{what} no caso {v.First}, na combinação 1,0 × caso {v.Second}")));
        }
    }
}
