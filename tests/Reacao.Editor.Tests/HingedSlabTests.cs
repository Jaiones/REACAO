using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>Laje apoiada nas vigas sem continuidade (formato 56, ADR 0279): arquivo, cálculo, balanço e janela do concreto.</summary>
public sealed class HingedSlabTests
{
    private const double A = 3.88, B = 4.24, E = 26.8e6, Q = 6.23;
    private static readonly Material C30 = new("C30", E, 0, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };

    /// <summary>Lajes lado a lado em X, de larguras dadas, com vigas quase indeformáveis em todas as linhas menos na ponta do balanço.</summary>
    private static StructuralModel Floor(bool hinged, double[] widths, bool cantilever = false, bool diaphragm = false)
    {
        var m = new StructuralModel();
        var x = widths.Aggregate(new List<double> { 0 }, (l, w) => [.. l, l[^1] + w]);
        var beams = cantilever ? x.Count - 1 : x.Count;
        var stiff = new Section("viga", 1, 1, 1, 1);
        var nodes = new Node[beams, 2];
        var id = 1;
        for (var i = 0; i < beams; i++)
            for (var j = 0; j < 2; j++)
            {
                var top = nodes[i, j] = m.AddNode(id, x[i], j * B, 3);
                var foot = m.AddNode(100 + id, x[i], j * B, 0);
                m.AddSupport(new Support(foot, [true, true, true, true, true, true]));
                m.AddMember(new Member(100 + id++, foot, top, stiff, C30));
            }

        for (var i = 0; i < beams; i++)
        {
            m.AddMember(new Member(id++, nodes[i, 0], nodes[i, 1], stiff, C30));
            for (var j = 0; j < 2 && i > 0; j++)
                m.AddMember(new Member(id++, nodes[i - 1, j], nodes[i, j], stiff, C30));
        }

        var q = new LoadCase("Q");
        for (var i = 0; i < widths.Length; i++)
        {
            m.SetPlate(new Plate(i + 1, [new(x[i], 0, 3), new(x[i + 1], 0, 3), new(x[i + 1], B, 3), new(x[i], B, 3)], 0.10, C30, 0.25) { Name = $"L{i + 1}", LocalAxisX = new Vector3(1, 0, 0), Hinged = hinged });
            q.Add(new PlatePressure(i + 1, -Q));
        }

        if (diaphragm)
            m.AddDiaphragm("piso", nodes.Cast<Node>().ToArray());
        m.AddLoadCase(q);
        m.AddCombination("ELU", (q, 1.4));
        return m;
    }

