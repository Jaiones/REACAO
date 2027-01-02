using Reacao.Editor.Editing;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Reacao.App.Localization;
using Reacao.App.Settings;
using Reacao.App.ViewModels;
using Reacao.App.Views;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// A janela de verdade, sem tela (Avalonia.Headless com Skia). Se a variável REACAO_SCREENSHOTS apontar uma pasta,
/// as capturas são gravadas lá em PNG.
/// </summary>
public class HeadlessWindowTests
{
    private static (MainWindow window, MainWindowViewModel vm, string dir) Open(UserSettings? settings = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var store = new UserSettingsStore(Path.Combine(dir, "settings.json"));
        if (settings is not null)
            store.Save(settings);
        var vm = new MainWindowViewModel(Localizer.Instance, store, (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        Dispatch();
        return (window, vm, dir);
    }

    /// <summary>Espera uma tarefa que continua no fio da tela, rodando a fila do Avalonia enquanto isso.</summary>
    private static void Pump(Task task)
    {
        var limit = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < limit)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Assert.True(task.IsCompleted, "A tarefa não terminou em 30 s.");
        task.GetAwaiter().GetResult();
        Dispatch();
    }

    private static void Dispatch()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static WriteableBitmap Capture(Window w, string? name)
    {
        Dispatch();
        var frame = w.CaptureRenderedFrame() ?? throw new InvalidOperationException("Sem quadro");
        var dir = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(dir) && name is not null)
        {
            Directory.CreateDirectory(dir);
            frame.Save(Path.Combine(dir, name + ".png"), new PngBitmapEncoderOptions());
        }
        return frame;
    }

    private static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    private static unsafe uint Pixel(WriteableBitmap bmp, int x, int y)
    {
        using var fb = bmp.Lock();
        return *(uint*)((byte*)fb.Address + y * fb.RowBytes + x * 4);
    }

