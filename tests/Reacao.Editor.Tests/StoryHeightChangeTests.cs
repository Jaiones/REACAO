using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Mudar o pé-direito de projeto pronto (passeio de revisão da casa, 02/01): a escada acompanha a viga onde apoia, e trocar a
/// cota de um nível leva junto os nós que estão nele. Geometria conferida à mão: viga de baixo em z = 0, a de cima em z = 1,75.
/// </summary>
public sealed class StoryHeightChangeTests
{
    private static readonly StairSpec Spec = new(0.4, 1.2, 0.17, 0.12, 1.2, 0, 1, 3, 25, 0.010);

    private static ModelDocument WithStair()
    {
        AddMemberOp B(double x1, double x2, double y, double z) => new(x1, y, z, x2, y, z, "Ret 20x40", "C25", Funcao: "viga", Insercao: "topo");
        var d = ModelDocument.Empty();
        foreach (var op in new[] { B(0, 5, 0, 0), B(0, 5, 3.72, 1.75) })
            d = op.ToEdit(d).Apply(d);
        var ids = d.Members.Keys.Order().ToArray();
        var stair = StairEdits.Between(d, ids[0], ids[1], Spec).Stair!;
        d = StairEdits.Set(stair, StairEdits.DeadCase, StairEdits.LiveCase).Apply(d);
        return ReferenceGenerator.SetReferences([], [new Level("Térreo", 0), new Level("N1", 1.75)]).Apply(d);
    }

    [Fact]
    public void Subir_os_nos_da_viga_de_cima_leva_a_ponta_da_escada()
    {
        var d = WithStair();
        var top = d.Nodes.Values.Where(n => n.Z > 1).Select(n => n.Id).ToList();
        d = ModelEdits.MoveNodes(top, 0, 0, 0.2).Apply(d);
        var s = Assert.Single(d.Stairs);
        Assert.Equal(0, s.Start.Z, 9);
        Assert.Equal(1.95, s.End.Z, 9);
        Assert.Equal(3.72, s.End.Y, 9);
        Assert.Equal(10, s.Risers); // fica; o inspetor avisa se o degrau sair da NBR 9050
    }

    [Fact]
    public void Mover_um_pilar_ao_longo_da_viga_nao_entorta_a_escada()
    {
        var d = WithStair();
        var corner = d.Nodes.Values.Where(n => n.Z > 1 && n.X > 4).Select(n => n.Id).ToList(); // ponta x = 5 da viga de cima
        d = ModelEdits.MoveNodes(corner, 1, 0, 0).Apply(d);
        var s = Assert.Single(d.Stairs);
        Assert.Equal((1.0, 1.0, 1.75), (s.Start.X, s.End.X, s.End.Z));
    }

    [Fact]
    public void Trocar_a_cota_do_nivel_leva_os_nos_dele_e_nada_mais()
    {
        var d = WithStair();
        var below = d.Nodes.Values.Where(n => n.Z < 1).Select(n => (n.Id, n.Z)).ToList();
        var levels = new[] { new Level("Térreo", 0), new Level("N1", 2.0) };
        Assert.Equal(2, ReferenceGenerator.LevelShifts(d, levels).Count);
        d = ReferenceGenerator.SetReferences([], levels).Apply(d);
        Assert.All(d.Nodes.Values.Where(n => !below.Any(b => b.Id == n.Id)), n => Assert.Equal(2.0, n.Z, 9));
        Assert.All(below, b => Assert.Equal(b.Z, d.Nodes[b.Id].Z, 9));
        Assert.All(d.Members.Values, m => Assert.Equal(d.Nodes[m.Start.Id].Z, m.Start.Z, 9)); // cópias do nó nas barras em dia
        Assert.Equal(2.0, Assert.Single(d.Stairs).End.Z, 9);
        // Mesmas cotas, ou nível novo sem o nome de antes: a estrutura fica.
        Assert.Empty(ReferenceGenerator.LevelShifts(d, levels));
        Assert.Empty(ReferenceGenerator.LevelShifts(d, [new Level("Térreo", 0), new Level("Cobertura", 3)]));
    }
}
