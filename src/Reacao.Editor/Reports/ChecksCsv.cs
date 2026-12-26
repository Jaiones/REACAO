using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;

namespace Reacao.Editor.Reports;

/// <summary>
/// Verificação em planilha: uma linha por elemento do memorial técnico (barras de aço, concreto e madeira, ligações,
/// fundações), com a verificação que governa, a combinação, o aproveitamento e a situação. Sai dos mesmos elementos do
/// memorial, da faixa de verificação e do Resumo do projeto. Ponto e vírgula e decimal com vírgula, como o Excel em
/// português abre.
/// </summary>
public static class ChecksCsv
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public const string Header = "grupo;elemento;norma;verificação que governa;item;combinação;x (m);aproveitamento;situação;pendências";

    /// <summary>"atende", "atende com pendência", "não atende" ou "não verificado" (a pendência nunca sai como "atende").</summary>
    public static string Situation(ApostilaElement e) => e.Pending ? "atende com pendência" : e.Status switch
    {
        CheckStatus.Ok => "atende",
        CheckStatus.Fails => "não atende",
        _ => "não verificado",
    };

    public static string Write(ApostilaDocument memorial)
    {
        using var w = new StringWriter(CultureInfo.InvariantCulture);
        w.WriteLine(Header);
        foreach (var e in memorial.Elements)
        {
            var g = e.Governing;
            var pending = string.Join(" | ", e.Notes.Where(PendingChecks.IsPending).Select(n => n.Message).Distinct());
            w.WriteLine(string.Join(';', new[]
            {
                e.Group, e.Name, e.Code ?? "", g?.Title ?? e.Notes.FirstOrDefault()?.Message ?? "", g?.Reference.Item ?? "",
                g?.Combination ?? "", g is null ? "" : g.X.ToString("0.###", PtBr), g is null ? "" : g.Utilization.ToString("0.000", PtBr),
                Situation(e), pending,
            }.Select(Cell)));
        }

        return w.ToString();
    }

    // Célula com ponto e vírgula, aspas ou quebra de linha vai entre aspas (RFC 4180).
    private static string Cell(string s) =>
        s.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
