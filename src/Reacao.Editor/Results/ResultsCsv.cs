using System.Globalization;
using System.Text;
using Reacao.Editor.Scene;

namespace Reacao.Editor.Results;

/// <summary>
/// Resultados dos casos e combinações em CSV para planilha: as três tabelas de <see cref="ResultTables"/>
/// (deslocamentos dos nós, reações de apoio e esforços nas seções dos diagramas). Ponto e vírgula e decimal com
/// vírgula, como o Excel em português abre; linhas que começam com <c>#</c> separam as tabelas (o <c>LoadTableCsv</c>
/// também as ignora). Unidades do núcleo (m, rad, kN, kN·m), ou as de exibição quando dadas (o título da tabela diz
/// quais), e sinais de <c>docs/convencoes.md</c>.
/// </summary>
public static class ResultsCsv
{
    private static readonly CultureInfo Decimal = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly (ResultTable Table, string Title, string Header)[] Tables =
    [
        (ResultTable.Displacements, "# Deslocamentos dos nós (m, rad)", "estado;no;ux;uy;uz;rx;ry;rz"),
        (ResultTable.Reactions, "# Reações de apoio (kN, kN·m)", "estado;no;fx;fy;fz;mx;my;mz"),
        (ResultTable.Forces, "# Esforços nas barras (kN, kN·m), eixos locais", "estado;barra;x;n;vy;vz;t;my;mz"),
    ];

    public static string Write(SceneModel scene, ResultSet set, DisplayUnits? units = null)
    {
        // A envoltória sai das combinações e os modos não têm esforços: ficam fora.
        var states = set.States.Where(s => s.Kind is ResultKind.Case or ResultKind.Combination && s.State is not null).ToList();
        var sb = new StringBuilder();
        foreach (var (table, title, header) in Tables)
        {
            sb.Append(units is null ? title : $"{title[..title.IndexOf('(')]}({ResultTables.UnitsOf(table, units)}){title[(title.IndexOf(')') + 1)..]}")
                .Append('\n').Append(header).Append('\n');
            foreach (var st in states)
                foreach (var row in ResultTables.Rows(scene, st, table))
                {
                    sb.Append(Text(st.Name)).Append(';').Append(row.Id);
                    if (row.X is { } x)
                        sb.Append(';').Append((units?.Convert(x, Quantity.Length) ?? x).ToString("G10", Decimal));
                    foreach (var v in units is null ? row.Values : ResultTables.Convert(table, row.Values, units))
                        sb.Append(';').Append(v.ToString("G10", Decimal));
                    sb.Append('\n');
                }
        }

        return sb.ToString();
    }

    private static string Text(string t) => t.IndexOfAny([';', '"', '\n']) >= 0 ? '"' + t.Replace("\"", "\"\"") + '"' : t;
}
