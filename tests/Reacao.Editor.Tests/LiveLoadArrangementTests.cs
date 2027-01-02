using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Casos da sobrecarga alternada entre vãos (NBR 6118:2023, 14.6.6.3), criados com as combinações. Os números contra o livro estão
/// em <c>MacGregorTests</c>; aqui, quais vãos cada arranjo carrega, quando a norma dispensa e quantas combinações saem.
/// </summary>
public sealed class LiveLoadArrangementTests
{
    private const double Bay = 5;

    private static Material Concrete => Reacao.Catalogs.Materials.Concrete.FromFck(30).ToCoreMaterial();

    // Piso de nx × ny lajes de 5 m, com viga em todos os eixos e pilar em todos os cruzamentos ou só nos de "columnEvery" em X.
    // Pano 1 + i + nx·j, de baixo para cima; viga em X sobre o eixo j: 100 + i + nx·j.
    private static StructuralModel Floor(int nx, int ny, double live, double dead = 5, int columnEvery = 1, Material? material = null)
    {
        material ??= Concrete;
        var m = new StructuralModel();
        var section = new Reacao.Catalogs.Sections.RectangleSection(0.2, 0.5).ToCoreSection();
        int Node(int i, int j) => 1 + i + (nx + 1) * j;
        for (var j = 0; j <= ny; j++)
            for (var i = 0; i <= nx; i++)
            {
                m.AddNode(Node(i, j), i * Bay, j * Bay, 3);
                if (i % columnEvery != 0)
                    continue;
                m.AddNode(1000 + Node(i, j), i * Bay, j * Bay, 0);
                m.AddSupport(Support.Fixed(m.GetNode(1000 + Node(i, j))));
                m.AddMember(new Member(1000 + Node(i, j), m.GetNode(1000 + Node(i, j)), m.GetNode(Node(i, j)), section, material));
            }

        for (var j = 0; j <= ny; j++)
            for (var i = 0; i < nx; i++)
                m.AddMember(new Member(100 + i + nx * j, m.GetNode(Node(i, j)), m.GetNode(Node(i + 1, j)), section, material));
        for (var j = 0; j < ny; j++)
            for (var i = 0; i <= nx; i++)
                m.AddMember(new Member(500 + i + (nx + 1) * j, m.GetNode(Node(i, j)), m.GetNode(Node(i, j + 1)), section, material));
        var g = new LoadCase("G", includeSelfWeight: true) { Nature = LoadNature.Permanent };
        var q = new LoadCase("Q") { Nature = LoadNature.Variable };
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                var id = 1 + i + nx * j;
                m.SetLoadPanel(new LoadPanel(id, [new(i * Bay, j * Bay, 3), new((i + 1) * Bay, j * Bay, 3), new((i + 1) * Bay, (j + 1) * Bay, 3), new(i * Bay, (j + 1) * Bay, 3)]));
                g.Add(new PanelLoad(id, -dead, LoadDirection.GlobalZ));
                q.Add(new PanelLoad(id, -live, LoadDirection.GlobalZ));
            }

