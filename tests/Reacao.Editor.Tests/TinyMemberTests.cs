using Reacao.Catalogs;
using Reacao.Catalogs.Sections;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Viga de 8 m com um trecho de milímetros lançado junto ao nó do meio (relato de outro projeto, item 7): com 1 mm ou menos
/// a rigidez do trecho passava 10⁹ vezes a das vizinhas e o cálculo parava com mecanismo falso. O trecho vira ligação rígida
/// só no cálculo, e o resultado é o da viga sem ele.
/// </summary>
public sealed class TinyMemberTests
{
    private static ResultSet Run(double piece)
    {
        var m = new StructuralModel();
        var c = Reacao.Catalogs.Materials.Concrete.FromFck(40).ToCoreMaterial();
        var (beam, column) = (new RectangleSection(0.3, 1.2).ToCoreSection(), new RectangleSection(0.25, 0.4).ToCoreSection());
        var (a, b, k, h) = (m.AddNode(1, 0, 0, 3), m.AddNode(2, 8, 0, 3), m.AddNode(3, 4, 0, 3), m.AddNode(4, 4, 0, 1));
        var (fa, fb) = (m.AddNode(5, 0, 0, 0), m.AddNode(6, 8, 0, 0));
        m.AddSupport(Support.Fixed(fa));
        m.AddSupport(Support.Fixed(fb));
        m.AddMember(new Member(1, fa, a, column, c));
        m.AddMember(new Member(2, fb, b, column, c));
        m.AddMember(new Member(3, a, k, beam, c));
        m.AddMember(new Member(5, k, h, column, c));
        if (piece > 0)
        {
            var x = m.AddNode(7, 4 + piece, 0, 3);
            m.AddMember(new Member(4, k, x, beam, c));
            m.AddMember(new Member(6, x, b, beam, c));
        }
        else
        {
            m.AddMember(new Member(6, k, b, beam, c));
        }

        m.AddLoadCase(new LoadCase("PP", true));
        return AnalysisRunner.Run(ModelBridge.FromModel(m), 1, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(0.001)]
    [InlineData(0.0001)]
    public void Millimetre_piece_becomes_a_rigid_link(double piece)
    {
        var reference = Run(0).States.First(s => s.Name == "PP").State!.Displacement(3).Uz;
        var set = Run(piece);
        var state = set.States.First(s => s.Name == "PP").State!;
        Assert.Equal(reference, state.Displacement(3).Uz, Math.Abs(reference) * 1e-3);
        Assert.Contains(set.Messages, x => x.Text.Contains("viraram ligação rígida") && x.Text.Contains(": 4."));
        _ = new ResultDesignForces(set).Stations(4, "PP"); // a barra sem trecho no cálculo não derruba a leitura
    }
}
