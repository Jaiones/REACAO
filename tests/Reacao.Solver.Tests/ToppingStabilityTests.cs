using Reacao.Core.Model;
using Reacao.Core.Preprocessing;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Viga com a disposição da seção no cálculo sob laje de vigotas biapoiadas (ADR 0284). Laje de 4 × 4 m com vigotas em x
/// sobre duas vigas de 14 × 50 em y, biapoiadas em 4 m: cada viga leva q·4/2 e, sozinha, M = (2q)·4²/8 = 4q (estática).
/// </summary>
public class ToppingStabilityTests
{
    private const double L = 4;

    private static StructuralModel Slab(double q, SectionPlacement? placement = null, Vector3 rigid = default)
    {
        var model = new StructuralModel();
        var concrete = new Material("C25", 24e6, 0, 10e6);
        var section = new Section("14x50", 0.07, 0.14 * 0.125 / 12, 0.5 * 0.002744 / 12, 3.8e-4) { Bounds = new SectionBounds(-0.07, 0.07, -0.25, 0.25) };
        var n = new[] { (0.0, 0.0), (L, 0.0), (L, L), (0.0, L) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 3)).ToArray();
        foreach (var (id, a, b) in new[] { (1, 0, 3), (2, 1, 2) })
        {
            model.AddMember(new Member(id, n[a], n[b], section, concrete) { Placement = placement, OffsetAtStart = rigid, OffsetAtEnd = rigid });
            // Rolete em y numa ponta; o giro da viga em torno do próprio eixo fica preso.
            model.AddSupport(new Support(n[a], new[] { true, true, true, false, true, true }));
            model.AddSupport(new Support(n[b], new[] { true, false, true, false, true, true }));
        }

        model.SetPlate(new Plate(1, new Vector3[] { new(0, 0, 3), new(L, 0, 3), new(L, L, 3), new(0, L, 3) }, 0.12, concrete, 0.5)
        {
            System = new SlabSystem(SlabType.Lattice) { Direction = new Vector3(1, 0, 0), RibSpacing = 0.42, RibWidth = 0.1, TotalHeight = 0.16, Topping = 0.04, PinnedRibs = true, Product = "TB 12M" },
        });
        model.AddLoadCase(new LoadCase("q")).Add(new PlatePressure(1, -q, ShellLoadDirection.GlobalZ));
        return model;
    }

    private static (double N, double M) Middle(AnalysisModel analysis, AnalysisResult result)
    {
        var piece = analysis.MemberPieces[1].OrderBy(p => p.Start).First(p => p.End >= 0.5 - 1e-9);
        var end = result.MemberEnd(piece.MemberId);
        return (end.FxJ, end.MyJ);
    }

    [Fact]
    public void Topo_da_viga_no_no_nao_vira_viga_T_com_a_laje()
    {
        var placement = new SectionPlacement
        {
            Point = InsertionPoint.TopCenter, AffectsAnalysis = true,
            GlobalOffsetAtStart = new Vector3(0.03, 0, 0), GlobalOffsetAtEnd = new Vector3(0.03, 0, 0),
        };
        var analysis = AnalysisModel.Build(Slab(5, placement));
        var (n, m) = Middle(analysis, LinearStaticAnalysis.Run(analysis.Model, analysis.Model.LoadCases[0]));

        Assert.Equal(0, n, 0.5);
        Assert.Equal(20, Math.Abs(m), 0.6);
        Assert.Contains(analysis.Notes, x => x.Contains("Barras 1, 2") && x.Contains("viga T"));
        var first = analysis.Model.GetMember(analysis.MemberPieces[1][0].MemberId);
        Near(0.03, first.OffsetAtStart.X);
        Near(0, first.OffsetAtStart.Z, absolute: 1e-12);
    }

    /// <summary>Com o trecho rígido digitado a viga é T de propósito: a capa comprimida não flamba com 1/1000 da rigidez dela.</summary>
    [Fact]
    public void Capa_comprimida_da_viga_T_nao_muda_a_segunda_ordem()
    {
        var analysis = AnalysisModel.Build(Slab(40, rigid: new Vector3(0, 0, -0.25)));
        var load = analysis.Model.LoadCases[0];
        var (n1, m1) = Middle(analysis, LinearStaticAnalysis.Run(analysis.Model, load));
        var (n2, m2) = Middle(analysis, PDeltaAnalysis.Run(analysis.Model, load));

        Assert.True(n1 > 100, $"a viga T leva tração: {n1}");
        Near(n1, n2, relative: 0.02);
        Near(m1, m2, relative: 0.02);
    }
}