        m.AddLoadCase(g);
        m.AddLoadCase(q);
        return m;
    }

    private static List<string> Loaded(StructuralModel m, bool always = false) =>
        [.. LiveLoadArrangements.Of(m, always).Select(a => string.Join(" ", m.LoadCases.Single(c => c.Name == "Q").PanelLoads.Where(p => a.Keep(p).Any()).Select(p => p.Panel)))];

    private static ModelDocument Generated(ModelDocument d) => CombinationEdits.Generate(d).Edit!.Apply(d);

    [Fact]
    public void Three_by_three_floor_loads_alternate_pairs_and_checkerboard()
    {
        Assert.Equal(new[]
        {
            "1 3 4 6 7 9", "2 5 8",              // alternados em X
            "2 3 5 6 8 9", "1 2 4 5 7 8",        // dois vizinhos em X (o terceiro par repete o alternado)
            "1 2 3 7 8 9", "4 5 6",              // em Y
            "4 5 6 7 8 9", "1 2 3 4 5 6",
            "1 3 5 7 9", "2 4 6 8",              // xadrez
        }.Order(), Loaded(Floor(3, 3, live: 6)).Order());
    }

    [Fact]
    public void Main_beam_span_with_two_panels_alternates_as_one()
    {
        // Pilar a cada dois panos: a viga principal em X vence 10 m, e a alternância dela carrega os dois panos do vão.
        var loaded = Loaded(Floor(4, 1, live: 6, columnEvery: 2));
        Assert.Contains("1 3", loaded);
        Assert.Contains("1 2", loaded);
        Assert.Contains("3 4", loaded);
    }

    [Theory]
    [InlineData(3, 5, 0)]    // dispensada: até 5 kN/m² e até metade da total
    [InlineData(5.1, 20, 4)] // passa de 5 kN/m²
    [InlineData(4, 0.5, 4)]  // passa da metade da total, com o peso próprio das vigas
    public void Code_waives_small_live_load(double live, double dead, int expected)
    {
        var m = Floor(3, 1, live, dead);
        Assert.Equal(expected, LiveLoadArrangements.Of(m).Count);
        Assert.Equal(4, LiveLoadArrangements.Of(m, always: true).Count);
    }

    // Três lajes de 5 m lado a lado, ou uma placa só de 15 m sobre as mesmas vigas.
    [Theory]
    [InlineData(6, false, 3)]
    [InlineData(3, false, 0)]
    [InlineData(6, true, 1)]
    [InlineData(6, false, 0, true)]
    public void Continuous_slabs_loaded_all_at_once_are_found(double live, bool single, int expected, bool deck = false)
    {
        var m = Floor(3, 1, 0);
        var (g, q) = (m.LoadCases.Single(c => c.Name == "G"), m.LoadCases.Single(c => c.Name == "Q"));
        for (var i = 0; i < (single ? 1 : 3); i++)
        {
            var (a, b) = (i * Bay, single ? 3 * Bay : (i + 1) * Bay);
            // Steel deck fica fora da lista (e as regiões nem são montadas).
            m.SetPlate(new Plate(1 + i, [new(a, 0, 3), new(b, 0, 3), new(b, Bay, 3), new(a, Bay, 3)], 0.15, Concrete, 0.5)
                { System = deck ? new SlabSystem(SlabType.SteelDeck) { Direction = new Vector3(1, 0, 0), Topping = 0.1, Composite = true, Product = "MF-75 0,80" } : null });
            g.Add(new PlatePressure(1 + i, -5));
            q.Add(new PlatePressure(1 + i, -live));
        }

        var found = LiveLoadArrangements.SlabsAtOnce(m);
        Assert.Equal(expected, found.Count);
        Assert.All(found, x => Assert.Equal(single, x.Inside));
        if (live <= 5)
            return;
        // Com os casos gerados, só a placa única segue com todos os vãos carregados.
        m.AddLoadCase(new LoadCase("Q1") { Nature = LoadNature.Variable });
        m.AddLoadGroup(LoadGroup.ArrangementPrefix + "Q", LoadGroupRelation.Alternative, q, m.LoadCases.Single(c => c.Name == "Q1"));
        Assert.Equal(single ? 1 : 0, LiveLoadArrangements.SlabsAtOnce(m).Count);
    }

    [Fact]
    public void Single_span_and_steel_floors_do_not_alternate()
    {
        Assert.Empty(LiveLoadArrangements.Of(Floor(1, 1, live: 10), always: true));
        var steel = Floor(3, 1, live: 10, material: new("A572", 2.0e8, 78.5, 7.7e7, 1.2e-5, 7.85) { Kind = MaterialKind.Steel });
        Assert.Empty(LiveLoadArrangements.Of(steel, always: true));
    }

    [Fact]
    public void Heavy_floor_does_not_alternate_the_other_floor()
    {
        var m = Floor(3, 1, live: 3);
        foreach (var i in new[] { 0, 1, 2 })
        {
            m.SetLoadPanel(new LoadPanel(50 + i, [new(i * Bay, 0, 9), new((i + 1) * Bay, 0, 9), new((i + 1) * Bay, Bay, 9), new(i * Bay, Bay, 9)]));
            m.LoadCases.Single(c => c.Name == "Q").Add(new PanelLoad(50 + i, -8, LoadDirection.GlobalZ));
        }

        // O piso pesado não tem viga de concreto por baixo: nada alterna, e o de 3 kN/m² segue dispensado.
        Assert.Empty(LiveLoadArrangements.Of(m));
    }

    [Fact]
    public void Generating_adds_the_cases_and_keeps_them_up_to_date()
    {
        var plain = ModelBridge.FromModel(Floor(3, 1, live: 3));
        var same = Generated(plain);
        Assert.Empty(CombinationEdits.PartialKeys(same));
        Assert.Equal(CombinationEdits.Nbr8681(plain).Entries.Count, same.Combinations.Count);

        var d = Generated(ModelBridge.FromModel(Floor(3, 1, live: 6)));
        var keys = CombinationEdits.PartialKeys(d);
        Assert.Equal(4, keys.Count);
        Assert.False(CombinationEdits.ArrangementsAreStale(d));
        Assert.Same(d, CombinationEdits.Arrange(d));
        Assert.False(CombinationEdits.ArrangementsAreStale(ModelBridge.FromModel(ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(d))))));

        // A sobrecarga mudou: os arranjos são refeitos nos mesmos casos.
        var q = d.LoadCases.Single(c => c.Name == "Q");
        ModelDocument With(double live) => d with { LoadCases = d.LoadCases.Replace(q, q with { Loads = [.. q.Loads.Cast<PanelLoad>().Select(p => p with { Value = -live })] }) };
        var changed = With(8);
        Assert.True(CombinationEdits.ArrangementsAreStale(changed));
        changed = Generated(changed);
        Assert.Equal(keys.Order(), CombinationEdits.PartialKeys(changed).Order());
        Assert.All(changed.LoadCases.Where(c => keys.Contains(c.Key)).SelectMany(c => c.Loads), l => Assert.Equal(-8, ((PanelLoad)l).Value));

        // De volta ao que a norma dispensa: os casos e o grupo somem.
        var light = Generated(With(3));
        Assert.Empty(light.LoadGroups);
        Assert.Equal(plain.LoadCases.Select(c => c.Name), light.LoadCases.Select(c => c.Name));
    }

    [Fact]
    public void Each_combination_has_one_arrangement_and_wind_only_in_the_ultimate_ones()
    {
        var m = Floor(3, 1, live: 6);
        var office = new LoadCase("Q2") { Nature = LoadNature.Variable };
        office.Add(new PanelLoad(1, -1, LoadDirection.GlobalZ));
        office.Add(new PanelLoad(2, -1, LoadDirection.GlobalZ));
        m.AddLoadCase(office);
        foreach (var name in new[] { "Vx", "Vy" })
            m.AddLoadCase(new LoadCase(name) { Nature = LoadNature.Wind });
        var d = Generated(ModelBridge.FromModel(m));
        var keys = CombinationEdits.PartialKeys(d);
        var names = d.LoadCases.ToDictionary(c => c.Key, c => c.Name);
        var arranged = d.Combinations.Where(c => c.Terms.Any(f => keys.Contains(f.CaseKey))).ToList();
        Assert.NotEmpty(arranged);
        foreach (var c in arranged)
        {
            var parts = c.Terms.Select(f => names[f.CaseKey]).Where(n => n.Contains("arranjo")).ToList();
            Assert.Single(parts.Select(n => n[n.IndexOf('(')..]).Distinct()); // o mesmo arranjo nas duas sobrecargas
            Assert.DoesNotContain(c.Terms, f => names[f.CaseKey] is "Q" && parts.Any(n => n.StartsWith("Q (")));
            Assert.True(c.Kind == CombinationKind.UltimateNormal || c.Terms.All(f => names[f.CaseKey] is not ("Vx" or "Vy")));
        }

        Assert.Contains(arranged, c => c.Terms.Any(f => names[f.CaseKey] == "Vx"));
    }

    [Fact]
    public void Criterion_turns_it_off_or_forces_it()
    {
        ModelDocument Mode(double live, string mode) => Generated(CriteriaEdits.SetOption("alternancia", mode).Apply(
            CriteriaEdits.SetLevel(CriteriaLevel.Advanced).Apply(ModelBridge.FromModel(Floor(3, 1, live)))));
        Assert.Empty(CombinationEdits.PartialKeys(Mode(6, "nao")));
        Assert.Equal(4, CombinationEdits.PartialKeys(Mode(2, "sempre")).Count);
    }
}
