using Reacao.App.ViewModels.Panes;
using Reacao.Core.Diagnostics;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Passeio de revisão do galpão com mezanino e de erros de uso pela tela (02/01): gerar de novo substitui o galpão, apagar um
/// pórtico leva os apoios e as sapatas do pé dele, o mesmo erro em todas as combinações vira uma linha e os textos de erro
/// dizem o que falta.
/// </summary>
public sealed class ShedRevisionAndMisuseTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private GeneratorsViewModel Shed(string span)
    {
        var g = _s.Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        (g.ShedSpanText, g.ShedBaysText, g.ShedEaveText, g.ShedRidgeText) = (span, "3x6", "6", "7,5");
        return g;
    }

    [Fact]
    public void Gerar_o_galpao_de_novo_substitui_o_anterior_com_o_que_pende_dele()
    {
        var vm = _s.Vm;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        Assert.True(Shed("15").Generate());
        var first = vm.Session.Document;
        var footing = new Foundation(1, FoundationKind.Footing, [new(first.Supports.Keys.First(), 0.2, 0.2)], 1.5, 1.5, 0.5, 0.05, 25_000) { SoilPressure = 200 };
        vm.Session.History.Execute(FoundationEdits.Set(footing));

        Assert.True(Shed("18").Generate());
        var d = vm.Session.Document;
        Assert.Equal(first.Members.Count, d.Members.Count); // um galpão só, não dois sobrepostos
        Assert.Equal(18, d.Nodes.Values.Max(n => n.X) - d.Nodes.Values.Min(n => n.X), 6);
        Assert.Empty(d.Foundations);
        Assert.Contains(_s.L.Format("gen.shed.replaced", first.Members.Count), vm.Generators!.Message);

        // Desmarcado, soma ao modelo (era o que acontecia sempre: o de 12 m por cima do de 18 m).
        vm.Generators.ReplaceExisting = false;
        Assert.True(Shed("12").Generate());
        Assert.True(vm.Session.Document.Members.Count > first.Members.Count);
    }

    [Fact]
    public async Task Pela_tela_a_troca_diz_antes_o_que_sai_e_o_desfazer_traz_o_feito_a_mao()
    {
        var vm = _s.Vm;
        var dialogs = new FakeDialogs();
        vm.Dialogs = dialogs;
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        Assert.True(Shed("15").Generate());
        // Feito à mão: uma barra acrescentada entre dois nós do galpão e uma sapata.
        var d0 = vm.Session.Document;
        var any = d0.Members.Values.First();
        var (a, b) = (d0.Nodes.Values.First(), d0.Nodes.Values.Last());
        vm.Session.History.Execute(DrawEdits.AddMember(new(a.X, a.Y, a.Z), new(b.X, b.Y, b.Z), any.Section, any.Material));
        vm.Session.History.Execute(FoundationEdits.Set(new Foundation(1, FoundationKind.Footing, [new(d0.Supports.Keys.First(), 0.2, 0.2)], 1.5, 1.5, 0.5, 0.05, 25_000) { SoilPressure = 200 }));
        var mine = vm.Session.Document;

        // Cancelar: nada muda e a pergunta contou o que sairia.
        Shed("18");
        await vm.Generators!.GenerateFrameCommand.ExecuteAsync(null);
        Assert.Same(mine, vm.Session.Document);
        var asked = Assert.Single(dialogs.Questions);
        Assert.Contains(_s.L.Format("gen.shed.replace.members", mine.Members.Count), asked);
        Assert.Contains(_s.L.Format("gen.shed.replace.foundations", 1), asked);
        Assert.Equal(_s.L["gen.shed.replace.kept"], vm.Generators.Message);

        // Substituir e desfazer: a barra e a sapata voltam.
        dialogs.YesNo.Enqueue(true);
        await vm.Generators.GenerateFrameCommand.ExecuteAsync(null);
        Assert.Empty(vm.Session.Document.Foundations);
        vm.Session.History.Undo();
        Assert.Same(mine, vm.Session.Document);
    }

    [Fact]
    public void Apagar_o_pilar_leva_o_apoio_e_a_sapata_do_pe_dele()
    {
        // Pórtico de 6 m: pilares 1–2 e 3–4 engastados em 1 e 3, viga 2–4; sapata no nó 1.
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 0, 0, 3); m.AddNode(3, 6, 0, 0); m.AddNode(4, 6, 0, 3);
        var (sec, mat) = (new Section("Q", 0.01, 1e-4, 1e-4, 1e-5), new Material("aço", 200e6, 0.3, 77));
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), sec, mat));
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(4), sec, mat));
        m.AddMember(new Member(3, m.GetNode(2), m.GetNode(4), sec, mat));
        m.AddSupport(Support.Fixed(m.GetNode(1)));
        m.AddSupport(Support.Fixed(m.GetNode(3)));
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new(1, 0.2, 0.2)], 1.5, 1.5, 0.5, 0.05, 25_000) { SoilPressure = 200 }];
        var d = ModelBridge.FromModel(m);
        var after = ModelEdits.DropDangling(ModelEdits.DeleteSelection(SelectionSet.Of(members: [1])).Apply(d));
        Assert.False(after.Nodes.ContainsKey(1));
        Assert.True(after.Nodes.ContainsKey(2)); // o topo segue na viga
        Assert.Single(after.Supports);
        Assert.Empty(after.Foundations);
    }

    [Fact]
    public void O_mesmo_erro_em_todas_as_combinacoes_vira_uma_linha()
    {
        var node = new EntityRef(EntityKind.Node, 342);
        var pane = new MessagesPaneViewModel(_s.L);
        pane.Show([.. Enumerable.Range(1, 98).Select(i => new ResultMessage(MessageSeverity.Error, "MECANISMO", $"ELU-N {i}: Mecanismo detectado: o nó 342 não tem rigidez em Ry.", [node]))]);
        var row = Assert.Single(pane.Rows);
        Assert.Equal(_s.L.Format("messages.repeated", "Mecanismo detectado: o nó 342 não tem rigidez em Ry.", 98), row.Text);
        Assert.True(row.IsError);
    }

    [Fact]
    public void Arquivo_danificado_diz_o_numero_que_falta()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0); m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new Section("Q", 0.01, 1e-4, 1e-4, 1e-5), new Material("aço", 200e6, 0.3, 77)));
        var j = System.Text.Json.Nodes.JsonNode.Parse(ModelFile.ToJson(m))!;
        j["members"]!.AsArray()[0]!["end"] = 999999;
        var e = Assert.Throws<InvalidDataException>(() => ModelFile.FromJson(j.ToJsonString()));
        Assert.Contains("999999", e.Message);
    }
}
