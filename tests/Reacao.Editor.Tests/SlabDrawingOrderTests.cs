using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Laje de concreto armado de 4 × 8 m em vigas rígidas nos quatro lados: a armadura em x (vão curto, a direção em que as barras são
/// detalhadas) não depende do vértice em que o contorno começa nem do tipo de malha. Antes, a verificação dava as armaduras
/// nos eixos dos elementos: começando o contorno por um lado em y, as de x e y saíam trocadas, e com um canto cortado cada
/// triângulo tinha os seus eixos.
/// </summary>
public sealed class SlabDrawingOrderTests
{
    private static (SlabFlexureRow Flexure, SlabServiceRow Service, IReadOnlyList<Reacao.Codes.Concrete.SlabMoment> Moments) Check(int start, double cut)
    {
        var c30 = new Material("C30", 26.8e6, 25, 11.2e6) { Kind = MaterialKind.CastInPlaceConcrete };
        List<Vector3> outline = cut > 0
            ? [new(0, 0, 0), new(4, 0, 0), new(4, 8 - cut, 0), new(4 - cut, 8, 0), new(0, 8, 0)]
            : [new(0, 0, 0), new(4, 0, 0), new(4, 8, 0), new(0, 8, 0)];
        outline = [.. outline.Skip(start), .. outline.Take(start)];
        var m = new StructuralModel();
        var nodes = outline.Select((p, i) => m.AddNode(i + 1, p.X, p.Y, 0)).ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            m.AddSupport(Support.Pinned(nodes[i]));
            m.AddMember(new Member(i + 1, nodes[i], nodes[(i + 1) % nodes.Count], new Section("20x80", 0.16, 8.5e-2, 5.3e-4, 1.8e-6), c30) { Design = new MemberDesign { Role = MemberRole.Beam } });
        }

        m.SetPlate(new Plate(1, outline, 0.18, c30, 0.5));
        var g = m.AddLoadCase(new LoadCase("G", includeSelfWeight: true));
        g.Add(new PlatePressure(1, -5));
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        m.AddCombination(new LoadCombination("CF", [(g, 1)]) { Kind = CombinationKind.ServiceFrequent });
        m.AddCombination(new LoadCombination("CQP", [(g, 1)]) { Kind = CombinationKind.ServiceQuasiPermanent });
        var document = ModelBridge.FromModel(m);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken);
        m = ModelBridge.ToModel(document);
        return (Assert.Single(SlabChecks.Flexure(m, set)), Assert.Single(SlabChecks.Serviceability(m, set)), SlabChecks.Moments(m, set));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(0, 0.4)]
    [InlineData(1, 0.4)]
    [InlineData(3, 0.4)]
    public void Steel_directions_do_not_depend_on_the_first_corner_nor_on_the_mesh(int start, double cut)
    {
        var (flexure, service, moments) = Check(0, 0);
        var (f, s, mm) = Check(start, cut);
        Assert.True(flexure.MdBottomX > 1.5 * flexure.MdBottomY, $"{flexure.MdBottomX} {flexure.MdBottomY}");
        Assert.True(f.Ok, f.Error);
        var tolerance = cut > 0 ? 0.1 : 1e-6;
        Assert.InRange(f.MdBottomX / flexure.MdBottomX, 1 - tolerance, 1 + tolerance);
        Assert.InRange(f.MdBottomY / flexure.MdBottomY, 1 - 2 * tolerance, 1 + 2 * tolerance);
        Assert.InRange(s.Deflection / service.Deflection, 1 - tolerance, 1 + tolerance);
        Assert.InRange(s.MaFrequent / service.MaFrequent, 1 - tolerance, 1 + tolerance);
        if (cut == 0)
            Assert.Equal(moments.Min(p => p.Mx), mm.Min(p => p.Mx), 6);
    }
}
