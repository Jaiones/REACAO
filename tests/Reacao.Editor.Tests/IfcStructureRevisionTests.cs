using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Reacao.Interop.Ifc;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Arquitetura revisada: a parede do meio da sala de 6 × 4 m andou de x = 3 para x = 3,5. A proposta nova traz só o
/// que mudou (pilares, vigas e lajes na posição nova) e tira o que a planta não tem mais, menos o que o usuário mudou.
/// </summary>
public sealed class IfcStructureRevisionTests
{
    private static IfcStructureLayout Layout(double middle)
    {
        IfcPlanWall W(double x1, double y1, double x2, double y2) => new("Térreo", null, x1, y1, x2, y2, 0.2) { Height = 3 };
        var plan = new IfcPlan([new IfcPlanStorey("Térreo", 0)], [], [])
        {
            Walls = [W(0, 0, 6, 0), W(0, 4, 6, 4), W(0, 0.1, 0, 3.9), W(6, 0.1, 6, 3.9), W(middle, 0.1, middle, 3.9)],
        };
        return IfcStructureLayout.Propose(plan);
    }

    [Fact]
    public void Revisao_propoe_so_o_que_mudou_e_nao_mexe_no_que_o_usuario_editou()
    {
        var s = new DocumentSession();
        var inbox = new AssistantInbox(s);
        var choice = IfcStructureChoice.Steel;
        var first = IfcStructureProposal.Operations(s.Document, Layout(3), choice);
        Assert.True(inbox.Approve(inbox.Submit(IfcStructureProposal.Client, "lançamento", first).Id, [.. Enumerable.Range(0, first.Count)]));
        var d = s.Document;
        int Member(double x1, double y1, double z1, double x2, double y2, double z2) => d.Members.Values.Single(m =>
            Math.Abs(m.Start.X - x1) + Math.Abs(m.Start.Y - y1) + Math.Abs(m.Start.Z - z1) + Math.Abs(m.End.X - x2) + Math.Abs(m.End.Y - y2) + Math.Abs(m.End.Z - z2) < 1e-6
            || Math.Abs(m.Start.X - x2) + Math.Abs(m.Start.Y - y2) + Math.Abs(m.Start.Z - z2) + Math.Abs(m.End.X - x1) + Math.Abs(m.End.Y - y1) + Math.Abs(m.End.Z - z1) < 1e-6).Id;

        // o usuário trocou a seção da viga do meio
        var middle = Member(3, 0, 3, 3, 4, 3);
        Assert.True(s.History.Execute(ModelEdits.SetSection([middle], d.Members[Member(0, 0, 0, 0, 0, 3)].Section)));
        d = s.Document;

        var ops = IfcStructureProposal.Revision(d, Layout(3), Layout(3.5), choice, preSize: false).Operations;
        var added = ops.OfType<AddMemberOp>().ToList();
        // novos: pilares em x = 3,5 (embaixo e em cima), viga do meio e os quatro trechos de viga cortados em 3,5
        Assert.Equal(2, added.Count(m => m.Funcao == "pilar"));
        Assert.All(added.Where(m => m.Funcao == "pilar"), m => Assert.Equal(3.5, m.Xi, 6));
        Assert.Equal(5, added.Count(m => m.Funcao == "viga"));
        Assert.Equal(2, ops.OfType<PlateOp>().Count());
        // nada repetido do que não mudou (pilares dos cantos, vigas das paredes de x = 0 e x = 6)
        Assert.DoesNotContain(added, m => m.Xi is 0 or 6 && m.Xf is 0 or 6 && m.Funcao == "pilar");

        var removed = Assert.Single(ops.OfType<RemoveOp>());
        Assert.DoesNotContain(middle, removed.Barras!); // mudada pelo usuário: fica
        Assert.Contains(Member(3, 0, 0, 3, 0, 3), removed.Barras!);
        Assert.Contains(Member(0, 0, 3, 3, 0, 3), removed.Barras!);
        Assert.Equal(6, removed.Barras!.Count); // 2 pilares e 4 trechos de viga
        Assert.Equal(2, removed.Lajes!.Count);
        Assert.All(ops.OfType<SetSupportOp>().SelectMany(o => o.Pontos), p => Assert.Equal(3.5, p[0], 6));

        Assert.True(inbox.Approve(inbox.Submit(IfcStructureProposal.Client, "revisão", ops).Id, [.. Enumerable.Range(0, ops.Count)]));
        Assert.Contains(middle, s.Document.Members.Keys);
        Assert.Empty(IfcStructureProposal.Revision(s.Document, Layout(3.5), Layout(3.5), choice, preSize: false).Operations); // sem mudança, nada a propor
    }
}