    [AvaloniaFact]
    public void Window_opens_with_ribbon_panes_and_status_bar()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Ribbon.Select(Commands.RibbonTab.Results);
        Capture(w, "janela-resultados-escuro");
        var texts = Texts(w).ToList();
        var missing = new[] { "Reação", "Arquivo", "Modelo", "Cargas", "Análise", "Resultados", "Vista",
                     "Diagramas", "Sonda", "Aço NBR 8800", "Projeto", "Propriedades", "Nada selecionado",
                     "ELEMENTOS", "Grade", "Snap", "Sem resultados" }.Except(texts).ToList();
        Assert.True(missing.Count == 0, "Textos ausentes: " + string.Join(", ", missing));
        // Barra de status enxuta (avaliação de 05/12): memória em uso, sem tema nem idioma.
        Assert.Contains(texts, t => t.StartsWith("Memória: ", StringComparison.Ordinal) && t.EndsWith(" MB", StringComparison.Ordinal));
        Assert.DoesNotContain("PT-BR", texts);
        Assert.DoesNotContain("Escuro", texts);
        w.Close();
    }

    [AvaloniaFact]
    public void Language_switch_updates_the_window_live()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Registry.Run("app.language");
        Dispatch();
        var texts = Texts(w).ToList();
        Assert.Contains("Analysis", texts);
        Assert.Contains("Properties", texts);
        Assert.Contains("Nothing selected", texts);
        Assert.DoesNotContain("Análise", texts);
        Capture(w, "janela-modelo-en");
        vm.Registry.Run("app.language");
        Dispatch();
        Assert.Contains("Análise", Texts(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Theme_switch_changes_the_background()
    {
        var (w, vm, _) = Open(new UserSettings());
        var dark = Pixel(Capture(w, null), 5, 60);
        vm.Registry.Run("app.theme");
        var light = Pixel(Capture(w, "janela-modelo-claro"), 5, 60);
        Assert.NotEqual(dark, light);
        vm.Registry.Run("app.theme");
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
        w.Close();
    }

    [AvaloniaFact]
    public void Hiding_future_features_removes_the_version_badges()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Ribbon.Select(Commands.RibbonTab.View);
        Dispatch();
        Assert.Contains("v1.0", Texts(w));
        vm.Registry.Run("app.futureFeatures");
        Dispatch();
        Assert.DoesNotContain("v1.0", Texts(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Example_opens_in_the_window_with_counts_and_file_tab_commands()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Registry.Run("file.openExample");
        vm.Ribbon.Select(Commands.RibbonTab.File);
        Dispatch();
        var texts = Texts(w).ToList();
        foreach (var t in new[] { "Exemplo — galpão 20 × 18 m", "Novo", "Abrir", "Salvar", "Salvar como", "Exemplo", "40", "77" })
            Assert.Contains(t, texts);
        Assert.Equal("Exemplo — galpão 20 × 18 m — Reação", w.Title);
        Capture(w, "janela-exemplo-arquivo");

        vm.Session.History.Execute(Reacao.Editor.Editing.ModelEdits.MoveNodes([1], 1, 0, 0));
        Dispatch();
        Assert.EndsWith(" • — Reação", w.Title);
        vm.Ribbon.Select(Commands.RibbonTab.Model);
        Capture(w, "janela-exemplo-modelo");
        vm.Session.History.Undo();
        w.Close();
    }

    private static int InkPixels(WriteableBitmap bmp, int x0, int y0, int x1, int y1)
    {
        var bg = Pixel(bmp, x0, y0);
        var count = 0;
        for (var y = y0; y < y1; y += 3)
        for (var x = x0; x < x1; x += 3)
        {
            var p = Pixel(bmp, x, y);
            var d = Math.Abs((int)(p & 0xFF) - (int)(bg & 0xFF)) + Math.Abs((int)((p >> 8) & 0xFF) - (int)((bg >> 8) & 0xFF))
                    + Math.Abs((int)((p >> 16) & 0xFF) - (int)((bg >> 16) & 0xFF));
            if (d > 60)
                count++;
        }

        return count;
    }

    [AvaloniaFact]
    public void Example_is_drawn_in_3D_with_profiles_and_the_view_cube()
    {
        var (w, vm, _) = Open(new UserSettings());
        var empty = InkPixels(Capture(w, null), 400, 200, 1200, 800);
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Ribbon.Select(Commands.RibbonTab.View);
        var drawn = InkPixels(Capture(w, "vista-3d-exemplo"), 400, 200, 1200, 800);
        Assert.True(drawn > empty + 2000, $"Pouco desenho: {drawn} contra {empty} com o modelo vazio.");

        vm.Registry.Run("app.theme");
        Capture(w, "vista-3d-exemplo-claro");
        vm.Registry.Run("app.theme");
        w.Close();
    }

    [AvaloniaFact]
    public void Saved_foundations_appear_in_the_3D_view()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync();
        vm.Ribbon.Select(Commands.RibbonTab.View);
        var before = InkPixels(Capture(w, null), 400, 200, 1200, 800);
        foreach (var node in vm.Session.Document.Supports.Keys.Order())
        {
            var id = FoundationEdits.NextId(vm.Session.Document);
            vm.Session.History.Execute(FoundationEdits.Set(new Reacao.Core.Model.Foundation(id, Reacao.Core.Model.FoundationKind.Footing,
                [new Reacao.Core.Model.FoundationColumn(node, 0.4, 0.2)], 2.0, 1.6, 0.6, 0.05, 25000) { SoilPressure = 300 }));
        }

        var after = InkPixels(Capture(w, "vista-3d-fundacoes"), 400, 200, 1200, 800);
        Assert.True(after > before + 200, $"As sapatas não mudaram o desenho: {after} contra {before}.");
        w.Close();
    }

    [AvaloniaFact]
    public void Split_puts_a_plan_beside_the_3D_view()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Registry.Run("view.split");
        vm.Ribbon.Select(Commands.RibbonTab.View);
        Dispatch();
        Assert.Equal(2, vm.Views.Count);
        var viewports = w.GetVisualDescendants().OfType<Reacao.App.Views.Controls.ModelViewport>().Where(v => v.IsEffectivelyVisible).ToList();
        Capture(w, "vistas-lado-a-lado");
        Assert.Equal(2, viewports.Count);
        Assert.True(viewports.All(v => v.Bounds.Width > 200), string.Join(", ", viewports.Select(v => v.Bounds.ToString())));

        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Elevation);
        var elevation = vm.ActiveView!;
        elevation.SelectedPlane = elevation.Planes[1];
        Capture(w, "vista-elevacao");
        w.Close();
    }

    [AvaloniaFact]
    public void Mouse_drag_in_the_view_selects_by_window_and_the_selection_is_drawn()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        Dispatch();
        var viewport = w.GetVisualDescendants().OfType<Reacao.App.Views.Controls.ModelViewport>().Single();
        var origin = viewport.TranslatePoint(new Point(0, 0), w)!.Value;
        var size = viewport.Bounds.Size;

        // Arrasto da esquerda para a direita cobrindo toda a área de desenho (abaixo do cubo de vistas): janela.
        var from = origin + new Point(4, 110);
        var to = origin + new Point(size.Width - 4, size.Height - 4);
        w.MouseDown(from, Avalonia.Input.MouseButton.Left);
        w.MouseMove(from + new Point(30, 30));
        w.MouseMove(to);
        Capture(w, "selecao-janela-arrastando");
        w.MouseUp(to, Avalonia.Input.MouseButton.Left);
        Dispatch();
        Assert.False(vm.Interaction.Selection.IsEmpty);
        Assert.True(vm.Dock.Properties.HasSelection);
        vm.Ribbon.Select(Commands.RibbonTab.Model);
        Capture(w, "selecao-no-modelo");

        // Ferramenta Nó com o cursor perto da grade.
        vm.Registry.Run("select.clear");
        vm.Registry.Run("model.node");
        w.MouseMove(origin + new Point(size.Width / 2, size.Height * 0.8));
        Dispatch();
        Assert.NotNull(vm.ActiveView!.SnapPreview);
        Capture(w, "ferramenta-no");
        w.Close();
    }

    [AvaloniaFact]
    public void Dynamic_dimension_takes_the_typed_length_toward_the_cursor()
    {
        // Tela de 08/12, item 1: cota junto do cursor; digitar sobre a vista vai para a caixa e o Enter põe o ponto.
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        Dispatch();
        var viewport = w.GetVisualDescendants().OfType<Reacao.App.Views.Controls.ModelViewport>().Single();
        var origin = viewport.TranslatePoint(new Point(0, 0), w)!.Value;
        var size = viewport.Bounds.Size;
        vm.Registry.Run("model.member");
        var top = vm.Session.Document.Nodes.Values.OrderByDescending(n => n.Z).First();
        vm.CoordinateText = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{top.X}; {top.Y}; {top.Z}");
        vm.SubmitCoordinates();
        w.MouseMove(origin + new Point(size.Width * 0.75, size.Height * 0.35));
        Dispatch();
        Assert.NotNull(vm.Interaction.LastPoint);
        var cursor = vm.Interaction.CursorPoint!.Value;
        Capture(w, "cota-dinamica");

        viewport.Focus();
        w.KeyTextInput("2");
        w.KeyTextInput(",5");
        Dispatch();
        // Vai para o painel junto do cursor (comprimento), não para a caixa da barra de status.
        var dyn = vm.Interaction.DynamicInput!;
        Assert.Equal("2,5", dyn.Fields[0].Text);
        Assert.Equal("", vm.CoordinateText);
        Capture(w, "cota-dinamica-digitando");
        w.KeyPressQwerty(Avalonia.Input.PhysicalKey.Enter, Avalonia.Input.RawInputModifiers.None);
        Dispatch();
        var from = new Reacao.Editor.Scene.Vec3(top.X, top.Y, top.Z);
        var placed = vm.Interaction.LastPoint!.Value;
        Assert.Equal(2.5, (placed - from).Length, 6);
        Assert.True(Reacao.Editor.Scene.Vec3.Dot((placed - from).Normalized(), (cursor - from).Normalized()) > 0.999);

        // Comprimento e ângulo: 2 m a 90° no plano da vista (horizontal no 3D: para +Y).
        dyn.SelectMode(dyn.Modes.Single(m => m.Mode == Reacao.Editor.Scene.DynamicInputMode.LengthAngle));
        Dispatch();
        Capture(w, "entrada-dinamica-angulo");
        dyn.Fields[0].Text = "2";
        dyn.Fields[1].Text = "90";
        Assert.True(dyn.Submit());
        var next = vm.Interaction.LastPoint!.Value;
        Assert.Equal(placed.Y + 2, next.Y, 6);
        Assert.Equal(placed.X, next.X, 6);
        w.Close();
    }

    [AvaloniaFact]
    public void Tool_options_bind_both_ways_and_loads_are_drawn()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Ribbon.Select(Commands.RibbonTab.Loads);
        vm.Registry.Run("loads.nodal");
        Dispatch();
        var boxes = w.GetVisualDescendants().OfType<NumericUpDown>().Where(n => n.IsEffectivelyVisible).ToList();
        Assert.Equal(6, boxes.Count); // Fx, Fy, Fz, Mx, My, Mz (ADR 0028)
        Assert.Equal(-10m, boxes[2].Value);
        boxes[2].Value = -12.5m;
        Assert.Equal(-12.5, vm.Tools.Options.Fz);

        vm.Tools.Pick(Reacao.Editor.Editing.SelectionSet.Of(nodes: [2, 3, 6, 7]));
        vm.Registry.Run("loads.member");
        vm.Tools.Pick(Reacao.Editor.Editing.SelectionSet.Of(members: [2, 3]));
        Dispatch();
        Assert.NotEmpty(vm.ActiveView!.BuildFrame(1000, 700).Arrows);
        Capture(w, "cargas-no-modelo");

        vm.Escape();
        vm.Ribbon.Select(Commands.RibbonTab.Model);
        vm.Registry.Run("model.member");
        Dispatch();
        Assert.Contains(w.GetVisualDescendants().OfType<ComboBox>(), c => c.IsEffectivelyVisible && c.SelectedItem is Reacao.Core.Model.Section);
        Capture(w, "ferramenta-barra");
        w.Close();
    }

    [AvaloniaFact]
    public void Inspector_and_tables_render_and_edit()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.ActivateProjectItem("select:section:W 360 x 32,9");
        vm.Ribbon.Select(Commands.RibbonTab.Model);
        Dispatch();
        var texts = Texts(w).ToList();
        Assert.Contains("8 elementos selecionados", texts);
        Assert.Contains("W 360 x 32,9", texts);
        Assert.Contains("Como trabalha", texts);
        Capture(w, "inspetor-em-lote");

        vm.Registry.Run("loads.cases");
        Dispatch();
        var grids = w.GetVisualDescendants().OfType<DataGrid>().Where(g => g.IsEffectivelyVisible).ToList();
        Assert.Single(grids);
        Assert.Contains("G — permanente", Texts(w));
        Capture(w, "tabela-casos");

        vm.Tables!.GenerateCommand.Execute(null);
        Dispatch();
        Assert.Contains(Texts(w), t => t.StartsWith("ELU-N 1", StringComparison.Ordinal));
        Capture(w, "tabela-combinacoes");

        vm.Tables.Show(Reacao.App.ViewModels.Panes.TableTab.Members);
        Dispatch();
        Capture(w, "tabela-barras");
        w.Close();
    }

    [AvaloniaFact]
    public void Results_are_drawn_with_the_results_bar_and_messages()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.RunAnalysisNow();
        vm.ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.My);
        vm.ResultsView.SelectState(3); // ELU 01
        Dispatch();
        var texts = Texts(w).ToList();
        Assert.Contains("Resultados: disponíveis", texts);
        Assert.Contains("Fletor My", texts);
        Capture(w, "resultados-fletor");

        vm.ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.None);
        vm.ResultsView.ShowReactions = true;
        vm.ResultsView.SelectState(0);
        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Elevation);
        vm.ActiveView!.SelectedPlane = vm.ActiveView.Planes[1];
        Dispatch();
        Capture(w, "resultados-deformada-elevacao");
        w.Close();
    }

    [AvaloniaFact]
    public void Layers_manager_and_coloured_layers_in_the_view()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        Dispatch();
        var d = vm.Session.Document;
        bool Vertical(Reacao.Core.Model.Member m) => Math.Abs(m.Start.X - m.End.X) < 1e-9 && Math.Abs(m.Start.Y - m.End.Y) < 1e-9;
        var columns = d.Members.Values.Where(Vertical).Select(m => m.Id).ToList();
        var others = d.Members.Values.Where(m => !Vertical(m)).Select(m => m.Id).ToList();
        vm.Registry.Run("model.layers");
        var layers = vm.Layers!;
        vm.Interaction.Selection = SelectionSet.Of(members: columns);
        layers.NewName = "Pilares";
        layers.AddCommand.Execute(null);
        vm.Interaction.Selection = SelectionSet.Of(members: others);
        layers.NewName = "Cobertura";
        layers.AddCommand.Execute(null);
        layers.Rows[0].PickCommand.Execute(layers.Palette[2]); // pilares em verde; a cobertura ficou com a primeira cor livre (azul)
        vm.Interaction.Selection = SelectionSet.Empty;
        Dispatch();
        Assert.Contains(w.GetVisualDescendants().OfType<TextBox>(), t => t.Text == "Pilares" && t.IsEffectivelyVisible);
        Capture(w, "camadas-gerenciador");

        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.ThreeD);
        Dispatch();
        Capture(w, "camadas-vista");
        layers.Rows[1].Visible = false;
        Dispatch();
        Capture(w, "camadas-escondida");
        w.Close();
    }

    [AvaloniaFact]
    public void Deformed_shape_is_coloured_by_displacement_and_the_mouse_probes_it()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.RunAnalysisNow();
        vm.ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.None);
        vm.ResultsView.SelectState(0);
        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Elevation);
        vm.ActiveView!.SelectedPlane = vm.ActiveView.Planes[1];
        Dispatch();
        var viewport = w.GetVisualDescendants().OfType<Reacao.App.Views.Controls.ModelViewport>().Single();
        var origin = viewport.TranslatePoint(new Point(0, 0), w)!.Value;
        var f = vm.ActiveView.BuildFrame(viewport.Bounds.Width, viewport.Bounds.Height);
        Assert.True(f.DeformedMax > 0);
        Assert.True(vm.ActiveView.Results!.ColorScale);

        // Cursor no ponto de maior deslocamento: a sonda mostra |u| daquele ponto.
        var trace = f.DeformedTraces.MaxBy(t => t.Magnitudes.Max())!;
        var p = trace.Points[Array.IndexOf(trace.Magnitudes, trace.Magnitudes.Max())];
        w.MouseMove(origin + new Point(p.X, p.Y));
        Dispatch();
        Assert.NotNull(vm.ActiveView.DeformedProbe);
        Assert.Contains("|u| = ", vm.ActiveView.HoverText);
        Capture(w, "resultados-deformada-cores-sonda");
        w.Close();
    }

    [AvaloniaFact]
    public void Verify_scan_materials_of_the_model_and_member_type_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Registry.Run("analysis.verify");
        Dispatch();
        Assert.Contains(Texts(w), t => t == "Nós coincidentes (28)");
        Capture(w, "verificar-varredura");

        vm.Registry.Run("model.material");
        Dispatch();
        Assert.Contains("Materiais do modelo", Texts(w));
        Capture(w, "materiais-do-modelo");

        vm.Registry.Run("model.member");
        Dispatch();
        Assert.Contains("TIPO DE BARRA", Texts(w));
        Capture(w, "ferramenta-barra-tipo");
        w.Close();
    }

    [AvaloniaFact]
    public void Prescribed_displacement_renders_and_the_inspector_has_no_load_list()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        var d = vm.Session.Document;
        var member = d.LoadCases[0].Loads.OfType<Reacao.Core.Model.MemberUniformLoad>().First().Member.Id;
        vm.Interaction.Selection = SelectionSet.Of(members: [member]);
        Dispatch();
        // A lista de cargas da seleção saiu do inspetor (avaliação de 05/12, item 9).
        Assert.DoesNotContain("CARGAS NA SELEÇÃO", Texts(w));

        vm.Interaction.Selection = SelectionSet.Empty;
        vm.Registry.Run("loads.nodal");
        vm.Tools.Options.Prescribed = true;
        Dispatch();
        Assert.Contains("Uz (mm)", Texts(w));
        Capture(w, "deslocamento-prescrito");
        w.Close();
    }

    [AvaloniaFact]
    public void Plate_tool_outline_and_meshed_slab_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        var d = vm.Session.Document;
        double x0 = d.Nodes.Values.Min(n => n.X), x1 = d.Nodes.Values.Max(n => n.X), y0 = d.Nodes.Values.Min(n => n.Y), y1 = d.Nodes.Values.Max(n => n.Y);
        // Forro no nível do beiral: os cantos e as bordas caem nos topos dos pilares, então a placa fica ligada.
        var z = d.Nodes.Values.Where(n => n.X == x0 && n.Y == y0).Max(n => n.Z);
        vm.Registry.Run("model.slab");
        vm.Tools.Options.MeshSize = 1;
        var plane = Reacao.Editor.Scene.WorkPlane.Horizontal(z);
        vm.Tools.Point(new(x0, y0, z), plane);
        vm.Tools.Point(new(x1, y0, z), plane);
        vm.Tools.Point(new(x1, y1, z), plane);
        Dispatch();
        Assert.Contains("Fechar a laje", w.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Capture(w, "placa-contorno");

        vm.Tools.Point(new(x0, y1, z), plane);
        vm.Tools.FinishPlate();
        vm.Registry.Run("select.clear");
        Dispatch();
        Assert.Single(vm.Session.Document.Plates);
        Assert.Empty(vm.Session.Document.Shells);
        Assert.DoesNotContain("ATENÇÃO", vm.Tools.Message);
        Capture(w, "laje-objeto");

        // Abertura pela ferramenta: cantos dentro da laje, fecha no primeiro; o inspetor da laje lista e tira.
        vm.Registry.Run("model.opening");
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        Reacao.Editor.Scene.Vec3[] hole = [new(cx - 2, cy - 1.5, z), new(cx + 2, cy - 1.5, z), new(cx + 2, cy + 1.5, z), new(cx - 2, cy + 1.5, z)];
        foreach (var p in hole)
            vm.Tools.Point(p, plane);
        Assert.True(vm.Tools.Point(hole[0], plane));
        var slab = vm.Session.Document.Plates.Values.Single();
        Assert.Single(slab.Openings!);
        Assert.Equal(Localizer.Instance.Format("tool.opening.done", slab.Name ?? $"L{slab.Id}"), vm.Tools.Message);
        vm.Registry.Run("select.clear");
        vm.Interaction.Selection = SelectionSet.Of(plates: [slab.Id]);
        Dispatch();
        Assert.Contains("Abertura 1", Texts(w));
        Capture(w, "laje-abertura");
        vm.Interaction.Selection = SelectionSet.Empty;
        Dispatch();

        // "Malha" na barra de status mostra os elementos que o cálculo vai gerar.
        vm.StatusBar.Toggles.Single(t => t.Key == "status.plateMesh").IsOn = true;
        Dispatch();
        Capture(w, "laje-malha");
        w.Close();
    }

    [AvaloniaFact]
    public void Member_type_window_renders()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        var cols = vm.Session.Document.Members.Values.Where(m => m.Start.X == m.End.X && m.Start.Y == m.End.Y).Select(m => m.Id).ToList();
        vm.Interaction.Selection = SelectionSet.Of(members: cols);
        vm.Registry.Run("model.memberDesign");
        var d = vm.MemberDesign!;
        d.Role = d.Roles.Single(r => r.Value == Reacao.Core.Model.MemberRole.Column);
        d.Buckling[0].Text = "2";
        d.Buckling[2].Text = "0,5";
        d.Deflection[0].Text = "300";
        d.Lateral[1].Text = "2; 4";
        Dispatch();
        Assert.Contains("Flambagem lateral", Texts(w));
        Capture(w, "tipo-de-barra");

        // Abas com o desenho do que cada campo configura (ADR 0034).
        foreach (var (tab, name) in new[] { (1, "tipo-de-barra-flambagem"), (2, "tipo-de-barra-flambagem-lateral"), (3, "tipo-de-barra-flecha") })
        {
            d.SelectedTab = tab;
            Dispatch();
            Assert.Single(w.GetVisualDescendants().OfType<Views.Controls.MemberSketch>(), x => x.IsEffectivelyVisible);
            Capture(w, name);
        }

        d.SelectedTab = 4;
        d.Point = Reacao.Core.Model.InsertionPoint.TopCenter;
        d.SameGlobal = false;
        Dispatch();
        var sketches = w.GetVisualDescendants().OfType<Views.Controls.PlacementSketch>().Where(x => x.IsEffectivelyVisible).ToList();
        Assert.Equal(4, sketches.Count); // três botões de giro e a posição
        Assert.All(sketches, x => Assert.NotNull(x.Outline));
        Assert.Contains("Deslocamentos nos eixos globais", Texts(w));
        Capture(w, "tipo-de-barra-disposicao");
        w.Close();
    }

    [AvaloniaFact]
    public void Load_panels_on_the_roof_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        var d = vm.Session.Document;
        var ridge = d.Nodes.Values.Max(n => n.Z);
        var eave = d.Nodes.Values.Where(n => n.X == 0 && n.Y == 0).Max(n => n.Z);
        var xr = d.Nodes.Values.Where(n => n.Z == ridge).Min(n => n.X);
        var x1 = d.Nodes.Values.Max(n => n.X);
        vm.Registry.Run("loads.panel");
        vm.Tools.Options.PanelLoad = -0.25;
        var plane = Reacao.Editor.Scene.WorkPlane.Horizontal(eave);
        foreach (var water in new[] { new Reacao.Editor.Scene.Vec3[] { new(0, 0, eave), new(xr, 0, ridge), new(xr, 18, ridge), new(0, 18, eave) },
                     [new(xr, 0, ridge), new(x1, 0, eave), new(x1, 18, eave), new(xr, 18, ridge)] })
        {
            foreach (var c in water)
                vm.Tools.Point(c, plane);
            vm.Tools.FinishPanel();
        }

        Dispatch();
        Assert.Equal(2, vm.Session.Document.LoadPanels.Count);
        Capture(w, "panos-de-carga");

        // Pano escolhido pelo painel Projeto (Elementos → Panos), com as cargas que ele manda às barras.
        vm.Registry.Run("select.tool");
        vm.Dock.Project.Toggle(vm.Dock.Project.Sections.SelectMany(x => x.Items).Single(i => i.Group == "panels"));
        vm.ActivateProjectItem("select:panel:1");
        vm.StatusBar.Toggle("status.loads");
        Dispatch();
        Assert.Contains("Pano P1", Texts(w));
        Capture(w, "panos-selecao-e-cargas");
        w.Close();
    }

    [AvaloniaFact]
    public void Real_contours_and_a_lying_profile_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        // Terças em U deitadas (formato 3): o desenho gira o contorno real do catálogo.
        var u = Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll("U 152 x 12,2").First();
        var lying = Reacao.Catalogs.CoreAdapters.ToCoreSection(u, Reacao.Catalogs.BendingAxis.Y);
        var purlins = vm.Session.Document.Members.Values.Where(m => m.Section.Name == u.Name).Select(m => m.Id).ToList();
        vm.Session.History.Execute(ModelEdits.SetSection(purlins, lying));
        var purlin = vm.Session.Document.Members[purlins[0]];
        Dispatch();
        var v = vm.ActiveView!;
        v.Camera.Target = new Reacao.Editor.Scene.Vec3(purlin.Start.X, purlin.Start.Y + 0.6, purlin.Start.Z);
        v.Camera.ViewHeight = 1.4;
        v.Invalidate();
        Dispatch();
        var faces = v.BuildFrame(1000, 700).Body.OfType<Reacao.Editor.Scene.FacePrim>().Count(f => f.Id == purlin.Id);
        Assert.True(faces > 4, "a terça é desenhada em perfil real");
        Capture(w, "contorno-real-e-deitado");
        w.Close();
    }

    [AvaloniaFact]
    public void Criteria_document_renders_its_sections()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Ribbon.Select(Commands.RibbonTab.Criteria);
        vm.Registry.Run("criteria.project");
        Dispatch();
        Assert.Contains("Dados gerais do projeto", Texts(w));
        Capture(w, "criterios-gerais");

        vm.Registry.Run("criteria.actions");
        vm.Criteria!.SelectedLevel = vm.Criteria.Levels[1];
        Dispatch();
        Assert.Contains("Opções da norma", Texts(w));
        Capture(w, "criterios-acoes");

        vm.Registry.Run("criteria.equations");
        Dispatch();
        Assert.Contains("Equações das combinações", Texts(w));
        Capture(w, "criterios-equacoes");
        w.Close();
    }

    [AvaloniaFact]
    public void User_profiles_document_shows_the_preview()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.OpenUserProfiles();
        var u = vm.UserProfiles!;
        u.Shape = u.Shapes.Single(s => s.Value.Key == "UE-dobrado");
        u.Designation = "Ue 150 x 60 x 20 x 2,25 especial";
        foreach (var (n, t) in new[] { ("bw", "150"), ("bf", "60"), ("D", "20"), ("t", "2,25") })
            u.Dimensions.Single(d => d.Name == n).Text = t;
        u.Save();
        Dispatch();
        Assert.Contains("Perfis cadastrados", Texts(w));
        Assert.Contains("Editando Ue 150 x 60 x 20 x 2,25 especial", Texts(w));
        Assert.NotNull(w.GetVisualDescendants().OfType<Views.Controls.ProfileOutlineView>().Single().Outline);
        Capture(w, "perfis-usuario");
        w.Close();
    }

    [AvaloniaFact]
    public void Engines_and_comparison_documents_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        var fake = new FakeOpenSees { Factor = 1.002 };
        vm.OpenSees = fake;
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Ribbon.Select(Commands.RibbonTab.Analysis);
        vm.Registry.Run("analysis.engine");
        Pump(vm.Engines.LocateAsync());
        Pump(vm.Engines.CheckUpdateAsync());
        Assert.Contains("Motor do Calcular", Texts(w));
        Assert.Contains("Pronto: OpenSees 3.8.0.", Texts(w));
        Capture(w, "motores");

        vm.Engines.Selected = vm.Engines.Choices.Single(c => c.Mode == Reacao.Core.Model.AnalysisEngine.Comparison);
        Pump(vm.RunAnalysisAsync());
        Assert.Contains("Maiores desvios", Texts(w));
        Capture(w, "comparacao");
        w.Close();
    }

    [AvaloniaFact]
    public void Improvements_render_in_the_window()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        Dispatch();

        // Eixos e níveis gerados, ligações nas pontas das barras e o painel com as setinhas abertas.
        vm.OpenAxes();
        var r = vm.AxesPane!;
        var d = vm.Session.Document;
        var xs = d.Nodes.Values.Select(n => n.X).Distinct().Order().ToList();
        var ys = d.Nodes.Values.Select(n => n.Y).Distinct().Order().ToList();
        string Sp(List<double> v) => string.Join(' ', v.Zip(v.Skip(1), (a, b) => (b - a).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        r.AxesX.Spacings = Sp(xs);
        r.AxesY.Spacings = Sp(ys);
        r.AxesX.Origin = xs[0];
        r.AxesY.Origin = ys[0];
        Dispatch();
        Capture(w, "eixos");
        r.Apply();
        vm.OpenLevels();
        var lv = vm.LevelsPane!;
        lv.LevelsGroup.Spacings = d.Nodes.Values.Max(n => n.Z).ToString(System.Globalization.CultureInfo.InvariantCulture);
        lv.GroundName = "Térreo";
        Dispatch();
        Capture(w, "niveis");
        lv.Apply();
        vm.OpenUnderlays();
        vm.Underlays!.Import(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"));
        vm.OpenLevels();
        Dispatch();
        Assert.Contains("Escolher dos níveis do IFC", Texts(w));
        Assert.Contains("+3,00", Texts(w));
        Capture(w, "niveis-ifc");
        foreach (var row in vm.Underlays.Rows.ToList())
            row.RemoveCommand.Execute(null);
        vm.Dock.CloseDockable(vm.Underlays);
        var nodes = vm.Dock.Project.Sections.Single(x => x.Header == "ELEMENTOS").Items.Single(i => i.Label == "Nós");
        vm.Dock.Project.ToggleCommand.Execute(nodes);
        vm.Dock.Project.ToggleCommand.Execute(vm.Dock.Project.Sections.Single(x => x.Header == "REFERÊNCIAS").Items.Single(i => i.Label == "Eixos"));
        vm.Dock.SetActiveDockable(vm.Dock.View3D);
        Dispatch();
        Capture(w, "modelo-eixos-ligacoes");

        // Carga em barra visual.
        vm.StartTool(ViewModels.ToolMode.MemberLoad);
        vm.Tools.Options.PickLoadTileCommand.Execute(vm.Tools.Options.LoadTypeTiles[1]);
        Dispatch();
        Capture(w, "carga-barra");
        vm.Escape();

        // Apoio visual.
        vm.StartTool(ViewModels.ToolMode.Support);
        Dispatch();
        Capture(w, "apoios");
        vm.Escape();

        // Casos de carga.
        vm.Registry.Run("loads.manager");
        vm.LoadCases!.Add(vm.LoadCases.NewCase.Single(t => t.Nature == Reacao.Core.Model.LoadNature.Wind));
        Dispatch();
        Capture(w, "casos-de-carga");

        // Configuração: ações com o "?" e unidades.
        vm.Registry.Run("criteria.actions");
        Dispatch();
        Capture(w, "configuracao-acoes");
        vm.Registry.Run("criteria.library");
        Dispatch();
        Capture(w, "configuracao-biblioteca");
        w.Close();
    }

    [AvaloniaFact]
    public void Section_picker_window_renders()
    {
        var vm = new ViewModels.SectionPickerViewModel(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), "U 152 x 12,2");
        var w = new Window { Width = 1080, Height = 720, Content = new Views.SectionPickerView { DataContext = vm } };
        w.Show();
        Dispatch();
        Assert.Contains("U 152 x 12,2", Texts(w));
        Capture(w, "escolha-secao");
        w.Close();
    }

    [AvaloniaFact]
    public void Section_picker_arrangement_step_renders()
    {
        // Tudo numa tela: formato, séries e perfis em cima; disposição, ligação e dados embaixo; a ficha com a montada.
        var vm = new ViewModels.SectionPickerViewModel(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), "U 152 x 12,2")
        {
            Translate = key => Localization.Localizer.Instance.Has(key) ? Localization.Localizer.Instance[key] : null,
        };
        var w = new Window { Width = 1080, Height = 720, Content = new Views.SectionPickerView { DataContext = vm } };
        w.Show();
        vm.SelectArrangement(vm.Arrangements.Single(a => a.Option.Arrangement == Reacao.Catalogs.Profiles.CompositeArrangement.DoubleBox));
        Dispatch();
        var texts = Texts(w);
        Assert.Contains("Forma de ligação", texts);
        Assert.Contains("Separação entre as peças", texts);
        Assert.Contains(vm.CompositeTitle, texts);
        Assert.Contains("Disposição", texts);
        Assert.Contains("U 152 x 12,2", texts); // a lista de perfis continua à vista
        Capture(w, "secao-disposicao");
        w.Close();
    }

    [AvaloniaFact]
    public void Dwg_underlay_renders_in_plan_and_in_its_pane()
    {
        // Máscara DWG (ADR 0038, revisão de 06/12): planta de arquitetura por baixo do galpão, e o painel da máscara.
        var dir = Directory.CreateTempSubdirectory("reacao-mascara-").FullName;
        try
        {
            var doc = new ACadSharp.CadDocument();
            doc.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Centimeters;
            foreach (var (a, b) in new[] { ((0.0, 0.0), (2000.0, 0.0)), ((2000.0, 0.0), (2000.0, 1800.0)), ((2000.0, 1800.0), (0.0, 1800.0)), ((0.0, 1800.0), (0.0, 0.0)),
                         ((0.0, 900.0), (2000.0, 900.0)), ((1000.0, 0.0), (1000.0, 900.0)) })
                doc.Entities.Add(new ACadSharp.Entities.Line(new CSMath.XYZ(a.Item1, a.Item2, 0), new CSMath.XYZ(b.Item1, b.Item2, 0)));
            doc.Entities.Add(new ACadSharp.Entities.Circle { Center = new CSMath.XYZ(500, 450, 0), Radius = 120 });
            // Camadas com cor, texto, porta em arco (bulge) e hachura; o mobiliário fica escondido no painel.
            ACadSharp.Tables.Layer L(string n, short c) { var l = new ACadSharp.Tables.Layer(n) { Color = new ACadSharp.Color(c) }; doc.Layers.Add(l); return l; }
            var textos = L("TEXTOS", 2);
            var portas = L("PORTAS", 4);
            var hach = L("HACHURA", 8);
            var mob = L("MOBILIARIO", 6);
            doc.Entities.Add(new ACadSharp.Entities.TextEntity { Value = "DEPÓSITO", InsertPoint = new CSMath.XYZ(1300, 1300, 0), Height = 60, Layer = textos });
            doc.Entities.Add(new ACadSharp.Entities.TextEntity { Value = "ESCRITÓRIO", InsertPoint = new CSMath.XYZ(250, 650, 0), Height = 45, Layer = textos });
            var porta = new ACadSharp.Entities.LwPolyline { Layer = portas };
            porta.Vertices.Add(new ACadSharp.Entities.LwPolyline.Vertex(new CSMath.XY(1000, 300)) { Bulge = Math.Tan(Math.PI / 8) });
            porta.Vertices.Add(new ACadSharp.Entities.LwPolyline.Vertex(new CSMath.XY(1100, 400)));
            doc.Entities.Add(porta);
            var h = new ACadSharp.Entities.Hatch { Layer = hach };
            var bp = new ACadSharp.Entities.Hatch.BoundaryPath();
            var pl = new ACadSharp.Entities.Hatch.BoundaryPath.Polyline { IsClosed = true };
            foreach (var (x, y) in new[] { (1700.0, 0.0), (2000.0, 0.0), (2000.0, 300.0), (1700.0, 300.0) })
                pl.Vertices.Add(new CSMath.XYZ(x, y, 0));
            bp.Edges.Add(pl);
            h.Paths.Add(bp);
            doc.Entities.Add(h);
            doc.Entities.Add(new ACadSharp.Entities.Line(new CSMath.XYZ(200, 200, 0), new CSMath.XYZ(700, 200, 0)) { Layer = mob });
            var path = Path.Combine(dir, "arquitetura.dwg");
            ACadSharp.IO.DwgWriter.Write(path, doc);

            var (w, vm, _) = Open(new UserSettings());
            _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
            vm.Registry.Run("model.underlay");
            vm.Underlays!.Import(path)!.Layers.Single(l => l.Name == "MOBILIARIO").Visible = false;
            Dispatch();
            Capture(w, "mascara-painel");
            vm.OpenView(ViewModels.Panes.ViewKind.Plan);
            Dispatch();
            Capture(w, "mascara-planta");
            Assert.Equal(0.01, vm.Underlays.Rows.Single().Underlay.Scale, 12); // arquivo em cm
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Frame_generator_window_renders_and_generates()
    {
        // Issue #121: botão Geradores abre o pórtico plano com esboço ao vivo.
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        vm.Registry.Run("model.generators");
        vm.Generators!.OriginY = "30";
        Dispatch();
        Assert.Contains("Pórtico plano", Texts(w));
        Capture(w, "gerador-portico");
        Assert.True(vm.Generators.Generate());
        vm.Dock.ActivateView(vm.Dock.View3D);
        vm.ActiveView = vm.Dock.View3D;
        vm.Registry.Run("view.zoomFit");
        Dispatch();
        Capture(w, "gerador-portico-3d");
    }

    [AvaloniaFact]
    public void Shed_generator_renders_the_frame_sketch_and_the_3d_shed()
    {
        var (w, vm, _) = Open(new UserSettings());
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        Dispatch();
        Assert.Contains("Altura da cumeeira (m)", Texts(w));
        Capture(w, "gerador-galpao");
        Assert.True(g.Generate());
        vm.Dock.ActivateView(vm.Dock.View3D);
        vm.ActiveView = vm.Dock.View3D;
        vm.Registry.Run("view.zoomFit");
        Dispatch();
        Capture(w, "gerador-galpao-3d");
    }

    [AvaloniaFact]
    public void Generator_keeps_the_choices_after_generating_and_follows_the_concrete()
    {
        var (_, vm, _) = Open(new UserSettings());
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        Dispatch();
        g.Material = g.Materials.First(m => m.Name == "C30");
        Dispatch();
        // Concreto não fica com o perfil W do padrão.
        Assert.Equal(("Ret 20x40", "Ret 20x50"), (g.ColumnSection!.Name, g.BeamSection!.Name));
        var (purlin, brace) = (g.PurlinSection!.Name, g.BraceSection!.Name);

        Assert.True(g.Generate());
        Dispatch(); // a lista da ferramenta Barra foi refeita: as caixas perdiam a escolha e "Gerar" travava
        Assert.Equal(("C30", "Ret 20x40", "Ret 20x50", purlin, brace),
            (g.Material?.Name, g.ColumnSection?.Name, g.BeamSection?.Name, g.PurlinSection?.Name, g.BraceSection?.Name));
        g.OriginX = "50";
        Assert.True(g.Generate());

        g.Material = g.Materials.First(m => m.Name == "ASTM A36");
        Assert.StartsWith("W", g.BeamSection!.Name, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Building_generator_renders_the_sketch_and_the_3d_building_with_panels()
    {
        // Manual, capítulo 11 (primeiro projeto): o prédio pelo gerador, com os panos de carga.
        var (w, vm, _) = Open(new UserSettings());
        vm.Registry.Run("file.new");
        vm.Registry.Run("model.generators");
        var g = vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "space");
        (g.SpansText, g.SpansYText, g.HeightsText) = ("3x6", "2x5", "3x3");
        Dispatch();
        Assert.Contains("Vãos ao longo de Y (m)", Texts(w));
        Capture(w, "gerador-predio");
        Assert.True(g.Generate());
        Assert.NotEmpty(vm.Session.Document.LoadPanels);
        vm.Dock.ActivateView(vm.Dock.View3D);
        vm.ActiveView = vm.Dock.View3D;
        vm.Registry.Run("view.zoomFit");
        Dispatch();
        Capture(w, "gerador-predio-3d");
    }

    [AvaloniaFact]
    public void Clicking_a_message_frames_and_marks_its_elements_in_the_3d_view()
    {
        // Pedido do Motor (22/12): achar no 3D o nó ou a barra de um aviso; clicar na mensagem enquadra e marca.
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync();
        vm.Dock.ActivateView(vm.Dock.View3D);
        vm.ActiveView = vm.Dock.View3D;
        vm.Registry.Run("view.zoomFit");
        Dispatch();
        var member = vm.Session.Document.Members.Keys.First();
        var row = new Reacao.App.ViewModels.Panes.MessageRow(Reacao.Editor.Results.MessageSeverity.Warning, "aviso", "",
            [new Reacao.Core.Diagnostics.EntityRef(Reacao.Core.Diagnostics.EntityKind.Member, member)]);
        var before = vm.Dock.View3D.Camera.ViewHeight;
        vm.ShowMessageEntities(row);
        Dispatch();
        Assert.False(Assert.IsType<FlaggedElements>(vm.Interaction.Flagged).IsError);
        Assert.True(vm.Dock.View3D.Camera.ViewHeight < before); // aproximou da barra
        Capture(w, "mensagem-marcada");
    }

    [AvaloniaFact]
    public void Lines_mode_shows_dashed_ties_and_joint_symbols_on_nodes_and_the_behavior_help()
    {
        // Tela de 07/12: tirante tracejado, ligação em cima do nó, "Ligação no nó" e explicação de como a barra trabalha.
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        var d = vm.Session.Document;
        var ties = d.Members.Values.Where(m => m.AxialLimit == Reacao.Core.Model.AxialLimit.TensionOnly).Select(m => m.Id).ToList();
        if (ties.Count == 0)
            vm.Session.History.Execute(Reacao.Editor.Editing.MemberKinds.Set(d.Members.Values.Where(m => m.Behavior == Reacao.Core.Model.MemberBehavior.Truss).Select(m => m.Id).ToList(), Reacao.Editor.Editing.MemberKind.Bracing));
        vm.StatusBar.Toggles.Single(t => t.Key == "status.profiles").IsOn = false;
        var node = vm.Session.Document.Members.Values.First(m => m.Behavior == Reacao.Core.Model.MemberBehavior.Frame).End.Id;
        vm.Interaction.Selection = SelectionSet.Of(nodes: [node]);
        Dispatch();
        Assert.Contains(vm.Dock.View3D.BuildFrame(1200, 700).Body.OfType<Reacao.Editor.Scene.LinePrim>(), l => l.Kind == Reacao.Editor.Scene.LineKind.Tie);
        Assert.Same(vm.Dock.Properties, vm.Dock.View3D.ViewBar);
        Assert.DoesNotContain("Prof. (m)", Texts(w)); // a barra do 3D não mostra campos de corte
        Capture(w, "linhas-tirantes-ligacoes");

        vm.Interaction.Selection = SelectionSet.Of(members: [vm.Session.Document.Members.Keys.First()]);
        vm.Dock.Properties.ShowBehaviorHelpCommand.Execute(null);
        Dispatch();
        Capture(w, "como-a-barra-trabalha");
    }

    [AvaloniaFact]
    public void New_views_by_points_and_of_the_selection_render()
    {
        // ADR 0038: corte por dois pontos, plano por três (água do telhado) e 3D da seleção, como no CYPE 3D.
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        Dispatch();
        // Corte pedido no 3D: vai para a planta e mostra a caixa da profundidade seguindo o cursor (item 5).
        var ground = Reacao.Editor.Scene.WorkPlane.Horizontal(0);
        vm.Registry.Run("view.new");
        Assert.Equal(ViewModels.Panes.ViewKind.Plan, vm.ActiveView!.Kind);
        vm.Tools.Point(new Reacao.Editor.Scene.Vec3(0, 6, 0), ground);
        vm.Tools.Point(new Reacao.Editor.Scene.Vec3(20, 6, 0), ground);
        Dispatch();
        Capture(w, "corte-linha"); // desenha a planta (o cursor precisa do quadro)
        var vp = w.GetVisualDescendants().OfType<Reacao.App.Views.Controls.ModelViewport>().Single(v => v.IsEffectivelyVisible);
        w.MouseMove(vp.TranslatePoint(new Point(vp.Bounds.Width * 0.55, vp.Bounds.Height * 0.32), w)!.Value);
        Dispatch();
        Assert.Equal(2, vm.Interaction.Outline.Count);
        Assert.NotNull(vm.ActiveView.SnapPreview);
        Capture(w, "corte-previa");
        vm.Tools.Point(new Reacao.Editor.Scene.Vec3(10, 9, 0), ground); // lado +Y, 3 m de profundidade
        Dispatch();
        Capture(w, "vista-corte-dois-pontos");

        // Nova vista abre a lista com ícones (avaliação de 06/12, item 6).
        vm.Ribbon.Select(Commands.RibbonTab.View);
        Dispatch();
        var menuButton = w.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "MenuOnlyButton" && b.IsEffectivelyVisible);
        menuButton.Flyout!.ShowAt(menuButton);
        Dispatch();
        Capture(w, "nova-vista-menu");
        menuButton.Flyout.Hide();


        vm.Registry.Get("view.new").Menu.Single(m => m.LabelKey == "cmd.view.new.plane").Run();
        foreach (var p in new[] { new Reacao.Editor.Scene.Vec3(0, 0, 6), new Reacao.Editor.Scene.Vec3(0, 18, 6), new Reacao.Editor.Scene.Vec3(10, 0, 7.8) })
            vm.Tools.Point(p, ground);
        Dispatch();
        Capture(w, "vista-plano-tres-pontos");

        vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Of(members: vm.Session.Document.Members.Values.Where(m => m.Start.Y == 0 || m.End.Y == 0).Select(m => m.Id));
        vm.OpenSelectionView();
        vm.Registry.Run("select.clear");
        Dispatch();
        Capture(w, "vista-3d-selecao");
        Assert.Equal("3D seleção 1", vm.ActiveView!.Title);
        Assert.Equal(["Corte 1", "Plano 1", "3D seleção 1"], vm.Session.Document.Views.Select(v => v.Name));

        // Marcas do corte, como no Revit: na planta (linha, cabeças e faixa) e no 3D (o plano).
        vm.OpenView(ViewModels.Panes.ViewKind.Plan);
        Dispatch();
        Capture(w, "corte-marca-planta");
        vm.Dock.ActivateView(vm.Dock.View3D);
        vm.ActiveView = vm.Dock.View3D;
        Dispatch();
        Capture(w, "corte-marca-3d");
    }

    [AvaloniaFact]
    public void Ribbon_order_plan_cut_releases_and_results_type_render()
    {
        var (w, vm, _) = Open(new UserSettings());
        _ = vm.OpenExampleAsync(); // galpão simples, modelo de referência dos testes
        // Aba Modelo: camadas primeiro, lançamento, atributos, seleção e edição e o assistente por último; eixos e níveis
        // ficam na aba Vista (avaliação de 06/12).
        vm.Ribbon.Select(Commands.RibbonTab.Model);
        var groups = vm.Ribbon.SelectedTab!.Groups.Select(g => g.Key).ToList();
        Assert.Equal(["grp.organize", "grp.draw", "grp.surfaces", "grp.selection", "grp.edit", "grp.assistant"], groups); // atributos nas Propriedades e módulos na Análise (20/12)
        // Aba Vista: níveis e eixos na frente; os tipos de vista só pela Nova vista (avaliação de 06/12, item 6).
        var view = vm.Ribbon.Tabs.Single(t => t.Tab == Commands.RibbonTab.View);
        Assert.Equal(["grp.references", "grp.views", "grp.layout", "grp.navigate"], view.Groups.Select(g => g.Key).Take(4));
        Assert.Equal(["model.levels", "model.grid"], view.Groups[0].Items.Select(b => b.Id));
        var newView = Assert.Single(view.Groups[1].Items);
        Assert.True(newView.IsMenuOnly);
        Assert.All(newView.MenuItems, m => Assert.NotNull(m.Icon));
        Assert.Equal(["grp.apply", "grp.cases"], vm.Ribbon.Tabs.Single(t => t.Tab == Commands.RibbonTab.Loads).Groups.Select(g => g.Key).Take(2));

        // Planta no nível 0: a base dos pilares aparece cortada.
        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Plan);
        Dispatch();
        var plan = vm.ActiveView!;
        plan.SelectedPlane = plan.Planes.First(p => p.Value is { } z && Math.Abs(z) < 1e-6);
        Dispatch();
        var frame = plan.BuildFrame(plan.Viewport.Width, plan.Viewport.Height);
        // Os 8 pilares e as 8 diagonais que chegam ao nível 0, cada um com o perfil cortado.
        Assert.Equal(16, frame.Body.OfType<Reacao.Editor.Scene.FacePrim>().Select(f => f.Id).Distinct().Count());
        var corner = vm.Session.Document.Nodes.Values.Where(n => n.Z == 0).OrderBy(n => n.X + n.Y).First();
        plan.Camera.Target = new Reacao.Editor.Scene.Vec3(corner.X, corner.Y, 0);
        plan.Camera.ViewHeight = 3;
        plan.Invalidate();
        Capture(w, "planta-nivel-0-pilares");

        // Níveis com nome nas elevações (item 8).
        vm.Session.History.Execute(Reacao.Editor.Editing.ReferenceGenerator.SetReferences(vm.Session.Document.GridAxes,
            [new Reacao.Core.Model.Level("Térreo", 0), new Reacao.Core.Model.Level("Beiral", vm.Session.Document.Nodes.Values.Where(n => n.X == 0 && n.Y == 0).Max(n => n.Z))]));
        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.Elevation);
        Dispatch();
        var elevation = vm.ActiveView!.BuildFrame(vm.ActiveView.Viewport.Width, vm.ActiveView.Viewport.Height);
        Assert.Equal(["Térreo", "Beiral"], elevation.Levels.Select(l => l.Name));
        Capture(w, "elevacao-com-niveis");

        // Liberações das barras selecionadas.
        var ids = vm.Session.Document.Members.Keys.Take(3).ToArray();
        vm.Interaction.Selection = SelectionSet.Of(members: ids);
        vm.Registry.Run("model.releases");
        Dispatch();
        Assert.Contains("Extremidade inicial", Texts(w));
        Capture(w, "liberacoes");

        // Resultados: tipo, depois caso ou combinação, depois o esforço.
        vm.RunAnalysisNow();
        vm.ResultsView.SelectedGroup = vm.ResultsView.Groups.Single(g => g.Label == "ELU");
        vm.ResultsView.SetQuantity(Reacao.Editor.Results.DiagramQuantity.My);
        vm.OpenView(Reacao.App.ViewModels.Panes.ViewKind.ThreeD);
        Dispatch();
        Assert.Contains("ELU", Texts(w));
        Capture(w, "resultados-por-tipo");
        w.Close();
    }
}
