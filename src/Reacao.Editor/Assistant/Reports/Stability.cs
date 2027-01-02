using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Estabilidade global para o assistente: o mesmo cálculo da aba Estabilidade global (roteiro 4.4d). O solver calcula o
/// modelo, o <see cref="StoreyBuilder"/> monta pavimentos e andares de cada combinação última e o
/// <see cref="GlobalStability"/> dá o γz e o α (NBR 6118, 15.5) e o B2 com a classificação da NBR 8800 (4.10.4). Só
/// leitura: a IA repete os números, nunca os produz.
/// </summary>
public static partial class AssistantReports
{
    /// <param name="limite">Quantas linhas listar, das mais críticas (maior γz ou B2) para as menos: o galpão com ponte rolante
    /// tem 1.296 combinações, e a lista inteira passava de 370 kB.</param>
    public static StabilityReport Stability(ModelDocument document, string source, int limite = 40)
    {
        var result = Analyze(document);
        if (result.Model is not { } model || !result.HasResults)
            return new StabilityReport(source, [], Messages(result), null, "O modelo não foi calculado: veja as mensagens.");

        var withImperfection = result.Sway is not null;
        var states = result.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
        var cases = result.States.Where(s => s.Kind == ResultKind.Case && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
        var rows = new List<StabilityInfo>();
        var storeys = new[] { StoreyBuilder.For(result, 0), StoreyBuilder.For(result, 1) };
        foreach (var c in new ResultDesignForces(result).Combinations.Where(c => c.Ultimate))
        {
            foreach (var axis in new[] { 0, 1 })
            {
                if (storeys[axis](c.Name, states[c.Name]) is { } input)
                    rows.Add(Row(c.Name, axis == 0 ? "X" : "Y", input, StoreyBuilder.CharacteristicVerticalLoad(model, input, c.Name, states[c.Name], cases), result.Reduced is not null));
            }
        }

        var imperfectionText = result.Sway is { } i ? $"desaprumo h/{i.Ratio:0.###} na direção ({i.X:0.###}; {i.Y:0.###})" : null;
        // O que a NBR 8800 (4.10.7) pede dos esforços e a análise não faz sozinha.
        var pending = string.Join(" ", new[]
        {
            // Casos de imperfeição do modelo (forças nocionais h/333 nas combinações últimas) também atendem 4.10.7, como no memorial.
            withImperfection || model.LoadCases.Any(c => c.Imperfection is not null) ? null : "Sem imperfeição inicial: para os esforços últimos do aço, escolha o desaprumo h/333 (NBR 8800, 4.10.7).",
            rows.Any(r => r.Deslocabilidade is "média deslocabilidade" or "grande deslocabilidade")
                ? "Há combinação acima de pequena deslocabilidade: use os esforços da 2ª ordem com EI e EA reduzidos a 80% (modificadores de rigidez das barras); a redução não é automática." : null,
        }.OfType<string>());
        var warning = rows.Count > 0 ? (pending.Length > 0 ? pending : null)
            : StoreyBuilder.Levels(model).Levels.Count == 0 ? "O modelo não tem pavimentos (barras ou cascas horizontais acima da base)."
            : "Nenhuma combinação última tem força horizontal nos pavimentos.";
        // A trilha só na linha que governa cada direção (maior γz ou B2): numa por combinação, a resposta passava de 80 kB.
        var governing = rows.GroupBy(r => r.Direcao)
            .Select(g => g.MaxBy(r => Math.Max(r.GammaZ ?? 0, r.B2 ?? 0))!).ToHashSet();
        var total = rows.Count;
        rows = [.. rows.Select(r => governing.Contains(r) ? r : r with { Trilha = null })
            .OrderByDescending(r => Math.Max(r.GammaZ ?? 0, r.B2 ?? 0)).Take(Math.Max(limite, 1))];
        return new StabilityReport(source, rows, Messages(result), imperfectionText, warning, total);
    }

    private static StabilityInfo Row(string combination, string direction, StoreyInput input, double characteristicLoad, bool reducedStiffness)
    {
        var notes = new List<string>();
        var trails = new List<CalcStep>();
        double? gz = null, alpha = null, alphaLimit = null, b2 = null;
        string? gzClass = null, sway = null;
        try
        {
            var r = GlobalStability.GammaZ(input.Storeys);
            (gz, gzClass) = (r.GammaZ, r.Class switch
            {
                GammaZClass.FixedNodes => "nós fixos",
                GammaZClass.Approximate => "nós móveis, processo aproximado",
                _ => "nós móveis, análise de 2ª ordem",
            });
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("γz: " + e.Message.Split(" (Parameter")[0]);
        }

        try
        {
            var stiffness = GlobalStability.EquivalentStiffness(input.HorizontalForce, input.Height, input.TopDisplacement);
            var r = GlobalStability.Alpha(input.Height, characteristicLoad, stiffness, input.Storeys.Count);
            (alpha, alphaLimit) = (r.Alpha, r.Limit);
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("α: " + e.Message.Split(" (Parameter")[0]);
        }

        try
        {
            var r = GlobalStability.Sway(input.Drifts, reducedStiffness);
            (b2, sway) = (r.B2.Max(), r.Class switch
            {
                SwayClass.Small => "pequena deslocabilidade",
                SwayClass.Medium => "média deslocabilidade",
                _ => "grande deslocabilidade",
            });
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("B2: " + e.Message.Split(" (Parameter")[0]);
        }

        return new StabilityInfo(combination, direction, input.Storeys.Count, gz, gzClass, alpha, alphaLimit, b2, sway, notes,
            string.Join("\n\n", trails.Select(t => t.ToText(1))));
    }
}


/// <summary>Estabilidade global: arquivo, uma linha por combinação e direção, mensagens do cálculo, imperfeição usada e aviso.</summary>
public sealed record StabilityReport(string Arquivo, IReadOnlyList<StabilityInfo> Linhas, IReadOnlyList<MessageInfo> Mensagens,
    string? Imperfeicao = null, string? Aviso = null, int Total = 0);

/// <summary>
/// Uma combinação última numa direção: número de pavimentos, γz e classificação, α e limite, B2 máximo e
/// deslocabilidade (nulos quando não calculados, com o motivo nas notas) e a trilha, só na linha que governa a direção.
/// </summary>
public sealed record StabilityInfo(string Combinacao, string Direcao, int Pavimentos, double? GammaZ, string? ClasseGammaZ, double? Alfa,
    double? LimiteAlfa, double? B2, string? Deslocabilidade, IReadOnlyList<string> Notas, string? Trilha);
