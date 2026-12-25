using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Assistant;

public static partial class AssistantReports
{
    /// <summary>
    /// O modelo em CSV (<see cref="ModelCsv"/>, roteiro 6.3) e, se pedido, os resultados dos casos e combinações calculados
    /// pelo solver (<see cref="ResultsCsv"/>). Só leitura.
    /// </summary>
    public static CsvReport Csv(ModelDocument document, string source, bool results = false)
    {
        var model = ModelCsv.Write(ModelBridge.ToModel(document));
        if (!results)
            return new CsvReport(source, model, null, []);
        var set = Analyze(document);
        if (!set.HasResults)
            return new CsvReport(source, model, null, Messages(set));
        using var writer = new LimitedWriter(ResultsLimit);
        try
        {
            ResultsCsv.Write(writer, SceneModel.Build(document), set);
        }
        catch (LimitedWriter.FullException)
        {
            return new CsvReport(source, model, null, Messages(set),
                $"Os resultados passam de {ResultsLimit / 1_000_000} milhão de caracteres, grandes demais para a conversa: grave-os com reacao_exportar (formato csv, resultados = true).");
        }

        return new CsvReport(source, model, writer.ToString(), Messages(set));
    }

    /// <summary>Tamanho máximo dos resultados devolvidos à conversa (caracteres).</summary>
    internal static int ResultsLimit { get; set; } = 1_000_000;

    /// <summary>Texto que para ao passar do limite, sem montar o resto (no galpão com ponte rolante passaria de 1 GB).</summary>
    private sealed class LimitedWriter(int limit) : StringWriter(System.Globalization.CultureInfo.InvariantCulture)
    {
        public sealed class FullException : Exception;

        private void Check(int more)
        {
            if (GetStringBuilder().Length + more > limit)
                throw new FullException();
        }

        public override void Write(char value)
        {
            Check(1);
            base.Write(value);
        }

        public override void Write(string? value)
        {
            Check(value?.Length ?? 0);
            base.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            Check(count);
            base.Write(buffer, index, count);
        }
    }
}

/// <summary>CSV do modelo e, quando pedidos, dos resultados (nulo se o cálculo não rodou, veja as mensagens, ou se passam
/// do tamanho que cabe na conversa, veja o aviso).</summary>
public sealed record CsvReport(string Arquivo, string Modelo, string? Resultados, IReadOnlyList<MessageInfo> Mensagens, string? Aviso = null);
