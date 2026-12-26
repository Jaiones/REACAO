using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Placas pela tela (ADR 0029). A malha é a do núcleo (PanelMesher, já validada na frente do Motor); aqui se confere a
/// ligação com o documento: contagem de elementos pela geometria, nós aproveitados, barras divididas, desfazer e
/// cargas. Não há número de engenharia novo.
/// </summary>
public sealed class PlateEditsTests
{
    /// <summary>Quatro vigas de 4 m formando um quadrado em z = 3, sobre quatro pilares.</summary>
    internal static DocumentHistory Bay(bool loadOneBeam = false)
    {
        var m = new StructuralModel();
        var c = new[] { (0.0, 0.0), (4, 0), (4, 4), (0, 4) };
        for (var i = 0; i < 4; i++)
        {
            m.AddNode(i + 1, c[i].Item1, c[i].Item2, 0);
            m.AddNode(i + 11, c[i].Item1, c[i].Item2, 3);
            m.AddMember(new Member(i + 1, m.GetNode(i + 1), m.GetNode(i + 11), SampleModels.W, SampleModels.Steel));
            m.AddSupport(Support.Fixed(m.GetNode(i + 1)));
        }

        for (var i = 0; i < 4; i++)
            m.AddMember(new Member(i + 11, m.GetNode(i + 11), m.GetNode((i + 1) % 4 + 11), SampleModels.W, SampleModels.Steel));
        var g = new LoadCase("G");
        if (loadOneBeam)
            g.Add(new MemberUniformLoad(m.GetMember(11), LoadDirection.GlobalZ, -5));
        m.AddLoadCase(g);
        return new DocumentHistory(ModelBridge.FromModel(m));
    }

