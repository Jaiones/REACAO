using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Lajes pela tela (ADR 0029; lote B de 05/12, ADR 0036): a laje é um objeto só, como no CYPE, e a malha de elementos
/// finitos só existe no cálculo.
/// </summary>
public sealed class PlatesWorkflowTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    [Fact]
    public async Task Floor_slab_is_one_object_with_loads_in_the_inspector_and_mesh_only_at_analysis()
    {
        await _s.Vm.OpenExampleAsync();
        var d = _s.Vm.Session.Document;
        var x0 = d.Nodes.Values.Min(n => n.X);
        var x1 = d.Nodes.Values.Max(n => n.X);
        var y0 = d.Nodes.Values.Min(n => n.Y);
        var y1 = d.Nodes.Values.Max(n => n.Y);
        var (nodesBefore, membersBefore) = (d.Nodes.Count, d.Members.Count);

        _s.Vm.Registry.Run("model.slab");
        Assert.Equal(ToolMode.Plate, _s.Vm.Interaction.Tool);
        var o = _s.Vm.Tools.Options;
        Assert.Equal("C30", o.PlateMaterial!.Name);
        Assert.Equal(MaterialKind.CastInPlaceConcrete, o.PlateMaterial.Kind);
        o.MeshSize = 3;
        var plane = WorkPlane.Horizontal(0);
        var t = _s.Vm.Tools;
        Vec3[] corners = [new(x0, y0, 0), new(x1, y0, 0), new(x1, y1, 0), new(x0, y1, 0)];
        foreach (var c in corners)
            t.Point(c, plane);
        Assert.Equal(4, _s.Vm.Interaction.Outline.Count);

        // Esc tira o último canto; clicar de novo e fechar no primeiro.
        t.Escape();
        Assert.Equal(3, _s.Vm.Interaction.Outline.Count);
        t.Point(corners[3], plane);
        t.Point(corners[0], plane);
        Assert.Empty(_s.Vm.Interaction.Outline);

        // Uma laje no documento; nada de nós, barras divididas ou cascas.
        d = _s.Vm.Session.Document;
        var plate = Assert.Single(d.Plates.Values);
        Assert.Empty(d.Shells);
        Assert.Equal((nodesBefore, membersBefore), (d.Nodes.Count, d.Members.Count));
        var mesh = PlateEdits.Mesh(d, plate.Id);
        Assert.True(mesh.Connected); // os pés dos pilares estão no contorno
        Assert.Equal($"Laje criada. No cálculo ela vira {mesh.Shells} elemento(s) finito(s), ligada às barras e apoios que toca.", t.Message);

        // Projeto → Lajes; o clique seleciona a laje e o inspetor mostra espessura, malha, material e cargas.
        var pane = _s.Vm.Dock.Project;
        var header = pane.Sections.SelectMany(x => x.Items).Single(i => i.Group == "plates");
        Assert.Equal("Lajes", header.Label);
        pane.Toggle(header);
        var row = pane.Sections.SelectMany(x => x.Items).Single(i => i.Key == "select:plate:" + plate.Id);
        Assert.Equal($"L{plate.Id} · 12 cm · C30", row.Label);
        _s.Vm.ActivateProjectItem(row.Key);
        Assert.Equal([plate.Id], _s.Vm.Interaction.Selection.Plates.ToList());
        var p = _s.Vm.Dock.Properties;
        Assert.Equal($"Laje {plate.Id}", p.SelectionTitle);
        // A contagem vem de fora da tela (a malha do prédio inteiro leva ~1 s num modelo grande): "…" até chegar.
        var elements = p.Fields.OfType<ReadOnlyField>().Single(f => f.Label == "Elementos no cálculo");
        Assert.True(SpinWait.SpinUntil(() => elements.Value != "…", TimeSpan.FromSeconds(30)));
        Assert.Equal(mesh.Shells.ToString(), elements.Value);

        PanelLoadsField Loads() => p.Fields.OfType<PanelLoadsField>().Single();
        var add = Loads();
        add.Magnitude = "2,5";
        add.AddCommand.Execute(null);
        var pressure = Assert.Single(_s.Vm.Session.Document.LoadCases.Single(c => c.Key == _s.Vm.ActiveCaseKey).Loads.OfType<PlatePressure>());
        Assert.Equal((plate.Id, -2.5, ShellLoadDirection.GlobalZ), (pressure.Plate, pressure.Value, pressure.Direction));
        Assert.Equal("2,5 kN/m² · ↓ −Z (gravidade)", Assert.Single(Loads().Rows).Text);

        // A ferramenta "Carga em placa" (teste de usuário novo, 22/12): clicar na laje carrega a laje inteira, num passo.
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        _s.Vm.Registry.Run("loads.surface");
        _s.Vm.Tools.Options.SurfaceLoad = -1.5;
        _s.Vm.Tools.Pick(SelectionSet.Of(plates: [plate.Id]));
        Assert.StartsWith("Pressão em 1 laje(s) inteira(s) no caso ", _s.Vm.Tools.Message, StringComparison.Ordinal); // diz o caso (25/12)
        Assert.Equal(2, _s.Vm.Session.Document.LoadCases.Single(c => c.Key == _s.Vm.ActiveCaseKey).Loads.OfType<PlatePressure>().Count());
        _s.Vm.Registry.Run("edit.undo");
        // X e Y globais também pela tela (antes só pelo arquivo).
        _s.Vm.Tools.Options.SurfaceAxis = _s.Vm.Tools.Options.SurfaceAxes.Single(c => c.Value == ShellLoadDirection.GlobalX);
        _s.Vm.Tools.Pick(SelectionSet.Of(plates: [plate.Id]));
        Assert.Contains(_s.Vm.Session.Document.LoadCases.Single(c => c.Key == _s.Vm.ActiveCaseKey).Loads.OfType<PlatePressure>(),
            l => l.Direction == ShellLoadDirection.GlobalX && l.Value == -1.5);
        _s.Vm.Registry.Run("edit.undo");
        _s.Vm.Tools.Options.SurfaceAxis = _s.Vm.Tools.Options.SurfaceAxes.Single(c => c.Value == ShellLoadDirection.GlobalZ);
        _s.Vm.Escape();
        Assert.Single(_s.Vm.Session.Document.LoadCases.Single(c => c.Key == _s.Vm.ActiveCaseKey).Loads.OfType<PlatePressure>());
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [plate.Id]);

        // Malha mais fina pelo inspetor: mais elementos no cálculo, ainda um objeto só.
        var meshField = p.Fields.OfType<TextField>().Single(f => f.Label == "Malha até (m)");
        meshField.Text = "1,5";
        meshField.Commit();
        Assert.True(PlateEdits.Mesh(_s.Vm.Session.Document, plate.Id).Shells > mesh.Shells);
        Assert.Single(_s.Vm.Session.Document.Plates);

        // O motor calcula o modelo com a laje; a verificação conta a laje.
        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
        _s.Vm.Registry.Run("analysis.verify");
        Assert.Contains(_s.Vm.Dock.Messages!.Rows, r => r.IsOk && r.Text == "Cascas (1)");

        // Apagar a laje leva as cargas dela; desfazer volta as duas.
        _s.Vm.Interaction.Selection = SelectionSet.Of(plates: [plate.Id]);
        _s.Vm.Registry.Run("edit.delete");
        Assert.Empty(_s.Vm.Session.Document.Plates);
        Assert.DoesNotContain(_s.Vm.Session.Document.LoadCases.SelectMany(c => c.Loads), l => l is PlatePressure);
        _s.Vm.Registry.Run("edit.undo");
        Assert.Single(_s.Vm.Session.Document.Plates);
        Assert.Single(_s.Vm.Session.Document.LoadCases.SelectMany(c => c.Loads).OfType<PlatePressure>());
    }

    [Fact]
    public async Task Mezzanine_across_wind_loaded_columns_is_tied_and_analysed()
    {
        // O caso que motivou o #74: laje a 3 m cruzando os pilares com vento. Antes ficava solta (mecanismo).
        // Agora os pilares são divididos só no modelo de análise; o documento fica como o usuário desenhou.
        await _s.Vm.OpenExampleAsync();
        var membersBefore = _s.Vm.Session.Document.Members.Count;
        _s.Vm.Registry.Run("model.slab");
        _s.Vm.Tools.Options.MeshSize = 2;
        var plane = WorkPlane.Horizontal(3);
        foreach (var p in new Vec3[] { new(0, 0, 3), new(20, 0, 3), new(20, 18, 3), new(0, 18, 3) })
            _s.Vm.Tools.Point(p, plane);
        _s.Vm.Tools.FinishPlate();
        Assert.DoesNotContain("ATENÇÃO", _s.Vm.Tools.Message);
        Assert.Equal(membersBefore, _s.Vm.Session.Document.Members.Count);

        _s.Vm.RunAnalysisNow();
        Assert.Equal(ResultsState.Available, _s.Vm.Results);
    }

    [Fact]
    public async Task Slab_in_open_air_warns_it_is_loose()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.slab");
        var plane = WorkPlane.Horizontal(50);
        foreach (var p in new Vec3[] { new(100, 100, 50), new(104, 100, 50), new(104, 104, 50), new(100, 104, 50) })
            _s.Vm.Tools.Point(p, plane);
        _s.Vm.Tools.FinishPlate();
        Assert.StartsWith("ATENÇÃO: a laje", _s.Vm.Tools.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plate_object_gives_the_same_reactions_as_the_old_meshed_shells()
    {
        // Comparação pedida no lote B: a laje como objeto (malha no cálculo) contra a malha gravada no documento (como
        // era até a v0.3). Mesmo contorno, mesmo tamanho de malha e mesma pressão: as reações de cada apoio (que dependem
        // da rigidez da laje e da ligação com os pilares) têm de bater. Os nós dos apoios são os do documento nos dois.
        static double[] Rz(Shell s) => s.Vm.Session.Document.Supports.Keys.Order()
            .Select(n => s.Vm.LastResults.States.First(x => x.State is not null).State!.Reaction(n).Fz).ToArray();

        Vec3[] outline = [new(0, 0, 3), new(20, 0, 3), new(20, 18, 3), new(0, 18, 3)];
        await _s.Vm.OpenExampleAsync();
        var key = _s.Vm.ActiveCaseKey!.Value;
        var spec = new PlateSpec(0.12, _s.Vm.Tools.Options.PlateMaterial!, 2);
        PlateReport? old = null;
        _s.Vm.Session.History.Execute(PlateEdits.Create(outline, spec, r => old = r));
        _s.Vm.Session.History.Execute(PlateEdits.AddPressure(key, _s.Vm.Session.Document.Shells.Keys.ToList(), -2.5));
        _s.Vm.RunAnalysisNow();
        var rOld = Rz(_s);

        using var s2 = new Shell();
        await s2.Vm.OpenExampleAsync();
        s2.Vm.Session.History.Execute(PlateEdits.AddPlate(outline, spec with { Material = s2.Vm.Tools.Options.PlateMaterial! }));
        s2.Vm.Session.History.Execute(PlateEdits.AddPlatePressure(s2.Vm.Session.Document.Plates.Keys.Single(), key, -2.5));
        s2.Vm.RunAnalysisNow();
        var rNew = Rz(s2);

        // A malha do cálculo é de triângulos e passa pelos nós de pilar dentro da laje; a antiga (4 cantos) era de
        // quadriláteros. Por isso a comparação é de equilíbrio (exato) e de distribuição (até 5% da maior reação).
        Assert.True(old!.Shells > 0 && PlateEdits.Mesh(s2.Vm.Session.Document, 1).Shells > 0);
        Assert.Contains(rOld, r => Math.Abs(r) > 1);
        Assert.Equal(rOld.Length, rNew.Length);
        Assert.Equal(rOld.Sum(), rNew.Sum(), Math.Abs(rOld.Sum()) * 1e-6);
        var max = rOld.Max(Math.Abs);
        for (var i = 0; i < rOld.Length; i++)
            Assert.Equal(rOld[i], rNew[i], max * 0.05);
    }
}
