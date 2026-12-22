using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Contraventamento em X pela tela (lote C de 05/12, ADR 0037). Só geometria e tipos; nenhum número novo.</summary>
public sealed class BracingEditsTests
{
    private static readonly Section Rod = new("Redondo 16", 2.0e-4, 3.2e-9, 3.2e-9, 6.4e-9);

    /// <summary>Dois pórticos de 6 × 4 m em XZ, a y = 0 e y = 5, pilares apoiados e vigas no topo; nada entre eles.</summary>
    private static DocumentHistory Frames()
    {
        var m = new StructuralModel();
        foreach (var (y, k) in new[] { (0.0, 0), (5.0, 10) })
        {
            m.AddNode(k + 1, 0, y, 0);
            m.AddNode(k + 2, 6, y, 0);
            m.AddNode(k + 3, 0, y, 4);
            m.AddNode(k + 4, 6, y, 4);
            m.AddMember(new Member(k + 1, m.GetNode(k + 1), m.GetNode(k + 3), SampleModels.W, SampleModels.Steel));
            m.AddMember(new Member(k + 2, m.GetNode(k + 2), m.GetNode(k + 4), SampleModels.W, SampleModels.Steel));
            m.AddMember(new Member(k + 3, m.GetNode(k + 3), m.GetNode(k + 4), SampleModels.W, SampleModels.Steel));
            m.AddSupport(Support.Fixed(m.GetNode(k + 1)));
            m.AddSupport(Support.Fixed(m.GetNode(k + 2)));
        }

        m.AddLoadCase(new LoadCase("G"));
        return new DocumentHistory(ModelBridge.FromModel(m));
    }

    [Fact]
    public void Two_opposite_corners_give_two_tension_only_ties_in_the_frame()
    {
        var h = Frames();
        BracingReport? report = null;
        Assert.True(h.Execute(BracingEdits.AddX(new Vec3(0, 0, 0), new Vec3(6, 0, 4), Rod, SampleModels.Steel, r => report = r)));

        // Pilares, viga e o lado entre os dois apoios: quadro fechado, como o CYPE aceita.
        Assert.Equal(4, report!.FramedSides);
        Assert.Equal(2, report.Members.Count);
        var ties = report.Members.Select(id => h.Current.Members[id]).ToList();
        Assert.All(ties, t => Assert.Equal((MemberKind.Bracing, MemberRole.Tie, "Redondo 16"), (MemberKinds.KindOf(t), t.Design!.Role, t.Section.Name)));
        Assert.Equal([(1, 4), (2, 3)], ties.Select(t => (Math.Min(t.Start.Id, t.End.Id), Math.Max(t.Start.Id, t.End.Id))).Order().ToList());

        h.Undo();
        Assert.Equal(6, h.Current.Members.Count);
    }

    [Fact]
    public void Roof_panel_between_frames_is_open_and_a_lone_corner_pair_has_no_frame()
    {
        // Entre os dois pórticos, no plano do topo (z = 4): as vigas são lados, os outros dois não têm barra. Como no
        // CYPE, a diagonal só de tração não entra em quadro aberto.
        var h = Frames();
        var d0 = h.Current;
        Assert.Equal(2, BracingEdits.Frame(d0, d0.Nodes[3], d0.Nodes[14])!.Value.Sides);
        Assert.Throws<InvalidOperationException>(() => BracingEdits.AddX(new Vec3(0, 0, 4), new Vec3(6, 5, 4), Rod, SampleModels.Steel).Apply(d0));

        // Com uma terça num dos lados abertos, três lados: a cruz entra e o relatório diz que falta um.
        h.Execute(DrawEdits.AddMember(new Vec3(0, 0, 4), new Vec3(0, 5, 4), SampleModels.W, SampleModels.Steel));
        BracingReport? report = null;
        h.Execute(BracingEdits.AddX(new Vec3(0, 0, 4), new Vec3(6, 5, 4), Rod, SampleModels.Steel, r => report = r));
        Assert.Equal(3, report!.FramedSides);

        // Dois nós sem os outros dois cantos: não há quadro; clique fora de nó também não.
        h.Execute(ModelEdits.AddNode(20, 0, 0, 99));
        Assert.Null(BracingEdits.Frame(h.Current, h.Current.Nodes[1], h.Current.Nodes[99]));
        Assert.Throws<InvalidOperationException>(() => BracingEdits.AddX(new Vec3(0, 0, 0), new Vec3(3, 0, 2), Rod, SampleModels.Steel).Apply(h.Current));
    }

