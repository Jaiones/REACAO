using Reacao.Codes.Design;
using Reacao.Codes.Stability;
using Reacao.Core.IO;
using Reacao.Core.Model;

namespace Reacao.Editor.Results;

/// <summary>
/// Imperfeições iniciais de material do aço (tensões residuais) na 2ª ordem: EI e EA a 80 % nas estruturas de média e grande
/// deslocabilidade, e EI a 64 % no pilar misto (NBR 8800:2024, 4.10.7.1.2; Vanin e Chamberlain, "Novidades da ABNT NBR
/// 8800:2024", Gerdau, 2024).
/// </summary>
internal static class MaterialImperfection
{
    private const double Steel = 0.8, CompositeColumn = 0.64;

    /// <summary>Cópia do modelo com a rigidez reduzida; nula quando não há barra de aço a reduzir.</summary>
    /// <remarks>Barra que o usuário já reduziu a 80 % ou menos fica como está.</remarks>
    public static StructuralModel? Reduce(StructuralModel model)
    {
        var members = model.Members.Where(m => m.Material.Kind == MaterialKind.Steel).Select(m => (m.Id, New: Factors(model, m))).Where(m => m.New is not null).ToList();
        if (members.Count == 0)
            return null;
        var copy = ModelFile.FromJson(ModelFile.ToJson(model), out _);
        copy.Connections = model.Connections;
        foreach (var (id, factors) in members)
            copy.ReplaceMember(copy.GetMember(id).WithModifiers(factors));
        return copy;
    }

    private static StiffnessModifiers? Factors(StructuralModel model, Member member)
    {
        var own = member.Modifiers ?? new StiffnessModifiers();
        var bending = !string.IsNullOrWhiteSpace(model.EffectiveDesignOptions(member).GetValueOrDefault(CompositeColumnKeys.Fck)) ? CompositeColumn : Steel;
        static double Of(double own, double factor) => own <= factor ? own : own * factor;
        var next = own with { Axial = Of(own.Axial, Steel), BendingY = Of(own.BendingY, bending), BendingZ = Of(own.BendingZ, bending) };
        return next == own ? null : next;
    }

    /// <summary>
    /// A pior deslocabilidade das combinações últimas de um resultado em 2ª ordem, com a rigidez do próprio cálculo: u₂/u₁ medido em cada
    /// andar ou, sem os casos lineares, o B2. Os mesmos andares da aba Estabilidade global. Sem andar com força, nula.
    /// </summary>
    /// <param name="axis">0 (X) ou 1 (Y); nulo para a pior das duas.</param>
    public static (double Ratio, SwayClass Class, string Combination)? WorstSway(ResultSet set, IReadOnlySet<string> ultimate, int? axis = null)
    {
        var storeys = (axis is { } one ? new[] { one } : [0, 1]).Select(a => StoreyBuilder.For(set, a)).ToArray();
        return set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null && ultimate.Contains(s.Name)).AsParallel()
            .SelectMany(s => storeys.Select(f => (s.Name, Input: f(s.Name, s.State!))))
            .Select(x =>
            {
                // Andar que se desloca contra a força (sucção no telhado) não tem B2, e o esforço já é o de 2ª ordem.
                if (x.Input?.Drifts.Where(d => d.Drift >= 0 || d.AxialLoad < 0).ToList() is not { Count: > 0 } drifts)
                    return ((double Ratio, SwayClass Class, string Combination)?)null;
                try
                {
                    var r = GlobalStability.Sway(drifts, set.Reduced is not null);
                    return (r.Ratio, r.Class, x.Name);
                }
                catch (ArgumentException e) when (e.Message.Contains("instável", StringComparison.Ordinal))
                {
                    return (double.PositiveInfinity, SwayClass.Large, x.Name);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            })
            .Where(r => r is not null).OrderByDescending(r => r!.Value.Ratio).ThenBy(r => r!.Value.Combination, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// Quanto a rigidez lateral precisa crescer, em X e em Y, para a estrutura sair da grande deslocabilidade: com
    /// u₂/u₁ = 1/(1 − t) e t inversamente proporcional à rigidez, t/(1 − 1/1,55). Nulo na 1ª ordem e na pequena deslocabilidade.
    /// </summary>
    public static double[]? StiffnessNeeded(ResultSet set)
    {
        if (set.Reduced is not { } model)
            return null;
        var ultimate = new ResultDesignForces(set).Combinations.Where(c => c.Ultimate).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        return [.. new[] { 0, 1 }.Select(axis => WorstSway(set, ultimate, axis) is { } w ? Math.Min(2, (1 - 1 / w.Ratio) / (1 - 1 / 1.55)) : 0)];
    }
}
