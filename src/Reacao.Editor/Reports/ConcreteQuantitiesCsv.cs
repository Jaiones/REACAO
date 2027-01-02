using System.Globalization;
using System.Text;
using Reacao.Codes.Concrete;
using Reacao.Core.Model;

namespace Reacao.Editor.Reports;

/// <summary>
/// Planilha (CSV com ponto e vírgula e vírgula decimal, como o <see cref="QuantitiesCsv"/>) do quantitativo do concreto
/// por elemento: volume, fôrma e aço de cada viga, pilar, laje, parede, fundação e escada, o aço por bitola e a taxa por tipo de peça.
/// </summary>
public static class ConcreteQuantitiesCsv
{
    private static readonly CultureInfo Decimal = CultureInfo.GetCultureInfo("pt-BR");

    public static string Write(ConcreteQuantities q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var sb = new StringBuilder();
        void Row(params object?[] cells) => sb.AppendJoin(';', cells.Select(Cell)).Append('\n');

        // Sem detalhamento (sem barras) o aço fica em branco, para não somar zero como se fosse valor.
        sb.Append("# Concreto por elemento\n");
        Row("tipo", "id", "volume_m3", "forma_m2", "aco_kg", "taxa_kg_m3");
        foreach (var m in q.Members)
            Row(m.Role == MemberRole.Column ? "pilar" : "viga", m.MemberId, m.Volume, m.Formwork, Steel(m.Marks.Count, m.SteelMass), Rate(m.Marks.Count, m.SteelMass, m.Volume));
        foreach (var (kind, list) in new[] { ("laje", q.Slabs), ("parede", q.Walls), ("fundacao", q.Foundations), ("sapata_corrida", q.StripFootings), ("escada", q.Stairs) })
            foreach (var e in list)
                Row(kind, e.Id, e.Volume, e.Formwork, Steel(e.Steel.Count, e.SteelMass), Rate(e.Marks.Count, e.SteelMass, e.Volume));
        Row("total", "", q.Volume, q.Formwork, q.SteelMass, q.Rate);

        sb.Append("# Aço por bitola\n");
        Row("diametro_mm", "comprimento_m", "massa_kg");
        foreach (var s in q.Summary)
            Row(s.Diameter * 1000, s.Length, s.Mass);
        Row("total", q.Summary.Sum(s => s.Length), q.Summary.Sum(s => s.Mass));

        sb.Append("# Taxa de aço por tipo de peça\n");
        Row("tipo", "taxa_kg_m3", "faixa_usual_min", "faixa_usual_max", "fora_da_faixa");
        foreach (var r in q.Rates)
            Row(r.Kind, r.Rate, r.Low, r.High, r.Unusual ? "sim" : "não");
        return sb.ToString();
    }

    private static object? Steel(int marks, double mass) => marks == 0 ? null : mass;

    private static object? Rate(int marks, double mass, double volume) => marks == 0 || volume <= 0 ? null : mass / volume;

    private static string Cell(object? v) => v switch
    {
        null => "",
        double d => d.ToString("G10", Decimal),
        int i => i.ToString(Decimal),
        _ => v.ToString() ?? "",
    };
}
