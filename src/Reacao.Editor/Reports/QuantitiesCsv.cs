using System.Globalization;
using System.Text;
using Reacao.Catalogs.Quantities;
using Reacao.Connections.Model;

namespace Reacao.Editor.Reports;

/// <summary>
/// Quantitativo do modelo em CSV (5.3b): barras por seção e material (<see cref="Quantities"/>, 5.3a) e ligações por
/// chapa, parafuso ou chumbador e solda (<see cref="ConnectionQuantities"/>). Mesmo formato do CSV de resultados:
/// ponto e vírgula, decimal com vírgula e linhas com <c>#</c> separando as tabelas. Unidades: m, m², m³, kg e mm nas
/// espessuras, diâmetros e pernas.
/// </summary>
public static class QuantitiesCsv
{
    private static readonly CultureInfo Decimal = CultureInfo.GetCultureInfo("pt-BR");

    public static string Write(IReadOnlyList<QuantityLine> members, ConnectionTakeoff connections)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendJoin(';', cells.Select(Cell)).Append('\n');

        sb.Append("# Barras por seção e material\n");
        Row("secao", "material", "barras", "comprimento_m", "volume_m3", "volume_concreto_m3", "massa_kg", "pintura_m2");
        foreach (var l in members)
            Row(l.Section, l.Material, l.Count, l.Length, l.Volume, l.ConcreteVolume, l.Mass, l.PaintArea);
        Row("total", "", members.Sum(l => l.Count), members.Sum(l => l.Length), members.Sum(l => l.Volume), members.Sum(l => l.ConcreteVolume),
            members.Sum(l => l.Mass), members.Sum(l => l.PaintArea ?? 0));

        sb.Append("# Ligações: chapas por espessura e aço\n");
        Row("espessura_mm", "aco", "quantidade", "area_m2", "massa_kg");
        foreach (var p in connections.Plates)
            Row(p.Thickness * 1000, p.Steel, p.Count, p.Area, p.Mass);

        sb.Append("# Ligações: parafusos e chumbadores\n");
        Row("tipo", "diametro_mm", "classe", "ancoragem_m", "quantidade");
        foreach (var b in connections.Bolts)
            Row(b.Anchor ? "chumbador" : "parafuso", b.Diameter * 1000, b.Grade, b.Embedment, b.Count);

        sb.Append("# Ligações: solda de filete\n");
        Row("perna_mm", "comprimento_m", "volume_m3", "massa_kg");
        foreach (var w in connections.Welds)
            Row(w.Leg * 1000, w.Length, w.Volume, w.Mass);

        if (connections.Skipped.Count > 0)
        {
            sb.Append("# Ligações fora do quantitativo\n");
            Row("ligacao", "motivo");
            foreach (var (id, reason) in connections.Skipped)
                Row(id, reason);
        }

        return sb.ToString();
    }

    private static string Cell(object? v) => v switch
    {
        null => "",
        double d => d.ToString("G10", Decimal),
        int i => i.ToString(Decimal),
        string s when s.IndexOfAny([';', '"', '\n']) >= 0 => '"' + s.Replace("\"", "\"\"") + '"',
        _ => v.ToString() ?? "",
    };
}
