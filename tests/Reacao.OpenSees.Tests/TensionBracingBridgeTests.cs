using System.Text.RegularExpressions;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// 2ª ordem com tirantes (issue #101, item 3). No OpenSees o tirante vai como treliça (Truss) de material bilinear,
/// resolvida por Newton junto com as barras de transformação PDelta; a Truss não tem rigidez geométrica, e a
/// diferença que isso dá está no catálogo ("tirante-segunda-ordem"). No Reação, P-Delta iterado com o conjunto de
/// barras frouxas.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TensionBracingBridgeTests : BridgeTestBase
{
    public TensionBracingBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static string ShedJson() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Modelos", "galpao-20x18.reacao"));

    /// <summary>Galpão de exemplo (20 × 18 m) com as oito diagonais de contraventamento só de tração.</summary>
    internal static StructuralModel Shed() =>
        ModelFile.FromJson(Regex.Replace(ShedJson(), "(\"behavior\": \"Truss\",(?:[^{}]*?))\"axialLimit\": \"None\"", "$1\"axialLimit\": \"TensionOnly\""));

    private static StaticAnalysis Elu02(StructuralModel m, bool secondOrder) =>
        new(LoadCase.FromCombination(m.Combinations.Single(c => c.Name.StartsWith("ELU 02", StringComparison.Ordinal))), secondOrder);

    /// <summary>Pórtico plano com um par de tirantes em X e vento: o da esquerda trabalha, o outro fica frouxo.</summary>
    private static (StructuralModel Model, LoadCase Load) TiedPortal()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 5, 0);
        var n3 = model.AddPlaneNode(3, 0, 3);
        var n4 = model.AddPlaneNode(4, 5, 3);
        var column = Section.Plane("perfil", 0.008, 1.2e-4);
        var bar = Section.Plane("barra", 0.0008, 1e-8);
        model.AddMember(new Member(1, n1, n3, column, steel));
        model.AddMember(new Member(2, n2, n4, column, steel));
        model.AddMember(new Member(3, n3, n4, column, steel));
        model.AddMember(new Member(4, n1, n4, bar, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, n2, n3, bar, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var load = model.AddLoadCase(new LoadCase("vento", includeSelfWeight: true).Add(new NodalLoad(n3, Fx: 30, Fz: -200)).Add(new NodalLoad(n4, Fz: -200)));
        return (model, load);
    }

    [Fact]
    public async Task Portico_com_tirantes_em_2a_ordem()
    {
        var (model, load) = TiedPortal();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-9);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.TensionTie, report.Explanations);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.Equal(0, reacao.Statics[0].EndForces[5].FxJ, 9);
        Assert.True(reacao.Statics[0].EndForces[4].FxJ > 0);
        Assert.Equal(0, opensees.Results.Statics[0].EndForces[5].FxJ, 9);
        foreach (var s in report.Summaries)
        {
            Assert.InRange(s.MaxRelativeDifference, 0, 5e-3);
        }
    }

    /// <summary>
    /// Galpão, ELU 02 (1,0 G + 1,4 V0), os oito tirantes trabalhando. Em 1ª ordem os motores coincidem (o peso dos
    /// tirantes vai aos nós e volta às pontas como no Reação). Em 2ª ordem, o mesmo galpão com as diagonais como
    /// treliça comum dá a referência da diferença dos pórticos; o tirante sem rigidez geométrica soma pouco a ela.
    /// </summary>
    [Fact]
    public async Task Galpao_com_tirantes_em_2a_ordem()
    {
        var shed = Shed();
        Assert.Equal(8, shed.Members.Count(m => m.AxialLimit == AxialLimit.TensionOnly));
        var plain = ModelFile.FromJson(ShedJson());

        var (first, _, _) = await CompareAsync(shed, new EngineAnalysis[] { Elu02(shed, false) });
        Assert.True(first.Agrees);

        var (ties, reacao, opensees) = await CompareAsync(shed, new EngineAnalysis[] { Elu02(shed, true) }, tolerance: 1e-9);
        var (reference, _, _) = await CompareAsync(plain, new EngineAnalysis[] { Elu02(plain, true) }, tolerance: 1e-9);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.TensionTie, ties.Explanations);
        Assert.DoesNotContain(ties.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        Assert.All(reacao.Statics[0].EndForces.Where(f => f.Key >= 40), f => Assert.True(f.Value.FxJ > 0));
        foreach (var s in ties.Summaries)
        {
            var r = reference.Summaries.Single(x => x.Quantity == s.Quantity);
            Output.WriteLine($"{s.Quantity}: tirantes {s.MaxRelativeDifference:E2}, treliça comum {r.MaxRelativeDifference:E2}");
            Assert.InRange(s.MaxRelativeDifference, 0, 4e-3);
        }

        // Força nos tirantes.
        foreach (var id in Enumerable.Range(40, 8))
        {
            var a = reacao.Statics[0].EndForces[id].FxJ;
            var b = opensees.Results.Statics[0].EndForces[id].FxJ;
            Assert.Equal(a, b, Math.Abs(a) * 1e-3);
        }
    }

    /// <summary>
    /// O ELU 02 com cada carga de barra levada aos nós como q·L/2, sem momentos: as cargas são as mesmas nos dois
    /// motores também em grandes deslocamentos (o Reação leva a carga de barra aos nós na geometria inicial; a eleLoad
    /// do OpenSees acompanha a barra deformada).
    /// </summary>
    private static LoadCase NodalOnly(StructuralModel model, LoadCase source)
    {
        var forces = new Dictionary<Node, double[]>();
        foreach (var m in model.Members)
        {
            var axes = m.LocalAxes();
            var w = new double[3];
            void Uniform(LoadDirection direction, bool projected, double value)
            {
                var k = (int)direction;
                if (k < 3)
                {
                    for (var i = 0; i < 3; i++)
                    {
                        w[i] += axes[k, i] * value;
                    }

                    return;
                }

                k -= 3;
                w[k] += value * (projected ? Math.Sqrt(Math.Max(0, 1 - axes[0, k] * axes[0, k])) : 1.0);
            }

            if (source.IncludeSelfWeight)
            {
                Uniform(LoadDirection.GlobalZ, false, -m.Material.UnitWeight * m.Section.Area * source.SelfWeightFactor);
            }

            foreach (var l in source.UniformLoads.Where(l => ReferenceEquals(l.Member, m)))
            {
                Uniform(l.Direction, l.Projected, l.Value);
            }

            Assert.DoesNotContain(source.DistributedLoads, l => ReferenceEquals(l.Member, m));
            Assert.DoesNotContain(source.PointLoads, l => ReferenceEquals(l.Member, m));
            foreach (var n in new[] { m.Start, m.End })
            {
                var f = forces.TryGetValue(n, out var v) ? v : forces[n] = new double[3];
                for (var i = 0; i < 3; i++)
                {
                    f[i] += w[i] * m.Length / 2;
                }
            }
        }

        var load = new LoadCase(source.Name + " (nodal)");
        foreach (var (n, f) in forces)
        {
            load.Add(new NodalLoad(n, Fx: f[0], Fy: f[1], Fz: f[2]));
        }

        return load;
    }

    /// <summary>
    /// Grandes deslocamentos (verificação pedida pelo João em 06/12/2026): a análise de grandes deslocamentos do Reação
    /// e o OpenSees todo corrotacional (pórticos com a transformação Corotational, tirantes com a corotTruss, 10
    /// passos) dão a mesma força nos tirantes e os mesmos deslocamentos no galpão. A força de 4 vezes que a corotTruss
    /// deu na 2ª ordem vem de misturá-la com pórticos de transformação PDelta (linearizados), não de falha do Reação.
    /// </summary>
    [Fact]
    public async Task Galpao_com_tirantes_em_grandes_deslocamentos()
    {
        var python = OpenSeesAvailability.Require();
        var shed = Shed();
        var load = NodalOnly(shed, Elu02(shed, true).LoadCase);
        var reacao = LargeDisplacementAnalysis.Run(shed, load, steps: 10)[^1];

        var analyses = new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) };
        var script = OpenSeesExporter.Export(shed, analyses).Script!;
        string Corotational(string text, string tie) => Regex.Replace(
            text.Replace("modelo('PDelta' if segunda_ordem else 'Linear', None, soltos)", "modelo('Corotational' if segunda_ordem else 'Linear', None, soltos)")
                .Replace("ops.integrator('LoadControl', 1.0)", "ops.integrator('LoadControl', 0.1)")
                .Replace("retorno = ops.analyze(1)", "retorno = ops.analyze(10)"),
            @"ops\.element\('Truss', (4[0-7]),",
            m => $"ops.element('{tie}', {m.Groups[1].Value},");
        async Task<EngineResults> RunAsync(string text)
        {
            var run = await OpenSeesRunner.RunAsync(python, text, cancellationToken: Token);
            Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
            return OpenSeesResultReader.Read(run.ResultJson!, analyses, python);
        }

        var corotational = await RunAsync(Corotational(script, "corotTruss"));
        var scale = reacao.Displacements.Values.Max(d => Math.Max(Math.Abs(d.Ux), Math.Max(Math.Abs(d.Uy), Math.Abs(d.Uz))));
        foreach (var (id, d) in reacao.Displacements)
        {
            var o = corotational.Statics[0].Displacements[id];
            Assert.Equal(d.Ux, o.Ux, scale * 1e-5);
            Assert.Equal(d.Uy, o.Uy, scale * 1e-5);
            Assert.Equal(d.Uz, o.Uz, scale * 1e-5);
        }

        foreach (var id in Enumerable.Range(40, 8))
        {
            Output.WriteLine($"tirante {id}: Reação {reacao.Members[id].Axial:F4} × OpenSees {corotational.Statics[0].EndForces[id].FxJ:F4}");
            Assert.Equal(reacao.Members[id].Axial, corotational.Statics[0].EndForces[id].FxJ, 1e-3);
        }

        // A mistura: pórticos em PDelta e tirantes em corotTruss. A força nos tirantes que trabalham fica 3 a 4 vezes maior.
        var mixed = await RunAsync(Regex.Replace(script, @"ops\.element\('Truss', (4[0-7]),", m => $"ops.element('corotTruss', {m.Groups[1].Value},"));
        Assert.True(mixed.Statics[0].EndForces[40].FxJ > 3 * reacao.Members[40].Axial);
    }
}
