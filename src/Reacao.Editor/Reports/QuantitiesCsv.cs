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

    /// <param name="pieces">Peças iguais (<see cref="Quantities.Pieces"/>); nula deixa a tabela de fora.</param>
    /// <param name="steelMass">Massa de aço das barras (kg), para o resumo com a taxa por m².</param>
    /// <param name="planArea">Área em planta (m²); zero deixa o resumo de fora.</param>
    public static string Write(IReadOnlyList<QuantityLine> members, ConnectionTakeoff connections,
        IReadOnlyList<PieceLine>? pieces = null, double steelMass = 0, double planArea = 0)
    {
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendJoin(';', cells.Select(Cell)).Append('\n');

        sb.Append("# Barras por seção e material\n");
        Row("secao", "material", "barras", "comprimento_m", "volume_m3", "volume_concreto_m3", "massa_kg", "pintura_m2");
        foreach (var l in members)
            Row(l.Section, l.Material, l.Count, l.Length, l.Volume, l.ConcreteVolume, l.Mass, l.PaintArea);
        Row("total", "", members.Sum(l => l.Count), members.Sum(l => l.Length), members.Sum(l => l.Volume), members.Sum(l => l.ConcreteVolume),
            members.Sum(l => l.Mass), members.Sum(l => l.PaintArea ?? 0));

        if (pieces is not null)
        {
            sb.Append("# Peças iguais\n");
            Row("secao", "material", "comprimento_m", "quantidade", "massa_kg");
            foreach (var l in pieces)
                Row(l.Section, l.Material, l.Length, l.Count, l.Mass);
        }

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

        if (connections.PerConnection is { Count: > 0 } each)
        {
            sb.Append("# Ligações: lista de fabricação por ligação\n");
            Row("ligacao", "chapas", "massa_chapas_kg", "parafusos", "chumbadores", "solda_m", "massa_solda_kg", "massa_kg");
            foreach (var l in each)
                Row(l.Connection, l.Plates, l.PlateMass, l.Bolts, l.Anchors, l.WeldLength, l.WeldMass, l.Mass);
            Row("total_ligacoes", each.Sum(l => l.Plates), each.Sum(l => l.PlateMass), each.Sum(l => l.Bolts), each.Sum(l => l.Anchors),
                each.Sum(l => l.WeldLength), each.Sum(l => l.WeldMass), each.Sum(l => l.Mass));
        }

        if (planArea > 0)
        {
            var total = steelMass + connections.SteelMass;
            sb.Append("# Resumo do aço\n");
            Row("massa_barras_kg", "massa_ligacoes_kg", "massa_total_kg", "area_planta_m2", "taxa_kg_m2");
            Row(steelMass, connections.SteelMass, total, planArea, total / planArea);
        }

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
