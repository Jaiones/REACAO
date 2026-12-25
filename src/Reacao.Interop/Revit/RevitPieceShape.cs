namespace Reacao.Interop.Revit;

/// <summary>Conjunto de barras de uma peça: a marca, a bitola e a quantidade em <paramref name="Key"/>, e as medidas e posições no eixo da peça, em milímetros.</summary>
public sealed record RevitPieceBars(string Key, IReadOnlyList<double> Values);

/// <summary>Viga ou pilar com a armadura, no eixo da própria peça, para achar as iguais, que saem num desenho só.</summary>
/// <param name="Type">Tipo da família no Revit.</param>
/// <param name="Size">Medidas da peça, em milímetros.</param>
public sealed record RevitPieceShape(string Type, IReadOnlyList<double> Size, IReadOnlyList<RevitPieceBars> Bars)
{
    /// <summary>Diferença (mm) que ainda é a mesma peça: as folhas mostram centímetro inteiro.</summary>
    private const double Tolerance = 5;

    public bool SameAs(RevitPieceShape other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Type != other.Type || !Close(Size, other.Size) || Bars.Count != other.Bars.Count)
            return false;
        var left = other.Bars.ToList();
        return Bars.All(b => left.Find(o => o.Key == b.Key && Close(o.Values, b.Values)) is { } twin && left.Remove(twin));
    }

    private static bool Close(IReadOnlyList<double> a, IReadOnlyList<double> b) => a.Count == b.Count && a.Zip(b).All(p => Math.Abs(p.First - p.Second) <= Tolerance);
}
