using System.ComponentModel;
using Reacao.Editor.Results;
using Reacao.Solver;
using ModelContextProtocol.Server;

namespace Reacao.Mcp.Tools;

/// <summary>
/// Análise modal e casos sísmicos para o assistente: o mesmo cálculo do botão Modal (<see cref="AnalysisRunner.RunModal"/>).
/// Só leitura: a IA repete períodos, massas participantes e cortantes, nunca os produz.
/// </summary>
[McpServerToolType]
public sealed class ModalTools
{
    [McpServerTool(Name = "reacao_modal", ReadOnly = true, Idempotent = true)]
    [Description("Análise modal calculada pelo solver do Reação, com as opções do modelo (número de modos, massas): período, frequência e fração da massa mobilizada em X, Y e Z de cada modo, e as somas acumuladas. Para cada caso sísmico gravado (espectro de resposta, combinação CQC dos modos e regra das direções do caso): o cortante na base em X e Y e a reação vertical, máximos prováveis, sempre positivos. Repita os números como vierem; não calcule nem estime.")]
    public static ModalReport Modal([Description(ReadTools.PathHelp)] string? path = null)
    {
        var (document, source) = ReadTools.Open(path);
        var result = AnalysisRunner.RunModal(document, version: 0);
        var modes = result.States.Where(s => s.Mode is { Period: not null }).Select(s => s.Mode!).ToList();
        if (result.Model is not { } model || modes.Count == 0)
            return new ModalReport(source, [], [0, 0, 0], [], ReadTools.Messages(result), "A análise modal não rodou: veja as mensagens.");

        var sum = new double[3];
        var rows = modes.Select(m =>
        {
            var ratio = m.MassRatio ?? [0, 0, 0];
            for (var i = 0; i < 3; i++)
                sum[i] += ratio[i];
            return new ModeRow(m.Number, m.Period!.Value, m.Value, ratio[0], ratio[1], ratio[2]);
        }).ToList();

        var supports = model.Supports.Select(s => s.Node.Id).ToList();
        var seismic = result.States.Where(s => s.State is SeismicResult).Select(s =>
        {
            var r = (SeismicResult)s.State!;
            double Base(Func<SupportReaction, double> part) => r.Combine(a => supports.Sum(n => part(a.Reaction(n))));
            return new SeismicRow(s.Name, Base(f => f.Fx), Base(f => f.Fy), Base(f => f.Fz));
        }).ToList();

        return new ModalReport(source, rows, sum, seismic, ReadTools.Messages(result));
    }
}

/// <summary>Modal: arquivo, modos, soma das frações de massa (X, Y, Z), casos sísmicos, mensagens e aviso.</summary>
public sealed record ModalReport(string Arquivo, IReadOnlyList<ModeRow> Modos, IReadOnlyList<double> MassaAcumulada,
    IReadOnlyList<SeismicRow> CasosSismicos, IReadOnlyList<MessageInfo> Mensagens, string? Aviso = null);

/// <summary>Um modo: número, período (s), frequência (Hz) e fração da massa mobilizada em X, Y e Z.</summary>
public sealed record ModeRow(int Modo, double Periodo, double Frequencia, double MassaX, double MassaY, double MassaZ);

/// <summary>Um caso sísmico: cortante na base em X e Y e reação vertical (kN), máximos prováveis.</summary>
public sealed record SeismicRow(string Caso, double CortanteX, double CortanteY, double ReacaoZ);
