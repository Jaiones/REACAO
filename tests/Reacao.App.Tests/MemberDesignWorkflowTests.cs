using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Janela Tipo de barra (item 3 da segunda avaliação de 03/12, ADR 0030).</summary>
public sealed class MemberDesignWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private MemberDesignViewModel W => _s.Vm.MemberDesign!;

    private static DesignText F(IEnumerable<DesignText> list, string label) => list.Single(f => f.Label.StartsWith(label, StringComparison.Ordinal));

    [Fact]
    public async Task Only_changed_fields_are_applied_to_the_selection_with_undo_and_file()
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Keys.Take(2).ToList();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [ids[0]]);
        _s.Vm.Dock.Properties.ShowMemberDesignCommand.Execute(null);
        Assert.Equal($"Barra {ids[0]} · {_s.Vm.Session.Document.Members[ids[0]].Section.Name}", W.Header);

        // Primeira barra: K = 0,7 e flecha L/250.
        F(W.Buckling, "Ky").Text = "0,7";
        F(W.Deflection, "Total: L").Text = "250";
        Assert.True(W.ApplyChanges());
        var d0 = _s.Vm.Session.Document.Members[ids[0]].Design!;
        Assert.Equal((0.7, 250.0), (d0.BucklingY!.Factor!.Value, d0.Deflection!.Total!.Ratio!.Value));

        // As duas juntas: Ky aparece como "vários"; mudar só o tipo mantém o K da primeira.
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        Assert.Equal("2 barras selecionadas", W.Header);
        Assert.Equal("vários", F(W.Buckling, "Ky").Placeholder);
        Assert.Equal(MemberRole.Generic, W.Role!.Value); // as duas são genéricas
        W.Role = W.Roles.Single(r => r.Value == MemberRole.Column);
        Assert.True(W.ApplyChanges());
        var d = _s.Vm.Session.Document;
        Assert.All(ids, id => Assert.Equal(MemberRole.Column, d.Members[id].Design!.Role));
        Assert.Equal(0.7, d.Members[ids[0]].Design!.BucklingY!.Factor);
        Assert.Null(d.Members[ids[1]].Design!.BucklingY);

        // Valor inválido e regra do núcleo: nada é gravado.
        F(W.Lateral, "Lb da mesa superior").Text = "abc";
        Assert.False(W.ApplyChanges());
        Assert.StartsWith("Número inválido", W.Error, StringComparison.Ordinal);
        F(W.Lateral, "Lb da mesa superior").Text = "2";
        F(W.Lateral, "ou travamentos da superior").Text = "1";
        Assert.False(W.ApplyChanges());
        Assert.Contains("informe o Lb ou as posições", W.Error);

        // Disposição: ponto 8 (topo) e considerar no cálculo.
        F(W.Lateral, "Lb da mesa superior").Text = "";
        W.PickPointCommand.Execute(W.Tiles.Single(t => t.Label == "8"));
        W.Flags[3].Value = true;
        Assert.True(W.ApplyChanges());
        Assert.All(ids, id => Assert.Equal(InsertionPoint.TopCenter, _s.Vm.Session.Document.Members[id].Placement!.Point));

        // Desfazer e gravar/reabrir.
        _s.Vm.Registry.Run("edit.undo");
        Assert.Null(_s.Vm.Session.Document.Members[ids[0]].Placement);
        var path = Path.Combine(Path.GetDirectoryName(_s.Store.Path)!, "tipo-barra.reacao");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        _s.Vm.Session.Save(path);
        _s.Vm.Session.New();
        _s.Vm.Session.Open(path);
        Assert.Equal(MemberRole.Column, _s.Vm.Session.Document.Members[ids[1]].Design!.Role);
        Assert.Equal(0.7, _s.Vm.Session.Document.Members[ids[0]].Design!.BucklingY!.Factor);
    }
}
