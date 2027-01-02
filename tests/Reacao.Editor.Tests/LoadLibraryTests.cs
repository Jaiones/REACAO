using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Biblioteca de cargas e conferência (ADR 0297), com valores da NBR 6120:2019 (Tabelas 2, 4, 5 e 10) e somas à mão: laje de
/// 4 × 5 m (20 m²) sobre quatro vigas, e um pano de 4 × 5 m ao lado.
/// </summary>
public class LoadLibraryTests
{
    private const string Bedroom = "nbr6120:uso:edificios-residenciais--dormitorios";

    private static ModelDocument Model()
    {
        var m = new StructuralModel();
        var concrete = new Material("C25", 25e6, 25, 10.4e6);
        var section = new Section("V", 0.06, 4.5e-4, 1.25e-4, 3e-4);
        var n = new[] { m.AddNode(1, 0, 0, 3), m.AddNode(2, 4, 0, 3), m.AddNode(3, 4, 5, 3), m.AddNode(4, 0, 5, 3), m.AddNode(5, 0, 0, 0) };
        for (var i = 0; i < 4; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[(i + 1) % 4], section, concrete));
            m.AddSupport(new Support(n[i], [true, true, true, true, true, true]));
        }

        m.AddMember(new Member(5, n[4], n[0], section, concrete)); // pilar
        m.AddSupport(Support.Fixed(n[4]));
        m.SetPlate(new Plate(5, n.Take(4).Select(p => new Vector3(p.X, p.Y, p.Z)).ToList(), 0.1, concrete, 0.5));
        m.SetLoadPanel(new LoadPanel(1, [new(5, 0, 3), new(9, 0, 3), new(9, 5, 3), new(5, 5, 3)]));
        m.AddLoadCase(new LoadCase("G", false) { Nature = LoadNature.Permanent });
        m.AddLoadCase(new LoadCase("Q", false) { Nature = LoadNature.Variable });
        return ModelBridge.FromModel(m);
    }

    private static LoadItem Item(string id) => LoadLibrary.Nbr.Single(i => i.Id == id);

    private static int Key(ModelDocument d, string name) => d.LoadCases.Single(c => c.Name == name).Key;

    [Fact]
    public void Every_norm_item_has_its_own_id_a_positive_value_and_a_place_to_go()
    {
        Assert.Equal(LoadLibrary.Nbr.Count, LoadLibrary.Nbr.Select(i => i.Id).Distinct().Count());
        Assert.All(LoadLibrary.Nbr, i =>
        {
            Assert.True(i.Value > 0, i.Id);
            Assert.Contains(i.Unit, LoadLibrary.Units);
            Assert.True(i.Fits(i.LineByDefault), i.Id);
            Assert.Contains("Tabela", i.Reference);
        });
        Assert.Equal((1.5, true), (Item(Bedroom).Value, Item(Bedroom).Variable)); // Tabela 10
        Assert.All(Enum.GetValues<LoadFamily>().Except([LoadFamily.Custom]), f => Assert.Contains(LoadLibrary.Nbr, i => i.Family == f));
    }

    [Fact]
    public void Use_load_goes_to_slabs_only_and_reaches_the_supports()
    {
        var d = Model();
        var all = SelectionSet.Of(members: [1, 2, 3, 4, 5], plates: [5]);
        d = LoadLibraryEdits.Apply(Item(Bedroom), line: false, 1, Key(d, "Q"), "", all, replace: false).Apply(d);
        var load = Assert.IsType<PlatePressure>(Assert.Single(d.LoadCases.Single(c => c.Name == "Q").Loads));
        Assert.Equal((-1.5, ShellLoadDirection.GlobalZ), (load.Value, load.Direction));
        Assert.Equal("Edifícios residenciais: Dormitórios", load.Source!.Name);

        var state = AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken).States.Single(s => s.Name == "Q").State!;
        Assert.Equal(1.5 * 20, new[] { 1, 2, 3, 4, 5 }.Sum(n => state.Reaction(n).Fz), 6);
    }

    [Fact]
    public void Wall_goes_to_beams_by_its_height_and_skips_the_column()
    {
        var d = Model();
        var wall = LoadLibrary.Nbr.First(i => i.Family == LoadFamily.Walls);
        d = LoadLibraryEdits.Apply(wall, line: true, 2.7, null, "Paredes", SelectionSet.Of(members: [1, 2, 5]), replace: false).Apply(d);
        var c = d.LoadCases.Single(x => x.Name == "Paredes");
        Assert.Equal(LoadNature.Permanent, c.Nature);
        Assert.Equal([1, 2], c.Loads.Cast<MemberUniformLoad>().Select(l => l.Member.Id));
        Assert.All(c.Loads.Cast<MemberUniformLoad>(), l => Assert.Equal(-2.7 * wall.Value, l.Value, 9));

        var row = Assert.Single(LoadAudit.Of(d, [c.Key], missing: false));
        Assert.Equal((LoadAuditKind.Line, 2, 9.0), (row.Kind, row.Count, row.Amount));
        Assert.Equal(2.7 * wall.Value * 9, row.Total, 9);
        Assert.False(row.Untagged || row.Changed);
    }

    [Fact]
    public void Replace_swaps_the_load_of_the_case_and_keeps_the_others()
    {
        var d = Model();
        var on = SelectionSet.Of(plates: [5], panels: [1]);
        d = PlateEdits.AddPlatePressure(5, Key(d, "Q"), -3).Apply(d);
        d = PlateEdits.AddPlatePressure(5, Key(d, "G"), -1).Apply(d);
        d = LoadLibraryEdits.Apply(Item(Bedroom), false, 1, Key(d, "Q"), "", on, replace: true).Apply(d);
        d = LoadLibraryEdits.Apply(Item(Bedroom), false, 1, Key(d, "Q"), "", on, replace: true).Apply(d);
        Assert.Equal(2, d.LoadCases.Single(c => c.Name == "Q").Loads.Count);
        Assert.Single(d.LoadCases.Single(c => c.Name == "G").Loads);
    }

    [Fact]
    public void Audit_tells_typed_changed_and_missing_apart()
    {
        var d = Model();
        var q = Key(d, "Q");
        Assert.Equal(40, Assert.Single(LoadAudit.Of(d, [q], missing: true)).Amount, 9); // laje e pano sem carga
        d = PlateEdits.AddPlatePressure(5, q, -2).Apply(d);
        var rows = LoadAudit.Of(d, [q], missing: true);
        Assert.Equal([LoadAuditKind.Missing, LoadAuditKind.Area], rows.Select(r => r.Kind));
        Assert.Equal([1], rows[0].Elements.Panels);
        Assert.True(rows[1].Untagged);
        Assert.Equal(40, rows[1].Total, 9);

        // Identificada como dormitório (1,5), a carga de 2,0 fica com o valor e é apontada.
        d = LoadLibraryEdits.Identify(rows[1].Loads, Item(Bedroom)).Apply(d);
        var row = LoadAudit.Of(d, [q], missing: false).Single();
        Assert.Equal((false, true, 2.0), (row.Untagged, row.Changed, row.Parts[0].Max));
    }

    [Fact]
    public void Wind_case_shows_the_normal_pressure_of_each_panel()
    {
        // Vento no pano de 4 × 5 m (20 m²): média −0,6 kN/m² com duas faixas, −0,9 nos 2 m de barlavento e −0,4 no resto
        // ((−0,9·2 + −0,4·3)/5 = −0,6). A conferência mostra a média, a menor e a maior zona, e a força normal −0,6·20 = −12 kN.
        var d = Model();
        var bands = new Reacao.Core.Model.PanelLoadBands(new Vector3(0, 1, 0), [new(0, -0.9), new(2, -0.4)], -0.6);
        var wind = new LoadCaseEntry(d.LoadCases.Max(c => c.Key) + 1, "V0", false, 1, [new PanelLoad(1, -0.6, LoadDirection.LocalZ) { Bands = bands }])
            { Nature = LoadNature.Wind };
        d = d with { LoadCases = d.LoadCases.Add(wind) };

        Assert.Equal(["V0"], LoadAudit.SingleCases(d).Select(c => c.Name));
        var row = Assert.Single(LoadAudit.Of(d, [wind.Key], missing: false));
        Assert.Equal(LoadAuditKind.Pressure, row.Kind);
        Assert.Equal([1], row.Elements.Panels);
        Assert.Equal((-0.9, -0.4), (row.Parts[0].Min, row.Parts[0].Max), (a, b) => Math.Abs(a.Item1 - b.Item1) < 1e-9 && Math.Abs(a.Item2 - b.Item2) < 1e-9);
        Assert.Equal(-12, row.Total, 9);
        Assert.False(row.Untagged);
        Assert.NotEqual(0u, row.Color);
    }

    [Fact]
    public void Panel_over_a_loaded_twin_is_not_missing()
    {
        // Como no Beachlife: dois panos iguais no mesmo lugar, um com a permanente e outro com a variável.
        var d = Model();
        var twin = d.LoadPanels[1];
        d = d with { LoadPanels = d.LoadPanels.Add(2, twin with { Id = 2, Outline = [.. twin.Outline.Reverse()] }) };
        var q = Key(d, "Q");
        Assert.Equal([1, 2], LoadAudit.Of(d, [q], missing: true).Single().Elements.Panels.Order());
        d = LoadLibraryEdits.Apply(Item(Bedroom), false, 1, q, "", SelectionSet.Of(plates: [5], panels: [2]), false).Apply(d);
        Assert.DoesNotContain(LoadAudit.Of(d, [q], missing: true), r => r.Kind == LoadAuditKind.Missing);
    }

    [Fact]
    public void Wind_panel_over_loaded_purlins_is_not_missing_but_edge_beams_do_not_count()
    {
        var d = Model();
        d = d with { LoadPanels = d.LoadPanels.SetItem(1, d.LoadPanels[1] with { Outline = [new(0, 0, 3), new(4, 0, 3), new(4, 10, 3), new(0, 10, 3)] }) };
        d = PropertyEdits.AddLoadCase("Vento", LoadNature.Wind).Apply(d);
        d = d with { LoadCases = [.. d.LoadCases.Select(c => c.Name == "Vento" ? c with { Loads = c.Loads.Add(new PanelLoad(1, -0.5)) } : c)] };
        var g = Key(d, "G");
        // Barra 1 em y = 0 (borda) e barra 3 em y = 5 (meio do pano).
        d = DrawEdits.AddMemberLoads(g, [1], new MemberLoadSpec { Value = 1 }).Apply(d);
        Assert.Equal([1], LoadAudit.Of(d, [g], missing: true).Single(r => r.Kind == LoadAuditKind.Missing).Elements.Panels);
        d = DrawEdits.AddMemberLoads(g, [3], new MemberLoadSpec { Value = 1 }).Apply(d);
        Assert.Empty(LoadAudit.Of(d, [g], missing: true).Single(r => r.Kind == LoadAuditKind.Missing).Elements.Panels); // sobra a laje
    }

    [Fact]
    public void Two_loads_on_a_slab_are_one_row_with_the_area_once_and_other_loads_are_counted()
    {
        var d = Model();
        var g = Key(d, "G");
        d = PlateEdits.AddPlatePressure(5, g, -1).Apply(d);
        d = PlateEdits.AddPlatePressure(5, g, -0.5).Apply(d);
        d = LoadEdits.AddNodal(g, [1], 0, 0, -10).Apply(d);
        var rows = LoadAudit.Of(d, [g], missing: false);
        Assert.Equal((2, 20.0, 30.0), (rows[0].Parts.Count, rows[0].Amount, rows[0].Total));
        Assert.Equal((LoadAuditKind.Other, 1), (rows[1].Kind, rows[1].Count));
    }

    [Fact]
    public void File_keeps_the_source_and_omits_it_on_typed_loads()
    {
        var d = Model();
        Assert.DoesNotContain("\"source\"", ModelFile.ToJson(ModelBridge.ToModel(d)));
        var (g, q) = (Key(d, "G"), Key(d, "Q"));
        var wall = LoadLibrary.Nbr.First(i => i.Family == LoadFamily.Walls);
        d = LoadLibraryEdits.Apply(Item(Bedroom), false, 1, q, "", SelectionSet.Of(plates: [5], panels: [1]), false).Apply(d);
        d = LoadLibraryEdits.Apply(wall, true, 2.5, g, "", SelectionSet.Of(members: [1]), false).Apply(d);
        d = PlateEdits.AddLineLoad(g, new(1, 1, 3), new(1, 4, 3), -5).Apply(d);
        d = LoadEdits.Change([.. d.LoadCases.Single(c => c.Key == g).Loads.Where(l => l is PlateLineLoad)], l => ((PlateLineLoad)l) with { Source = wall.Source(2.5) }).Apply(d);
        d = d with { LoadCases = [.. d.LoadCases.Select(c => c.Key != g ? c : c with { Loads = c.Loads.Add(new MemberDistributedLoad(d.Members[2], LoadDirection.GlobalZ, -5, -5) { Source = wall.Source(2) }) })] };

        var back = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d)));
        var (bg, bq) = (back.LoadCases.Single(c => c.Name == "G"), back.LoadCases.Single(c => c.Name == "Q"));
        Assert.Equal(Item(Bedroom).Source(), bq.PlatePressures.Single().Source);
        Assert.Equal(Item(Bedroom).Source(), bq.PanelLoads.Single().Source);
        Assert.Equal(wall.Source(2.5), bg.UniformLoads.Single().Source);
        Assert.Equal(wall.Source(2), bg.DistributedLoads.Single().Source);
        Assert.Equal(wall.Source(2.5), bg.PlateLineLoads.Single().Source);
    }

    [Fact]
    public void User_loads_survive_the_file_and_a_broken_file_is_refused()
    {
        UserLoad[] mine = [new("usuario:1", "", "Telha sanduíche 30 mm", 0.12, "kN/m²", false)];
        Assert.Equal(mine, LoadLibrary.FromJson(LoadLibrary.ToJson(mine)));
        Assert.Throws<InvalidDataException>(() => LoadLibrary.FromJson("{"));
        Assert.Throws<InvalidDataException>(() => LoadLibrary.FromJson(LoadLibrary.ToJson([mine[0] with { Value = -1 }])));
    }
}
