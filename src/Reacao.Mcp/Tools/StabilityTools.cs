using System.ComponentModel;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Editor.Results;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Estabilidade global para o assistente: o mesmo cálculo da aba Estabilidade global (roteiro 4.4d). O solver calcula o
/// modelo, o <see cref="StoreyBuilder"/> monta pavimentos e andares de cada combinação última e o
/// <see cref="GlobalStability"/> dá o γz e o α (NBR 6118, 15.5) e o B2 com a classificação da NBR 8800 (4.10.4). Só
/// leitura: a IA repete os números, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class StabilityTools
{
    [McpServerTool(Name = "reacao_estabilidade", ReadOnly = true, Idempotent = true)]
    [Description("Estabilidade global calculada pelo Reação sobre as combinações últimas do solver, em cada direção (X, Y) com força horizontal: γz e sua classificação (NBR 6118, 15.5), parâmetro α e o limite, B2 máximo dos andares e a classificação de deslocabilidade da NBR 8800 (4.10.4), com a trilha de cálculo. Usa a imperfeição geométrica gravada no modelo, se houver. Repita os números como vierem; não calcule nem estime γz, α ou B2.")]
    public static StabilityReport Stability([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        var imperfection = document.Analysis.Imperfection;
        // shortcut: o motor aplica sempre h/333; a razão gravada no modelo ainda não chega ao AnalysisRunner.
        var result = AnalysisRunner.Run(document, version: 0, sway: imperfection is { } i ? (i.X, i.Y) : null);
        if (result.Model is not { } model)
            return new StabilityReport(source, [], ReadTools.Messages(result), null, "O modelo não foi calculado: veja as mensagens.");

        var withImperfection = result.Sway is not null;
        var states = result.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
        var rows = new List<StabilityInfo>();
        foreach (var c in new ResultDesignForces(result).Combinations.Where(c => c.Ultimate))
        {
            foreach (var axis in new[] { 0, 1 })
            {
                if (StoreyBuilder.Build(model, states[c.Name], axis) is { } input)
                    rows.Add(Row(c.Name, axis == 0 ? "X" : "Y", input, withImperfection));
            }
        }

        var imperfectionText = withImperfection ? $"desaprumo h/333 na direção ({result.Sway!.Value.X:0.###}; {result.Sway.Value.Y:0.###})" : null;
        var warning = rows.Count > 0 ? null
            : StoreyBuilder.Levels(model).Levels.Count == 0 ? "O modelo não tem pavimentos (barras ou cascas horizontais acima da base)."
            : "Nenhuma combinação última tem força horizontal nos pavimentos.";
        return new StabilityReport(source, rows, ReadTools.Messages(result), imperfectionText, warning);
    }

    private static StabilityInfo Row(string combination, string direction, StoreyInput input, bool withImperfection)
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
            notes.Add("γz: " + e.Message);
        }

        try
        {
            var stiffness = GlobalStability.EquivalentStiffness(input.HorizontalForce, input.Height, input.TopDisplacement);
            var r = GlobalStability.Alpha(input.Height, input.VerticalLoad, stiffness, input.Storeys.Count);
            (alpha, alphaLimit) = (r.Alpha, r.Limit);
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("α: " + e.Message);
        }

        try
        {
            var r = GlobalStability.Sway(input.Drifts, withImperfection);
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
            notes.Add("B2: " + e.Message);
        }

        return new StabilityInfo(combination, direction, input.Storeys.Count, gz, gzClass, alpha, alphaLimit, b2, sway, notes,
            string.Join("\n\n", trails.Select(t => t.ToText(1))));
    }
}

/// <summary>Estabilidade global: arquivo, uma linha por combinação e direção, mensagens do cálculo, imperfeição usada e aviso.</summary>
public sealed record StabilityReport(string Arquivo, IReadOnlyList<StabilityInfo> Linhas, IReadOnlyList<MessageInfo> Mensagens,
    string? Imperfeicao = null, string? Aviso = null);

/// <summary>
/// Uma combinação última numa direção: número de pavimentos, γz e classificação, α e limite, B2 máximo e
/// deslocabilidade (nulos quando não calculados, com o motivo nas notas) e a trilha.
/// </summary>
public sealed record StabilityInfo(string Combinacao, string Direcao, int Pavimentos, double? GammaZ, string? ClasseGammaZ, double? Alfa,
    double? LimiteAlfa, double? B2, string? Deslocabilidade, IReadOnlyList<string> Notas, string Trilha);
