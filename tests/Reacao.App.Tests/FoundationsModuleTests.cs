using Reacao.App.Modules.Fundacoes;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// ADR 0131, parte 1: janela de Fundações com a sapata isolada rígida; os números são os de SpreadFooting
// (conferidos em SpreadFootingTests da frente Concreto), aqui só a ligação da tela com eles.
public sealed class FoundationsModuleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    private FoundationsViewModel Open(Action<StructuralModel>? setup = null)
    {
        var m = new StructuralModel();
        var steel = new Material("S", 200e6, 0.3, 78.5);
        var n1 = m.AddNode(1, 0, 0, 0);
        var n2 = m.AddNode(2, 0, 0, 3);
        var n3 = m.AddNode(3, 5, 0, 3);
        var n4 = m.AddNode(4, 5, 0, 0);
        var s = new Section("P", 0.01, 1e-4, 1e-4, 1e-6);
        m.AddMember(new Member(1, n1, n2, s, steel));
        m.AddMember(new Member(2, n2, n3, s, steel));
        m.AddMember(new Member(3, n3, n4, s, steel));
        m.AddSupport(new Support(n1, [true, true, true, true, true, true]));
        m.AddSupport(new Support(n4, [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -40));
        m.AddLoadCase(q);
        m.AddCombination("ELS", (q, 1.0));
        m.AddCombination("ELU", (q, 1.4));
        setup?.Invoke(m);
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        return _s.Vm.Foundations!;
    }

    /// <summary>Bloco com a sondagem digitada: a menor carga dos dois métodos vai para o campo, a fundação gravada a traz de volta e a linha errada é apontada.</summary>
    [Fact]
    public void Pile_cap_takes_its_allowable_load_from_the_typed_boring()
    {
        var f = Open();
        _s.Vm.RunAnalysisNow();
        f.Kind = f.Kinds.First(k => k.Value == FoundationKind.PileCap);
        (f.Piles, f.Spacing, f.PileDiameter, f.A, f.B, f.H, f.FillHeight) = ("2", "1,2", "0,4", "2", "0,8", "0,6", "0,4");
        f.PileType = f.PileTypes.First(t => t.Value == PileType.ContinuousAuger);
        f.PileLength = "10";
        f.PileSpt = string.Join("\n", Enumerable.Repeat("12 Areia siltosa", 12)) + "\n15 barro";
        f.CheckCommand.Execute(null);
        Assert.Contains("linha 13", f.Error);
        // Linha vazia no meio deslocaria a profundidade das de baixo; no fim, não conta.
        f.PileSpt = "12 Areia siltosa\n\n" + string.Join("\n", Enumerable.Repeat("12 Areia siltosa", 12));
        f.CheckCommand.Execute(null);
        Assert.Contains("linha 2", f.Error);
        f.PileSpt = string.Join("\n", Enumerable.Repeat("12 Areia siltosa", 13)) + "\n\n";
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.Contains("Aoki-Velloso", f.PileSoilText);
        f.UseSoilCapacityCommand.Execute(null);
        Assert.Contains(f.Checks, c => c.Item.StartsWith("Carga admissível da estaca", StringComparison.Ordinal) && c.Ok);
        f.SaveCommand.Execute(null);
        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((13, 10.0), (saved.Pile!.Spt.Count, saved.Pile.Length));
        (f.SelectedSaved, f.PileSpt) = (null, "");
        f.SelectedSaved = f.Saved[0];
        Assert.StartsWith("12 areia siltosa\n", f.PileSpt);
    }

    /// <summary>
    /// Divisa pequena demais no nó 1: "Otimizar as sapatas" traz a sapata, a viga alavanca e as barras; gravadas, a verificação atende, o
    /// memorial leva a viga na figura e na lista de ferros, e o pacote do Revit segue sem ela.
    /// </summary>
    [Fact]
    public void Edge_footing_is_sized_with_its_strap_beam_and_goes_to_the_memorial()
    {
        var f = Open();
        _s.Vm.RunAnalysisNow();
        f.Kind = f.Kinds[2];
        (f.Node2, f.A, f.B, f.H, f.Ap, f.Bp, f.Gap, f.LeverBw, f.LeverH) = ("4", "1", "1", "0,4", "0,3", "0,3", "0", "", "");
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        f.ResizeCommand.Execute(null);
        var row = Assert.Single(f.Resizes);
        Assert.True(row.Ok, row.Text);
        Assert.Contains("viga", row.Text);
        f.ApplyResizeCommand.Execute(null);

        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal(saved.A / 2 - 0.15, saved.OffsetX, 6);
        Assert.NotNull(saved.LeverBeam);
        Assert.Equal(saved.LeverBeam!.Height, double.Parse(f.LeverH, _s.L.Culture), 9);
        Assert.NotNull(f.Detail!.Lever);
        Assert.Equal(f.Detail.Marks.Keys.ToHashSet(), f.Detail.Labels.Keys.ToHashSet()); // toda posição tem chamada no desenho
        Assert.All(f.Detail.Labels, x => Assert.Matches($@"^N{f.Detail.Marks[x.Key]} \d+ φ .* C = \d+ cm", x.Value));
        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var bars = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, saved.Id)!.Bars;
        Assert.Superset(new HashSet<string> { "F1.AS", "F1.AI", "F1.AE1", "F1.AE2" }, bars.Select(b => b.Mark).ToHashSet());
        // As barras de cima vão da divisa ao eixo do nó 4 (o pilar de lá não tem fundação) e os estribos ficam dentro da seção.
        var top = bars.First(b => b.Mark == "F1.AS");
        Assert.InRange(top.Points[2].X, 4.9, 5.0);
        Assert.InRange(top.Points[1].X, -0.15, -0.09);
        Assert.All(bars.Where(b => b.Kind == Reacao.Codes.Concrete.RebarKind.Stirrup), b => Assert.All(b.Points, p => Assert.True(Math.Abs(p.Y) < saved.LeverBeam.Width / 2)));

        var memorial = Reacao.Editor.Reports.ProjectMemorial.Build(model, _s.Vm.LastResults!, Reacao.Codes.Memorial.ApostilaLevel.Technical).ToHtml();
        Assert.Contains("F1.AS", memorial);
        Assert.Contains("Viga alavanca: sapata", memorial);
        var package = Reacao.Editor.Results.RevitRebars.AddTo(Reacao.Interop.Revit.RevitExchange.Export(model).Package, model, null);
        Assert.DoesNotContain(package.Slabs.SelectMany(x => x.Rebars ?? []), r => r.Mark.Contains(".A", StringComparison.Ordinal));

        f.ResizeCommand.Execute(null); // já é a mais econômica
        Assert.Empty(f.Resizes);
    }

    [Fact]
    public void Combined_footing_gets_its_top_bars_and_stirrups_in_the_window_the_list_and_the_memorial()
    {
        var f = Open();
        _s.Vm.RunAnalysisNow();
        f.Kind = f.Kinds.Single(k => k.Value == FoundationKind.CombinedFooting);
        (f.Node, f.Node2, f.Span, f.A, f.B, f.H, f.Ap, f.Bp) = ("1", "4", "5,0", "6,0", "1,2", "0,6", "0,3", "0,3");
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        f.SuggestBarsCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.Equal(["a", "b", "estribo", "superior"], f.Bars.Select(b => b.Position).Order());
        Assert.All(f.Bars, b => Assert.True(b.Ok && b.Required > 0, b.Position));
        f.CheckCommand.Execute(null);
        Assert.Contains(f.Checks, c => c.Item == "Sapata associada: barras de cima e estribos gravados" && c.Ok);
        Assert.True(f.Detail!.Lever!.Combined);
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);

        var model = Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
        var bars = Reacao.Codes.Concrete.ConcreteMemberDesigner.FoundationRebars(model, 1)!;
        var list = Reacao.Codes.Concrete.ConcreteMemberDesigner.ScheduleOf(bars).Select(m => m.Mark).ToList();
        Assert.Superset(new HashSet<string> { "F1.1", "F1.2", "F1.3", "F1.4" }, list.ToHashSet());
        var memorial = Reacao.Editor.Reports.ProjectMemorial.Build(model, _s.Vm.LastResults!, Reacao.Codes.Memorial.ApostilaLevel.Technical).ToHtml();
        Assert.Contains("F1.4", memorial);
        // Estribo com os quatro lados e os dois ganchos, no comprimento da lista de ferros.
        var hoop = bars.Bars.First(b => b.Mark == "F1.4");
        var around = 2 * ((hoop.Points[1] - hoop.Points[0]).Length + (hoop.Points[2] - hoop.Points[1]).Length) + 2 * hoop.HookLength;
        Assert.Matches($"F1\\.4</td>\\s*<td[^>]*>[^<]*</td>\\s*<td[^>]*>[^<]*</td>\\s*<td[^>]*>{around.ToString("0.##", _s.L.Culture)}<", memorial);
        Assert.Contains("ao longo dos pilares: 6,00 m", memorial);
        var package = Reacao.Editor.Results.RevitRebars.AddTo(Reacao.Interop.Revit.RevitExchange.Export(model).Package, model, null);
        Assert.Contains(package.Slabs.SelectMany(x => x.Rebars ?? []), r => r.Mark == "F1.4");
    }

    [Fact]
    public void Combined_footing_recorded_along_b_keeps_its_place_when_saved_in_the_window()
    {
        Open();
        // Pilares ao longo de X (nós 1 e 4) e a sapata girada de 90°: o lado comprido é o b.
        var turned = new Foundation(1, FoundationKind.CombinedFooting, [new(1, 0.2, 0.3), new(4, 0.2, 0.3)], 1.2, 6, 0.6, 0.05, 25_000)
        { SoilPressure = 300, OffsetX = 2.5, Rotation = Math.PI / 2, Bars = [new("a", 0.010, 31, 0.19), new("b", 0.0125, 9, 0.13)] };
        _s.Vm.Session.OpenJson(Reacao.Core.IO.ModelFile.ToJson(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document with { Foundations = [turned] })));
        _s.Vm.RunAnalysisNow();
        _s.Vm.Interaction.Selection = Reacao.Editor.Editing.SelectionSet.Empty with { Nodes = [1] };
        Assert.True(_s.Vm.Registry.Run("model.foundations"));
        var f = _s.Vm.Foundations!;
        f.SelectedSaved = f.Saved.Single(x => x.Value.Id == 1);
        Assert.Equal(("6", "1,2", "0,3", "0,2"), (f.A, f.B, f.Ap, f.Bp));
        Assert.Equal(["9", "31"], f.Bars.Where(b => b.Position is "a" or "b").OrderBy(b => b.Position).Select(b => b.Count));
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        f.SaveCommand.Execute(null);
        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((6.0, 1.2, 0.0), (saved.A, saved.B, saved.Rotation));
    }

    [Fact]
    public void Brings_the_node_reactions_and_checks_through_the_concrete_facade()
    {
        var f = Open();
        Assert.Equal("1", f.Node);
        f.FromModelCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noResults"], f.Error);

        _s.Vm.RunAnalysisNow();
        f.FromModelCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.Equal(new[] { ("ELS", false), ("ELU", true) }, f.Loads.Select(l => (l.Name, l.Ultimate)));
        Assert.Equal(40 * 5 / 2.0, double.Parse(f.Loads[0].N, _s.L.Culture), 1); // pórtico simétrico: metade em cada pilar
        // Reação do pilar engastado: o pilar empurra a base para dentro do pórtico (+x) e a gira; a ação é o oposto da reação.
        var r = _s.Vm.LastResults.States.Single(x => x.Name == "ELS").State!.Reaction(1);
        Assert.Equal((-r.Fx).ToString("0.0", _s.L.Culture), f.Loads[0].Ha);
        Assert.Equal((-r.My).ToString("0.0", _s.L.Culture), f.Loads[0].Ma);

        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        var loads = f.Loads.Select(l => new FoundationLoad(l.Name, l.Ultimate, P(l.N), P(l.Ma), P(l.Mb), P(l.Ha), P(l.Hb))).ToList();
        var direct = FoundationDesigner.Footing(1, new FootingData(2.0, 1.6, 0.6, 0.4, 0.2, 0.05, 25, 300), loads);
        Assert.Equal(direct.Checks.Select(c => (c.Title, c.Combination, c.Utilization.ToString("0.00", _s.L.Culture))),
            f.Checks.Where(c => c.Item is not (Cover or MinSide)).Select(c => (c.Item, c.Combination, c.Utilization)));
        Assert.Equal(direct.Checks[0].Trail.ToText(), f.SelectedCheck!.Trail);
        Assert.Equal(_s.L["foundations.ok"], f.Summary);

        // Bloco de 4 estacas com o mesmo carregamento.
        f.Kind = f.Kinds[1];
        Assert.True(f.IsPileCap);
        f.CheckCommand.Execute(null);
        var radius = 1.2 / (2 * Math.Sin(Math.PI / 4));
        var cap = FoundationDesigner.PileCapCheck(1, new PileCapData(4, radius, Math.PI / 4, 0.6, 0.4, 0.2, 0.4, 600, 0.05, 25), loads);
        Assert.Equal(cap.Checks.Select(c => c.Title), f.Checks.Where(c => c.Item is not (Cover or MinSide)).Select(c => c.Item));
        // A janela não pede a altura do aterro: a pendência de aterro não informado vem junto.
        Assert.Equal(cap.Notes.Select(n => n.Message), f.Notes.Where(n => !n.StartsWith("Altura do aterro", StringComparison.Ordinal)));
    }

    [Fact]
    public void Fill_and_base_friction_reach_the_check_and_the_file()
    {
        var f = Open();
        _s.Vm.RunAnalysisNow();
        f.FromModelCommand.Execute(null);
        var loads = f.Loads.Select(l => new FoundationLoad(l.Name, l.Ultimate, P(l.N), P(l.Ma), P(l.Mb), P(l.Ha), P(l.Hb))).ToList();

        f.SoilFriction = "1,5"; // μ = tg δ acima de 1 é recusado
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.number"], f.Error);

        f.FillHeight = "0,8";
        f.SoilFriction = "0,3";
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        // Peso: sapata 2,0 × 1,6 × 0,6 a 25 kN/m³ e aterro 0,8 m a 18 kN/m³ fora do pilar 0,4 × 0,2 (FoundationDesigner.WeightOf).
        var weight = 25 * 2.0 * 1.6 * 0.6 + 18 * 0.8 * (2.0 * 1.6 - 0.4 * 0.2);
        var direct = FoundationDesigner.Footing(1, new FootingData(2.0, 1.6, 0.6, 0.4, 0.2, 0.05, 25, 300) { Weight = weight, SoilFriction = 0.3 }, loads);
        Assert.Equal(direct.Checks.Select(c => (c.Title, c.Combination, c.Utilization.ToString("0.00", _s.L.Culture))),
            f.Checks.Where(c => c.Item is not (Cover or MinSide)).Select(c => (c.Item, c.Combination, c.Utilization)));
        var without = FoundationDesigner.Footing(1, new FootingData(2.0, 1.6, 0.6, 0.4, 0.2, 0.05, 25, 300) { Weight = weight }, loads);
        Assert.True(direct.Checks.Count > without.Checks.Count); // o deslizamento só entra com μ

        f.SaveCommand.Execute(null);
        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((0.8, (double?)null, 0.3), (saved.FillHeight!.Value, saved.FillUnitWeight, saved.SoilFriction!.Value));
    }

    private double P(string s) => double.Parse(s, _s.L.Culture);

    // Cobrimento contra a Tabela 7.2 da NBR 6118 (contato com o solo): vem do FoundationDesigner.Check, não da fachada da sapata.
    private const string Cover = "Cobrimento em contato com o solo";

    // Lado mínimo de 60 cm (NBR 6122:2019, 7.7.1): também do FoundationDesigner.Check.
    private const string MinSide = "Dimensão mínima em planta";

    [Fact]
    public void Cover_check_uses_the_exposure_class_of_the_model()
    {
        // Antes a janela verificava sempre com a CAA II; o cálculo do projeto usava a do critério de concreto.
        var f = Open(m => m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign())
        {
            Options = new Dictionary<string, string> { [Reacao.Codes.Concrete.ConcreteCriteriaKeys.Exposure] = "4" },
        }));
        _s.Vm.RunAnalysisNow();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        var need = Reacao.Codes.Concrete.Nbr6118.NominalCover(Reacao.Codes.Concrete.ConcreteKind.Reinforced, Reacao.Codes.Concrete.CoverElement.SoilContact,
            Reacao.Codes.Concrete.ExposureClass.IV, false);
        var row = Assert.Single(f.Checks, c => c.Item == Cover);
        Assert.Equal((need / 0.05).ToString("0.00", _s.L.Culture), row.Utilization);
        var caa2 = Reacao.Codes.Concrete.Nbr6118.NominalCover(Reacao.Codes.Concrete.ConcreteKind.Reinforced, Reacao.Codes.Concrete.CoverElement.SoilContact,
            Reacao.Codes.Concrete.ExposureClass.II, false);
        Assert.True(need > caa2); // a CAA IV pede mais que a II, então o número da linha mudou

        // Abaixo do mínimo, a nota diz quanto pôr no campo, não só que falta.
        f.Cover = (need - 0.01).ToString(_s.L.Culture);
        f.CheckCommand.Execute(null);
        Assert.False(Assert.Single(f.Checks, c => c.Item == Cover).Ok);
        Assert.Contains(_s.L.Format("foundations.cover.fix", 4, need.ToString("0.###", _s.L.Culture)), f.Notes);
    }

    [Fact]
    public void Typed_loads_flag_soil_overload_flexible_footing_and_bad_input()
    {
        var f = Open();
        f.AddLoadCommand.Execute(null);
        f.Loads[0].N = "2000";
        f.CheckCommand.Execute(null);
        Assert.False(Assert.Single(f.Checks, c => c.Item is not (Cover or MinSide)).Ok); // 625 kPa contra 300
        Assert.Contains(f.Notes, n => n.StartsWith("Sem combinação última", StringComparison.Ordinal));

        f.H = "0,3"; // (2,0 − 0,4)/3 = 0,53 > 0,3
        f.CheckCommand.Execute(null);
        Assert.Contains(f.Notes, n => n.StartsWith("Sapata flexível", StringComparison.Ordinal));

        f.A = "x";
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.number"], f.Error);
        Assert.Empty(f.Checks);

        f.A = "2,0";
        f.RemoveLoadCommand.Execute(f.Loads[0]);
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noLoads"], f.Error);
    }

    // Números de AssociatedFootings (conferidos em AssociatedFootingsTests da frente Concreto); aqui só a ligação da tela.
    [Fact]
    public async Task Combined_footing_takes_the_second_column_moments_from_the_analysis()
    {
        var f = Open();
        f.Kind = f.Kinds.Single(k => k.Value == FoundationKind.CombinedFooting);
        (f.Node, f.Node2, f.Span, f.A, f.B, f.Ap, f.Soil, f.N2) = ("1", "4", "5,0", "6,0", "2,0", "0,3", "300", "100");

        // Sem cálculo (linhas digitadas), o pilar 2 entra só com o N2, e a nota diz isso.
        f.AddLoadCommand.Execute(null);
        f.Loads[0].N = "100";
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.Contains(_s.L["foundations.note.secondOnlyN"], f.Notes);

        // Vento no topo do pórtico: os dois pés têm momento do mesmo lado, que se soma no solo da associada.
        var d = _s.Vm.Session.Document;
        _s.Vm.Session.History.Execute(LoadEdits.AddNodal(d.LoadCases[0].Key, [2], 30, 0, 0));
        await _s.Vm.RunAnalysisAsync();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.DoesNotContain(_s.L["foundations.note.secondOnlyN"], f.Notes);
        var soil = Assert.Single(f.Checks, c => c.Item == "Tensão no solo da sapata associada");

        // A janela dá o mesmo que a verificação da fundação gravada, que lê as reações dos dois nós por combinação.
        f.SaveCommand.Execute(null);
        var saved = Reacao.Editor.Results.FoundationChecks.Run(_s.Vm.Session.BuildModel(), _s.Vm.LastResults).Single();
        var truth = saved.Result.Checks.Single(c => c.Title == "Tensão no solo da sapata associada");
        Assert.Equal(truth.Utilization.ToString("0.00", _s.L.Culture), soil.Utilization);
    }

    [Fact]
    public void Edge_and_combined_footings_are_sized_with_the_largest_service_load()
    {
        var f = Open();
        f.AddLoadCommand.Execute(null);
        f.AddLoadCommand.Execute(null);
        f.Loads[0].N = "600";
        f.Loads[1].N = "900";
        f.Loads[1].Ultimate = true; // a linha última não entra no pré-dimensionamento

        f.Kind = f.Kinds[2];
        Assert.True(f.IsEdge && f.IsPair && !f.IsCentered);
        f.A = "1,6";
        f.Ap = "0,3";
        f.Gap = "0,05";
        f.Span = "4,0";
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        var e = AssociatedFootings.Edge(600, 4.0, 1.6, 0.3, 0.05, 300);
        Assert.Equal(e.Width.ToString("0.00", _s.L.Culture) + " m", f.Checks[0].Utilization);
        Assert.Equal(e.BeamMoment.ToString("0.00", _s.L.Culture) + " kN·m", f.Checks[4].Utilization);
        Assert.All(f.Checks, c => Assert.Equal(f.Loads[0].Name, c.Combination));

        // Com o nó do pilar interno, a sapata montada vai a FoundationDesigner.Check: b adotada (arredondada) ≥ necessária.
        f.Node2 = "4";
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);
        var solo = Assert.Single(f.Checks, x => x.Item == "Tensão no solo da sapata de divisa");
        Assert.True(solo.Ok);

        // Viga alavanca com a seção dos campos, verificada no núcleo; sem barras, a pendência fica. Com 25 × 60 não atende.
        bool Beam() => Assert.Single(f.Checks, x => x.Item == "Viga alavanca: flexão e bielas").Ok;
        Assert.False(Beam());
        f.SuggestBarsCommand.Execute(null);
        Assert.Equal(_s.L["foundations.lever.noBars"], f.Error);
        (f.LeverBw, f.LeverH) = ("0,40", "1,00");
        f.CheckCommand.Execute(null);
        Assert.True(Beam());
        f.SuggestBarsCommand.Execute(null);
        Assert.Equal("", f.Error);
        f.CheckCommand.Execute(null);
        Assert.True(Assert.Single(f.Checks, x => x.Item == "Viga alavanca: barras gravadas").Ok);
        Assert.Equal(6, f.Bars.Count(b => b.Position.StartsWith("viga ", StringComparison.Ordinal)));
        Assert.DoesNotContain(f.Notes, n => n.StartsWith("Viga alavanca", StringComparison.Ordinal));
        f.LeverH = "";
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.lever.error"], f.Error);
        (f.LeverBw, f.LeverH) = ("0,25", "0,60");
        f.Node2 = "";

        f.Kind = f.Kinds[3];
        f.N2 = "800";
        f.A = "5,0";
        f.CheckCommand.Execute(null);
        var c = AssociatedFootings.Combined(600, 0, 800, 4.0, 5.0, 300);
        Assert.Equal(c.Width.ToString("0.00", _s.L.Culture) + " m", f.Checks[1].Utilization);
        Assert.Equal(c.MaxNegative.ToString("0.00", _s.L.Culture) + " kN·m", f.Checks[4].Utilization);

        f.A = "3,0"; // não alcança os dois pilares
        f.CheckCommand.Execute(null);
        Assert.NotEqual("", f.Error);

        f.Loads.RemoveAt(0);
        f.CheckCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.noService"], f.Error);
    }

    [Fact]
    public void Combined_footing_takes_the_second_column_from_the_model()
    {
        var f = Open();
        f.Kind = f.Kinds[3];
        _s.Vm.RunAnalysisNow();
        f.Node2 = "4";
        f.FromModelCommand.Execute(null);
        Assert.Equal(100, double.Parse(f.N2, _s.L.Culture), 1); // ELS: metade de 40 × 5
    }

    // Parte 3b: gravar no arquivo (formato 24, ADR 0248), ligada aos nós dos pilares, com desfazer.
    [Fact]
    public void Adopted_bars_follow_the_required_area_and_go_to_the_file()
    {
        var f = Open();
        _s.Vm.RunAnalysisNow();
        f.FromModelCommand.Execute(null);
        f.CheckCommand.Execute(null);
        Assert.Equal("", f.Error);

        // As necessária de cada direção = a maior dos símbolos As,a / As,b das trilhas da fachada (cm²).
        var loads = f.Loads.Select(l => new FoundationLoad(l.Name, l.Ultimate, P(l.N), P(l.Ma), P(l.Mb), P(l.Ha), P(l.Hb))).ToList();
        var direct = FoundationDesigner.Footing(1, new FootingData(2.0, 1.6, 0.6, 0.4, 0.2, 0.05, 25, 300), loads);
        double Max(string name) => direct.Checks.SelectMany(c => c.Trail.All()).SelectMany(t => t.Symbols).Where(x => x.Name == name).Max(x => x.Value);
        Assert.Equal(new[] { "a", "b" }, f.Bars.Select(b => b.Position).Order());
        Assert.Equal(Max("As,a"), f.Bars.Single(b => b.Position == "a").Required!.Value, 9);
        Assert.Equal(Max("As,b"), f.Bars.Single(b => b.Position == "b").Required!.Value, 9);

        f.SuggestBarsCommand.Execute(null);
        Assert.Equal("", f.Error);
        Assert.All(f.Bars, b => Assert.True(b.Ok && b.Area >= b.Required));

        var a = f.Bars.Single(b => b.Position == "a");
        a.Count = "1";
        a.Diameter = "6,3";
        Assert.False(a.Ok); // menos que a necessária
        a.Diameter = "16";
        a.Count = "10";
        a.Spacing = "150";
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        var bars = _s.Vm.Session.Document.Foundations.Single().Bars!;
        Assert.Equal(("a", 0.016, 10, 0.15), (bars[0].Position, bars[0].Diameter, bars[0].Count, bars[0].Spacing!.Value));

        // Outro nó começa sem barras; voltar ao nó 1 relê as gravadas.
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [4] };
        Assert.Empty(f.Bars);
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };
        Assert.Equal("10", f.Bars.Single(b => b.Position == "a").Count);

        f.Bars[0].Count = "x";
        f.SaveCommand.Execute(null);
        Assert.Equal(_s.L.Format("foundations.error.bars", f.Bars[0].Position), f.Error);
    }

    [Fact]
    public void Sloped_footing_is_edited_in_the_window()
    {
        var f = Open();
        f.SaveCommand.Execute(null);
        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        _s.Vm.Session.History.Execute(FoundationEdits.Set(saved with { EdgeHeight = 0.25, TopMargin = 0.05 }));
        _s.Vm.Interaction.Selection = SelectionSet.Empty;
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };

        f.A = "2,2";
        f.SaveCommand.Execute(null);
        var edited = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((2.2, (double?)0.25, (double?)0.05), (edited.A, edited.EdgeHeight, edited.TopMargin));

        Assert.Equal(("0,25", "0,05"), (f.EdgeHeight, f.TopMargin)); // a rampa aparece na janela (26/12)

        // h abaixo de h0 não cabe: a janela diz por quê; limpar h0 e a folga grava com altura constante.
        f.H = "0,2";
        f.SaveCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.sloped"], f.Error);
        (f.EdgeHeight, f.TopMargin) = ("", "");
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        edited = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((0.2, (double?)null), (edited.H, edited.EdgeHeight));

        // E a rampa nova se lança pela janela, sem passar pelo arquivo.
        (f.H, f.EdgeHeight, f.TopMargin) = ("0,6", "0,3", "0,05");
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        edited = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal(((double?)0.3, (double?)0.05, true), (edited.EdgeHeight, edited.TopMargin, edited.IsSloped));
    }

    [Fact]
    public void Saves_foundations_in_the_file_and_reopens_them_by_node()
    {
        var f = Open();
        f.SaveCommand.Execute(null);
        Assert.Equal("", f.Error);
        var saved = Assert.Single(_s.Vm.Session.Document.Foundations);
        Assert.Equal((Reacao.Core.Model.FoundationKind.Footing, 1, 2.0, 1.6, 25000.0, 300.0),
            (saved.Kind, saved.Columns[0].Node, saved.A, saved.B, saved.Fck, saved.SoilPressure!.Value));
        Assert.Equal(saved.Id, f.SelectedSaved!.Value.Id);

        // Bloco de 4 estacas no nó 4: estacas no quadrado de lado igual ao espaçamento.
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [4] };
        Assert.Null(f.SelectedSaved);
        Assert.Equal("4", f.Node);
        f.Kind = f.Kinds[1];
        f.SaveCommand.Execute(null);
        var cap = _s.Vm.Session.Document.Foundations.Single(x => x.Columns[0].Node == 4);
        Assert.Equal(4, cap.Piles!.Count);
        Assert.All(cap.Piles, p => Assert.Equal(0.6, Math.Abs(p.X), 9));

        // Selecionar o nó 1 de novo abre a sapata gravada; a de divisa troca a mesma fundação.
        _s.Vm.Interaction.Selection = SelectionSet.Empty with { Nodes = [1] };
        Assert.Equal(saved.Id, f.SelectedSaved!.Value.Id);
        Assert.True(f.IsFooting);
        f.Kind = f.Kinds[2];
        f.Node2 = "4";
        f.A = "1,6";
        f.Ap = "0,3";
        f.Gap = "0,05";
        f.SaveCommand.Execute(null);
        var edge = _s.Vm.Session.Document.Foundations.Single(x => x.Id == saved.Id);
        Assert.Equal((Reacao.Core.Model.FoundationKind.EdgeFooting, 4), (edge.Kind, edge.LeverNode!.Value));
        Assert.Equal(1.6 / 2 - 0.05 - 0.3 / 2, edge.OffsetX, 9); // e na direção do nó 4 (+X)
        Assert.Equal(0, edge.Rotation, 9);
        Assert.Equal(2, _s.Vm.Session.Document.Foundations.Count);

        f.Node2 = "1";
        f.SaveCommand.Execute(null);
        Assert.Equal(_s.L["foundations.error.node2"], f.Error);

        f.DeleteSavedCommand.Execute(null);
        Assert.Single(_s.Vm.Session.Document.Foundations);
        _s.Vm.Session.History.Undo();
        Assert.Equal(2, _s.Vm.Session.Document.Foundations.Count);
    }
}

public class FoundationsWindowTests
{
    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Module_opens_in_its_own_window()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reacao-ui-" + Guid.NewGuid().ToString("N"));
        var vm = new ViewModels.MainWindowViewModel(Localization.Localizer.Instance,
            new Settings.UserSettingsStore(Path.Combine(dir, "settings.json")), (App)Avalonia.Application.Current!);
        var main = new Views.MainWindow { DataContext = vm, Width = 1600, Height = 940 };
        main.Show();
        vm.Registry.Run("model.foundations");
        vm.Foundations!.AddLoadCommand.Execute(null);
        vm.Foundations.Loads[0].N = "900";
        vm.Foundations.CheckCommand.Execute(null);
        vm.Registry.Run("model.foundations"); // a mesma janela
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var module = main.OwnedWindows.Single();
        Assert.Equal("Fundações", module.Title);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots) && Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(module) is { } frame)
        {
            Directory.CreateDirectory(shots);
            frame.Save(Path.Combine(shots, "fundacoes.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        module.Close();
        main.Close();
    }
}
