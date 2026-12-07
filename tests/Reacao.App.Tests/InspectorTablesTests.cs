using Reacao.App.ViewModels;
using Reacao.App.ViewModels.Panes;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.App.Tests;

public sealed class InspectorTablesTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly FakeDialogs _dialogs = new();

    public InspectorTablesTests() => _s.Vm.Dialogs = _dialogs;

    public void Dispose() => _s.Dispose();

    private PropertiesPaneViewModel P => _s.Vm.Dock.Properties;

    private T Field<T>(string label) where T : InspectorField => P.Fields.OfType<T>().Single(f => f.Label == label);

    private async Task<int[]> TwoColumns()
    {
        await _s.Vm.OpenExampleAsync();
        var ids = _s.Vm.Session.Document.Members.Values.Where(m => m.Section.Name.StartsWith("W 360", StringComparison.Ordinal))
            .Take(2).Select(m => m.Id).ToArray();
        _s.Vm.Interaction.Selection = SelectionSet.Of(members: ids);
        return ids;
    }

    [Fact]
    public async Task Members_are_edited_in_batch_from_the_inspector()
    {
        var ids = await TwoColumns();
        Assert.Equal("2 elementos selecionados", P.SelectionTitle);
        Assert.Equal("W 360 x 32,9", Field<PickerField>("Seção").Value);
        Assert.Equal("(sem camada)", Field<ChoiceField>("Camada").Selected!.Label); // sempre à vista, mesmo sem camadas

        var roll = Field<TextField>("Giro");
        roll.Text = "90";
        roll.Commit();
        Assert.All(ids, id => Assert.Equal(Math.PI / 2, _s.Vm.Session.Document.Members[id].RollAngle, 12));
        Assert.Equal("Desfazer: mudar 2 barra(s)", _s.Vm.UndoDetail);

        var bad = Field<TextField>("Giro");
        bad.Text = "noventa";
        bad.Commit();
        Assert.Equal("Digite um número (vírgula ou ponto decimal).", bad.Error);
        Assert.Equal("90", bad.Text);

        // Ligação nas pontas saiu da barra (vai pelo nó); "Como trabalha" junta comportamento e esforço axial (tela de 07/12).
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f.Label is "Ligação fim" or "Ligação início" or "Comportamento" or "Esforço axial");
        Field<ChoiceField>("Como trabalha").Selected = Field<ChoiceField>("Como trabalha").Items.Single(i => i.Label == "Treliça");
        var material = Field<ChoiceField>("Material");
        material.Selected = material.Items.Single(i => i.Label == "ASTM A36");
        foreach (var id in ids)
        {
            var m = _s.Vm.Session.Document.Members[id];
            Assert.Equal(MemberBehavior.Truss, m.Behavior);
            Assert.Equal("ASTM A36", m.Material.Name);
        }

        // Seção pelo catálogo (o dublê responde com um W 410).
        var w410 = Reacao.Catalogs.Profiles.ProfileCatalogs.FindAll("W 410 x 46,1")[0];
        _dialogs.Sections.Enqueue(Reacao.Catalogs.CoreAdapters.ToCoreSection(w410));
        await Field<PickerField>("Seção").PickCommand.ExecuteAsync(null);
        Assert.All(ids, id => Assert.Equal("W 410 x 46,1", _s.Vm.Session.Document.Members[id].Section.Name));
    }

    [Fact]
    public async Task Nodes_show_various_when_values_differ_and_align_on_commit()
    {
        await _s.Vm.OpenExampleAsync();
        var doc = _s.Vm.Session.Document;
        var ids = doc.Nodes.Values.Where(n => n.Z == 0).Select(n => n.Id).Take(3).ToArray();
        _s.Vm.Interaction.Selection = SelectionSet.Of(nodes: ids);
        var x = Field<TextField>("X");
        Assert.Equal("", x.Text);
        Assert.Equal("vários", x.Placeholder);
        Assert.Equal("0", Field<TextField>("Z").Text);

        var z = Field<TextField>("Z");
        z.Text = "-0,5";
        z.Commit();
        Assert.All(ids, id => Assert.Equal(-0.5, _s.Vm.Session.Document.Nodes[id].Z));

        // O apoio se lança com a ferramenta; no nó, a ligação das barras (tela de 07/12).
        Assert.DoesNotContain(_s.Vm.Dock.Properties.Fields, f => f.Label == "Apoio");
    }

    [Fact]
    public void Section_picker_goes_by_fabrication_then_shape_then_series()
    {
        var vm = new SectionPickerViewModel(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), "W 360 x 32,9");
        // Abre na aba, no formato e na série do perfil atual, com a ficha preenchida.
        Assert.Equal(Reacao.Catalogs.Profiles.Fabrication.Rolled, vm.SelectedFabrication!.Fabrication);
        Assert.Equal("I ou H de mesas paralelas", vm.SelectedShape!.Label);
        Assert.NotNull(vm.SelectedShape.Outline);
        Assert.Equal("W 360 x 32,9", vm.SelectedTitle);
        Assert.NotNull(vm.Outline);
        Assert.Contains(vm.Properties, p => p.Symbol == "I_{x}");

        // Concreto aparece, mas desabilitado até o catálogo ter seções de concreto.
        var concrete = vm.Fabrications.Single(f => f.Fabrication == Reacao.Catalogs.Profiles.Fabrication.Concrete);
        Assert.False(concrete.IsEnabled);
        vm.SelectFabrication(concrete);
        Assert.Equal(Reacao.Catalogs.Profiles.Fabrication.Rolled, vm.SelectedFabrication.Fabrication);

        // Formado a frio → U enrijecido → série → perfil.
        vm.SelectFabrication(vm.Fabrications.Single(f => f.Fabrication == Reacao.Catalogs.Profiles.Fabrication.ColdFormed));
        Assert.All(vm.Shapes, s => Assert.True(s.Count > 0));
        vm.SelectShape(vm.Shapes.Single(s => s.Label == "U enrijecido"));
        Assert.True(vm.SelectedShape!.IsSelected);
        Assert.NotEmpty(vm.Series);
        Assert.All(vm.Series, s => Assert.Equal(Reacao.Catalogs.Profiles.ProfileShape.ColdFormedLippedChannel, s.Series.Family.Shape));
        vm.Selected = vm.Profiles[0];
        Assert.Equal(vm.Profiles[0].Designation, vm.Result!.Name);
    }

    [Fact]
    public void Section_picker_searches_the_whole_catalog()
    {
        var vm = new SectionPickerViewModel(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), "W 360 x 32,9");
        Assert.True(vm.AllSeries.Count > 10);
        Assert.Equal("W 360 x 32,9", vm.Selected?.Designation);
        Assert.Contains("Gerdau", vm.SelectedSeries!.Path);

        vm.Search = "w410";
        Assert.Contains(vm.Profiles, p => p.Designation == "W 410 x 46,1");
        Assert.All(vm.Profiles, p => Assert.StartsWith("W 410", p.Designation));
        vm.Selected = vm.Profiles.First(p => p.Designation == "W 410 x 46,1");
        Assert.Equal("W 410 x 46,1", vm.Result!.Name);
        Assert.Contains("kg/m", vm.Selected.Detail);
    }

    [Fact]
    public async Task Project_pane_rows_select_by_section_and_activate_cases()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.ActivateProjectItem("select:section:W 360 x 32,9");
        Assert.Equal(8, _s.Vm.Interaction.Selection.Members.Count);
        _s.Vm.ActivateProjectItem("select:supports");
        Assert.Equal(8, _s.Vm.Interaction.Selection.Nodes.Count);

        var attrs = _s.Vm.Dock.Project.Sections.Single(s => s.Header == "ATRIBUTOS").Items;
        Assert.Contains(attrs, i => i.Level == 1 && i.Label == "W 360 x 32,9" && i.Count == "8");

        var q = _s.Vm.Session.Document.LoadCases[1].Key;
        _s.Vm.ActivateProjectItem("case:" + q);
        Assert.Equal(q, _s.Vm.ActiveCaseKey);
        _s.Vm.ActivateProjectItem("tables:combinations");
        Assert.Equal((int)TableTab.Combinations, _s.Vm.Tables!.SelectedTab);
    }

    [Fact]
    public async Task Tables_edit_nodes_members_and_loads_with_undo()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("view.tables");
        var t = _s.Vm.Tables!;
        Assert.Contains(t, _s.Vm.Dock.Views!.VisibleDockables!);
        Assert.Equal(28, t.Nodes.Count);
        Assert.Equal(47, t.Members.Count);

        t.Nodes[0].X = 0.25;
        Assert.Equal(0.25, _s.Vm.Session.Document.Nodes[t.Nodes[0].Id].X);
        Assert.Equal(0.25, _s.Vm.Tables!.Nodes[0].X); // remontada pelo documento novo
        _s.Vm.Registry.Run("edit.undo");
        Assert.Equal(0, _s.Vm.Tables.Nodes[0].X);

        t.Members[0].Roll = 90;
        Assert.Equal(Math.PI / 2, _s.Vm.Session.Document.Members[t.Members[0].Id].RollAngle, 12);

        // Cargas do caso ativo (G): a primeira é uniforme em barra (projetada da cobertura).
        Assert.StartsWith("Cargas do caso ativo: G", t.LoadsCaption);
        var load = t.Loads.First(l => l.IsEditable);
        var before = load.Value1;
        load.Value1 = -3.25;
        var lc = _s.Vm.Session.Document.LoadCases[0];
        Assert.Contains(lc.Loads, l => l is MemberUniformLoad u && u.Value == -3.25 || l is NodalLoad n && n.Fx == -3.25);
        Assert.NotEqual(before, -3.25);

        var count = lc.Loads.Count;
        t.SelectedTab = (int)TableTab.Loads;
        t.SelectedRows = [t.Loads[0], t.Loads[1]];
        t.DeleteSelectedCommand.Execute(null);
        Assert.Equal(count - 2, _s.Vm.Session.Document.LoadCases[0].Loads.Count);
    }

    [Fact]
    public async Task Cases_and_combinations_are_created_edited_and_generated()
    {
        await _s.Vm.OpenExampleAsync();
        _s.Vm.Registry.Run("loads.cases");
        var t = _s.Vm.Tables!;
        Assert.Equal((int)TableTab.Cases, t.SelectedTab);
        Assert.Equal(4, t.Cases.Count); // G, Q, V0 e V90
        Assert.Equal("Vento", t.Cases[2].Nature!.Label);
        Assert.True(t.Cases[0].GammaClasses.Count > 1); // classes de ações permanentes da NBR 8681
        Assert.True(t.Cases[1].PsiClasses.Count > 1);

        t.AddCaseCommand.Execute(null);
        Assert.Equal(5, _s.Vm.Session.Document.LoadCases.Count);
        var row = t.Cases[4];
        row.Name = "SC — sobrecarga de piso";
        row.Gamma = row.GammaClasses[1];
        Assert.Equal("SC — sobrecarga de piso", _s.Vm.Session.Document.LoadCases[4].Name);
        Assert.NotNull(_s.Vm.Session.Document.LoadCases[4].GammaClass);
        _s.Vm.Tables!.Cases[4].Nature = _s.Vm.Tables.Cases[4].Natures.Single(n => n.Value == LoadNature.Permanent);
        Assert.Null(_s.Vm.Session.Document.LoadCases[4].GammaClass); // trocar a natureza limpa as classes
        Assert.Equal(5, _s.Vm.Dock.Project.Cases.Count);

        // Combinação escrita à mão, com nomes curtos.
        var combo = _s.Vm.Tables.Combinations[0];
        combo.Terms = "1,4 G + 1,4 Q";
        Assert.Equal([1.4, 1.4], _s.Vm.Session.Document.Combinations[0].Terms.Select(x => x.Factor));
        _s.Vm.Tables.Combinations[0].Terms = "1,4 G + 2 Neve";
        Assert.StartsWith("Termo não entendido", _s.Vm.Tables.Message);

        // Geração pela NBR 8681: troca as geradas e mantém as do usuário.
        var users = _s.Vm.Session.Document.Combinations.Count;
        _s.Vm.Tables.GenerateCommand.Execute(null);
        var d = _s.Vm.Session.Document;
        Assert.True(d.Combinations.Count > users);
        Assert.Equal(users, d.Combinations.Count(c => c.Kind == CombinationKind.User));
        Assert.Contains(d.Combinations, c => c.Kind == CombinationKind.UltimateNormal);
        Assert.Contains("combinações geradas pela NBR 8681", _s.Vm.Message);
        Reacao.Editor.Document.ModelBridge.ToModel(d); // as combinações apontam para casos do modelo

        // Apagar um caso tira os termos dele das combinações.
        _s.Vm.Tables.SelectedTab = (int)TableTab.Cases;
        _s.Vm.Tables.SelectedRows = [_s.Vm.Tables.Cases[2]];
        _s.Vm.Tables.DeleteSelectedCommand.Execute(null);
        Assert.Equal(4, _s.Vm.Session.Document.LoadCases.Count);
        Reacao.Editor.Document.ModelBridge.ToModel(_s.Vm.Session.Document);
    }
}