    // X da cobertura de um galpão treliçado: o quadro passa por dois vãos de terça e o banzo tem um nó no meio do lado.
    [Fact]
    public void A_side_made_of_bars_in_line_closes_the_frame()
    {
        var h = Frames();
        foreach (var y in new double[] { 20, 25 })
        {
            h.Execute(DrawEdits.AddMember(new Vec3(0, y, 7), new Vec3(2.5, y, 7.25), SampleModels.W, SampleModels.Steel));
            h.Execute(DrawEdits.AddMember(new Vec3(2.5, y, 7.25), new Vec3(5, y, 7.5), SampleModels.W, SampleModels.Steel));
        }

        h.Execute(DrawEdits.AddMember(new Vec3(5, 20, 7.5), new Vec3(5, 25, 7.5), SampleModels.W, SampleModels.Steel));
        BracingReport? report = null;
        h.Execute(BracingEdits.AddX(new Vec3(0, 20, 7), new Vec3(5, 25, 7.5), Rod, SampleModels.Steel, r => report = r));
        Assert.Equal(3, report!.FramedSides);
        Assert.Equal(Expect([], [], []), Lists(BracingEdits.Review(h.Current)));

        // Lado em linha mas que não chega ao canto não fecha.
        var half = h.Current.Members.Values.Single(m => m.Start.X == 2.5 && m.Start.Y == 25).Id;
        h.Execute(ModelEdits.DeleteMembers([half]));
        Assert.Equal(2, BracingEdits.Review(h.Current).Open.Count);
    }

    [Fact]
    public void Review_finds_open_frames_lonely_and_mismatched_ties()
    {
        var h = Frames();
        BracingReport? report = null;
        h.Execute(BracingEdits.AddX(new Vec3(0, 0, 0), new Vec3(6, 0, 4), Rod, SampleModels.Steel, r => report = r));
        Assert.Equal(Expect([], [], []), Lists(BracingEdits.Review(h.Current)));

        // Seções diferentes no mesmo X.
        var (a, b) = (report!.Members[0], report.Members[1]);
        h.Execute(ModelEdits.SetSection([a], SampleModels.Wsmall));
        Assert.Equal(Expect([], [], [a, b]), Lists(BracingEdits.Review(h.Current)));

        // X com uma diagonal só.
        h.Execute(ModelEdits.DeleteMembers([a]));
        Assert.Equal(Expect([], [b], []), Lists(BracingEdits.Review(h.Current)));

        // Tirante desenhado à mão entre os pórticos, no topo, sem barras em volta.
        h.Execute(DrawEdits.AddMember(new Vec3(0, 0, 4), new Vec3(6, 5, 4), Rod, SampleModels.Steel, MemberKind.Bracing));
        var loose = h.Current.Members.Keys.Max();
        Assert.Equal(Expect([loose], [b], []), Lists(BracingEdits.Review(h.Current)));
    }

    // Corrente (tirante de terça a terça, perpendicular às duas): não é diagonal, não precisa de quadro fechado.
    [Fact]
    public void A_sag_rod_square_to_the_bars_it_ties_is_not_reviewed_as_a_diagonal()
    {
        var h = Frames();
        foreach (var x in new double[] { 0, 2 })
        {
            h.Execute(DrawEdits.AddMember(new Vec3(x, 20, 7), new Vec3(x, 22.5, 7), SampleModels.W, SampleModels.Steel));
            h.Execute(DrawEdits.AddMember(new Vec3(x, 22.5, 7), new Vec3(x, 25, 7), SampleModels.W, SampleModels.Steel));
        }

        h.Execute(DrawEdits.AddMember(new Vec3(0, 22.5, 7), new Vec3(2, 22.5, 7), Rod, SampleModels.Steel, MemberKind.Bracing));

        Assert.Equal(Expect([], [], []), Lists(BracingEdits.Review(h.Current)));
    }

    private static string Lists((IReadOnlyList<int> Open, IReadOnlyList<int> Lonely, IReadOnlyList<int> Mismatched) r) =>
        $"aberto [{string.Join(",", r.Open.Order())}] só [{string.Join(",", r.Lonely.Order())}] diferente [{string.Join(",", r.Mismatched.Order())}]";

    private static string Expect(int[] open, int[] lonely, int[] mismatched) =>
        $"aberto [{string.Join(",", open.Order())}] só [{string.Join(",", lonely.Order())}] diferente [{string.Join(",", mismatched.Order())}]";
}

/// <summary>Pares de contraventamento no documento do editor (formato 12, ADR 0056).</summary>
public sealed class BracingPairBridgeTests
{
    private static readonly Section Rod = new("Redondo 16", 2.0e-4, 3.2e-9, 3.2e-9, 6.4e-9);

    [Fact]
    public void Pairs_survive_the_document_and_invalid_ones_are_dropped()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, 4);
        m.AddNode(4, 6, 0, 4);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), SampleModels.W, SampleModels.Steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), SampleModels.W, SampleModels.Steel));
        m.AddMember(new Member(3, m.GetNode(1), m.GetNode(4), Rod, SampleModels.Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddMember(new Member(4, m.GetNode(2), m.GetNode(3), Rod, SampleModels.Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        m.AddBracingPair(3, 4);

        var doc = ModelBridge.FromModel(m);
        Assert.Equal(new BracingPair(3, 4), ModelBridge.ToModel(doc).BracingPairs.Single());
        var edited = doc with { BracingPairs = doc.BracingPairs.Add(new BracingPair(1, 2)) };
        Assert.Single(ModelBridge.ToModel(edited).BracingPairs);
    }
}
