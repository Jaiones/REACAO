using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// Calcula os dois documentos com o solver e compara, estado a estado (casos, combinações e envoltória do modelo
    /// depois), os maiores valores de <see cref="Peaks"/>. É o antes e depois do <c>reacao_analisar_proposta</c> e do
    /// botão Comparar do painel de propostas. Devolve também o resultado do depois, para as mensagens.
    /// </summary>
    public static (ResultSet After, List<StateComparison> States) Compare(ModelDocument before, ModelDocument after)
    {
        var now = AnalysisRunner.Run(before, version: 0, Cancel.Value);
        var then = AnalysisRunner.Run(after, version: 0, Cancel.Value);
        var nowScene = SceneModel.Build(before);
        var thenScene = SceneModel.Build(after);
        var current = now.States.ToDictionary(StateName, s => Peaks(s, now, nowScene));
        var states = then.States.Select(s =>
        {
            var name = StateName(s);
            return new StateComparison(name, s.Kind.ToString(), current.GetValueOrDefault(name), Peaks(s, then, thenScene));
        }).ToList();
        return (then, states);
    }

    /// <summary>Nome do estado para mostrar: a envoltória não tem nome no núcleo, então recebe "Envoltória".</summary>
    public static string StateName(ResultState state) => state.IsEnvelope ? "Envoltória" : state.Name;

    /// <summary>
    /// Maiores valores absolutos de um estado, todos do solver: deslocamento pela mesma regra de reacao_resultados;
    /// esforços pela amostragem dos diagramas da tela (seções da malha e mudanças de carga); reação como a resultante
    /// das forças em cada apoio (na envoltória, com o maior valor absoluto de cada componente).
    /// </summary>
    public static Peaks Peaks(ResultState state, ResultSet result, SceneModel scene)
    {
        if (result.Model is null || (state.State is null && !state.IsEnvelope))
            return new Peaks(0, 0, 0, 0, 0);
        double Max(params DiagramQuantity[] quantities) => quantities
            .SelectMany(q => ResultSampler.Sample(scene, state, q))
            .SelectMany(m => m.Max.Concat(m.Min))
            .Select(Math.Abs).DefaultIfEmpty(0).Max();
        double Reaction(int node)
        {
            if (state.IsEnvelope)
            {
                var (max, min) = state.Envelope!.Reaction(node);
                double A(double a, double b) => Math.Max(Math.Abs(a), Math.Abs(b));
                return Math.Sqrt(Math.Pow(A(max.Fx, min.Fx), 2) + Math.Pow(A(max.Fy, min.Fy), 2) + Math.Pow(A(max.Fz, min.Fz), 2));
            }

            var r = state.State!.Reaction(node);
            return Math.Sqrt(r.Fx * r.Fx + r.Fy * r.Fy + r.Fz * r.Fz);
        }

        return new Peaks(MaxDisplacement(state, result.Model), Max(DiagramQuantity.N), Max(DiagramQuantity.Vy, DiagramQuantity.Vz),
            Max(DiagramQuantity.My, DiagramQuantity.Mz), result.Model.Supports.Select(sup => Reaction(sup.Node.Id)).DefaultIfEmpty(0).Max());
    }

    /// <summary>Maior deslocamento resultante de nó no estado (m); na envoltória, pelo máximo de cada componente.</summary>
    public static double MaxDisplacement(ResultState state, StructuralModel? model)
    {
        if (model is null)
            return 0;
        if (state.IsEnvelope)
            return model.Nodes.Select(n => state.Envelope!.Displacement(n.Id).Max)
                .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
                .DefaultIfEmpty(0).Max();
        if (state.State is null)
            return 0;
        return model.Nodes.Select(n => state.State.Displacement(n.Id))
            .Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz))
            .DefaultIfEmpty(0).Max();
    }
}

/// <summary>Maiores valores de um estado no modelo antes e depois; o de antes é nulo se o estado não existia.</summary>
public sealed record StateComparison(string Nome, string Tipo, Peaks? Atual, Peaks Proposto);

/// <summary>
/// Maiores valores absolutos de um estado: deslocamento (m), esforço normal e cortante (kN), momento fletor (kN·m) nas
/// barras e reação resultante num apoio (kN). Do solver; a IA só repete.
/// </summary>
public sealed record Peaks(double Deslocamento, double Normal, double Cortante, double Momento, double Reacao);
