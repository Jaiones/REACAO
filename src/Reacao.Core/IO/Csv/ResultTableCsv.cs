namespace Reacao.Core.IO;

/// <summary>Uma linha de resultado lida do CSV: tabela (o título sem o <c>#</c>), estado, nó ou barra, seção x (m) e valores.</summary>
public sealed record ResultTableRow(string Table, string State, int Id, double? X, IReadOnlyList<double> Values);

/// <summary>
/// Lê de volta as tabelas de resultados que o aplicativo exporta (deslocamentos, reações e esforços; roteiro 6.3), ou as
/// de outro programa no mesmo formato, para conferir ou comparar. Cada tabela começa numa linha <c># título</c> seguida
/// do cabeçalho; a coluna <c>x</c>, quando existe, é a seção da barra. Separador ponto e vírgula, decimal com vírgula ou
/// ponto.
/// </summary>
public static class ResultTableCsv
{
    public static IReadOnlyList<ResultTableRow> Read(string csv, out IReadOnlyList<LoadTableError> errors)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var rows = new List<ResultTableRow>();
        var found = new List<LoadTableError>();
        string? table = null;
        List<string>? header = null;
        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var text = lines[i].TrimStart('﻿');
            if (text.Trim().Length == 0)
                continue;
            if (text.StartsWith('#'))
            {
                (table, header) = (text.TrimStart('#').Trim(), null);
                continue;
            }

            var cells = LoadTableCsv.Split(text, ';');
            if (header is null)
            {
                header = cells.Select(LoadTableCsv.Normalize).ToList();
                continue;
            }

            try
            {
                if (cells.Count != header.Count)
                    throw new FormatException($"A linha tem {cells.Count} colunas e o cabeçalho, {header.Count}.");
                var hasX = header.Count > 2 && header[2] == "x";
                var first = hasX ? 3 : 2;
                rows.Add(new ResultTableRow(table ?? "", cells[0].Trim(), LoadTableCsv.ParseInt(cells[1].Trim(), header[1]),
                    hasX ? LoadTableCsv.ParseNumber(cells[2].Trim(), "x", ';') : null,
                    Enumerable.Range(first, cells.Count - first).Select(j => LoadTableCsv.ParseNumber(cells[j].Trim(), header[j], ';')).ToList()));
            }
            catch (FormatException e)
            {
                found.Add(new(i + 1, e.Message));
            }
        }

        errors = found;
        return rows;
    }
}
