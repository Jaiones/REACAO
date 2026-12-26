using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Galpão de uma água saído do gerador do Catálogo (vão 20 m, beiral baixo 6 m e alto 9 m, 8,5°), com o vento da
/// ABNT NBR 6123:2023: a cobertura recebe a Tabela 8 em todas as direções, nenhum pano fica sem vento e, em cada caso,
/// a soma das reações fecha com a resultante dos panos (equilíbrio).
/// </summary>
public class GeneratedMonoPitchWindTests(ITestOutputHelper output)
{
    private static ModelDocument Shed(double[] bays)
    {
        var w = SampleModels.Frame().Members.First();
        var d = GeneratorEdits.Shed(new Vec3(0, 0, 0), 20, bays, 6, 9, 4, w.Section, w.Section, w.Section, w.Section, w.Material,
            SupportType.Fixed, loadPanels: true, sagRods: 1, girtSpaces: 3, gableEnds: true, monoSlope: true).Apply(ModelDocument.Empty());
        return d with { Wind = new WindSettings { V0 = 30, Category = "III", S3Group = 3, Cpi = [0.2, -0.3] } };
    }

    [Fact]
    public void Generated_mono_pitch_shed_gets_table_8_and_closes_equilibrium()
    {
        var doc = Shed([6, 6, 6, 6, 6]);
        var m = ModelBridge.ToModel(doc);
        var g = WindCaseGenerator.Generate(m);
        foreach (var x in g.Warnings) output.WriteLine(x);
        var roof = doc.LoadPanels.Values.Single(p => p.Name == "Cobertura").Id;
        var traces = g.Memorial!.Panels.Where(t => t.Panel == roof).ToList();
        Assert.Equal(4, traces.Count);
        Assert.All(traces, t => Assert.Contains("Tabela 8", t.Source));
        foreach (var c in g.Cases)
            m.AddLoadCase(c.Case);
        Assert.Empty(AnalysisRunner.UnloadedWindPanels(m));

        var set = AnalysisRunner.Run(ModelBridge.FromModel(m), 0, TestContext.Current.CancellationToken);
        Assert.True(set.HasResults);
        var supports = m.Supports.Select(s => s.Node.Id).ToList();
        foreach (var c in g.Cases)
        {
            var applied = c.Case.PanelLoads.Aggregate(Vector3.Zero, (sum, l) =>
            {
                var o = m.FindLoadPanel(l.Panel)!.Outline;
                return sum + PlaneGeometry.Normal(o) * (l.Value * PlaneGeometry.Area(o));
            });
            var state = set.States.Single(s => s.Name == c.Case.Name).State!;
            var r = supports.Aggregate(Vector3.Zero, (sum, n) => sum + new Vector3(state.Reaction(n).Fx, state.Reaction(n).Fy, state.Reaction(n).Fz));
            output.WriteLine($"{c.Case.Name}: {applied.X:0.0} {applied.Y:0.0} {applied.Z:0.0} | {r.X:0.0} {r.Y:0.0} {r.Z:0.0}");
            var tol = 1e-3 * Math.Max(1, applied.Length);
            Assert.Equal(-applied.X, r.X, tol);
            Assert.Equal(-applied.Y, r.Y, tol);
            Assert.Equal(-applied.Z, r.Z, tol);
        }
    }

    /// <summary>
    /// Comprimento menor que o vão (18 m contra 20 m): a água cai na direção do lado maior, que a norma não cobre. O
    /// gerador aplica a Tabela 8 com as zonas pelo vão (ADR 0120), com aviso, e a cobertura não fica sem vento.
    /// </summary>
    [Fact]
    public void Short_generated_mono_pitch_shed_still_loads_the_roof()
    {
        var doc = Shed([6, 6, 6]);
        var m = ModelBridge.ToModel(doc);
        var g = WindCaseGenerator.Generate(m);
        foreach (var x in g.Warnings) output.WriteLine(x);
        foreach (var c in g.Cases)
            m.AddLoadCase(c.Case);
        Assert.Empty(AnalysisRunner.UnloadedWindPanels(m));
        Assert.Contains(g.Warnings, w => w.StartsWith("Telhado com a cumeeira paralela ao lado menor", StringComparison.Ordinal));
    }
}
