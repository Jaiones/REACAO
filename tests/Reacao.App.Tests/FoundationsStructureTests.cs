using Reacao.Codes.Concrete;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Reacao.App.Modules.Fundacoes;
using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.App.Tests;

// Janela de Fundações com a edificação em 3D (pedido do João, 27/12): só os apoios respondem ao clique, a cor diz a
// situação e o tipo troca pela imagem. As contas são do FoundationDesigner, conferidas em Codes.
public sealed class FoundationsStructureTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    /// <summary>Pórtico de dois pilares 30 × 30 a 5 m, com 600 e 900 kN no topo, e uma sapata pequena demais no nó 1.</summary>
    private static string Portal(Dictionary<string, string>? options = null)
    {
        var c25 = Concrete.FromFck(25).ToCoreMaterial();
        var column = new RectangleSection(0.30, 0.30).ToCoreSection();
        var m = new StructuralModel();
        for (var i = 0; i < 2; i++)
        {
            var foot = m.AddNode(2 * i + 1, 5 * i, 0, 0);
            m.AddMember(new Member(i + 1, foot, m.AddNode(2 * i + 2, 5 * i, 0, 3), column, c25) { Design = new MemberDesign { Role = MemberRole.Column } });
            m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
        }

        m.AddMember(new Member(3, m.GetNode(2), m.GetNode(4), column, c25));
        m.Foundations = [new Foundation(1, FoundationKind.Footing, [new FoundationColumn(1, 0.3, 0.3)], 0.8, 0.8, 0.4, 0.05, 25_000) { SoilPressure = 200, FillHeight = 0 }];
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(2), 0, 0, -600));
        q.Add(new NodalLoad(m.GetNode(4), 0, 0, -900));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        if (options is not null)
            m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign()) { Options = options });
        return ModelFile.ToJson(m);
    }

    private FoundationsViewModel Open(Dictionary<string, string>? options = null)
    {
        _s.Vm.Session.OpenJson(Portal(options));
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        _s.Vm.RunAnalysisNow();
        return _s.Vm.Foundations!;
    }

    private static Vec2 On(ViewDocumentViewModel view, double x, double y, double z)
    {
        var (w, h) = view.Viewport;
        return view.Camera.Project(new Vec3(x, y, z), w, h).Screen;
    }

    [Fact]
    public void Only_the_foundation_nodes_answer_the_click()
    {
        var f = Open();
        var view = f.Structure!;
        var frame = view.BuildFrame(900, 700);
        view.Click(On(view, 5, 0, 0), frame, SelectionModifier.Replace);
        Assert.Equal("3", f.Node);
        Assert.NotEmpty(f.Loads);

        // A sapata do nó 1 responde pela face dela, longe do ponto do nó.
        view.Click(On(view, 0.3, -0.4, -0.2), frame, SelectionModifier.Replace);
        Assert.Equal("1", f.Node);
        Assert.NotEmpty(f.Checks); // fundação gravada já mostra o que está dimensionado
        Assert.NotNull(f.Detail);

        // Topo do pilar e meio da viga não são fundação: a escolha fica.
        view.Click(On(view, 5, 0, 3), frame, SelectionModifier.Replace);
        view.Click(On(view, 2.5, 0, 3), frame, SelectionModifier.Replace);
        Assert.Equal("1", f.Node);
        Assert.Equal([1], _s.Vm.Interaction.Selection.Nodes);
        Assert.Empty(_s.Vm.Interaction.Selection.Members);
    }

    [Fact]
    public async Task Supports_are_painted_by_the_situation_of_their_foundation()
    {
        var f = Open();
        await f.StatusWork;
        var colors = f.Structure!.Display.NodeColorOverride!;
        Assert.Equal(0xFFFF6B5E, colors[1]); // 600 kN em 0,64 m² = 938 kPa > 200 kPa
        Assert.Equal(0xFF8A94A3, colors[3]); // sem fundação
        Assert.Equal(2, colors.Count);
    }

    [Theory]
    [InlineData(FoundationKind.Footing, false, 0)]
    [InlineData(FoundationKind.Footing, true, 0)]
    [InlineData(FoundationKind.EdgeFooting, false, 0)]
    [InlineData(FoundationKind.CombinedFooting, false, 0)]
    [InlineData(FoundationKind.PileCap, false, 2)]
    [InlineData(FoundationKind.PileCap, false, 3)]
    [InlineData(FoundationKind.PileCap, false, 4)]
    public void A_picture_changes_the_type_with_starting_sizes_and_a_drawing(FoundationKind kind, bool sloped, int piles)
    {
        var f = Open();
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [3] };
        if (kind == FoundationKind.Footing && !sloped)
            f.ChooseCardCommand.Execute(f.Cards.First(c => c.Kind == FoundationKind.PileCap)); // volta de outro tipo
        var before = _s.Vm.Session.Document;
        var card = f.Cards.Single(c => c.Kind == kind && c.Sample.IsSloped == sloped && c.Piles == piles);
        f.ChooseCardCommand.Execute(card);

        Assert.Equal("", f.Error);
        Assert.True(card.IsSelected);
        Assert.Single(f.Cards, c => c.IsSelected);
        Assert.NotEmpty(f.Checks);
        // Já sai dimensionada; no bloco, a quantidade de estacas é escolha de quem projeta e a reação delas pode reprovar.
        if (piles == 0)
            Assert.All(f.Checks, c => Assert.True(c.Ok, $"{c.Item} {c.Utilization} a={f.A} b={f.B} h={f.H}"));
        Assert.All(f.Bars, b => Assert.True(b.Ok, $"{b.Position}: {b.Adopted} < {b.RequiredText}"));
        if (piles == 3) // os tirantes seguem os lados do triângulo, com a quantidade do bloco todo
        {
            var side = Assert.Single(f.Bars);
            Assert.Equal(("lado", 0), (side.Position, int.Parse(side.Count, System.Globalization.CultureInfo.InvariantCulture) % 3));
            Assert.True(f.Checks.Single(c => c.Item == "Tirantes gravados nos lados do bloco").Ok);
        }

        if (piles == 4)
        {
            // Quadrado: a As da trilha é de cada lado; a e b levam duas filas cada (NBR 6118:2023, 22.7.4.1.1).
            Assert.Equal(["a", "b"], f.Bars.Select(b => b.Position));
            Assert.True(f.Checks.Single(c => c.Item == "Malha gravada").Ok);
        }

        if (piles > 0) // a sugestão já escolhe barras que ancoram na estaca
        {
            var anchored = f.Checks.Where(c => c.Item.StartsWith("Ancoragem dos tirantes", StringComparison.Ordinal)).ToList();
            Assert.NotEmpty(anchored);
            Assert.All(anchored, c => Assert.True(c.Ok, $"{c.Item} {c.Utilization} {string.Join("; ", f.Bars.Select(b => $"{b.Count} φ {b.Diameter}"))}"));
        }

        Assert.NotNull(f.Detail);
        Assert.NotEmpty(f.Detail.Schedule);
        Assert.Same(before, _s.Vm.Session.Document); // só Gravar muda o modelo

        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        var saved = _s.Vm.Session.Document.Foundations.Single(x => x.Columns[0].Node == 3);
        Assert.Equal((kind, sloped, piles), (saved.Kind, saved.IsSloped, saved.Piles?.Count ?? 0));
    }

    [Fact]
    public void A_pile_cap_starts_from_the_project_settings()
    {
        var f = Open(new()
        {
            [ConcreteCriteriaKeys.PileCapMinSpacing] = "3.5", [ConcreteCriteriaKeys.PileCapEdge] = "0.2", [ConcreteCriteriaKeys.PileCapMinAngle] = "55",
        });
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [3] };
        f.ChooseCardCommand.Execute(f.Cards.Single(c => c.Piles == 4));
        // 3,5 diâmetros de 0,4 = 1,4 m; lado 1,4 + 0,4 + 2·0,2 = 2,2 m. Biela: 1,4/√2 − 0,3·√2/4 = 0,884 m em planta, e tg 55° pede
        // d = 1,262: h = 1,262 + 0,05 + 0,01 = 1,32, para cima 1,35.
        Assert.Equal(("1.4", "2.2", "2.2", "1.35"), (f.Spacing.Replace(',', '.'), f.A.Replace(',', '.'), f.B.Replace(',', '.'), f.H.Replace(',', '.')));
        Assert.DoesNotContain(f.Notes, n => n.Contains("Biela a") || n.Contains("Estacas a"));
    }

    [Fact]
    public void A_picture_without_a_node_asks_for_one()
    {
        var f = Open();
        f.Node = "";
        f.ChooseCardCommand.Execute(f.Cards[1]);
        Assert.Contains("apoio", f.Error);
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task Window_draws_the_building_the_pictures_and_the_detail()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localization.Localizer.Instance, new Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var main = new Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Session.OpenJson(File.ReadAllText(Environment.GetEnvironmentVariable("REACAO_FOUNDATIONS_MODEL") is { Length: > 0 } path ? path : Write(dir)));
        vm.Registry.Run("model.foundations");
        vm.RunAnalysisNow();
        var f = vm.Foundations!;
        var module = main.OwnedWindows.Single();
        var node = vm.Session.Document.Foundations[vm.Session.Document.Foundations.Count / 2].Columns[0].Node;
        vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [node] };
        await f.StatusWork;
        var tabs = module.GetVisualDescendants().OfType<TabControl>().First();
        Shoot("tipo");
        Assert.Equal(7, module.GetVisualDescendants().OfType<FoundationPicture>().Count(p => p.Bounds.Width > 40));
        tabs.SelectedIndex = 1;
        Shoot("detalhamento");
        Assert.Contains(module.GetVisualDescendants(), v => v is FoundationDetailView { IsEffectivelyVisible: true, Detail: not null });
        tabs.SelectedIndex = 2;
        Shoot("calculo");
        tabs.SelectedIndex = 1;
        foreach (var (card, name) in new[] { (1, "piramidal"), (2, "divisa"), (3, "associada"), (4, "bloco2"), (6, "bloco4") })
        {
            f.ChooseCardCommand.Execute(f.Cards[card]);
            Assert.Equal("", f.Error);
            Shoot(name);
        }

        module.Close();
        main.Close();

        void Shoot(string name)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
            if (string.IsNullOrEmpty(shots) || Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(module) is not { } frame)
                return;
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, $"fundacoes-{name}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        static string Write(string folder)
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "portico.reacao");
            File.WriteAllText(file, Portal());
            return file;
        }
    }
}
