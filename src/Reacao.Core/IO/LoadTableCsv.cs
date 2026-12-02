using System.Globalization;
using System.Text;
using Reacao.Core.Model;

namespace Reacao.Core.IO;

/// <summary>Erro numa linha da tabela de cargas.</summary>
/// <param name="Line">Número da linha no arquivo (a primeira é 1).</param>
/// <param name="Message">O que está errado, em frase pronta para a tela.</param>
public sealed record LoadTableError(int Line, string Message);

/// <summary>Resultado da importação de uma tabela de cargas.</summary>
/// <param name="CreatedCases">Casos de carga criados pela importação.</param>
/// <param name="LoadsAdded">Quantidade de cargas acrescentadas ao modelo.</param>
/// <param name="Errors">Erros encontrados. Havendo erro, nada é acrescentado ao modelo.</param>
public sealed record LoadTableImport(IReadOnlyList<LoadCase> CreatedCases, int LoadsAdded, IReadOnlyList<LoadTableError> Errors)
{
    /// <summary>Verdadeiro quando a tabela foi importada inteira.</summary>
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>
/// Importa cargas de uma tabela CSV (ADR 0043). A primeira linha é o cabeçalho; a ordem das colunas é livre.
/// <para>Colunas: <c>caso</c>, <c>tipo</c>, <c>alvo</c>, <c>direcao</c>, <c>valor</c> (obrigatórias); <c>natureza</c>,
/// <c>valor2</c>, <c>posicao</c>, <c>posicao2</c>, <c>projetada</c> (opcionais).</para>
/// <para>Tipos: <c>nodal</c> (alvo = nó; direção FX, FY, FZ, MX, MY ou MZ), <c>uniforme</c>, <c>distribuida</c>
/// (valor no início e valor2 no fim do trecho posicao–posicao2), <c>pontual</c> e <c>momento</c> (alvo = barra;
/// direção X, Y, Z globais ou LX, LY, LZ locais; posição medida do início da barra).</para>
/// <para>Separador de colunas: ponto e vírgula, tabulação ou vírgula, reconhecido pelo cabeçalho. Com ponto e
/// vírgula ou tabulação, o decimal pode ser vírgula ou ponto; com vírgula, só ponto. Linhas vazias e as que começam
/// com <c>#</c> são ignoradas. Valores nas unidades do modelo e sinais conforme <c>docs/convencoes.md</c>.</para>
/// <para>O caso é procurado pelo nome; se não existir, é criado com a natureza informada. A importação é tudo ou
/// nada: havendo erro em qualquer linha, o modelo não muda.</para>
/// </summary>
public static class LoadTableCsv
{
    private static readonly Dictionary<string, string> ColumnAliases = new(StringComparer.Ordinal)
    {
        ["caso"] = "caso", ["case"] = "caso",
        ["natureza"] = "natureza", ["nature"] = "natureza",
        ["tipo"] = "tipo", ["type"] = "tipo",
        ["alvo"] = "alvo", ["target"] = "alvo", ["no"] = "alvo", ["barra"] = "alvo", ["elemento"] = "alvo",
        ["direcao"] = "direcao", ["direction"] = "direcao",
        ["valor"] = "valor", ["value"] = "valor", ["valor1"] = "valor",
        ["valor2"] = "valor2", ["value2"] = "valor2",
        ["posicao"] = "posicao", ["position"] = "posicao", ["posicao1"] = "posicao",
        ["posicao2"] = "posicao2", ["position2"] = "posicao2",
        ["projetada"] = "projetada", ["projected"] = "projetada",
    };

    private static readonly Dictionary<string, LoadNature> Natures = new(StringComparer.Ordinal)
    {
        ["permanente"] = LoadNature.Permanent, ["permanent"] = LoadNature.Permanent,
        ["variavel"] = LoadNature.Variable, ["variable"] = LoadNature.Variable, ["uso"] = LoadNature.Variable,
        ["vento"] = LoadNature.Wind, ["wind"] = LoadNature.Wind,
        ["temperatura"] = LoadNature.Temperature, ["temperature"] = LoadNature.Temperature,
        ["excepcional"] = LoadNature.Exceptional, ["exceptional"] = LoadNature.Exceptional,
        ["sismo"] = LoadNature.Seismic, ["seismic"] = LoadNature.Seismic,
    };

