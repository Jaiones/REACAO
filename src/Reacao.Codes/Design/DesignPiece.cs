using Reacao.Core.Model;

namespace Reacao.Codes.Design;

/// <summary>
/// Barra dentro de uma peça definida à mão (ADR 00197): a peça inteira dá o comprimento de K·L, o L_b padrão e o vão da
/// flecha. Guarda a posição de cada barra na cadeia para levar x local para x na peça e de volta.
/// </summary>
/// <param name="Name">Nome da peça.</param>
/// <param name="Length">Comprimento da peça (m).</param>
/// <param name="Parts">Barras na ordem da cadeia.</param>
/// <param name="Member">Barra verificada.</param>
public sealed record DesignPiece(string Name, double Length, IReadOnlyList<DesignPiece.Part> Parts, int Member)
{
    /// <summary>Barra da cadeia: início na peça (m), comprimento e se o x local corre contra a peça.</summary>
    public sealed record Part(int Id, double Offset, double Length, bool Reversed)
    {
        /// <summary>Furos na alma da barra, com a posição no x local dela.</summary>
        public IReadOnlyList<MemberWebOpening> Openings { get; init; } = [];
    }

    private Part Own => Parts.First(p => p.Id == Member);

    /// <summary>Início e fim da barra verificada na peça (m).</summary>
    public (double A, double B) Range => (Own.Offset, Own.Offset + Own.Length);

    /// <summary>x local da barra verificada levado para x na peça.</summary>
    public double ToPiece(double x) => Own.Offset + (Own.Reversed ? Own.Length - x : x);

    /// <summary>Barra e x local no ponto <paramref name="x"/> da peça; nulo fora dela.</summary>
    public (int Id, double X)? At(double x)
    {
        var p = Parts.FirstOrDefault(q => x >= q.Offset - 1e-9 && x <= q.Offset + q.Length + 1e-9);
        if (p is null)
            return null;
        var local = Math.Clamp(x - p.Offset, 0, p.Length);
        return (p.Id, p.Reversed ? p.Length - local : local);
    }

    /// <summary>
    /// Peça da barra, conferida por <see cref="MemberPieces.Chain"/>; nulo sem peça. Quando a cadeia é recusada, devolve
    /// nulo e a nota PECA_RECUSADA: a barra volta a ser verificada sozinha.
    /// </summary>
    public static DesignPiece? Of(StructuralModel model, Member member, out CriteriaIssue? note)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(member);
        note = null;
        if (model.PieceOf(member.Id) is not { } piece)
            return null;
        var (ids, length, problem) = MemberPieces.Chain(model, piece.Members);
        if (ids is null)
        {
            note = new(CriteriaIssueKind.Note, "PECA_RECUSADA", $"Peça \"{piece.Name}\" recusada ({problem}): barra verificada com o próprio comprimento.");
            return null;
        }

        var members = ids.Select(model.GetMember).ToList();
        var first = members[0];
        var node = members.Count > 1 && (members[1].Start.Id == first.Start.Id || members[1].End.Id == first.Start.Id) ? first.End.Id : first.Start.Id;
        var parts = new List<Part>();
        var offset = 0.0;
        foreach (var m in members)
        {
            var reversed = m.Start.Id != node;
            parts.Add(new Part(m.Id, offset, m.Length, reversed) { Openings = m.WebOpenings });
            offset += m.Length;
            node = reversed ? m.Start.Id : m.End.Id;
        }

        return new DesignPiece(piece.Name, length, parts, member.Id);
    }
}
