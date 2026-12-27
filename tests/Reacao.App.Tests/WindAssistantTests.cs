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
using Reacao.Codes.Nbr;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// 5.1d: assistente de vento na tela. Mesmo galpão do teste do gerador (Reacao.Codes, WindCaseGeneratorTests: 40 × 20 m,
// beiral a 6 m, cumeeira a 8 m; NBR 6123:2023, V0 = 30 m/s, S1 = 1, categoria III, grupo 3 → q = 0,446745 kN/m²).
public sealed class WindAssistantTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Shed()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        model.AddLoadCase(new LoadCase("G"));
        return ModelFile.ToJson(model);
    }

    // Atrito da cobertura isolada (7.2.2, formato 46): vazio deixa o valor da edição; número de 0 a 1 vai para o arquivo.
    [Fact]
    public void Isolated_roof_friction_field_is_saved_and_validated()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        w.V0 = "30";
        w.GenerateCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Wind!.IsolatedFriction);

        w.IsolatedFriction = "1,5";
        w.GenerateCommand.Execute(null);
        Assert.Contains("0 a 1", w.Error);

        w.IsolatedFriction = "0,05";
        w.GenerateCommand.Execute(null);
        Assert.Equal("", w.Error);
        Assert.Equal(0.05, _s.Vm.Session.Document.Wind!.IsolatedFriction);
    }

    // Força de arrasto global (6.1.2, formato 57): o padrão é pelas faces; Ca vazio = Figura 4; Ca fora de 0 a 5 é recusado.
    [Fact]
    public void Global_drag_option_is_saved_and_faces_stay_the_default()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        w.V0 = "30";
        Assert.False(w.HasGlobalDrag);
        w.GenerateCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Wind!.GlobalDrag);

        w.DragMode = w.DragModes[1];
        w.DragCaX = "6";
        w.GenerateCommand.Execute(null);
        Assert.Contains("Figura 4", w.Error);

        w.DragCaX = "1,2";
        w.HighTurbulence = true;
        w.GenerateCommand.Execute(null);
        Assert.Equal("", w.Error);
        Assert.Equal(new WindGlobalDrag(1.2, null, true), _s.Vm.Session.Document.Wind!.GlobalDrag);

        w.DragMode = w.DragModes[0];
        w.GenerateCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Wind!.GlobalDrag);
    }

    [Fact]
    public void Generates_the_cases_saves_the_data_and_regenerates_in_place()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        Assert.True(w.HasPanels);

        w.GenerateCommand.Execute(null);
        Assert.NotEmpty(w.Error); // sem V0
        w.V0 = "30";
        w.Category = w.Categories.Single(c => c.Value == "III");
        w.S3Group = w.S3Groups.Single(g => g.Value == 3);
        w.Cpi = "0,2; -0,3";
        w.GenerateCommand.Execute(null);
        Assert.Equal("", w.Error);
        Assert.Contains("q = 0,447", w.Summary);

        var d = _s.Vm.Session.Document;
        Assert.Equal(new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] }, d.Wind);
        Assert.Equal(9, d.LoadCases.Count);
        Assert.Equal(8, w.Cases.Count);
        var at0 = d.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2));
        Assert.Equal(10, at0.Loads.Count); // 6 pressões e o atrito (6.1.5) em 4 panos

        // Uma combinação do usuário com o caso a 0°: regerar só a 0° e 90° mantém a chave e a combinação.
        _s.Vm.Session.History.Execute(PropertyEdits.AddCombination("C1", [new CombinationTerm(at0.Key, 1.4)]));
        foreach (var row in w.Directions.Where(r => r.Angle >= 180))
            row.IsChecked = false;
        w.GenerateCommand.Execute(null);
        d = _s.Vm.Session.Document;
        Assert.Equal(5, d.LoadCases.Count);
        Assert.Equal(at0.Key, d.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2)).Key);
        Assert.Equal(at0.Key, d.Combinations.Single(c => c.Kind == Reacao.Core.Model.CombinationKind.User).Terms.Single().CaseKey);
        Assert.Equal("G", d.LoadCases[0].Name);

        // Gravado no arquivo e de volta.
        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d)));
        Assert.Equal(new double[] { 0, 90 }, back.Wind!.Directions);
        Assert.Equal(4, back.LoadCases.Count(c => c.WindOrigin is not null));

        // Desfazer volta às 4 direções, e a tela relê os dados.
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(9, _s.Vm.Session.Document.LoadCases.Count);
        Assert.All(w.Directions, r => Assert.True(r.IsChecked));
    }

    // Muro (7.1, Tabela 23): o Cf é o do Codes; a tela só multiplica por q·ℓ·ha.
    [Fact]
    public void Wall_calculation_uses_the_code_and_the_project_wind()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        var t = w.Tools;
        t.CalculateWallCommand.Execute(null);
        Assert.Contains("V0", t.WallResult); // sem vento gravado

        t.WallQ = "1";
        t.CalculateWallCommand.Execute(null);
        var cf = Nbr6123.Edition2023.Coefficients.WallOrPlate(10, 2.5, 0, false)[0].Cf;
        Assert.Contains($"F = Cf·q·ℓ·ha = {(cf * 25).ToString("0.0", new System.Globalization.CultureInfo("pt-BR"))} kN", t.WallResult);
        Assert.Contains("Tabela 23", t.WallResult);

        w.V0 = "30";
        w.GenerateCommand.Execute(null);
        t.WallQ = "";
        t.CalculateWallCommand.Execute(null);
        Assert.Contains("na cota 2,5 m", t.WallResult);

        t.WallHeight = "-1";
        t.CalculateWallCommand.Execute(null);
        Assert.Contains("inválidas", t.WallResult);
    }

    // As telas só mostram o número do Codes: S2 da mudança de rugosidade (5.5) e resposta de vórtices (10.4).
    [Fact]
    public void Roughness_and_vortex_tools_show_the_code_numbers()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;
        var pt = new System.Globalization.CultureInfo("pt-BR");

        t.FarCategory = t.Categories.Single(c => c.Value == "IV");
        t.LocalCategory = t.Categories.Single(c => c.Value == "II");
        t.RoughDistance = "300";
        t.RoughHeight = "20";
        t.CalculateRoughnessCommand.Execute(null);
        var s2 = Nbr6123.Edition2023.S2AfterRoughnessChange(TerrainCategory.IV, TerrainCategory.II, 300, BuildingClass.A, 20).Value;
        Assert.Contains($"S2 = {s2.ToString("0.000", pt)}", t.RoughResult);
        Assert.DoesNotContain("Vk", t.RoughResult); // sem vento gravado
        t.RoughDistance = "0";
        t.CalculateRoughnessCommand.Execute(null);
        Assert.Contains("positivas", t.RoughResult);

        t.CalculateVortexCommand.Execute(null);
        var r = new Reacao.Codes.Wind.VortexShedding(Nbr6123.Edition2023).CircularResponse(1, 1, 30, 300, 0.01);
        Assert.Contains("esbelta", t.VortexResult);
        Assert.Contains($"{(r.PeakDisplacement * 1000).ToString("0.0", pt)} mm", t.VortexResult);
        Assert.Contains($"FL = {r.EquivalentLoad.ToString("0.000", pt)} kN/m", t.VortexResult);
        Assert.DoesNotContain("ispensada", t.VortexResult);

        _s.Vm.Wind.V0 = "30";
        _s.Vm.Wind.GenerateCommand.Execute(null);
        t.CalculateVortexCommand.Execute(null);
        Assert.Contains("ispensada", t.VortexResult);
        t.VortexMass = "-1";
        t.CalculateVortexCommand.Execute(null);
        Assert.Contains("inválidos", t.VortexResult);

        // Seção composta (Tabela 33): perfil I com vento na alma, b/a = 1,5 → St = 0,11; Vcr = f·d/St = 1·1/0,11.
        t.VortexMass = "300";
        t.VortexShape = t.VortexShapes.Single(s => s.Value == "IWindAlongWeb");
        t.VortexRatio = "1,5";
        t.CalculateVortexCommand.Execute(null);
        Assert.Contains("St = 0,11 (Tabela 33)", t.VortexResult);
        Assert.Contains($"= {(1 / 0.11).ToString("0.0", pt)} m/s", t.VortexResult);
        Assert.Contains("10.4 só dá", t.VortexResult);
        t.VortexRatio = "5";
        t.CalculateVortexCommand.Execute(null);
        Assert.DoesNotContain("Vcr", t.VortexResult); // fora da tabela: recusa, sem extrapolar
    }

    // Pontes (Seção 11): a tela repete V̄ae, P_ae e as forças do Codes (BridgeWind), com o vento do projeto.
    [Fact]
    public void Bridge_tool_shows_the_code_numbers()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;
        var pt = new System.Globalization.CultureInfo("pt-BR");
        t.CalculateBridgeCommand.Execute(null);
        Assert.Contains("V0", t.BridgeResult); // sem vento gravado

        _s.Vm.Wind.V0 = "30";
        _s.Vm.Wind.GenerateCommand.Execute(null);
        t.CalculateBridgeCommand.Execute(null);
        var w = _s.Vm.Session.Document.Wind!;
        var code = Nbr6123.Edition2023;
        var bw = new Reacao.Codes.Wind.BridgeWind(code);
        var cat = Enum.Parse<TerrainCategory>(w.Category);
        var vae = bw.MeanHourlySpeed(30, w.S1, code.S3(w.S3Group).Value, cat, 15);
        var pae = bw.Susceptibility(12, 15000, 40, 2, vae);
        var cls = w.BuildingClass is null ? code.ClassFor(40) : Enum.Parse<BuildingClass>(w.BuildingClass);
        var vk = code.CharacteristicSpeed(30, w.S1, code.S2(cat, cls, 15).Value, code.S3(1).Value);
        var f = bw.DeckLoads(vk, 12, 2.5);
        Assert.Contains($"= {vae.ToString("0.0", pt)} m/s (Tabela 35)", t.BridgeResult);
        Assert.Contains($"P_ae = {pae.ToString("0.0000", pt)}, Classe {bw.SusceptibilityClass(pae)}", t.BridgeResult);
        Assert.Contains($"Fx = {f.Fx.ToString("0.00", pt)} kN/m", t.BridgeResult);
        Assert.Contains("ζ = 2,5 % (Tabela 36)", t.BridgeResult); // concreto armado, o padrão
        t.BridgeMass = "0";
        t.CalculateBridgeCommand.Execute(null);
        Assert.Contains("inválidos", t.BridgeResult);
    }

    // Fio/cabo (Tabela 29) e faces da torre (Tabela 30): a tela repete o número do Codes.
    [Fact]
    public void Cable_and_tower_tools_show_the_code_numbers()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var t = _s.Vm.Wind!.Tools;
        var pt = new System.Globalization.CultureInfo("pt-BR");
        var mw = new Reacao.Codes.Wind.MemberWind(Nbr6123.Edition2023);

        t.CableQ = "1";
        t.CableKind = t.CableKinds[2];
        t.CalculateCableCommand.Execute(null);
        var vk = Math.Sqrt(1 / Nbr6123.Edition2023.DynamicPressure(1));
        var ca = mw.StrandedCable(0.04, vk, 0.012);
        Assert.Contains($"Ca = {ca.ToString("0.00", pt)}", t.CableResult);
        Assert.Contains($"{(Reacao.Codes.Wind.MemberWind.CableForce(ca, 1, 0.012) * 1000).ToString("0.0", pt)} N/m", t.CableResult);
        t.CableAngle = "120";
        t.CalculateCableCommand.Execute(null);
        Assert.Contains("inválidos", t.CableResult);

        t.TowerWind = t.TowerWinds.Single(w => w.Value == Reacao.Codes.Wind.TowerWind.SquareFace);
        t.TowerEta = "0,5";
        t.CalculateTowerCommand.Execute(null);
        var (n, _, _) = mw.TowerFaces(Reacao.Codes.Wind.TowerWind.SquareFace, 0.5);
        Assert.Contains($"Face I: n = {(n[0] * 10).ToString("0.00", pt)} kN", t.TowerResult);
        Assert.Contains("Tabela 30", t.TowerResult);
    }

    // Teste de usuário novo: gerar o vento refaz as combinações da NBR 8681 no mesmo passo (antes ficavam sem vento).
    [Fact]
    public void Generating_wind_redoes_the_combinations_in_one_undo_step()
    {
        _s.Vm.Session.OpenJson(Shed());
        var g = _s.Vm.Session.Document.LoadCases[0].Key; // "G" do arquivo vem sem natureza; o usuário novo já tem a do Novo
        _s.Vm.Session.History.Execute(PropertyEdits.UpdateLoadCase(g, c => c with { Nature = Reacao.Core.Model.LoadNature.Permanent }));
        var before = _s.Vm.Session.Document;
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        w.V0 = "30";
        w.GenerateCommand.Execute(null);
        var d = _s.Vm.Session.Document;
        var wind = d.LoadCases.Where(c => c.Nature == Reacao.Core.Model.LoadNature.Wind).Select(c => c.Key).ToHashSet();
        Assert.NotEmpty(wind);
        Assert.Equal(wind, d.LoadGroups.Single(g => g.Name == Reacao.Editor.Editing.WindEdits.GroupName).CaseKeys.ToHashSet());
        Assert.Contains(d.Combinations, c => c.Terms.Any(t => wind.Contains(t.CaseKey)));
        Assert.Equal(Reacao.Editor.Editing.CombinationEdits.Nbr8681(d).Entries.Count, d.Combinations.Count(c => c.Kind != Reacao.Core.Model.CombinationKind.User));
        _s.Vm.Registry.Run("edit.undo");
        Assert.Same(before, _s.Vm.Session.Document);
    }

    // Formato 33: Cf de atrito (6.1.5) e excentricidade (6.1.4) escolhidos na tela, gravados e usados na geração.
    [Fact]
    public void Friction_and_eccentricity_are_saved_and_used()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        Assert.Equal(0.04, w.Friction!.Value);
        Assert.False(w.Eccentric);
        w.V0 = "30";
        w.Friction = w.Frictions.Single(f => f.Value == 0);
        w.GenerateCommand.Execute(null);
        Assert.Equal("", w.Error);
        var d = _s.Vm.Session.Document;
        Assert.Equal(0, d.Wind!.Friction);
        Assert.Equal(6, d.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2)).Loads.Count); // só as pressões
        var plain = d.LoadCases.Count(c => c.WindOrigin is not null);

        w.Eccentric = true;
        w.GenerateCommand.Execute(null);
        d = _s.Vm.Session.Document;
        Assert.True(d.Wind!.Eccentric);
        Assert.True(d.LoadCases.Count(c => c.WindOrigin is not null) > plain);

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d)));
        Assert.Equal(0, back.Wind!.Friction);
        Assert.True(back.Wind.Eccentric);
    }

    // Formato 36: abertura dominante (6.3.2.2) escolhida na tela entre os panos de parede, gravada e relida.
    [Fact]
    public void Dominant_opening_is_picked_among_the_wall_panels_and_saved()
    {
        _s.Vm.Session.OpenJson(Shed());
        Assert.True(_s.Vm.Registry.Run("loads.wind"));
        var w = _s.Vm.Wind!;
        var d = _s.Vm.Session.Document;
        var walls = d.LoadPanels.Values.Where(p => Reacao.Core.Model.Plate.IsVertical(p.Outline)).Select(p => (int?)p.Id).ToList();
        Assert.Equal([null, .. walls], w.OpeningPanels.Select(c => c.Value));
        Assert.False(w.HasOpening);
        w.V0 = "30";
        w.OpeningPanel = w.OpeningPanels[1];
        w.OpeningRatio = "";
        w.GenerateCommand.Execute(null);
        Assert.Equal(_s.L["wind.error.opening"], w.Error);

        w.OpeningRatio = "3";
        w.GenerateCommand.Execute(null);
        Assert.Equal("", w.Error);
        Assert.Equal(new Reacao.Core.Model.WindDominantOpening(walls[0]!.Value, 3), _s.Vm.Session.Document.Wind!.DominantOpening);
        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document)));
        Assert.Equal(3, back.Wind!.DominantOpening!.Ratio);

        // Sem abertura de novo: o campo volta a nulo.
        w.OpeningPanel = w.OpeningPanels[0];
        w.GenerateCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Wind!.DominantOpening);
    }

    [Fact]
    public void Model_without_panels_is_refused()
    {
        _s.Vm.Session.OpenJson(ModelFile.ToJson(new StructuralModel()));
        _s.Vm.Registry.Run("loads.wind");
        var w = _s.Vm.Wind!;
        Assert.False(w.HasPanels);
        w.V0 = "30";
        w.GenerateCommand.Execute(null);
        Assert.NotEmpty(w.Error);
        Assert.Null(_s.Vm.Session.Document.Wind);
    }
}

/// <summary>A tela do assistente de vento desenha os campos e a lista dos casos (captura com REACAO_SCREENSHOTS).</summary>
public class WindViewTests
{
    [AvaloniaFact]
    public void Wind_view_shows_fields_and_generated_cases()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new MainWindowViewModel(Localizer.Instance, new UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Application.Current!);
        var window = new MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        window.Show();
        vm.Session.OpenJson(WindAssistantTests.Shed());
        vm.Registry.Run("loads.wind");
        vm.Wind!.V0 = "30";
        vm.Wind.GenerateCommand.Execute(null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();

        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && window.CaptureRenderedFrame() is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "vento.png"), new PngBitmapEncoderOptions());
        }

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains("Velocidade básica V0 (m/s)", texts);
        Assert.Contains(texts, t => t.StartsWith("Vento 270° Cpi"));

        window.Close();
    }

}