    /// <summary>Importa a tabela de um arquivo (UTF-8).</summary>
    public static LoadTableImport ImportFile(StructuralModel model, string path) => Import(model, File.ReadAllText(path, Encoding.UTF8));

    /// <summary>Importa a tabela a partir do texto CSV.</summary>
    public static LoadTableImport Import(StructuralModel model, string csv)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(csv);
        var errors = new List<LoadTableError>();
        var lines = csv.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var header = Array.FindIndex(lines, l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#'));
        if (header < 0)
        {
            return new(Array.Empty<LoadCase>(), 0, new[] { new LoadTableError(1, "A tabela está vazia.") });
        }

        var separator = new[] { ';', '\t', ',' }.OrderByDescending(c => lines[header].Count(x => x == c)).First();
        var columns = Split(lines[header], separator).Select(Normalize).ToList();
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < columns.Count; i++)
        {
            if (ColumnAliases.TryGetValue(columns[i], out var name) && !map.ContainsKey(name))
            {
                map[name] = i;
            }
        }

        foreach (var required in new[] { "caso", "tipo", "alvo", "direcao", "valor" })
        {
            if (!map.ContainsKey(required))
            {
                errors.Add(new(header + 1, $"Falta a coluna \"{required}\" no cabeçalho."));
            }
        }

        if (errors.Count > 0)
        {
            return new(Array.Empty<LoadCase>(), 0, errors);
        }

        // Primeiro monta tudo em casos provisórios; só mexe no modelo se nenhuma linha tiver erro.
        var existing = model.LoadCases.ToDictionary(c => Normalize(c.Name), c => c, StringComparer.Ordinal);
        var staged = new Dictionary<string, (LoadCase Stage, LoadCase? Target, string Name, LoadNature Nature)>(StringComparer.Ordinal);
        var order = new List<string>();
        var count = 0;
        for (var n = header + 1; n < lines.Length; n++)
        {
            var text = lines[n];
            if (text.Trim().Length == 0 || text.TrimStart().StartsWith('#'))
            {
                continue;
            }

            var cells = Split(text, separator);
            string Cell(string column) => map.TryGetValue(column, out var i) && i < cells.Count ? cells[i].Trim() : string.Empty;
            var line = n + 1;
            try
            {
                var caseName = Cell("caso");
                if (caseName.Length == 0)
                {
                    throw new FormatException("Falta o nome do caso.");
                }

                var key = Normalize(caseName);
                var nature = LoadNature.Unspecified;
                var natureText = Normalize(Cell("natureza"));
                if (natureText.Length > 0 && !Natures.TryGetValue(natureText, out nature))
                {
                    throw new FormatException(
                        $"Natureza \"{Cell("natureza")}\" desconhecida (use permanente, variavel, vento, temperatura, excepcional ou sismo).");
                }

                if (!staged.TryGetValue(key, out var entry))
                {
                    existing.TryGetValue(key, out var target);
                    entry = (new LoadCase(caseName), target, caseName, nature);
                    staged[key] = entry;
                    order.Add(key);
                }

                if (nature != LoadNature.Unspecified)
                {
                    var current = entry.Target?.Nature ?? entry.Nature;
                    if (current != LoadNature.Unspecified && current != nature)
                    {
                        throw new FormatException($"A natureza informada difere da que o caso \"{entry.Name}\" já tem.");
                    }

                    entry.Nature = nature;
                    staged[key] = entry;
                }

                var type = Normalize(Cell("tipo"));
                var id = ParseInt(Cell("alvo"), "alvo");
                var direction = Normalize(Cell("direcao"));
                var value = ParseNumber(Cell("valor"), "valor", separator);
                double? Optional(string column) => Cell(column).Length == 0 ? null : ParseNumber(Cell(column), column, separator);
                var projected = ParseBool(Cell("projetada"));

                switch (type)
                {
                    case "nodal":
                        var node = model.Nodes.FirstOrDefault(x => x.Id == id) ?? throw new FormatException($"O nó {id} não existe no modelo.");
                        var f = new double[6];
                        var component = Array.IndexOf(new[] { "fx", "fy", "fz", "mx", "my", "mz" }, direction);
                        if (component < 0)
                        {
                            throw new FormatException($"Direção \"{Cell("direcao")}\" inválida para carga nodal (use FX, FY, FZ, MX, MY ou MZ).");
                        }

                        f[component] = value;
                        entry.Stage.Add(new NodalLoad(node, f[0], f[1], f[2], f[3], f[4], f[5]));
                        break;
                    case "uniforme":
                        entry.Stage.Add(new MemberUniformLoad(Member(model, id), MemberDirection(direction, Cell("direcao")), value, projected));
                        break;
                    case "distribuida":
                        entry.Stage.Add(new MemberDistributedLoad(
                            Member(model, id), MemberDirection(direction, Cell("direcao")), value, Optional("valor2") ?? value,
                            Optional("posicao") ?? 0.0, Optional("posicao2"), projected));
                        break;
                    case "pontual":
                        entry.Stage.Add(new MemberPointLoad(
                            Member(model, id), MemberDirection(direction, Cell("direcao")), value,
                            Optional("posicao") ?? throw new FormatException("Falta a posição da carga concentrada.")));
                        break;
                    case "momento":
                        entry.Stage.Add(new MemberPointMoment(
                            Member(model, id), MemberDirection(direction, Cell("direcao")), value,
                            Optional("posicao") ?? throw new FormatException("Falta a posição do momento concentrado.")));
                        break;
                    default:
                        throw new FormatException($"Tipo \"{Cell("tipo")}\" desconhecido (use nodal, uniforme, distribuida, pontual ou momento).");
                }

                count++;
            }
            catch (Exception e) when (e is FormatException or ArgumentException)
            {
                errors.Add(new(line, e.Message));
            }
        }