    private static (double Mx, double My, double Edge, double Reaction) Read(StructuralModel m, int plate = 1)
    {
        var set = SlabChecksTests.Run(m);
        Assert.DoesNotContain(set.Messages, x => x.Severity == MessageSeverity.Error);
        var state = set.States.Single(s => s.Name == "Q").State!;
        var shells = set.Model!.Shells.Where(s => s.Id / AnalysisModel.PlateShellBlock == plate).Select(s => (F: state.Shell(s.Id), C: s.LocalAxes().Center)).ToList();
        var middle = shells.OrderBy(s => Math.Abs(s.C.X - m.Plates.Single(p => p.Id == plate).Outline.Average(p => p.X)) + Math.Abs(s.C.Y - B / 2)).First().F;
        // Linha de vigas à direita da laje, no meio do vão.
        var right = m.Plates.Single(p => p.Id == plate).Outline.Max(p => p.X);
        var edge = shells.Where(s => s.C.X > right - 0.3).OrderBy(s => Math.Abs(s.C.Y - B / 2)).First().F;
        return (Math.Abs(middle.Mx), Math.Abs(middle.My), edge.Mx * Math.Sign(middle.Mx), set.Model.Supports.Sum(s => state.Reaction(s.Node.Id).Fz));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hinged_slab_carries_the_moments_of_the_simply_supported_plate(bool diaphragm)
    {
        // Laje L207 do prédio de J. M. de Araújo, Projeto Estrutural de Edifícios de Concreto Armado, 4. ed., Dunas, 2021:
        // 3,88 × 4,24 m, h = 10 cm, 4,73 + 1,5 kN/m², apoiada nas quatro bordas: 4,95 e 4,22 kN·m/m.
        // Com diafragma, também com P-Delta: a restrição passa pelas duas montagens.
        double[] three = [A, A, A];
        var m = Floor(true, three, diaphragm: diaphragm);
        m.Analysis = m.Analysis with { PDelta = m.Analysis.PDelta with { Enabled = diaphragm } };
        var hinged = Read(m, 2);
        Assert.Equal(4.95, hinged.Mx, 0.05 * 4.95);
        Assert.Equal(4.22, hinged.My, 0.05 * 4.22);
        Assert.Equal(3 * A * B * Q, hinged.Reaction, 1e-3);

        var continuous = Read(Floor(false, three, diaphragm: diaphragm), 2);
        Assert.True(continuous.Mx < 0.6 * hinged.Mx, $"contínua {continuous.Mx:0.00}, apoiada {hinged.Mx:0.00}");
        Assert.True(continuous.Edge < -0.5 * hinged.Mx && hinged.Edge > 0, $"borda {continuous.Edge:0.00} e {hinged.Edge:0.00}");
    }

    [Fact]
    public void Cantilever_keeps_its_moment_and_the_slab_behind_it_stays_tied_there()
    {
        // Balanço de 1,2 m com q: q·ℓ²/2 na viga, que a laje de trás precisa receber (a viga só o levaria por torção).
        var m = Floor(true, [A, 1.2], cantilever: true);
        var analysis = AnalysisModel.Build(m);
        Assert.Contains(analysis.Notes, n => n.Contains("balanço"));
        var line = analysis.Model.Nodes.Where(n => Math.Abs(n.X - A) < 1e-9 && Math.Abs(n.Z - 3) < 1e-9).ToList();
        Assert.Equal(line.Count, line.Select(n => Math.Round(n.Y, 6)).Distinct().Count());
        Assert.NotEmpty(analysis.Model.EqualConstraints);
        Assert.Equal((A + 1.2) * B * Q, Read(m).Reaction, 1e-3);
    }

    [Fact]
    public void Column_without_beam_stays_rigid_and_ribs_keep_their_own_option()
    {
        var m = Floor(true, [A, A]);
        var plain = AnalysisModel.Build(m).Model.EqualConstraints.Count;
        var column = m.AddNode(500, A / 2, B / 2, 3);
        var foot = m.AddNode(501, A / 2, B / 2, 0);
        m.AddMember(new Member(500, foot, column, m.GetMember(101).Section, C30));
        var tied = AnalysisModel.Build(m).Model;
        Assert.DoesNotContain(tied.EqualConstraints, c => c.Nodes.Contains(tied.GetNode(500)));
        Assert.True(plain > 0 && tied.EqualConstraints.Count >= plain);
    }

    [Fact]
    public void File_window_and_new_slabs()
    {
        var json = ModelFile.ToJson(Floor(true, [A]));
        Assert.Contains("\"hinged\": true", json);
        Assert.True(ModelFile.FromJson(json).Plates.Single().Hinged);
        Assert.DoesNotContain("hinged", ModelFile.ToJson(Floor(false, [A])));
        Assert.Contains((Floor(true, [A]).Plates.Single() with { Kind = PlateKind.Wall }).Validate(), e => e.Contains("sem continuidade"));

        var d = ModelBridge.FromModel(Floor(false, [A, A]));
        Assert.False(ConcreteSettingsEdits.HingedSlabs(d));
        Assert.Null(ConcreteSettingsEdits.HingedSlabs(PlateEdits.SetPlates([1], hinged: true).Apply(d)));
        var all = ConcreteSettingsEdits.SetHingedSlabs(true).Apply(d);
        Assert.True(ConcreteSettingsEdits.HingedSlabs(all));
        var added = all with { Plates = all.Plates.Add(9, all.Plates[1] with { Id = 9, Hinged = false }) };
        Assert.True(ConcreteSettingsEdits.WithDefaultNonlinearity(all, added, [], [9]).Plates[9].Hinged);
        Assert.True(PlateEdits.Mesh(all, 1).Connected);
    }
}
