using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Unir em peça e Separar peça (formato 29, ADR 00197): a cadeia vem de MemberPieces.Chain, e a recusa aparece na barra de status.
public sealed class PiecesTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Joins_aligned_members_refuses_a_corner_and_splits()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        static (double, double, double) Dir(Reacao.Core.Model.Member m)
        {
            var (x, y, z) = (m.End.X - m.Start.X, m.End.Y - m.Start.Y, m.End.Z - m.Start.Z);
            var l = Math.Sqrt(x * x + y * y + z * z);
            return (x / l, y / l, z / l);
        }

        bool Shares(Reacao.Core.Model.Member a, Reacao.Core.Model.Member b) =>
            a.Start.Id == b.Start.Id || a.Start.Id == b.End.Id || a.End.Id == b.Start.Id || a.End.Id == b.End.Id;
        double Cos(Reacao.Core.Model.Member a, Reacao.Core.Model.Member b)
        {
            var (p, q) = (Dir(a), Dir(b));
            return Math.Abs(p.Item1 * q.Item1 + p.Item2 * q.Item2 + p.Item3 * q.Item3);
        }

        var members = d.Members.Values.ToList();
        var corner = members.SelectMany(a => members.Where(b => b.Id > a.Id && Shares(a, b) && Cos(a, b) < 0.1).Select(b => new[] { a.Id, b.Id })).First();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: corner);
        Assert.True(_s.Vm.Registry.Run("model.joinPiece"));
        Assert.Empty(_s.Vm.Session.Document.Pieces);
        Assert.StartsWith("Não deu para unir em peça: ", _s.Vm.Message, StringComparison.Ordinal);

        // Barras alinhadas que se tocam e não se cruzam com rótula: a primeira cadeia que o Motor aceita.
        var line = members.SelectMany(a => members.Where(b => b.Id > a.Id && Shares(a, b) && Cos(a, b) > 0.99999).Select(b => new[] { a.Id, b.Id }))
            .First(p => PieceEdits.Check(d, p).Members is not null);
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: line);
        Assert.True(_s.Vm.Registry.Run("model.joinPiece"));
        var piece = Assert.Single(_s.Vm.Session.Document.Pieces);
        Assert.Equal("P1", piece.Name);
        Assert.Equal(line.Order(), piece.Members.Order());
        // A vista desenha as barras da peça em negrito.
        Assert.Equal(line.Order(), _s.Vm.ActiveView!.PieceMembers.Order());
        Assert.True(_s.Vm.Registry.Get("model.splitPiece").IsEnabled);

        Assert.True(_s.Vm.Registry.Run("model.splitPiece"));
        Assert.Empty(_s.Vm.Session.Document.Pieces);
        _s.Vm.Session.History.Undo();
        Assert.Single(_s.Vm.Session.Document.Pieces);
    }
}
