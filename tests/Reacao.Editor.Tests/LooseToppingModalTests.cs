using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Modal com laje de vigota biapoiada: os nós da capa entre as vigotas só têm 1/1000 da flexão da capa (ADR 00199) e não
/// podem dar modos próprios, sem sentido físico (casa de dois pavimentos: modos locais a partir de 6 Hz).
/// </summary>
public sealed class LooseToppingModalTests
{
    private const double E = 26_838_405;
    private static readonly Material C30 = new("C30", E, 25, E / 2.4) { Kind = MaterialKind.CastInPlaceConcrete, MassDensity = 2.5 };

    internal static StructuralModel Building(double? cut)
    {
        const double L = 3, B = 4, S = 0.5;
        var m = new StructuralModel();
        double[] xs = cut is { } c ? [0, c, B] : [0, B];
        var beam = new Section("V 20x100", 0.2, 0.2 / 12, 6.67e-4, 2e-3);
        var id = 1;
        foreach (var y in new[] { 0, L })
        {
            var line = xs.Select(x => m.AddNode(id++, x, y, 3)).ToList();
            foreach (var (a, b) in line.Zip(line.Skip(1)))
                m.AddMember(new Member(id++, a, b, beam, C30));
            foreach (var t in new[] { line[0], line[^1] })
            {
                var foot = m.AddNode(id++, t.X, t.Y, 0);
                m.AddSupport(Support.Fixed(foot));
                m.AddMember(new Member(id++, foot, t, new Section("P 50x50", 0.25, 5.2e-3, 5.2e-3, 8.8e-3), C30));
            }
        }

        var dir = new Vector3(0, 1, 0);
        m.SetPlate(new Plate(1, [new(0, 0, 3), new(B, 0, 3), new(B, L, 3), new(0, L, 3)], 0.14, C30, 0.5)
        {
            Name = "L1", LocalAxisX = dir,
            System = new SlabSystem(SlabType.Lattice) { Direction = dir, RibSpacing = S, RibWidth = 0.09, TotalHeight = 0.14, Topping = 0.05, Product = "TR 08644", PinnedRibs = true },
        });
        var g = new LoadCase("G");
        g.Add(new PlatePressure(1, -1));
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.0)]) { Kind = CombinationKind.UltimateNormal });
        return m;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(2.0)]
    public void Pinned_joist_slab_gives_no_modes_of_the_loose_topping_nodes(double? cut)
    {
        var doc = ModelBridge.FromModel(Building(cut));
        doc = doc with { Analysis = doc.Analysis with { Modal = doc.Analysis.Modal with { Modes = 12 } } };
        var set = AnalysisRunner.RunModal(doc, 1, TestContext.Current.CancellationToken);
        Assert.False(set.HasErrors, string.Join("; ", set.Messages.Select(x => x.Text)));
        var loose = LooseToppingNodes.Of(set.Model);
        foreach (var s in set.States)
        {
            double Amp(Node n) => s.State!.Displacement(n.Id) is var u ? Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy + u.Uz * u.Uz) : 0;
            var (free, held) = (set.Model!.Nodes.Where(n => loose.Contains(n.Id)).Select(Amp).DefaultIfEmpty(0).Max(), set.Model.Nodes.Where(n => !loose.Contains(n.Id)).Max(Amp));
            Assert.True(free <= 1.05 * held, $"{s.Name}, {s.Mode!.Value:0.00} Hz: nó solto da capa com {free:0.000} contra {held:0.000} no resto");
        }

        // Vigota T biapoiada (50 × 5 + 9 × 9 cm, L = 3 m) sobre vigas rígidas: f₁ = π/(2L²)·√(EI/m) (Clough e Penzien,
        // Dynamics of Structures, 2ª ed., viga simplesmente apoiada). Antes, o 1º modo era a capa sozinha, a 10 Hz.
        const double L = 3, S = 0.5;
        var (af, aw) = (S * 0.05, 0.09 * 0.09);
        var yg = (af * 0.025 + aw * 0.095) / (af + aw);
        var i = S * Math.Pow(0.05, 3) / 12 + af * Math.Pow(yg - 0.025, 2) + 0.09 * Math.Pow(0.09, 3) / 12 + aw * Math.Pow(0.095 - yg, 2);
        var f1 = Math.PI / (2 * L * L) * Math.Sqrt(E * i / (2.5 * (af + aw)));
        Assert.Contains(set.States, s => s.Mode!.Value > 0.95 * f1 && s.Mode.Value < 1.1 * f1);
        Assert.All(set.States, s => Assert.True(s.Mode!.Value > 0.6 * f1, $"{s.Name}: {s.Mode.Value:0.00} Hz"));
        Assert.Contains(set.Messages, x => x.Code == "CAPA_SOLTA_MODAL");
    }
}
