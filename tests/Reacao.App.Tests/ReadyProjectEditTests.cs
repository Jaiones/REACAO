using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Projeto pronto (galpão com mezanino, ligações geradas, sapata, armadura, grupo, peça e grupo de flecha): copiar leva
/// o que é das barras, espelhar avisa das ligações que não vão, apagar diz o que foi junto, e Ctrl+Z volta tudo.
/// Sem conta de engenharia: só contagem e referências.
/// </summary>
public sealed class ReadyProjectEditTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private static string Json(ModelDocument d) => ModelFile.ToJson(ModelBridge.ToModel(d));

    private static SelectionSet All(ModelDocument d) =>
        SelectionSet.Empty with { Members = [.. d.Members.Keys], Nodes = [.. d.Nodes.Keys] };

    [Fact]
    public void Copia_leva_ligacoes_sapata_grupos_e_peca_das_barras_copiadas()
    {
        var doc = ModelBridge.FromModel(FileRoundTripAuditTests.Full());
        var copy = DrawEdits.Copy(All(doc), new Vec3(0, 200, 0)).Apply(doc);

        Assert.Equal(2 * doc.Connections.Count, copy.Connections.Count);
        Assert.Equal(copy.Connections.Count, copy.Connections.Select(c => c.Id).Distinct().Count());
        Assert.Equal(2 * doc.Foundations.Count, copy.Foundations.Count);
        Assert.Equal(2 * doc.Reinforcements.Count, copy.Reinforcements.Count);
        Assert.Equal(2 * doc.MemberGroups.Sum(g => g.Members.Count), copy.MemberGroups.Sum(g => g.Members.Count));
        Assert.Equal(2 * doc.DeflectionGroups.Sum(g => g.Members.Count), copy.DeflectionGroups.Sum(g => g.Members.Count));
        Assert.Equal(2 * doc.Pieces.Count, copy.Pieces.Count);
        Assert.Empty(EditSweepTests.Dangling(copy));
    }

    [Fact]
    public void Espelho_leva_sapata_e_nao_as_ligacoes_e_avisa()
    {
        var doc = ModelBridge.FromModel(FileRoundTripAuditTests.Full());
        var mirror = DrawEdits.Mirror(All(doc), new Vec3(300, 0, 0), new Vec3(1, 0, 0)).Apply(doc);

        Assert.Equal(doc.Connections.Count, mirror.Connections.Count);
        Assert.Equal(2 * doc.Foundations.Count, mirror.Foundations.Count);
        var (f, g) = (doc.Foundations[0], mirror.Foundations[^1]);
        Assert.Equal(-f.OffsetX, g.OffsetX, 9);
        Assert.Equal(f.OffsetY, g.OffsetY, 9);
        Assert.Equal(doc.Connections.Count, DrawEdits.ConnectionsWithin(doc, All(doc)));
        Assert.Empty(EditSweepTests.Dangling(mirror));
    }

    [Fact]
    public void Matriz_polar_leva_o_que_e_das_barras_e_a_volta_completa_nao_duplica()
    {
        var doc = ModelBridge.FromModel(FileRoundTripAuditTests.Full());
        var ring = DrawEdits.PolarArray(All(doc), new Vec3(-50, -50, 0), Vec3.UnitZ, Math.PI / 2, 3).Apply(doc);

        Assert.Equal(4 * doc.Connections.Count, ring.Connections.Count);
        Assert.Equal(4 * doc.Foundations.Count, ring.Foundations.Count);
        Assert.Equal(4 * doc.Pieces.Count, ring.Pieces.Count);
        Assert.Empty(EditSweepTests.Dangling(ring));
        // A quarta cópia cai sobre a original: nós unidos, nada repetido.
        var full = DrawEdits.PolarArray(All(doc), new Vec3(-50, -50, 0), Vec3.UnitZ, Math.PI / 2, 4).Apply(doc);
        Assert.Equal(ring.Nodes.Count, full.Nodes.Count);
        Assert.Equal(ring.Members.Count, full.Members.Count);
        Assert.Equal(ring.Connections.Count, full.Connections.Count);
        Assert.Equal(ring.Foundations.Count, full.Foundations.Count);
        Assert.Empty(EditSweepTests.Dangling(full));
    }

    [Fact]
    public void Apagar_pilar_diz_o_que_foi_junto_e_desfazer_volta_igual()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(FileRoundTripAuditTests.Full()));
        var doc = _s.Vm.Session.Document;
        var column = doc.Reinforcements[0].Member;
        var before = Json(doc);

        _s.Vm.Interaction.Selection = SelectionSet.Of(members: [column]);
        _s.Vm.DeleteSelection();

        var after = _s.Vm.Session.Document;
        Assert.False(after.Members.ContainsKey(column));
        Assert.Empty(EditSweepTests.Dangling(after));
        var (connections, _, _, bars, groups) = DrawEdits.Dropped(doc, after);
        Assert.True(bars > 0 && groups > 0);
        Assert.Contains(_s.L.Format("delete.with.reinforcements", bars), _s.Vm.Message);
        Assert.Contains(_s.L.Format("delete.with.groups", groups), _s.Vm.Message);
        if (connections > 0)
            Assert.Contains(_s.L.Format("delete.with.connections", connections), _s.Vm.Message);
        Assert.Contains("Ctrl+Z", _s.Vm.Message);

        _s.Vm.Session.History.Undo();
        Assert.Equal(before, Json(_s.Vm.Session.Document));
    }
}
