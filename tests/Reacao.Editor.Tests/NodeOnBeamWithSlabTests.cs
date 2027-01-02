using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Core.Validation;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga que se apoia no meio de outra, num nó que a de apoio não tem (relato de outro projeto): com laje no modelo, a malha
/// divide a viga de apoio no nó e os dois trabalham juntos, com o mesmo deslocamento da viga dividida à mão; o aviso
/// NO_SOBRE_BARRA, que diz que não se ligam, não pode sair. Sem laje, o aviso continua.
/// </summary>
public sealed class NodeOnBeamWithSlabTests
{
    private static (double Uz, int Warnings) Run(bool slab, bool split)
    {
        var m = new StructuralModel();
        var c = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial();
        var (beam, column) = (new RectangleSection(0.2, 0.6).ToCoreSection(), new RectangleSection(0.3, 0.3).ToCoreSection());
        (double X, double Y)[] corners = [(0, 0), (8, 0), (8, 6), (0, 6)];
        for (var i = 0; i < 4; i++)
        {
            var foot = m.AddNode(i + 1, corners[i].X, corners[i].Y, -3);
            m.AddSupport(Support.Fixed(foot));
            m.AddMember(new Member(i + 1, foot, m.AddNode(i + 11, corners[i].X, corners[i].Y, 0), column, c) { Design = new MemberDesign { Role = MemberRole.Column } });
        }

        var (a, b) = (m.AddNode(21, 4, 0, 0), m.AddNode(22, 4, 6, 0));
        var id = 10;
        Member Beam(Node s, Node e) => m.AddMember(new Member(++id, s, e, beam, c) { Design = new MemberDesign { Role = MemberRole.Beam } });
        var hung = Beam(a, b);
        Beam(m.GetNode(12), m.GetNode(13));
        Beam(m.GetNode(14), m.GetNode(11));
        if (split)
        {
            Beam(m.GetNode(11), a); Beam(a, m.GetNode(12)); Beam(m.GetNode(13), b); Beam(b, m.GetNode(14));
        }
        else
        {
            Beam(m.GetNode(11), m.GetNode(12)); Beam(m.GetNode(13), m.GetNode(14));
        }

        var g = new LoadCase("PP", true);
        g.Add(new MemberUniformLoad(hung, LoadDirection.GlobalZ, -20));
        if (slab)
            m.SetPlate(new Plate(1, [new(0, 0, 0), new(8, 0, 0), new(8, 6, 0), new(0, 6, 0)], 0.15, c, 0.6) { LocalAxisX = new Vector3(1, 0, 0) });
        m.AddLoadCase(g);
        m.AddCombination(new LoadCombination("ELU", [(g, 1.4)]) { Kind = CombinationKind.UltimateNormal });
        var warnings = ModelValidator.Validate(m).Count(i => i.Diagnostic.Code == "NO_SOBRE_BARRA");
        if (!slab)
            return (double.NaN, warnings); // a viga apoiada fica solta: sem laje, o cálculo nem fecha
        var state = AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken).States.First(s => s.Name == "PP").State!;
        return (state.Displacement(21).Uz, warnings);
    }

    [Fact]
    public void With_a_slab_the_node_is_tied_and_not_reported()
    {
        var (uz, warnings) = Run(slab: true, split: false);
        Assert.Equal(0, warnings);
        Assert.Equal(Run(slab: true, split: true).Uz, uz, 1e-4);
        Assert.Equal(2, Run(slab: false, split: false).Warnings);
    }
}
