using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>Peça definida à mão (ADR 00197): validação e ordem das barras alinhadas. Geometria pura, sem fonte.</summary>
public class MemberPiecesTests
{
    private static (StructuralModel Model, Node[] Nodes) Line()
    {
        var model = new StructuralModel();
        var mat = new Material("A", 200e6);
        var sec = new Section("S", 0.01, 1e-4, 1e-4, 1e-6);
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 2, 0, 0), model.AddNode(3, 5, 0, 0), model.AddNode(4, 6, 0, 0), model.AddNode(5, 2, 3, 0) };
        // Barras fora de ordem e uma de sentido trocado; 5 é transversal.
        model.AddMember(new Member(2, n[2], n[1], sec, mat));
        model.AddMember(new Member(1, n[0], n[1], sec, mat));
        model.AddMember(new Member(3, n[2], n[3], sec, mat));
        model.AddMember(new Member(5, n[1], n[4], sec, mat));
        return (model, n);
    }

    [Fact]
    public void Barras_alinhadas_viram_peca_na_ordem_da_cadeia()
    {
        var (model, _) = Line();
        var (members, length, problem) = MemberPieces.Chain(model, new[] { 3, 1, 2 });
        Assert.Null(problem);
        Assert.True(members!.SequenceEqual(new[] { 1, 2, 3 }) || members!.SequenceEqual(new[] { 3, 2, 1 }));
        Assert.Equal(6, length, 9);
    }

    [Fact]
    public void Barra_transversal_falha_ou_buraco_nao_formam_peca()
    {
        var (model, _) = Line();
        Assert.NotNull(MemberPieces.Chain(model, new[] { 1, 5 }).Problem);
        Assert.NotNull(MemberPieces.Chain(model, new[] { 1, 3 }).Problem);
        Assert.NotNull(MemberPieces.Chain(model, new[] { 1 }).Problem);
        Assert.NotNull(MemberPieces.Chain(model, new[] { 1, 9 }).Problem);
    }

    [Fact]
    public void Rotula_no_no_interno_nao_forma_peca()
    {
        var (model, n) = Line();
        var old = model.Members.First(m => m.Id == 1);
        model.RemoveMember(1);
        model.AddMember(new Member(1, n[0], n[1], old.Section, old.Material) { ConnectionAtEnd = EndConnection.Pinned });
        Assert.Contains("rótula", MemberPieces.Chain(model, new[] { 1, 2 }).Problem);
        Assert.Null(MemberPieces.Chain(model, new[] { 2, 3 }).Problem);
    }
}
