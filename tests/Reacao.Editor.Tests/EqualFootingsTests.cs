using Xunit;
using Reacao.Catalogs;
using Reacao.Codes.Concrete;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Tests;

/// <summary>Sapatas isoladas de medidas parecidas igualadas pela maior em "Otimizar as sapatas" (prática de obra, menos tamanhos de fôrma).</summary>
public class EqualFootingsTests
{
    [Fact]
    public void Close_sizes_take_the_larger_one_and_far_ones_stay()
    {
        var plain = Sizes(Resize(null));
        var equal = Resize("0.15");
        var sizes = Sizes(equal);
        Assert.All(equal, r => Assert.True(r.Ok));
        // Três cargas próximas e uma bem maior: sem a opção, três medidas ou mais; com ela, as próximas tomam a maior delas.
        Assert.True(plain.Distinct().Count() >= 3, string.Join(" ", plain));
        Assert.Equal((plain[2], plain[2], plain[2], plain[3]), (sizes[0], sizes[1], sizes[2], sizes[3]));
        // Gravadas, não há mais o que propor.
        Assert.Empty(Resize("0.15", [.. equal.Select(r => r.After)]));
    }

    private static List<(double A, double B, double H)> Sizes(IReadOnlyList<Codes.Concrete.Foundations.FootingResize> list) => [.. list.Select(r => (r.After.A, r.After.B, r.After.H))];

    private static IReadOnlyList<Codes.Concrete.Foundations.FootingResize> Resize(string? tolerance, IReadOnlyList<Foundation>? saved = null)
    {
        var m = new StructuralModel();
        var g = new LoadCase("G");
        var steel = new Material("S", 200e6, 0.3, 78.5);
        double[] loads = [300, 330, 360, 900];
        for (var i = 0; i < loads.Length; i++)
        {
            var (foot, top) = (m.AddNode(2 * i + 1, 6 * i, 0, 0), m.AddNode(2 * i + 2, 6 * i, 0, 3));
            m.AddMember(new Member(i + 1, foot, top, new Section("P", 0.01, 1e-4, 1e-4, 1e-6), steel));
            m.AddSupport(Support.Fixed(foot));
            g.Add(new NodalLoad(top, 0, 0, -loads[i]));
        }

        m.AddLoadCase(g);
        m.AddCombination("ELS", (g, 1.0));
        m.AddCombination("ELU", (g, 1.4));
        m.Foundations = saved ?? [.. loads.Select((_, i) => new Foundation(i + 1, FoundationKind.Footing, [new(2 * i + 1, 0.2, 0.2)], 0.8, 0.8, 0.4, 0.05, 25_000)
            { SoilPressure = 200, Bars = [new("a", 0.010, 6, 0.14), new("b", 0.010, 6, 0.14)] })];
        if (tolerance is not null)
            m.SetDesignCriterion(new DesignCriterion("Concreto", MaterialKind.CastInPlaceConcrete, new MemberDesign()) { Options = new Dictionary<string, string> { [ConcreteCriteriaKeys.FootingEqualSizes] = tolerance } });
        var doc = ModelBridge.FromModel(m);
        return FoundationChecks.Resize(ModelBridge.ToModel(doc), AnalysisRunner.Run(doc, 1));
    }
}
