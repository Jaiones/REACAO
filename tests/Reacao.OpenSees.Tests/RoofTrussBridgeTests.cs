using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// As duas coberturas dos testes do gerador de ligações (TrussConnectionTests e TubeTrussTests), agora com dois pórticos
/// ligados pelas terças: tesoura Pratt em cantoneira dupla sobre pilares W e tesoura Warren em tubos circulares sobre
/// pilares de tubo quadrado. Esforços, 2ª ordem, modal e flambagem, com as diagonais engastadas ou rotuladas.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class RoofTrussBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Cobertura_em_trelica(bool tubes, bool pinnedWebs)
    {
        var whole = Prepared(tubes, pinnedWebs, 1);
        var cases = whole.LoadCases;
        var lumped = new ModalOptions { Mass = MassFormulation.Lumped };
        await AssertAgreesAsync(whole, cases.Select(c => (EngineAnalysis)new StaticAnalysis(c)).Append(new ModalRequest(6, lumped)).ToArray(), 1e-8);
        await AssertAgreesAsync(whole, cases.Select(c => (EngineAnalysis)new StaticAnalysis(c, SecondOrder: true)).ToArray(), 1e-3);

        var divided = Prepared(tubes, pinnedWebs, AnalysisRunner.BucklingDivisions);
        var (report, reacao, opensees) = await CompareAsync(divided, divided.LoadCases.Select(c => (EngineAnalysis)new BucklingRequest(c, 3)).ToArray());
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.NotCompared or BridgeDiagnostics.AnalysisFailed);
        Assert.Equal(cases.Count, reacao.Bucklings.Count);
        foreach (var (own, other) in reacao.Bucklings.Zip(opensees.Results.Bucklings))
        {
            Output.WriteLine($"{own.Analysis}: {string.Join(" ", own.Factors.Select(f => f.ToString("G6")))} × {string.Join(" ", other.Factors.Select(f => f.ToString("G6")))}");
            Assert.NotEmpty(own.Factors);
            Assert.All(own.Factors.Zip(other.Factors), f => Assert.Equal(1, f.Second / f.First, 0.01));
        }
    }

    private static StructuralModel Prepared(bool tubes, bool pinnedWebs, int divisions)
    {
        var document = ModelBridge.FromModel(Roof(tubes, pinnedWebs));
        var (model, messages, _) = AnalysisRunner.Prepare(document with { Analysis = document.Analysis with { MemberDivisions = divisions } });
        Assert.True(model is not null, string.Join(" | ", messages.Select(m => m.Code)));
        return model;
    }

    private static CatalogProfile P(string designation) => ProfileCatalogs.All.SelectMany(c => c.Profiles).First(p => p.Designation == designation);

    private static Section Twin(string designation) =>
        new CompositeSection(P(designation), CompositeArrangement.DoubleTee, CompositeConnection.BattenPlates, new CompositeData { Separation = 0.008 }).ToCoreSection();

    private static StructuralModel Roof(bool tubes, bool pinnedWebs)
    {
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        var purlin = P("Ue 150 x 60 x 20 x 2,25").ToCoreSection();
        var (chord, web, column) = tubes
            ? (P("Tubo Ø 114,30 x 4,75").ToCoreSection(), P("Tubo Ø 60,30 x 3,00").ToCoreSection(), P("Tubo 100 x 100 x 4,75").ToCoreSection())
            : (Twin("L 76,20 x 6,35"), Twin("L 63,50 x 6,35"), P("W 250 x 25,3").ToCoreSection());
        Node N(double x, double y, double z) =>
            model.Nodes.FirstOrDefault(n => Math.Abs(n.X - x) + Math.Abs(n.Y - y) + Math.Abs(n.Z - z) < 1e-9) ?? model.AddNode(model.Nodes.Count + 1, x, y, z);
        Member Bar(double x0, double y0, double z0, double x1, double y1, double z1, Section s, EndConnection? end = null) =>
            model.AddMember(new Member(model.Members.Count + 1, N(x0, y0, z0), N(x1, y1, z1), s, steel)
            {
                ConnectionAtStart = end ?? EndConnection.Rigid,
                ConnectionAtEnd = end ?? EndConnection.Rigid,
            });

        foreach (var y in new[] { 0.0, 5 })
        {
            var bottom = tubes ? new[] { 0, 0.75, 2.25, 3.75, 5.25, 6 } : new[] { 0, 1.5, 3, 4.5, 6 };
            for (var i = 0; i < 4; i++)
            {
                Bar(1.5 * i, y, 5, 1.5 * (i + 1), y, 5, chord);
            }

            for (var i = 0; i + 1 < bottom.Length; i++)
            {
                Bar(bottom[i], y, 4, bottom[i + 1], y, 4, chord);
            }

            var webs = tubes
                ? bottom[1..^1].SelectMany(x => new[] { (x, x - 0.75), (x, x + 0.75) })
                : new[] { (1.5, 1.5), (3, 3), (4.5, 4.5), (1.5, 0), (3, 1.5), (3, 4.5), (4.5, 6.0) };
            foreach (var (low, high) in webs)
            {
                Bar(low, y, 4, high, y, 5, web, pinnedWebs ? EndConnection.Pinned : EndConnection.Rigid);
            }

            foreach (var x in new[] { 0.0, 6 })
            {
                Bar(x, y, 0, x, y, 4, column);
                Bar(x, y, 4, x, y, 5, column);
                model.AddSupport(Support.Fixed(N(x, y, 0)));
            }
        }

        var gravity = model.AddLoadCase(new LoadCase("gravidade", includeSelfWeight: true));
        var suction = model.AddLoadCase(new LoadCase("sucção e vento lateral"));
        foreach (var x in new[] { 1.5, 3, 4.5 })
        {
            var bar = Bar(x, 0, 5, x, 5, 5, purlin);
            gravity.Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, -1.5));
            suction.Add(new MemberUniformLoad(bar, LoadDirection.GlobalZ, 1.2));
        }

        foreach (var y in new[] { 0.0, 5 })
        {
            suction.Add(new NodalLoad(N(0, y, 5), Fx: 3, Fy: 0.5));
        }

        return model;
    }
}
