using Reacao.Catalogs.Quantities;
using Reacao.Connections.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Quantitativos das barras para o assistente: lê o que o catálogo calcula (<see cref="Quantities"/>, roteiro 5.3a). Só
/// leitura; os totais também saem daqui, para a IA não somar nada.
/// </summary>
public static partial class AssistantReports
{
    public static QuantityReport Quantities(ModelDocument document, string source)
    {
        var lines = Catalogs.Quantities.Quantities.Of(ModelBridge.ToModel(document).Members);
        var rows = lines.Select(l => new QuantityInfo(l.Section, l.Material, l.Count, l.Length, l.Volume, l.ConcreteVolume, l.Weight, l.Mass,
            l.PaintArea)).ToList();
        var total = new QuantityTotal(rows.Sum(r => r.Barras), rows.Sum(r => r.Comprimento), rows.Sum(r => r.VolumeConcreto),
            rows.Sum(r => r.Peso), rows.Sum(r => r.Massa), rows.Sum(r => r.Pintura ?? 0), rows.Count(r => r.Pintura is null));
        return new QuantityReport(source, rows, total) { Ligacoes = document.Connections.IsEmpty ? null : Connections(document) };
    }

    // Quantitativo das ligações gravadas (5.3a, ConnectionQuantities do Reacao.Connections), em mm para a conversa.
    private static ConnectionQuantityInfo Connections(ModelDocument document)
    {
        var t = ConnectionQuantities.Of(ModelBridge.ToModel(document));
        static double Mm(double m) => Math.Round(m * 1000, 1);
        return new ConnectionQuantityInfo(
            [.. t.Plates.Select(p => new PlateQuantityInfo(Mm(p.Thickness), p.Steel, p.Count, Math.Round(p.Area, 4), Math.Round(p.Mass, 2)))],
            [.. t.Bolts.Select(b => new BoltQuantityInfo(Mm(b.Diameter), b.Grade, b.Anchor, b.Embedment is { } e ? Mm(e) : null, b.Count))],
            [.. t.Welds.Select(w => new WeldQuantityInfo(Mm(w.Leg), Math.Round(w.Length, 3), Math.Round(w.Mass, 2)))],
            Math.Round(t.SteelMass, 2), [.. t.Skipped.Select(x => $"ligação {x.Connection}: {x.Reason}")]);
    }
}


/// <summary>Quantitativos: de que arquivo vieram, uma linha por seção e material e os totais.</summary>
public sealed record QuantityReport(string Arquivo, IReadOnlyList<QuantityInfo> Linhas, QuantityTotal Total)
{
    /// <summary>Quantitativo das ligações; nulo sem ligação no modelo.</summary>
    public ConnectionQuantityInfo? Ligacoes { get; init; }
}

/// <summary>Chapas de mesma espessura (mm) e aço: quantidade, área de uma face (m²) e massa (kg).</summary>
public sealed record PlateQuantityInfo(double Espessura, string Aco, int Quantidade, double Area, double Massa);

/// <summary>Parafusos ou chumbadores de mesmo diâmetro (mm) e classe; nos chumbadores, a ancoragem (mm).</summary>
public sealed record BoltQuantityInfo(double Diametro, string Classe, bool Chumbador, double? Ancoragem, int Quantidade);

/// <summary>Solda de filete de mesma perna (mm): comprimento dos cordões (m) e massa do metal depositado (kg).</summary>
public sealed record WeldQuantityInfo(double Perna, double Comprimento, double Massa);

/// <summary>Quantitativo das ligações: chapas, parafusos e chumbadores, solda, massa de aço (kg, chapas e solda) e as que não entraram.</summary>
public sealed record ConnectionQuantityInfo(IReadOnlyList<PlateQuantityInfo> Chapas, IReadOnlyList<BoltQuantityInfo> Parafusos,
    IReadOnlyList<WeldQuantityInfo> Soldas, double MassaAco, IReadOnlyList<string> DeFora);

/// <summary>Uma seção num material: barras, comprimento (m), volume e volume de concreto (m³), peso (kN), massa (kg), pintura (m²).</summary>
public sealed record QuantityInfo(string Secao, string Material, int Barras, double Comprimento, double Volume, double VolumeConcreto,
    double Peso, double Massa, double? Pintura);

/// <summary>Totais; a pintura soma só as linhas que a têm, e <c>LinhasSemPintura</c> diz quantas ficaram de fora.</summary>
public sealed record QuantityTotal(int Barras, double Comprimento, double VolumeConcreto, double Peso, double Massa, double Pintura,
    int LinhasSemPintura);
