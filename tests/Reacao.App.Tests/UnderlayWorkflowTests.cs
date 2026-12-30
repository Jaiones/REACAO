using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using CSMath;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>Máscara DWG de lançamento, como no CYPE 3D (ADR 0038, revisão de 06/12).</summary>
public sealed class UnderlayWorkflowTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("reacao-mascara-").FullName;

    public void Dispose()
    {
        _s.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Planta sem unidade: retângulo 2000 × 1800 (unidades) com uma diagonal; vale 20 × 18 m.</summary>
    private string Drawing()
    {
        var doc = new CadDocument();
        doc.Header.InsUnits = UnitsType.Unitless;
        var rect = new LwPolyline { IsClosed = true };
        foreach (var (x, y) in new[] { (0.0, 0.0), (2000.0, 0.0), (2000.0, 1800.0), (0.0, 1800.0) })
            rect.Vertices.Add(new LwPolyline.Vertex(new XY(x, y)));
        doc.Entities.Add(rect);
        doc.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(2000, 1800, 0)));
        var path = Path.Combine(_dir, "arquitetura.dwg");
        DwgWriter.Write(path, doc);
        return path;
    }

    [Fact]
    public async Task Import_scale_by_measuring_move_origin_snap_and_toggle()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var pane = _s.Vm.Underlays!;
        var row = pane.Import(Drawing())!;
        Assert.Equal("", pane.Error);
        Assert.Equal(1, row.Underlay.Scale); // sem unidade: 1 m por unidade até medir

        // Medir a parede de baixo (2000 unidades) e dizer que tem 20 m: escala 0,01, origem no lugar.
        row.StartMeasureCommand.Execute(null);
        Assert.Equal(ToolMode.UnderlayMeasure, _s.Vm.Interaction.Tool);
        var ground = WorkPlane.Horizontal(0);
        _s.Vm.Tools.Point(new Vec3(0, 0, 0), ground);
        _s.Vm.Tools.Point(new Vec3(2000, 0, 0), ground);
        Assert.Equal(ToolMode.Select, _s.Vm.Interaction.Tool);
        Assert.True(row.HasMeasure);
        Assert.StartsWith("Medida no desenho, na escala atual: 2000 m", row.MeasuredText, StringComparison.Ordinal);
        row.RealLength = "20";
        row.ApplyMeasureCommand.Execute(null);
        Assert.Equal(0.01, row.Underlay.Scale, 12);
        Assert.Equal(new Vec3(0, 0, 0), row.Underlay.World(new Vec2(0, 0)));
        Assert.Equal(new Vec3(20, 18, 0), row.Underlay.World(new Vec2(2000, 1800)));

        // Mover: o canto (0, 0) do desenho vai para o nó (0, 6, 0) do modelo.
        row.StartMoveCommand.Execute(null);
        _s.Vm.Tools.Point(new Vec3(0, 0, 0), ground);
        _s.Vm.Tools.Point(new Vec3(0, 6, 0), ground);
        Assert.Equal(new Vec3(0, 6, 0), row.Underlay.World(new Vec2(0, 0)));

        // Na planta do térreo aparece; o lançamento prende na ponta da diagonal (fora de qualquer nó).
        _s.Vm.OpenView(ViewKind.Plan);
        var plan = _s.Vm.ActiveView!;
        plan.SelectedPlane = plan.Planes.First(p => p.Value is { } z && Math.Abs(z) < 1e-9);
        var frame = plan.BuildFrame(800, 600);
        Assert.NotEmpty(frame.Underlay); // trechos fora da tela ficam de fora do quadro
        var corner = frame.Underlay.Single(u => u.WB == new Vec3(20, 24, 0) && u.WA == new Vec3(0, 6, 0)).B;
        var snap = Snapper.Resolve(corner, frame, plan.Scene, plan.Camera, ground, new SnapOptions(), null);
        Assert.Equal((SnapKind.Endpoint, new Vec3(20, 24, 0)), (snap!.Value.Kind, snap.Value.Point));

        // Na elevação não aparece; noutro nível também não; desligada na barra de status, some.
        _s.Vm.OpenView(ViewKind.Elevation);
        Assert.Empty(_s.Vm.ActiveView!.BuildFrame(800, 600).Underlay);
        plan.SelectedPlane = plan.Planes.First(p => p.Value is { } z && z > 1);
        Assert.Empty(plan.BuildFrame(800, 600).Underlay);
        row.Plane = row.Planes.Single(); // só o térreo (o exemplo não tem níveis)
        _s.Vm.StatusBar.Toggles.Single(t => t.Key == "status.underlay").IsOn = false;
        Assert.Empty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);
        _s.Vm.StatusBar.Toggles.Single(t => t.Key == "status.underlay").IsOn = true;
        Assert.NotEmpty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);

        // Camada escondida pela lista do painel some das vistas; mostrar todas traz de volta.
        var layer = Assert.Single(row.Layers); // o desenho de teste está todo na camada "0"
        layer.Visible = false;
        Assert.Empty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);
        row.ShowAllLayersCommand.Execute(null);
        Assert.True(row.Layers.Single().Visible);
        Assert.NotEmpty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);

        // Visível por máscara e remover.
        row.Visible = false;
        Assert.Empty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);
        row.RemoveCommand.Execute(null);
        Assert.True(pane.HasNoRows);
    }

    [Fact]
    public async Task Unreadable_file_reports_without_crashing()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.OpenUnderlays();
        var bad = Path.Combine(_dir, "ruim.dwg");
        await File.WriteAllTextAsync(bad, "não é um dwg", TestContext.Current.CancellationToken);
        Assert.Null(_s.Vm.Underlays!.Import(bad));
        Assert.StartsWith("Não deu para ler ruim.dwg", _s.Vm.Underlays.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Underlay_is_kept_in_the_project_file_with_undo_and_found_next_to_the_project()
    {
        // Avaliação de 06/12, item 2: a máscara fica no .reacao (formato 10).
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var row = _s.Vm.Underlays!.Import(Drawing())!;
        Assert.Single(_s.Vm.Session.Document.Underlays);
        row.ScaleText = "0.02"; // ponto também vale
        Assert.Equal(0.02, _s.Vm.Session.Document.Underlays.Single().Scale, 12);
        row.ScaleText = "0,01";
        row.Layers.Single().Visible = false;
        var saved = _s.Vm.Session.Document.Underlays.Single();
        Assert.Equal(0.01, saved.Scale, 12);
        Assert.Equal(["0"], saved.HiddenLayers!);
        _s.Vm.Registry.Run("edit.undo"); // a camada volta
        Assert.Null(_s.Vm.Session.Document.Underlays.Single().HiddenLayers);
        Assert.True(_s.Vm.Underlays.Rows.Single().Layers.Single().Visible);

        // Projeto e desenho levados para outra pasta: o desenho é achado ao lado do projeto.
        var moved = Directory.CreateDirectory(Path.Combine(_dir, "outra-pasta")).FullName;
        var project = Path.Combine(moved, "galpao.reacao");
        _s.Vm.Session.Save(project);
        File.Move(Path.Combine(_dir, "arquitetura.dwg"), Path.Combine(moved, "arquitetura.dwg"));

        using var other = new Shell();
        await other.Vm.OpenProjectAsync(project);
        Assert.Single(other.Vm.Session.Document.Underlays);
        Assert.NotEmpty(other.Vm.Dock.View3D.BuildFrame(800, 600).Underlay); // aparece sem abrir o painel

        // Sem o desenho, a máscara continua no arquivo e o painel avisa.
        File.Delete(Path.Combine(moved, "arquitetura.dwg"));
        using var third = new Shell();
        await third.Vm.OpenProjectAsync(project);
        third.Vm.Registry.Run("model.underlay");
        Assert.True(third.Vm.Underlays!.Rows.Single().IsMissing);
        Assert.Empty(third.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);
    }

    /// <summary>
    /// IFC de arquitetura como máscara (pedido do coordenador, 25/12): uma máscara por pavimento, na cota dele, mostrando
    /// só as camadas dele; as sem pavimento ficam na de baixo. Tudo num passo do desfazer.
    /// </summary>
    [Fact]
    public async Task Architecture_ifc_gives_one_underlay_per_storey_at_its_level()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var pane = _s.Vm.Underlays!;
        var path = Path.Combine(_dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        Assert.NotNull(pane.Import(path));
        Assert.Equal("", pane.Error);

        var saved = _s.Vm.Session.Document.Underlays;
        Assert.Equal([0.0, 3.0], saved.Select(u => u.Origin[2]));
        Assert.All(saved, u => Assert.Equal(1, u.Scale)); // o IFC já vem em metros
        // Os eixos das paredes entram ocultos em todas.
        Assert.Equal(["Pavimento 1 · Eixos das paredes", "Pavimento 1 · IfcFurniture", "Pavimento 1 · IfcWall", "Térreo · Eixos das paredes"],
            saved[0].HiddenLayers!.Order(StringComparer.Ordinal));
        Assert.Equal(["Pavimento 1 · Eixos das paredes", "Térreo · Eixos das paredes", "Térreo · IfcSlab", "Térreo · IfcWall"],
            saved[1].HiddenLayers!.Order(StringComparer.Ordinal));
        Assert.NotEmpty(_s.Vm.Dock.View3D.BuildFrame(800, 600).Underlay);

        // Editar o modelo não refaz as faces do IFC (900 mil no Beachlife), que ainda voltavam todas para a placa de vídeo.
        var geometry = _s.Vm.Display.Underlay;
        _s.Vm.Session.History.Execute(Reacao.Editor.Editing.DrawEdits.Move(
            Reacao.Editor.Editing.SelectionSet.Of(members: [_s.Vm.Session.Document.Members.Keys.First()]), new Vec3(0, 0, 0.5)));
        Assert.Same(geometry, _s.Vm.Display.Underlay);
        _s.Vm.Registry.Run("edit.undo");

        // O IFC também aparece em 3D, transparente (25 % de partida), só com as faces dos pavimentos ligados; na planta, não.
        Assert.True(pane.HasFaces);
        Assert.Equal("25 %", pane.FaceOpacityText);
        var faces = _s.Vm.Dock.View3D.BuildFrame(800, 600).UnderlayFaces;
        Assert.NotEmpty(faces);
        Assert.All(faces, f => Assert.Equal(64u, f.Argb >> 24)); // 0,25·255
        Assert.Equal(-0.2, _s.Vm.Display.Underlay.Faces.Min(f => f.Points.Min(p => p.Z)), 9); // laje do térreo de 0,20 m abaixo da cota 0
        _s.Vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Plan);
        Assert.Empty(_s.Vm.ActiveView!.BuildFrame(800, 600).UnderlayFaces);
        pane.FaceOpacity = 0;
        Assert.Empty(_s.Vm.Dock.View3D.BuildFrame(800, 600).UnderlayFaces); // 0 % = só a planta cortada
        pane.FaceOpacity = 50;
        Assert.All(_s.Vm.Dock.View3D.BuildFrame(800, 600).UnderlayFaces, f => Assert.Equal(128u, f.Argb >> 24));

        // Com placa de vídeo as faces não passam pelo quadro (vão uma vez para a placa): girar não refaz nada delas.
        _s.Vm.Dock.View3D.GpuBodies = true;
        Assert.Empty(_s.Vm.Dock.View3D.BuildFrame(800, 600).UnderlayFaces);
        _s.Vm.Dock.View3D.GpuBodies = false;
        var (fills, box) = Reacao.App.Views.Controls.GlSceneView.FaceFills(_s.Vm.Display.Underlay.Faces, 0.5, default);
        Assert.True(fills.Length > 0 && fills.Length % 21 == 0 && box is not null); // triângulos inteiros, 7 valores por vértice

        _s.Vm.Registry.Run("edit.undo");
        Assert.Empty(_s.Vm.Session.Document.Underlays);
    }

    private sealed class PickFile(string path) : Reacao.App.Services.IFileDialogs
    {
        public Task<string?> PickOpenAsync() => Task.FromResult<string?>(path);

        public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> PickDrawingAsync() => Task.FromResult<string?>(path);

        public Task<string?> PickExchangeOpenAsync(string extension) => Task.FromResult<string?>(path);
    }

    /// <summary>Níveis escolhidos do IFC em vez de digitar as medidas (pedido do João, 28/12): os da máscara já vêm na tela.</summary>
    [Fact]
    public async Task Levels_are_generated_from_the_ticked_ifc_storeys()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.levels");
        var lv = _s.Vm.LevelsPane!;
        Assert.False(lv.HasIfcLevels);
        Assert.True(lv.ShowTyped);

        // Importar o IFC como máscara com a tela aberta: os níveis dele aparecem marcados.
        var path = Path.Combine(_dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        _s.Vm.Registry.Run("model.underlay");
        _s.Vm.Underlays!.Import(path);
        Assert.True(lv.FromIfc);
        Assert.False(lv.ShowTyped);
        Assert.Equal([("Térreo", 0.0), ("Pavimento 1", 3.0)], lv.IfcLevels.Select(r => (r.Name, r.Source.Elevation)));
        Assert.Equal(["Térreo", "Pavimento 1"], lv.PreviewLevels.Select(r => r.Name));

        // Nome repetido ou vazio e nada marcado não geram.
        lv.IfcLevels[0].Name = "pavimento 1";
        Assert.False(lv.CanApply);
        lv.IfcLevels[0].Name = " ";
        Assert.False(lv.CanApply);
        lv.IfcLevels[0].Chosen = lv.IfcLevels[1].Chosen = false;
        Assert.False(lv.Apply());

        // Só o de cima, com outro nome; gerar não perde a escolha da tela.
        lv.IfcLevels[1].Chosen = true;
        lv.IfcLevels[1].Name = "Cobertura";
        Assert.True(lv.Apply());
        Assert.Equal([new Reacao.Core.Model.Level("Cobertura", 3)], _s.Vm.Session.Document.Levels);
        Assert.Equal([false, true], lv.IfcLevels.Select(r => r.Chosen));
        Assert.Equal("Cobertura", lv.IfcLevels[1].Name);

        // Máscara levada a outra cota: o nível acompanha.
        _s.Vm.Underlays.Rows[1].ElevationText = "3.2";
        Assert.Equal([0.0, 3.2], lv.IfcLevels.Select(r => r.Source.Elevation));

        // Sem o IFC, a tela volta às medidas digitadas.
        _s.Vm.Underlays.Rows[1].RemoveCommand.Execute(null);
        _s.Vm.Underlays.Rows[0].RemoveCommand.Execute(null);
        Assert.False(lv.HasIfcLevels);
        Assert.True(lv.ShowTyped);
    }

    /// <summary>IFC que não é máscara: Abrir IFC lê só os níveis; arquivo ruim avisa e outro projeto não herda a lista.</summary>
    [Fact]
    public async Task Levels_pane_opens_an_ifc_without_importing_it()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.levels");
        var lv = _s.Vm.LevelsPane!;
        var bad = Path.Combine(_dir, "vazio.ifc");
        await File.WriteAllTextAsync(bad, "não é um ifc", TestContext.Current.CancellationToken);
        _s.Vm.Files = new PickFile(bad);
        await lv.OpenIfcCommand.ExecuteAsync(null);
        Assert.False(lv.HasIfcLevels);
        Assert.NotEqual("", lv.Message);

        _s.Vm.Files = new PickFile(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"));
        await lv.OpenIfcCommand.ExecuteAsync(null);
        Assert.True(lv.FromIfc);
        Assert.True(lv.Apply());
        Assert.Equal(["Térreo", "Pavimento 1"], _s.Vm.Session.Document.Levels.Select(v => v.Name));
        Assert.Empty(_s.Vm.Session.Document.Underlays);

        _s.Vm.Registry.Run("edit.undo"); // sem mudança pendente, para trocar de projeto sem pergunta
        Assert.True(lv.HasIfcLevels);
        await _s.Vm.OpenExampleAsync();
        Assert.False(_s.Vm.IsDirty);
        Assert.False(_s.Vm.LevelsPane?.HasIfcLevels ?? false);
    }

    /// <summary>IFC com vários pavimentos (pedido do coordenador, 26/12): o botão Importar pergunta quais viram fundo.</summary>
    [Fact]
    public async Task Importing_an_ifc_asks_which_storeys_become_underlays()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var pane = _s.Vm.Underlays!;
        var path = Path.Combine(_dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        _s.Vm.Files = new PickFile(path);

        await pane.ImportCommand.ExecuteAsync(null);
        Assert.True(pane.HasPendingStoreys);
        Assert.Equal(["Térreo", "Pavimento 1"], pane.PendingStoreys.Select(c => c.Name));
        Assert.Empty(_s.Vm.Session.Document.Underlays); // nada entra antes da escolha

        pane.PendingStoreys[0].Chosen = false;
        pane.ConfirmStoreysCommand.Execute(null);
        Assert.False(pane.HasPendingStoreys);
        var only = Assert.Single(_s.Vm.Session.Document.Underlays);
        Assert.Equal(3.0, only.Origin[2]);
        Assert.Equal(["Pavimento 1 · Eixos das paredes", "Térreo · Eixos das paredes", "Térreo · IfcSlab", "Térreo · IfcWall"], only.HiddenLayers!.Order(StringComparer.Ordinal));

        // Nenhum marcado: nada entra, e a tela diz.
        _s.Vm.Registry.Run("edit.undo");
        await pane.ImportCommand.ExecuteAsync(null);
        foreach (var c in pane.PendingStoreys)
            c.Chosen = false;
        pane.ConfirmStoreysCommand.Execute(null);
        Assert.Empty(_s.Vm.Session.Document.Underlays);
        Assert.Equal("Nenhum pavimento marcado: nada foi importado.", pane.Error);
    }

    /// <summary>
    /// IFC de arquitetura revisado (pedido do coordenador, 25/12): importar de novo o mesmo arquivo, depois que ele mudou no
    /// disco, não duplica as máscaras e diz o que mudou; importar a revisão num arquivo novo compara com o IFC anterior.
    /// </summary>
    [Fact]
    public async Task Revised_architecture_ifc_says_what_changed()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var pane = _s.Vm.Underlays!;
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"));
        var revised = text.Replace("#47=IFCCARTESIANPOINT((0.,3000.,0.));", "#47=IFCCARTESIANPOINT((0.,3500.,0.));", StringComparison.Ordinal);
        var path = Path.Combine(_dir, "arquitetura.ifc");
        File.WriteAllText(path, text);
        pane.Import(path);
        Assert.DoesNotContain("alterado", pane.Notice, StringComparison.Ordinal); // primeira leitura: sem revisão (só os avisos da leitura, se houver)
        Assert.StartsWith("Leitura do IFC com 1 aviso(s): 1 forma(s) IfcSwept", pane.Notice, StringComparison.Ordinal);

        File.WriteAllText(path, revised);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));
        pane.Import(path);
        Assert.Equal(2, _s.Vm.Session.Document.Underlays.Count);
        Assert.Contains("0 elemento(s) novo(s), 1 alterado(s) e 0 removido(s)", pane.Notice, StringComparison.Ordinal);
        Assert.Contains(pane.Rows[1].Underlay.Drawing.Layers, l => l == "Pavimento 1 · " + Reacao.Interop.Ifc.IfcPlanRevision.ChangedLayer);

        // Revisão em outro arquivo: compara com o IFC que já estava (o de cima voltou para 3 m).
        var other = Path.Combine(_dir, "arquitetura-rev2.ifc");
        File.WriteAllText(other, text);
        pane.Import(other);
        Assert.Equal(4, _s.Vm.Session.Document.Underlays.Count);
        Assert.Contains("1 alterado(s)", pane.Notice, StringComparison.Ordinal);
    }

    /// <summary>
    /// Proposta de estrutura pela planta IFC: vai para o quadro de propostas (nada entra no modelo antes de aprovar) com um
    /// pilar e uma viga por eixo de parede, e o apoio na base; aprovar tudo cria as barras.
    /// </summary>
    [Fact]
    public async Task Structure_from_the_architecture_ifc_is_only_a_proposal()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("model.underlay");
        var pane = _s.Vm.Underlays!;
        var path = Path.Combine(_dir, "arquitetura.ifc");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), path);
        pane.Import(path);
        Assert.All(pane.Rows, r => Assert.Contains(r.Underlay.HiddenLayers, l => l.EndsWith(Reacao.Interop.Ifc.IfcPlan.AxesLayer, StringComparison.Ordinal)));
        var members = _s.Vm.Session.Document.Members.Count;

        pane.ProposeStructure();

        Assert.Equal("", pane.Error);
        Assert.Equal(members, _s.Vm.Session.Document.Members.Count);
        var proposal = Assert.Single(_s.Vm.Assistant.Pending);
        Assert.Equal(Reacao.Editor.Assistant.IfcStructureProposal.Client, proposal.Client);
        Assert.Contains(proposal.Operations, o => o is Reacao.Editor.Assistant.AddMemberOp { Funcao: "pilar" });
        Assert.Contains(proposal.Operations, o => o is Reacao.Editor.Assistant.AddMemberOp { Funcao: "viga" });

        Assert.True(_s.Vm.Assistant.Approve(proposal.Id, Enumerable.Range(0, proposal.Operations.Count).ToList()));
        Assert.True(_s.Vm.Session.Document.Members.Count > members);
    }
}
