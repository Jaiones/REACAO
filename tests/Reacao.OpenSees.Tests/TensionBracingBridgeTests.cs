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

    internal static StaticAnalysis Elu02(StructuralModel m, bool secondOrder) =>
        new(LoadCase.FromCombination(Elu02(m)), secondOrder);

    /// <summary>
    /// Metade do ELU 02, para os grandes deslocamentos: as travessas do exemplo não têm travamento lateral no modelo e
    /// flambam com torção entre 0,62 e 0,65 da carga (a flambagem linear dá 0,515), e a análise para ali.
    /// </summary>
    internal static LoadCase HalfElu02(StructuralModel m) =>
        LoadCase.FromCombination(new LoadCombination("ELU 02 pela metade", Elu02(m).Terms.Select(t => (t.Case, t.Factor / 2)).ToArray()));

    private static LoadCombination Elu02(StructuralModel m) => m.Combinations.Single(c => c.Name.StartsWith("ELU 02", StringComparison.Ordinal));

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
    /// Escora só de compressão sobre um apoio de mola horizontal, em 2ª ordem: o P-Δ dela é o que conta. Solução
    /// fechada da barra rígida rotulada na base (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., seção 1.1):
    /// u = H/(k − N/L). A barra de seção agregada com PDelta confere com o Reação; a Truss, sem rigidez geométrica,
    /// daria H/k (6% a menos).
    /// </summary>
    [Fact]
    public async Task Escora_sobre_mola_em_2a_ordem()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 3);
        model.AddMember(new Member(1, a, b, Section.Plane("barra", 0.002, 1e-8), steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.CompressionOnly });
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(new Support(b, new[] { false, false, false, false, false, false }, new[] { 500.0, 0, 1e4, 0, 0, 0 }));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fx: 1, Fz: -100)));
        // Deslocamentos em 3·10⁻⁹; o momento do diagrama (N·δ ao longo da barra) em 6·10⁻⁸ da escala dele, que é pequena.
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 1e-7);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
        var n = reacao.Statics[0].EndForces[1].FxJ;
        Assert.Equal(1 / (500 + n / 3), reacao.Statics[0].Displacements[2].Ux, 1e-15);
        Assert.Equal(1 / (500 + n / 3), opensees.Results.Statics[0].Displacements[2].Ux, 1e-11);
        Assert.Contains(FormulationCatalog.TensionTie, report.Explanations);
    }

    /// <summary>
    /// Pórtico com tirantes em 2ª ordem: o tirante que trabalha dá no OpenSees o mesmo que a diagonal como treliça
    /// comum (barra rotulada com transformação PDelta), sem a frouxa. A diferença que sobra contra o Reação é só a da
    /// 2ª ordem dos pórticos.
    /// </summary>
    [Fact]
    public async Task Tirante_em_2a_ordem_igual_a_trelica_comum()
    {
        var (tied, _) = TiedPortal();
        var load = tied.AddLoadCase(new LoadCase("vento sem peso")
            .Add(new NodalLoad(tied.Nodes.Single(x => x.Id == 3), Fx: 30, Fz: -200)).Add(new NodalLoad(tied.Nodes.Single(x => x.Id == 4), Fz: -200)));
        var plain = StructuralModel.Plane();
        foreach (var node in tied.Nodes)
        {
            plain.AddPlaneNode(node.Id, node.X, node.Z);
        }

        foreach (var m in tied.Members.Where(m => m.Id != 5))
        {
            plain.AddMember(new Member(m.Id, plain.Nodes.Single(x => x.Id == m.Start.Id), plain.Nodes.Single(x => x.Id == m.End.Id), m.Section, m.Material, m.Behavior));
        }

        plain.AddSupport(Support.Pinned(plain.Nodes.Single(x => x.Id == 1)));
        plain.AddSupport(Support.Pinned(plain.Nodes.Single(x => x.Id == 2)));
        var plainLoad = plain.AddLoadCase(new LoadCase("vento sem peso")
            .Add(new NodalLoad(plain.Nodes.Single(x => x.Id == 3), Fx: 30, Fz: -200)).Add(new NodalLoad(plain.Nodes.Single(x => x.Id == 4), Fz: -200)));
        var (_, _, a) = await CompareAsync(tied, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) }, tolerance: 5e-3);
        var (_, _, b) = await CompareAsync(plain, new EngineAnalysis[] { new StaticAnalysis(plainLoad, SecondOrder: true) }, tolerance: 5e-3);
        Assert.Equal(0, a.Results.Statics[0].EndForces[5].FxJ, 12);
        var tie = a.Results.Statics[0].EndForces[4].FxJ;
        Assert.Equal(b.Results.Statics[0].EndForces[4].FxJ, tie, Math.Abs(tie) * 1e-9);
        foreach (var (id, d) in a.Results.Statics[0].Displacements)
        {
            Assert.Equal(b.Results.Statics[0].Displacements[id].Ux, d.Ux, 1e-12);
            Assert.Equal(b.Results.Statics[0].Displacements[id].Uz, d.Uz, 1e-12);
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
    /// Modal, espectro e histórico no tempo com barras de um só sentido: análises lineares da estrutura descarregada,
    /// em que o Reação deixa essas barras trabalharem nos dois sentidos.
    /// </summary>
    [Theory]
    [InlineData("quadro")]
    [InlineData("galpão")]
    public async Task Analises_dinamicas_com_barras_de_um_so_sentido(string name)
    {
        var model = Shed();
        var load = Elu02(model, false).LoadCase;
        if (name == "quadro")
        {
            (model, load) = PendingFeaturesBridgeTests.Braced();
        }

        await AssertAgreesAsync(model, DynamicAnalyses(load), tolerance: 1e-7);
    }

    internal static EngineAnalysis[] DynamicAnalyses(LoadCase load)
    {
        var lumped = new ModalOptions { Mass = MassFormulation.Lumped };
        return new EngineAnalysis[] { new ModalRequest(2, lumped), new SpectrumRequest(2, SpectrumBridgeTests.Spectrum, GroundDirection.X, Options: lumped), TimeHistoryBridgeTests.Ramp(load) };
    }

    /// <summary>
    /// O ELU 02 com cada carga de barra levada aos nós como q·L/2, sem momentos: as cargas são as mesmas nos dois
    /// motores também em grandes deslocamentos (o Reação leva a carga de barra aos nós na geometria inicial; a eleLoad
    /// do OpenSees acompanha a barra deformada).
    /// </summary>
    internal static LoadCase NodalOnly(StructuralModel model, LoadCase source)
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
    /// Grandes deslocamentos (verificação pedida pelo João em 06/12/2026): o galpão todo corrotacional concorda com o
    /// Reação (<see cref="LargeDisplacementBridgeTests.Galpao_com_tirantes"/>). A força mais de 2 vezes maior (4 no ELU 02 inteiro) que a corotTruss dá
    /// na 2ª ordem vem de misturá-la com pórticos de transformação PDelta (linearizados), não de falha do Reação: a
    /// deformação dela é a de grandes deslocamentos (quadrática nos deslocamentos transversais das pontas), e a 2ª
    /// ordem do Reação é linearizada. Por isso a ponte não a usa na 2ª ordem (roteiro 7.3c, medido de novo em 19/12).
    /// </summary>
    [Fact]
    public async Task Galpao_com_tirantes_corotTruss_e_porticos_PDelta()
    {
        var python = OpenSeesAvailability.Require();
        var shed = Shed();
        var load = NodalOnly(shed, HalfElu02(shed));
        var reacao = LargeDisplacementAnalysis.Run(shed, load, steps: 10)[^1];

        var analyses = new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true) };
        var script = OpenSeesExporter.Export(shed, analyses).Script!
            .Replace("if transformacao in ('PDelta', 'PDeltaNL') else ('corotTruss' if transformacao == 'Corotational' else 'Truss',", "if False else ('corotTruss',", StringComparison.Ordinal);
        Assert.Equal(8, Regex.Matches(script, @"if False else \('corotTruss'").Count);
        var run = await OpenSeesRunner.RunAsync(python, script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(d => d.Message)));
        var mixed = OpenSeesResultReader.Read(run.ResultJson!, analyses, python);
        Assert.True(mixed.Statics[0].EndForces[40].FxJ > 2 * reacao.Members[40].Axial);
    }
}
