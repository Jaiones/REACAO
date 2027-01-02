using Reacao.App.Modules.Concreto;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

// Janela do módulo Concreto (itens 5 e 6 do João): configurações gravadas nos critérios de concreto e aba Elemento
// com armaduras editáveis. Viga biapoiada 20 × 50 de 6 m com 20 kN/m: Md = qL²/8 = 90 kN·m
// (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3).
public sealed class ConcreteModuleTests : IDisposable
{
    private readonly Shell _s = new();

    public void Dispose() => _s.Dispose();

    internal static string Model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.20, 0.50).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, false, false]));
        m.AddSupport(new Support(m.GetNode(2), [false, true, true, true, false, false]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(1), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        return ModelFile.ToJson(m);
    }

    [Fact]
    public void Commands_are_registered()
    {
        Assert.True(_s.Vm.Registry.TryGet("criteria.concrete", out _));
        Assert.True(_s.Vm.Registry.TryGet("design.concreteElement", out _));
    }

    [Fact]
    public void Choosing_a_member_with_the_window_details_it_off_screen_and_shows_it_after()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteModule();
        var vm = _s.Vm.ConcreteModule!;
        var queued = new List<(Action Work, Action Then)>();
        vm.RunInBackground = (work, then) => queued.Add((work, then));
        var item = vm.Members.Single();
        vm.SelectedMember = null;
        vm.SelectedMember = item;

        // A tela não espera pela conta: fica o aviso e nada da peça anterior.
        Assert.Single(queued);
        Assert.Equal(_s.L["concreteModule.working"], vm.WorkingText);
        Assert.Empty(vm.Bars);
        queued[0].Work();
        queued[0].Then();
        Assert.Equal("", vm.WorkingText);
        Assert.NotEmpty(vm.Bars);

        // Um clique mais novo vence o anterior, que termina sem mexer na tela.
        vm.SelectedMember = null;
        vm.SelectedMember = item;
        vm.SelectedMember = null;
        vm.SelectedMember = item;
        queued[1].Then();
        Assert.Equal(_s.L["concreteModule.working"], vm.WorkingText);
        queued[2].Then();
        Assert.NotEmpty(vm.Bars);
    }

    [Fact]
    public void The_first_opening_already_details_off_screen()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        var queued = new List<(Action Work, Action Then)>();
        _s.Vm.RunInBackground = (work, then) => queued.Add((work, then));
        _s.Vm.OpenConcreteModule();

        // Antes ia à conta na hora, antes de a janela existir: 7 s no Superleste e 97 s no Beachlife com a tela parada.
        Assert.Single(queued);
        Assert.Equal(_s.L["concreteModule.working"], _s.Vm.ConcreteModule!.WorkingText);
        queued[0].Work();
        queued[0].Then();
        Assert.NotEmpty(_s.Vm.ConcreteModule.Bars);
    }

    [Fact]
    public void Element_tab_details_beam_and_accepts_edited_bars()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;

        Assert.True(vm.IsBeam);
        Assert.NotNull(vm.Detail);
        Assert.NotEmpty(vm.Bars);
        Assert.Contains(vm.Checks, c => c.Title.Length > 0);
        var auto = vm.Detail!.Bottom;

        vm.BottomCount = "2";
        vm.BottomDiameter = "8";
        vm.ApplyBarsCommand.Execute(null);

        // 2 φ8 (1,0 cm²) não cobre os 90 kN·m: a verificação da armadura inferior falha.
        Assert.Equal(new AdoptedBars(2, 0.008), vm.Detail!.Bottom);
        Assert.Contains(vm.Checks, c => !c.Ok);
        // Gravada no documento (formato 26) e de volta ao abrir o arquivo.
        var saved = ReinforcementEdits.Of(_s.Vm.Session.Document, 1);
        Assert.Equal(new BarSet(2, 0.008), saved!.Bottom);
        Assert.Null(saved.Stirrups);                 // estribo não editado segue automático, com as faixas do cortante
        Assert.NotEmpty(vm.BeamRun!.Stirrups);
        vm.StirrupSpacing = "7";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(0.07, ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Stirrups!.Spacing, 9);
        Assert.Contains(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document))).Reinforcements, r => r.Member == 1);

        vm.AutoBarsCommand.Execute(null);
        Assert.Equal(auto, vm.Detail!.Bottom);
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1));
    }

    [Fact]
    public void Composite_column_bars_are_edited_and_checked()
    {
        Assert.True(Reacao.Catalogs.Profiles.ConcreteSections.TryParse("U 20x220 mesa 220x20", out var u));
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), u!.ToCoreSection(), Concrete.FromFck(30).ToCoreMaterial())
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(2), Fz: -1000));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;
        var (auto, mass) = (vm.BottomCount, vm.TotalText);
        Assert.NotEmpty(vm.Checks);
        Assert.All(vm.Checks, c => Assert.True(c.Ok, c.Title));

        // Gravadas, são as da conta e da lista de ferros; a tela mostra as que cabem na distribuição.
        vm.BottomCount = "61";
        vm.BottomDiameter = "16";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(new BarSet(61, 0.016), ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Longitudinal);
        Assert.True(int.Parse(vm.BottomCount) >= 61);
        Assert.Contains("61", vm.ElementMessage);
        Assert.Equal("16", vm.BottomDiameter);
        Assert.NotEqual(mass, vm.TotalText);
        vm.StirrupSpacing = "25";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Contains(vm.Checks, c => !c.Ok);

        vm.AutoBarsCommand.Execute(null);
        Assert.Equal((auto, mass), (vm.BottomCount, vm.TotalText));
    }

    [Fact]
    public void Column_bars_are_edited_and_checked()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(2), new RectangleSection(0.25, 0.25).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(2), Fz: -100));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(1);
        var vm = _s.Vm.ConcreteModule!;

        Assert.False(vm.IsBeam);
        Assert.Equal("4", vm.BottomCount);
        Assert.Contains(vm.Checks, c => c.Item == "18.4.3");

        vm.BottomCount = "5";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1));   // ímpar não entra

        vm.BottomCount = "4";
        vm.BottomDiameter = "12,5";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(new BarSet(4, 0.0125), ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Longitudinal);

        // O estribo que a pessoa não editou acompanha a longitudinal: 12φ de 18.4.3 dá 15 cm com φ 12,5 e 12 cm com φ 10.
        Assert.Equal("15", vm.StirrupSpacing);
        vm.BottomDiameter = "10";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal("12", vm.StirrupSpacing);
        Assert.All(vm.Checks.Where(c => c.Item == "18.4.3"), c => Assert.True(c.Ok));
        // Digitado, vale como está, também o que reprova; gravado e não editado, volta à automática em vez de reprovar.
        vm.StirrupSpacing = "15";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(0.15, ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Stirrups!.Spacing, 9);
        Assert.Contains(vm.Checks, c => c.Item == "18.4.3" && !c.Ok);
        vm.ApplyBarsCommand.Execute(null);
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Stirrups);
        vm.StirrupSpacing = "10";
        vm.ApplyBarsCommand.Execute(null);
        vm.BottomDiameter = "12.5";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(0.10, ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Stirrups!.Spacing, 9);
        Assert.Equal((0.25, 0.25), (vm.ColumnSection!.Value.B, vm.ColumnSection.Value.H));
        Assert.Equal(4, vm.ColumnSection.Value.Count);
        Assert.NotEmpty(vm.Summary);

        // Quantitativo: o pilar 25 × 25 × 3 m (0,1875 m³) com as 4 φ 12,5 gravadas.
        vm.ComputeQuantitiesCommand.Execute(null);
        var row = Assert.Single(vm.QuantityRows);
        Assert.Equal("0.188", row.Volume.Replace(',', '.'));
        Assert.Contains(vm.Quantities, q => q.Diameter is "φ 12.5 CA-50" or "φ 12,5 CA-50");
        // Taxa dos pilares (ConcreteQuantities.Rates): uma linha, com aviso só fora da faixa usual.
        var rate = Assert.Single(vm.Rates);
        Assert.StartsWith("Pilares: ", rate.Text, StringComparison.Ordinal);
        Assert.Equal(rate.Unusual, rate.Text.Contains("confira", StringComparison.Ordinal));
    }

    [Fact]
    public void Column_with_storey_above_gets_lap_length()
    {
        // Dois lances de 3 m de 25 × 25 com 100 kN no topo: só o de baixo leva espera (traspasse comprimido, 9.5.2.3).
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 0, 0, 6);
        foreach (var (id, a, b) in new[] { (1, 1, 2), (2, 2, 3) })
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), new RectangleSection(0.25, 0.25).ToCoreSection(), c30)
                { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        foreach (var n in new[] { 2, 3 }) // pavimentos contraventados: sem eles o pilar é um balanço de 6 m
            m.AddSupport(new Support(m.GetNode(n), [true, true, false, false, false, false]));
        var q = new LoadCase("Q");
        q.Add(new NodalLoad(m.GetNode(3), Fz: -100));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.0));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        var forces = new Reacao.Editor.Results.ResultDesignForces(_s.Vm.LastResults);

        var lower = Reacao.Codes.Concrete.ConcreteMemberDesigner.DetailColumn(model, 1, forces)!;
        var upper = Reacao.Codes.Concrete.ConcreteMemberDesigner.DetailColumn(model, 2, forces)!;
        Assert.True(lower.Lap >= Math.Max(15 * lower.Bars.Diameter, 0.2));
        Assert.Equal(0, upper.Lap);
        var quantities = Reacao.Codes.Concrete.ConcreteMemberDesigner.Quantities(model, forces, TestContext.Current.CancellationToken);
        // Barra do Revit: 3 m mais a espera, com a dobra 1:6 de um φ no topo (√37·φ − 6φ ≈ 0,08φ a mais).
        var phi = lower.Bars.Diameter;
        Assert.Equal(3 + lower.Lap + (Math.Sqrt(37) - 6) * phi, quantities.Members[0].Marks[0].Length, 3);
    }

    [Fact]
    public void Settings_are_written_to_concrete_criteria()
    {
        var withSlab = ModelFile.FromJson(Model());
        Vector3 V(double x, double y) => new(x, y, 0);
        withSlab.SetPlate(new Plate(1, [V(0, 0), V(6, 0), V(6, 4), V(0, 4)], 0.12, Concrete.FromFck(30).ToCoreMaterial(), 0.5));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(withSlab));
        // Janela própria: abrir pela faixa ou pelo botão da janela Concreto não abre a de editar vigas, pilares e lajes.
        var (settings, module) = (0, 0);
        _s.Vm.ConcreteSettingsRequested += _ => settings++;
        _s.Vm.ConcreteModuleRequested += _ => module++;
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        vm.ShowSettingsCommand.Execute(null);
        Assert.Equal((2, 0), (settings, module));

        vm.LinkCriteriaCommand.Execute(null);
        vm.Cover = "35";
        vm.Aggregate = "25";
        vm.PDelta = true;
        vm.PhysicalNonlinearity = true;
        (vm.RigidJoints, vm.FlexibleWideColumns, vm.ConstructionSequence, vm.WindSoil, vm.PileStrut) = (true, true, true, "15", true);
        (vm.FootingMinSide, vm.FootingMinHeight, vm.FootingSideStep, vm.FootingEqualSizes) = ("80", "40", "10", "15");
        vm.ApplySettingsCommand.Execute(null);

        var doc = _s.Vm.Session.Document;
        Assert.NotEmpty(ConcreteSettingsEdits.Criteria(doc));
        Assert.Equal("0.035", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Cover));
        Assert.Equal("0.025", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Aggregate));
        // P-Delta e 15.7.3 sobrevivem à recarga da tela entre as edições; viga com EI × 0,4.
        Assert.True(doc.Analysis.PDelta.Enabled);
        Assert.True(doc.Analysis is { RigidJoints: true, FlexibleWideColumns: true, ConstructionSequence: true });
        Assert.True(Reacao.Editor.Results.FoundationChecks.Criteria(doc.DesignCriteria) is { WindSoilIncrease: 0.15, PileStrutSpread: true, FootingMinSide: 0.8, FootingMinHeight: 0.4, FootingSideStep: 0.1, FootingEqualSizes: 0.15 });
        Assert.Equal(StiffnessModifiers.Bending(0.4), doc.Members[1].Modifiers);
        Assert.Equal(0.3, doc.Plates[1].StiffnessFactor);
        Assert.True(vm.PhysicalNonlinearity);

        // Fatores digitados por tipo de peça; em branco vale o da norma.
        Assert.Equal(("", ""), (vm.BeamStiffness, vm.SlabStiffness));
        vm.BeamStiffness = "1.2";
        vm.ApplySettingsCommand.Execute(null);
        Assert.Equal("Os fatores de rigidez vão de 0 a 1.", vm.SettingsMessage);
        (vm.BeamStiffness, vm.SlabStiffness) = ("0.5", "0.25");
        vm.ApplySettingsCommand.Execute(null);
        Assert.Equal((0.5, 0.25), (_s.Vm.Session.Document.Members[1].Modifiers!.BendingY, _s.Vm.Session.Document.Plates[1].StiffnessFactor));
        Assert.Equal(("0.5", "0.25", true), (vm.BeamStiffness.Replace(',', '.'), vm.SlabStiffness.Replace(',', '.'), vm.PhysicalNonlinearity));

        vm.PhysicalNonlinearity = false;
        vm.ApplySettingsCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Members[1].Modifiers);
        Assert.Equal(1, _s.Vm.Session.Document.Plates[1].StiffnessFactor);
    }

    /// <summary>
    /// Bitolas, estribo e cobrimento por tipo de peça: cada critério guarda o seu, a laje tem chaves próprias e o cálculo lê
    /// o de cada uma. Torção das vigas a 15 % (NBR 6118:2023, 14.6.6.2) e limite de flecha gravado no critério de viga.
    /// </summary>
    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Settings_are_separate_for_beams_columns_and_slabs()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = ModelFile.FromJson(Model());
        m.AddNode(3, 0, 0, -3);
        m.AddMember(new Member(2, m.GetNode(3), m.GetNode(1), new RectangleSection(0.25, 0.25).ToCoreSection(), c30)
            { Design = new MemberDesign { Role = MemberRole.Column } });
        Vector3 V(double x, double y) => new(x, y, 0);
        m.SetPlate(new Plate(1, [V(0, 0), V(6, 0), V(6, 4), V(0, 4)], 0.12, c30, 0.5));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        vm.LinkCriteriaCommand.Execute(null);
        vm.Cover = "30";
        vm.ColumnCover = "40";
        vm.ColumnStirrup = "6.3";
        vm.Deflection = "350";
        vm.WallDeflection = "500";
        (vm.SlabDeflection, vm.SlabWallDeflection, vm.SlabCriticalSection) = ("300", "500", true);
        vm.LongTermAge = "4";
        (vm.StockLength, vm.SlabNegativeReach, vm.SlabEdgeReach) = ("11", "0.3", "0.22");
        (vm.SlabBottomHooks, vm.SlabTopLegs) = (true, false);
        (vm.SlabCrackingMoment, vm.FireMinutes, vm.FloorFrequency) = ("0.67", "90", "8");
        vm.SlabTwist = "0.6";
        vm.SlabHinged = true;
        vm.TwoLegWidth = "40";
        (vm.ColumnLeastSteel, vm.BeamFewestBars) = (true, true);
        (vm.ColumnMinBars, vm.ColumnLongFaces, vm.ColumnReducedLap) = ("6", true, true);
        (vm.VibratorGap, vm.CrackLimit) = ("6", "0.2");
        (vm.PunchingDiameter, vm.PunchingFirst, vm.PunchingSpacing, vm.PunchingGlobal) = ("12.5", "0.4", "0.5", true);
        (vm.PileCapMinAngle, vm.PileCapMaxAngle, vm.PileCapMinSpacing, vm.PileCapEdge) = ("45", "55", "3", "20");
        vm.PileCapUplift = "0.3";
        (vm.PileCapSideDiameter, vm.PileCapSideSpacing, vm.PileCapTopDiameter, vm.PileCapTopRatio) = ("10", "15", "12.5", "0.25");
        (vm.StirrupSingleBand, vm.HangerDiameter, vm.SkinHeight, vm.SkinDiameter) = (true, "10", "45", "6.3");
        (vm.BarLengthStep, vm.SplitNegatives, vm.FullBottomBars, vm.EqualBars, vm.GroupAreaRatio) = ("5", "150", true, "43", "2");
        (vm.SameDiameter, vm.CompressionDiameter, vm.StirrupMinBand, vm.StirrupHeightRatio) = ("15", "10", "80", "0.3");
        (vm.FixedCreep, vm.Camber, vm.SlabCamber, vm.StrutAngle, vm.Redistribution) = ("1.6", true, true, "35", "0.85");
        (vm.StirrupStep, vm.StirrupMin, vm.StirrupMax) = ("2.5", "10", "25");
        (vm.ColumnStirrupStep, vm.ColumnStirrupMax, vm.SlabStep, vm.SlabMin, vm.SlabMax) = ("5", "15", "2.5", "12.5", "20");
        (vm.MaxLayers, vm.BeamSteelRatio, vm.ColumnSteelRatio) = ("2", "2.5", "3");
        vm.ReducedTorsion = true;
        Assert.All(vm.LibraryRows, r => Assert.Equal(r.Diameter == 0.005 ? "CA-60" : "CA-50", r.Steel));
        foreach (var row in vm.LibraryRows)
            (row.Beam, row.Column, row.Slab, row.Footing) = (row.Diameter is 0.010 or 0.0125, row.Diameter is 0.020, row.Diameter is 0.008, row.Diameter is 0.010 or 0.016);
        vm.ApplySettingsCommand.Execute(null);

        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        var (beam, column) = (ConcreteCriteria.For(model, model.GetMember(1)), ConcreteCriteria.For(model, model.GetMember(2)));
        Assert.Equal((0.030, 0.005), (beam.Cover, beam.StirrupDiameter));
        Assert.Equal([0.010, 0.016], Reacao.Editor.Results.FoundationChecks.Criteria(model.DesignCriteria).FootingBarDiameters);
        Assert.Equal((0.040, 0.0063), (column.Cover, column.StirrupDiameter));
        Assert.Equal((new SpacingRule(0.025, 0.10, 0.25), 2, 0.025), (beam.StirrupSpacing, beam.MaxLayers, beam.MaxSteelRatio));
        Assert.Equal((new SpacingRule(0.05, 0.05, 0.15), null, 0.03), (column.StirrupSpacing, column.MaxLayers, column.MaxSteelRatio));
        Assert.Equal(new SpacingRule(0.025, 0.125, 0.20), ConcreteCriteria.ForSlabs(model).SlabSpacing);
        Assert.True(ConcreteCriteria.ForSlabs(model) is { SlabDeflection: 300, SlabWallDeflection: 500, SlabCriticalSection: true, LongTermLoadingMonths: 4 });
        Assert.All(model.Plates, p => Assert.Equal((0.6, true), (p.TwistFactor, p.Hinged)));
        Assert.True(ConcreteCriteria.ForSlabs(model) is { FixedCreep: 1.6, SlabCamber: true, SlabCrackingMoment: 0.67, SlabNegativeReach: 0.3, SlabEdgeReach: 0.22, SlabBottomHooks: true, SlabTopLegs: false });
        Assert.Equal((true, false), (beam.Camber, column.Camber));
        Assert.Equal((90, 90, 90), (beam.FireMinutes, column.FireMinutes, ConcreteCriteria.ForSlabs(model).FireMinutes));
        Assert.Equal(8, ConcreteCriteria.ForSlabs(model).FloorFrequency);
        Assert.Equal((11, 12), (beam.StockLength, column.StockLength));
        Assert.Equal((0.05, 1.5, true, 0.43, 2), (beam.BarLengthStep, beam.SplitNegatives, beam.FullBottomBars, beam.EqualBars, beam.GroupAreaRatio));
        Assert.Equal((0.15, 0.010, 0.8, 0.3), (beam.SameDiameter, beam.CompressionDiameter, beam.StirrupMinBand, beam.StirrupHeightRatio));
        Assert.Equal((0.10, 0, 0, 0), (column.SameDiameter, column.CompressionDiameter, column.StirrupMinBand, column.StirrupHeightRatio));
        Assert.Equal((0.40, null), (beam.StirrupTwoLegWidth, column.StirrupTwoLegWidth));
        Assert.Equal((false, true), (beam.ColumnLeastSteel, column.ColumnLeastSteel));
        Assert.Equal((0.06, 0, 0.0002, 0.0002, 0.0002), (beam.VibratorGap, column.VibratorGap, beam.CrackWidthLimit, column.CrackWidthLimit, ConcreteCriteria.ForSlabs(model).CrackWidthLimit));
        Assert.Equal(new Reacao.Codes.Concrete.Slabs.PunchingSettings(0.4, 0.5, 0.0125, true), ConcreteCriteria.ForSlabs(model).Punching);
        Assert.Equal(new Reacao.Codes.Concrete.Foundations.PileCapSettings
        {
            MinAngle = 45, MaxAngle = 55, MinSpacing = 3, UpliftRatio = 0.3, EdgeDistance = 0.20, SideDiameter = 0.010, SideSpacing = 0.15, TopDiameter = 0.0125, TopRatio = 0.25,
        }, ConcreteCriteria.ForSlabs(model).PileCap);
        Assert.Equal((6, 6, false, true), (beam.ColumnMinBars, column.ColumnMinBars, beam.ColumnLongFaces, column.ColumnLongFaces));
        Assert.Equal((false, true), (beam.ColumnReducedLap, column.ColumnReducedLap));
        Assert.Equal((true, false), (beam.BeamFewestBars, column.BeamFewestBars));
        Assert.Equal((true, 0.010, 0.45, 0.0063), (beam.StirrupSingleBand, beam.HangerDiameter, beam.SkinHeight, beam.SkinDiameter));
        Assert.Equal((false, null, 0.60, 0.008), (column.StirrupSingleBand, column.HangerDiameter, column.SkinHeight, column.SkinDiameter));
        Assert.Equal((0, 4.5, false, 0.40, 3), (column.BarLengthStep, column.SplitNegatives, column.FullBottomBars, column.EqualBars, column.GroupAreaRatio));
        Assert.Equal((35, null, 0.85, 1), (beam.StrutAngle, column.StrutAngle, beam.Redistribution, column.Redistribution));
        Assert.Equal([0.010, 0.0125], beam.BarDiameters);
        Assert.Equal([0.020], column.BarDiameters);
        // Laje em branco: Tabela 7.2, CAA II = 25 mm, e não o cobrimento das barras; malha só com φ8.
        Assert.Equal(0.025, ConcreteCriteria.ForSlabs(model).NominalCover(ConcreteKind.Reinforced, CoverElement.Slab), 6);
        Assert.Equal(0.008, ConcreteMemberDesigner.SlabLayers(model, 1, (1.5e-4, 1.5e-4, 0, 0)).BottomX!.Diameter);
        // 40 cm²/m não cabe em φ8 (nem na laje de 12 cm com φ ≤ h/8 = 15 mm a cada 10 cm): sem camada, como antes.
        Assert.Null(ConcreteMemberDesigner.SlabLayers(model, 1, (40e-4, 0, 0, 0)).BottomX);
        // 8 cm²/m não cabe em φ8 c/10 (5,03): usa a série inteira em vez de deixar a laje sem barra.
        Assert.Equal(0.0125, ConcreteMemberDesigner.SlabLayers(model, 1, (8e-4, 0, 0, 0)).BottomX!.Diameter);
        Assert.Equal(0.15, model.GetMember(1).Modifiers!.Torsion);
        Assert.Null(model.GetMember(2).Modifiers);
        Assert.Equal(350, model.EffectiveDesign(model.GetMember(1)).Deflection!.Total!.Ratio);
        Assert.Equal(500, model.EffectiveDesign(model.GetMember(1)).Deflection!.Active!.Ratio);

        var shots = Environment.GetEnvironmentVariable("REACAO_SCREENSHOTS");
        if (!string.IsNullOrEmpty(shots))
        {
            var view = new ConcreteSettingsView { DataContext = vm };
            var w = new Avalonia.Controls.Window { Width = 1080, Height = 760, Content = view };
            w.Show();
            var tabs = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(view).OfType<Avalonia.Controls.TabControl>().Single();
            for (var i = 0; i < tabs.ItemCount; i++)
            {
                if (tabs.Items[i] is Avalonia.Controls.TabItem { IsEnabled: false })
                    continue;
                tabs.SelectedIndex = i;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)!.Save(Path.Combine(shots, $"config-concreto-{i:00}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }

            w.Close();
        }

        // De volta à tela, e gravar sem mudar nada não mexe no documento.
        Assert.Equal(("30", "40", "", "350", true), (vm.Cover, vm.ColumnCover, vm.SlabCover, vm.Deflection, vm.ReducedTorsion));
        var before = _s.Vm.Session.Document;
        vm.ApplySettingsCommand.Execute(null);
        Assert.Same(before, _s.Vm.Session.Document);

        // Pavimento: fck da laje e cobrimento só das vigas dele; valor fora da faixa não grava nada.
        var level = Assert.Single(vm.LevelRows);
        Assert.Equal(("30", "30", "30", "", "geral"), (level.BeamFck, level.ColumnFck, level.SlabFck, level.BeamCover, level.BeamCoverHint));
        level.SlabFck = "120";
        vm.ApplySettingsCommand.Execute(null);
        Assert.Same(before, _s.Vm.Session.Document);
        Assert.Contains("20 a 90", vm.SettingsMessage);
        (level.SlabFck, level.BeamCover, level.SlabCover) = ("35", "45", "30");
        vm.ApplySettingsCommand.Execute(null);
        var after = ModelFile.FromJson(ModelFile.ToJson(Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document)));
        Assert.Equal((35.0, 30.0), (ConcreteMemberDesigner.FckOf(after.Plates.Single().Material), ConcreteMemberDesigner.FckOf(after.GetMember(1).Material)));
        Assert.Equal((0.045, 0.040), (ConcreteCriteria.For(after, after.GetMember(1)).Cover, ConcreteCriteria.For(after, after.GetMember(2)).Cover));
        Assert.Equal(("35", "45", "30"), (vm.LevelRows[0].SlabFck, vm.LevelRows[0].BeamCover, vm.LevelRows[0].SlabCover));
        Assert.Equal(0.030, ConcreteCriteria.ForSlab(after, after.Plates.Single()).Cover);

        vm.ReducedTorsion = false;
        vm.Deflection = "";
        vm.ApplySettingsCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Members[1].Modifiers);
        Assert.Null(ConcreteSettingsEdits.BeamDeflection(_s.Vm.Session.Document));
    }

    /// <summary>
    /// Arquivo de antes da separação: a laje seguia o cobrimento das barras. Mudar só o das vigas não pode mudar o da laje sem
    /// a tela dizer: ela fica com o que a tela mostrava.
    /// </summary>
    [Fact]
    public void Slab_cover_of_an_old_file_is_kept_when_only_the_beams_change()
    {
        _s.Vm.Session.OpenJson(Model());
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        vm.LinkCriteriaCommand.Execute(null);
        _s.Vm.Session.History.Execute(ConcreteSettingsEdits.SetOptions(new Dictionary<string, string?> { [ConcreteCriteriaKeys.Cover] = "0.035" }));
        vm.Refresh(_s.Vm.Session.Document);
        Assert.Equal("35", vm.SlabCover);
        vm.Cover = "30";
        vm.ApplySettingsCommand.Execute(null);
        var model = ModelBridge.ToModel(_s.Vm.Session.Document);
        Assert.Equal(0.035, ConcreteCriteria.ForSlabs(model).Cover);
        Assert.Equal(0.030, ConcreteCriteria.For(model, model.GetMember(1)).Cover);
    }

    /// <summary>
    /// Planilha do quantitativo do concreto (pedido do coordenador, 25/12): cada elemento numa linha e os totais batendo
    /// com o modelo. Pórtico com dois pilares 25 × 25 × 3 m e viga 20 × 50 × 5 m: volume 2·0,1875 + 0,5 = 0,875 m³; fôrma
    /// dos pilares 4 faces (2·0,5·3 m² cada) e da viga fundo e lados ((0,2 + 2·0,5)·5 = 6 m²), 12 m² ao todo.
    /// </summary>
    [Fact]
    public void Concrete_quantities_spreadsheet_matches_the_model()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 0, 0, 3);
        m.AddNode(3, 5, 0, 3);
        m.AddNode(4, 5, 0, 0);
        var column = new RectangleSection(0.25, 0.25).ToCoreSection();
        foreach (var (id, a, b) in new[] { (1, 1, 2), (3, 4, 3) })
            m.AddMember(new Member(id, m.GetNode(a), m.GetNode(b), column, c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(3), new RectangleSection(0.2, 0.5).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(4), [true, true, true, true, true, true]));
        var q = new LoadCase("Q");
        q.Add(new MemberUniformLoad(m.GetMember(2), LoadDirection.GlobalZ, -20));
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.RunAnalysisNow();
        _s.Vm.OpenConcreteElement(2);
        var vm = _s.Vm.ConcreteModule!;
        Assert.False(vm.ExportQuantitiesCommand.CanExecute(null)); // nada calculado ainda
        vm.ComputeQuantitiesCommand.Execute(null);
        Assert.True(vm.ExportQuantitiesCommand.CanExecute(null));

        var tables = vm.QuantitiesCsv()!.Split('#', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(t => t[..t.IndexOf('\n')].Trim(), t => t.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(2).Select(r => r.Split(';')).ToList());
        var br = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        double N(string cell) => cell.Length == 0 ? 0 : double.Parse(cell, br);
        var elements = tables["Concreto por elemento"];
        var total = elements.Single(r => r[0] == "total");
        var rows = elements.Where(r => r[0] != "total").ToList();
        Assert.Equal(["pilar", "viga", "pilar"], rows.Select(r => r[0]));
        Assert.Equal(0.875, N(total[2]), 9);
        Assert.Equal(12, N(total[3]), 9);
        Assert.Equal(rows.Sum(r => N(r[2])), N(total[2]), 9);
        Assert.Equal(rows.Sum(r => N(r[3])), N(total[3]), 9);
        Assert.Equal(rows.Sum(r => N(r[4])), N(total[4]), 6);
        Assert.True(N(total[4]) > 0, "o aço dos elementos detalhados entra na planilha");

        // O aço por bitola soma o mesmo que os elementos.
        var bars = tables["Aço por bitola"];
        Assert.Equal(bars.Where(r => r[0] != "total").Sum(r => N(r[2])), N(bars.Single(r => r[0] == "total")[2]), 6);
        Assert.Equal(N(total[4]), N(bars.Single(r => r[0] == "total")[2]), 6);
    }

    [Fact]
    public void Sway_in_all_directions_comes_in_the_combinations_and_leaves_with_the_option()
    {
        var c30 = Concrete.FromFck(30).ToCoreMaterial();
        var m = new StructuralModel();
        var (foot, top) = (m.AddNode(1, 0, 0, 0), m.AddNode(2, 0, 0, 3));
        m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
        m.AddMember(new Member(1, foot, top, new RectangleSection(0.20, 0.40).ToCoreSection(), c30) { Design = new MemberDesign { Role = MemberRole.Column } });
        var g = new LoadCase("G") { Nature = LoadNature.Permanent };
        g.Add(new NodalLoad(top, Fz: -200));
        m.AddLoadCase(g);
        _s.Vm.Session.OpenJson(ModelFile.ToJson(m));
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        Assert.Equal(3, vm.Directions.Count);
        vm.LinkCriteriaCommand.Execute(null);

        (vm.Imperfection, vm.ImperfectionDirection) = (true, 2);
        vm.ApplySettingsCommand.Execute(null);
        var d = _s.Vm.Session.Document;
        Assert.Equal((true, 2), (vm.Imperfection, vm.ImperfectionDirection));
        Assert.True(CriteriaEdits.HasSwayEnvelope(d));
        Assert.Null(d.Analysis.Imperfection);
        var sway = d.LoadCases.Where(c => c.Imperfection is not null).Select(c => c.Key).ToList();
        foreach (var key in sway)
            foreach (var sign in new[] { 1, -1 })
                Assert.Contains(d.Combinations, c => c.Terms.Any(t => t.CaseKey == key && Math.Sign(t.Factor) == sign));
        Assert.Equal(5, _s.Vm.Imperfection); // a aba Estabilidade global mostra a mesma opção

        vm.ImperfectionDirection = 0;
        vm.ApplySettingsCommand.Execute(null);
        d = _s.Vm.Session.Document;
        Assert.Equal(1, d.Analysis.Imperfection!.X);
        Assert.DoesNotContain(d.LoadCases, c => c.Imperfection is not null);
    }
}
