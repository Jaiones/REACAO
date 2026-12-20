using Reacao.Core.Model;
using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Peças definidas à mão (formato 29, ADR 00197): barras alinhadas em cadeia que se verificam como um elemento só.
/// A cadeia e a recusa vêm de <see cref="MemberPieces.Chain"/>.
/// </summary>
public static class PieceEdits
{
    /// <summary>Próximo nome livre ("P1", "P2", ...).</summary>
    public static string NextName(ModelDocument d)
    {
        var n = 1;
        while (d.Pieces.Any(p => string.Equals(p.Name, "P" + n, StringComparison.OrdinalIgnoreCase)))
            n++;
        return "P" + n;
    }

    /// <summary>Barras na ordem da cadeia, ou o motivo da recusa.</summary>
    public static (IReadOnlyList<int>? Members, string? Problem) Check(ModelDocument d, IReadOnlyCollection<int> members)
    {
        var (chain, _, problem) = MemberPieces.Chain(ModelBridge.ToModel(d), members);
        return (chain, problem);
    }

    /// <summary>Une as barras (já na ordem da cadeia) numa peça; elas saem de outras peças.</summary>
    public static EditCommand Create(string name, IReadOnlyList<int> chain) => new("edit.piece.create", d =>
    {
        var others = d.Pieces
            .Select(p => p with { Members = p.Members.Except(chain).ToList() })
            .Where(p => p.Members.Count >= 2);
        return d with { Pieces = [.. others, new MemberPiece(name, chain)] };
    }, name);

    /// <summary>Separa a peça; as barras ficam como estão.</summary>
    public static EditCommand Remove(string name) => new("edit.piece.remove",
        d => d.Pieces.FindIndex(p => p.Name == name) is var i and >= 0 ? d with { Pieces = d.Pieces.RemoveAt(i) } : d, name);

    public static MemberPiece? PieceOf(ModelDocument d, int member) => d.Pieces.FirstOrDefault(p => p.Members.Contains(member));
}
