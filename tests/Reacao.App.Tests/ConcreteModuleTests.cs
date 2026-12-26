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
        Assert.Equal(vm.Detail.Stirrups.Spacing, saved.Stirrups!.Spacing, 9);
        Assert.Contains(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(_s.Vm.Session.Document))).Reinforcements, r => r.Member == 1);

        vm.AutoBarsCommand.Execute(null);
        Assert.Equal(auto, vm.Detail!.Bottom);
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1));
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
        Assert.Equal("8", vm.BottomCount);
        Assert.Contains(vm.Checks, c => c.Item == "18.4.3");

        vm.BottomCount = "5";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Null(ReinforcementEdits.Of(_s.Vm.Session.Document, 1));   // ímpar não entra

        vm.BottomCount = "4";
        vm.BottomDiameter = "12,5";
        vm.ApplyBarsCommand.Execute(null);
        Assert.Equal(new BarSet(4, 0.0125), ReinforcementEdits.Of(_s.Vm.Session.Document, 1)!.Longitudinal);
        Assert.Equal((0.25, 0.25), (vm.ColumnSection!.Value.B, vm.ColumnSection.Value.H));
        Assert.Equal(4, vm.ColumnSection.Value.Count);
        Assert.NotEmpty(vm.Summary);

        // Quantitativo: o pilar 25 × 25 × 3 m (0,1875 m³) com as 4 φ 12,5 gravadas.
        vm.ComputeQuantitiesCommand.Execute(null);
        var row = Assert.Single(vm.QuantityRows);
        Assert.Equal("0.188", row.Volume.Replace(',', '.'));
        Assert.Contains(vm.Quantities, q => q.Diameter == "φ 12.5" || q.Diameter == "φ 12,5");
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
        _s.Vm.OpenConcreteSettings();
        var vm = _s.Vm.ConcreteModule!;
        Assert.Equal(1, vm.TabIndex);

        vm.LinkCriteriaCommand.Execute(null);
        vm.Cover = "35";
        vm.Aggregate = "25";
        vm.PDelta = true;
        vm.PhysicalNonlinearity = true;
        vm.ApplySettingsCommand.Execute(null);

        var doc = _s.Vm.Session.Document;
        Assert.NotEmpty(ConcreteSettingsEdits.Criteria(doc));
        Assert.Equal("0.035", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Cover));
        Assert.Equal("0.025", ConcreteSettingsEdits.Value(doc, ConcreteCriteriaKeys.Aggregate));
        // P-Delta e 15.7.3 sobrevivem à recarga da tela entre as edições; viga com EI × 0,4.
        Assert.True(doc.Analysis.PDelta.Enabled);
        Assert.Equal(StiffnessModifiers.Bending(0.4), doc.Members[1].Modifiers);
        Assert.Equal(0.3, doc.Plates[1].StiffnessFactor);
        Assert.True(vm.PhysicalNonlinearity);

        vm.PhysicalNonlinearity = false;
        vm.ApplySettingsCommand.Execute(null);
        Assert.Null(_s.Vm.Session.Document.Members[1].Modifiers);
        Assert.Equal(1, _s.Vm.Session.Document.Plates[1].StiffnessFactor);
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
}
