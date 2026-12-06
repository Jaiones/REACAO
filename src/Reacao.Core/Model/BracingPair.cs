namespace Reacao.Core.Model;

/// <summary>Par de contraventamento: os números das duas diagonais (o menor primeiro).</summary>
public sealed record BracingPair(int MemberA, int MemberB)
{
    public bool Contains(int member) => member == MemberA || member == MemberB;
}