        if (errors.Count > 0)
        {
            return new(Array.Empty<LoadCase>(), 0, errors);
        }

        var created = new List<LoadCase>();
        foreach (var key in order)
        {
            var (stage, target, name, nature) = staged[key];
            if (target is null)
            {
                target = model.AddLoadCase(new LoadCase(name) { Nature = nature });
                created.Add(target);
            }
            else if (target.Nature == LoadNature.Unspecified)
            {
                target.Nature = nature;
            }

            foreach (var l in stage.NodalLoads) { target.Add(l); }
            foreach (var l in stage.UniformLoads) { target.Add(l); }
            foreach (var l in stage.DistributedLoads) { target.Add(l); }
            foreach (var l in stage.PointLoads) { target.Add(l); }
            foreach (var l in stage.PointMoments) { target.Add(l); }
        }

        return new(created, count, errors);
    }

    private static Member Member(StructuralModel model, int id) =>
        model.Members.FirstOrDefault(x => x.Id == id) ?? throw new FormatException($"A barra {id} não existe no modelo.");

    private static LoadDirection MemberDirection(string normalized, string original) => normalized switch
    {
        "x" or "gx" or "globalx" => LoadDirection.GlobalX,
        "y" or "gy" or "globaly" => LoadDirection.GlobalY,
        "z" or "gz" or "globalz" => LoadDirection.GlobalZ,
        "lx" or "localx" => LoadDirection.LocalX,
        "ly" or "localy" => LoadDirection.LocalY,
        "lz" or "localz" => LoadDirection.LocalZ,
        _ => throw new FormatException($"Direção \"{original}\" inválida para carga em barra (use X, Y, Z globais ou LX, LY, LZ locais)."),
    };

    private static int ParseInt(string text, string column) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"\"{text}\" não é um número inteiro válido na coluna \"{column}\".");

    private static double ParseNumber(string text, string column, char separator)
    {
        var t = separator == ',' ? text : text.Replace(',', '.');
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? v
            : throw new FormatException($"\"{text}\" não é um número válido na coluna \"{column}\".");
    }

    private static bool ParseBool(string text) => Normalize(text) switch
    {
        "" or "0" or "nao" or "n" or "false" or "no" => false,
        "1" or "sim" or "s" or "true" or "yes" => true,
        _ => throw new FormatException($"\"{text}\" não é sim nem não na coluna \"projetada\"."),
    };

    /// <summary>Minúsculas, sem acentos e sem espaços nas pontas: "Direção" e "direcao" são a mesma coluna.</summary>
    private static string Normalize(string text)
    {
        var builder = new StringBuilder();
        foreach (var c in text.Trim().Trim('﻿').ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Separa as células de uma linha; aspas duplas protegem o separador dentro da célula.</summary>
    private static List<string> Split(string line, char separator)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (c == separator && !quoted)
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString());
        return cells;
    }
}