    private static readonly Vec3[] Square = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(0, 4, 3)];

    private static PlateSpec Slab(double size = 1) => new(0.12, SampleModels.Concrete, size);

    [Fact]
    public void Four_corners_give_a_quad_mesh_tied_to_the_beams()
    {
        var h = Bay();
        PlateReport? report = null;
        Assert.True(h.Execute(PlateEdits.Create(Square, Slab(), r => report = r)));

        // 4 m / 1 m = 4 divisões por lado: 16 quadriláteros e 25 nós, 4 já existiam (os cantos).
        Assert.Equal(16, h.Current.Shells.Count);
        Assert.All(h.Current.Shells.Values, s => Assert.Equal(4, s.Nodes.Count));
        Assert.Equal(new PlateReport(16, 21, 4, []), report! with { NotSplit = [] });
        Assert.Empty(report!.NotSplit);
        Assert.Equal(8 + 21, h.Current.Nodes.Count);

        // Cada viga virou 4 trechos ligados à malha; os pilares ficam inteiros.
        Assert.Equal(4 + 4 * 4, h.Current.Members.Count);
        Assert.All(new[] { 1, 2, 3, 4 }, id => Assert.Equal(3, h.Current.Members[id].Length, 9));
        Assert.Equal(0.12, h.Current.Shells.Values.First().Thickness);

        // O caso e as combinações do documento ficam como estavam; o modelo do núcleo valida.
        Assert.Single(h.Current.LoadCases);
        Assert.DoesNotContain(Reacao.Core.Validation.ModelValidator.Validate(ModelBridge.ToModel(h.Current)),
            i => i.Severity == Reacao.Core.Validation.IssueSeverity.Error);

        h.Undo();
        Assert.Empty(h.Current.Shells);
        Assert.Equal(8, h.Current.Members.Count);
    }

    [Fact]
    public void Loaded_beams_are_split_and_keep_their_load()
    {
        var h = Bay(loadOneBeam: true);
        PlateReport? report = null;
        h.Execute(PlateEdits.Create(Square, Slab(), r => report = r));
        Assert.Empty(report!.NotSplit);
        Assert.Equal(4, report.SplitMembers);
        Assert.Equal(1, h.Current.Members[11].Length, 9);

        // A carga uniforme da viga 11 (4 m) foi para os quatro trechos de 1 m, que existem no documento.
        var loads = h.Current.LoadCases[0].Loads.OfType<MemberUniformLoad>().ToList();
        Assert.Equal(4, loads.Count);
        Assert.All(loads, l => Assert.Same(h.Current.Members[l.Member.Id], l.Member));
        Assert.Equal(4, loads.Sum(l => l.Member.Length), 9);
        Assert.True(h.Undo());
        Assert.Single(h.Current.LoadCases[0].Loads);
    }

    [Fact]
    public void A_plate_at_mid_height_of_loaded_columns_is_tied_to_them()
    {
        // Laje a meia altura dos pilares com vento: os pilares são divididos e a carga vai para os dois trechos.
        var h = Bay();
        var g = h.Current.LoadCases[0].Key;
        h.Execute(DrawEdits.AddMemberLoads(g, [1, 2, 3, 4], LoadDirection.GlobalX, 1));
        PlateReport? report = null;
        h.Execute(PlateEdits.Create([new(0, 0, 1.5), new(4, 0, 1.5), new(4, 4, 1.5), new(0, 4, 1.5)], Slab(), r => report = r));
        Assert.True(report!.Connected);
        Assert.Empty(report.NotSplit);
        Assert.Equal(4, report.SplitMembers);
        Assert.Equal(8, h.Current.LoadCases[0].Loads.Count);
    }

    [Fact]
    public void Other_outlines_give_triangles_and_bad_outlines_are_refused()
    {
        var h = Bay();
        Vec3[] pentagon = [new(0, 0, 3), new(4, 0, 3), new(4, 4, 3), new(2, 5, 3), new(0, 4, 3)];
        Assert.True(h.Execute(PlateEdits.Create(pentagon, Slab())));
        Assert.All(h.Current.Shells.Values, s => Assert.Equal(3, s.Nodes.Count));

        Assert.Equal("plate.error.points", PlateEdits.Problem([new(0, 0, 0), new(1, 0, 0)], Slab()));
        Assert.Equal("plate.error.collinear", PlateEdits.Problem([new(0, 0, 0), new(1, 0, 0), new(2, 0, 0)], Slab()));
        Assert.Equal("plate.error.flat", PlateEdits.Problem([new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 1)], Slab()));
        Assert.Equal("plate.error.values", PlateEdits.Problem(Square, Slab(0)));
    }

    [Fact]
    public void Pressure_goes_to_shells_inside_the_picked_nodes_and_leaves_with_them()
    {
        var h = Bay();
        h.Execute(PlateEdits.Create(Square, Slab(2)));
        var key = h.Current.LoadCases[0].Key;
        var all = PlateEdits.ShellsWithin(h.Current, h.Current.Nodes.Keys.ToHashSet());
        Assert.Equal(4, all.Count);
        Assert.Empty(PlateEdits.ShellsWithin(h.Current, new HashSet<int> { 11, 12 }));

        Assert.True(h.Execute(PlateEdits.AddPressure(key, all, -3)));
        var p = h.Current.LoadCases[0].Loads.OfType<ShellPressure>().ToList();
        Assert.Equal(4, p.Count);
        Assert.All(p, x => Assert.Equal((-3.0, ShellLoadDirection.GlobalZ), (x.Value, x.Direction)));
        Assert.Equal(4, ModelBridge.ToModel(h.Current).LoadCases[0].ShellPressures.Count);

        Assert.True(h.Execute(PlateEdits.DeleteShells(all)));
        Assert.Empty(h.Current.Shells);
        Assert.Empty(h.Current.LoadCases[0].Loads.OfType<ShellPressure>());
    }

    [Fact]
    public void Slab_object_keeps_the_document_and_meshes_only_for_analysis()
    {
        // Lote B de 05/12 (ADR 0036): a laje é um objeto (formato 7). O documento não ganha nós, barras nem cascas;
        // a malha e a divisão das vigas são do modelo de análise do núcleo.
        var h = Bay(loadOneBeam: true);
        var before = h.Current;
        PlateReport? report = null;
        Assert.True(h.Execute(PlateEdits.AddPlate(Square, Slab(), r => report = r)));
        var plate = Assert.Single(h.Current.Plates.Values);
        Assert.Equal((0.12, 1.0), (plate.Thickness, plate.MeshSize));
        Assert.Equal((before.Nodes.Count, before.Members.Count, 0), (h.Current.Nodes.Count, h.Current.Members.Count, h.Current.Shells.Count));
        Assert.Equal(before.LoadCases, h.Current.LoadCases);

        var mesh = PlateEdits.Mesh(h.Current, plate.Id);
        Assert.True(mesh.Connected);
        Assert.Equal(mesh.Shells, report!.Shells);
        Assert.Equal(mesh.Shells, mesh.Elements.Count);
        Assert.Equal(mesh.Shells, PlateEdits.MeshAll(h.Current).Count);
        Assert.All(mesh.Elements.SelectMany(e => e), v => Assert.Equal(3, v.Z, 9));

        // Malha mais fina: mais elementos, mesmo objeto.
        Assert.True(h.Execute(PlateEdits.SetPlates([plate.Id], meshSize: 0.5)));
        Assert.True(PlateEdits.Mesh(h.Current, plate.Id).Shells > mesh.Shells);
        Assert.Equal(0.12, h.Current.Plates[plate.Id].Thickness);
    }

    [Fact]
    public void Slab_pressure_flips_and_goes_away_with_the_slab()
    {
        var h = Bay();
        h.Execute(PlateEdits.AddPlate(Square, Slab()));
        var key = h.Current.LoadCases[0].Key;
        Assert.True(h.Execute(PlateEdits.AddPlatePressure(1, key, -3)));
        var index = h.Current.LoadCases[0].Loads.Count - 1;
        Assert.Equal(new PlatePressure(1, -3, ShellLoadDirection.GlobalZ), h.Current.LoadCases[0].Loads[index]);
        h.Execute(PlateEdits.FlipPlatePressure(key, index));
        Assert.Equal(3, ((PlatePressure)h.Current.LoadCases[0].Loads[index]).Value);

        // Apagar pela seleção leva a carga junto; desfazer devolve as duas.
        Assert.True(h.Execute(ModelEdits.DeleteSelection(SelectionSet.Of(plates: [1]))));
        Assert.Empty(h.Current.Plates);
        Assert.DoesNotContain(h.Current.LoadCases[0].Loads, l => l is PlatePressure);
        h.Undo();
        Assert.Single(h.Current.Plates);
        Assert.Contains(h.Current.LoadCases[0].Loads, l => l is PlatePressure);
    }

    [Fact]
    public void Selection_set_carries_plates()
    {
        var a = SelectionSet.Of(nodes: [1], plates: [2]);
        Assert.True(a.Contains(ElementKinds.Plates, 2));
        Assert.Equal(2, a.Count);
        Assert.Equal([2], a.Filter(ElementKinds.Plates).Plates.ToList());
        Assert.Empty(a.Filter(ElementKinds.Nodes).Plates);
        Assert.Empty(a.Except(SelectionSet.Of(plates: [2])).Plates);
        var h = Bay();
        Assert.Empty(a.Prune(h.Current).Plates); // a laje 2 não existe
    }

    [Fact]
    public void Beam_split_by_the_slab_mesh_shows_results_along_the_whole_beam()
    {
        // As vigas sob a laje-objeto são divididas só no cálculo (ADR 0036). A tela lê a barra do documento pelos
        // trechos (ResultState.Locate). Referência: o mesmo pórtico sem laje. Com uma laje de 1 mm (rigidez de flexão
        // ~t³, desprezível) os momentos da viga carregada têm de ser os do pórtico sozinho; sem o mapeamento, a
        // posição do meio do vão cairia fora do primeiro trecho e não haveria resultado.
        static double Moment(ModelDocument d, double x)
        {
            var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 1, TestContext.Current.CancellationToken);
            var state = set.States.First(s => s.Kind == Reacao.Editor.Results.ResultKind.Case);
            var f = Reacao.Editor.Results.ResultSampler.ForcesAt(state, 11, x)!.Value.Max;
            return Math.Sqrt(f.My * f.My + f.Mz * f.Mz);
        }

        var bare = Bay(loadOneBeam: true);
        var h = Bay(loadOneBeam: true);
        h.Execute(PlateEdits.AddPlate(Square, new PlateSpec(0.001, SampleModels.Concrete, 1)));
        var set = Reacao.Editor.Results.AnalysisRunner.Run(h.Current, 1, TestContext.Current.CancellationToken);
        var state = set.States.First(s => s.Kind == Reacao.Editor.Results.ResultKind.Case);
        // 4 m em trechos de 1 m mais as linhas de refino a 0,25 e 0,125 m de cada pilar (SlabBeamShearMeshTests).
        Assert.Equal(8, state.Pieces[11].Count);
        Assert.Equal((state.Pieces[11][4].Member, 0.5), state.Locate(11, 2.5));
        Assert.Contains(2.0, state.LoadBreakpoints(11)); // divisa entre trechos

        // A laje fina ainda trava a viga no plano (membrana), o que tira ~0,13 kN·m dos engastes: tolerância de 3% do
        // maior momento. A forma do diagrama (engaste, ponto de momento nulo, meio do vão) tem de ser a mesma.
        var max = Moment(bare.Current, 2);
        foreach (var x in new[] { 0.0, 1.0, 1.5, 2.0, 2.5, 3.25, 4.0 })
            Assert.Equal(Moment(bare.Current, x), Moment(h.Current, x), 0.03 * max);
    }
}
