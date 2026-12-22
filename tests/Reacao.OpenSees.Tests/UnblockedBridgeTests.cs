using System.Text.RegularExpressions;
using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>Recursos que a ponte bloqueava e passou a exportar (roteiro 7.3c).</summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class UnblockedBridgeTests : BridgeTestBase
{
    public UnblockedBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    /// <summary>
    /// Ponta de um balanço presa em X à ponta de um pilar e em Z à de outro: o nó depende de duas restrições em graus
    /// diferentes. Com restrições por transformação o OpenSees ignoraria a segunda; com multiplicadores de Lagrange as
    /// duas valem, como no Reação.
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) DoublyTied()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, 3);
        var c = model.AddPlaneNode(3, 5, 0);
        var d = model.AddPlaneNode(4, 5, 3);
        var e = model.AddPlaneNode(5, 2, 0);
        var f = model.AddPlaneNode(6, 2, 3);
        model.AddMember(new Member(1, a, b, Section.Plane("p1", 0.01, 1e-4), steel));
        model.AddMember(new Member(2, c, d, Section.Plane("p2", 0.01, 2e-4), steel));
        model.AddMember(new Member(3, e, f, Section.Plane("p3", 0.01, 3e-4), steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(c));
        model.AddSupport(Support.Fixed(e));
        model.AddEqualConstraint("x", new[] { true, false, false, false, false, false }, b, f);
        model.AddEqualConstraint("z", new[] { false, false, true, false, false, false }, d, f);
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(f, Fx: 10, Fz: -50)).Add(new NodalLoad(d, Fx: 4)));
        return (model, load);
    }

    [Fact]
    public async Task No_dependente_de_duas_restricoes()
    {
        var (model, load) = DoublyTied();
        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new LargeDisplacementRequest(load) }, tolerance: 1e-8);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains("RESTRICOES = 'Lagrange'", opensees.Export.Script);
        Assert.Equal(reacao.Statics[0].Displacements[4].Uz, reacao.Statics[0].Displacements[6].Uz, 12);
        Assert.NotEqual(0, reacao.Statics[0].Displacements[4].Uz);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Analysis} {s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// Viga de 10 m sobre base de Winkler (βL = 5) em dois trechos de barra,, presa só em X numa ponta, com carga concentrada,
    /// peso próprio e carga linear em trecho, base axial num trecho e crescente no outro. O OpenSees leva a base
    /// em molas concentradas em 128 trechos; o desvio é o da discretização (Hetényi, Beams on Elastic Foundation).
    /// </summary>
    [Fact]
    public async Task Base_elastica()
    {
        var model = StructuralModel.Plane();
        var steel = PendingFeaturesBridgeTests.Steel;
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 6, 0);
        var c = model.AddPlaneNode(3, 10, 0);
        var section = Section.Plane("viga", 0.01, 1e-4);
        var left = model.AddMember(new Member(1, a, b, section, steel) { Foundation = new ElasticFoundation(Kz: 5000, Kx: 800) });
        var right = model.AddMember(new Member(2, b, c, section, steel) { Foundation = new ElasticFoundation(Kz: 5000, KzEnd: 9000) });
        model.AddSupport(Support.RollerX(a));
        var load = model.AddLoadCase(new LoadCase("P", includeSelfWeight: true)
            .Add(new NodalLoad(b, Fx: 20, Fz: -100))
            .Add(new MemberPointLoad(left, LoadDirection.GlobalZ, -40, 2.3))
            .Add(new MemberDistributedLoad(right, LoadDirection.GlobalZ, -10, -30, 0.7, 3.1)));
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-3);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.Foundation, report.Explanations);
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>Estaca inclinada no espaço, girada em torno do eixo, com a base crescendo com a profundidade nas três direções.</summary>
    [Fact]
    public async Task Base_elastica_em_estaca_inclinada()
    {
        var model = new StructuralModel();
        var top = model.AddNode(1, 0, 0, 0);
        var tip = model.AddNode(2, 2, 1, -12);
        var pile = model.AddMember(new Member(1, top, tip, new Section("estaca", 0.07, 4e-4, 3e-4, 6e-4), PendingFeaturesBridgeTests.Steel)
        {
            RollAngle = 0.4,
            Foundation = new ElasticFoundation(Ky: 2000, Kz: 3000, Kx: 500, KyEnd: 12000, KzEnd: 15000, KxEnd: 4000),
        });
        model.AddSupport(new Support(top, new[] { false, false, false, false, false, true }));
        var load = model.AddLoadCase(new LoadCase("H")
            .Add(new NodalLoad(top, Fx: 60, Fy: -25, Fz: -300, My: 15))
            .Add(new MemberDistributedLoad(pile, LoadDirection.GlobalX, 8, 0, 0, 4)));
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) }, tolerance: 1e-3);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.True(report.Agrees, string.Join(" | ", report.Summaries.Select(s => $"{s.Quantity} {s.MaxRelativeDifference:E2}")));
    }

    /// <summary>
    /// Barra de 10 m rotulada nas pontas sobre base de Winkler, comprimida e com carga lateral. A carga crítica é
    /// (π²·E·I/L²)·(m² + k·L⁴/(m²·π⁴·E·I)), aqui com m = 2 e depois 3 (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 2.10).
    /// </summary>
    internal static (StructuralModel Model, LoadCase Load) CompressedPile(int divisions)
    {
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, divisions + 1).Select(i => model.AddPlaneNode(i + 1, 10.0 * i / divisions, 0)).ToArray();
        for (var i = 0; i < divisions; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], Section.Plane("estaca", 0.01, 1e-4), PendingFeaturesBridgeTests.Steel) { Foundation = new ElasticFoundation(Kz: 5000) });
        }

        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(new Support(nodes[^1], new[] { false, true, true, true, false, true }));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fx: -10000)).Add(new MemberUniformLoad(model.Members.First(), LoadDirection.GlobalZ, -20)));
        return (model, load);
    }

    [Fact]
    public async Task Barra_comprimida_sobre_base_elastica()
    {
        double Critical(int m) => Math.PI * Math.PI * 2e4 / 100 * (m * m + 5000 * 1e4 / (m * m * Math.Pow(Math.PI, 4) * 2e4)) / 10000;
        var (model, load) = CompressedPile(4);
        foreach (var divisions in new[] { 1, 4 })
        {
            var (pile, compression) = CompressedPile(divisions);
            var (second, _, _) = await CompareAsync(pile, new EngineAnalysis[] { new StaticAnalysis(compression, SecondOrder: true) }, tolerance: 2e-3);
            // Com uma barra só, os momentos nas pontas rotuladas são zero, e a comparação relativa veria só arredondamento.
            Assert.All(second.Summaries.Where(s => divisions > 1 || s.Quantity != ComparedQuantity.EndMoment), s => Assert.True(s.MaxRelativeDifference < 2e-3, $"{divisions} barra(s): {s.Quantity} {s.MaxRelativeDifference:E2}"));
        }

        var (_, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new BucklingRequest(load, 2) });
        // O Reação usa a rigidez geométrica da barra sem a base (cúbica entre os nós), daí a folga maior.
        Assert.All(new[] { 2, 3 }, m =>
        {
            Assert.Equal(1, opensees.Results.Bucklings[0].Factors[m - 2] / Critical(m), 1e-3);
            Assert.Equal(1, reacao.Bucklings[0].Factors[m - 2] / Critical(m), 3e-2);
        });

        // Uma barra só: o OpenSees segue na fórmula. O Reação dá 1,22 (docs/limitacoes.md, flambagem da barra sobre base elástica).
        var (single, one) = CompressedPile(1);
        var run = await OpenSeesBridge.RunAsync(single, new EngineAnalysis[] { new BucklingRequest(one, 1) }, OpenSeesAvailability.Require(), cancellationToken: Token);
        Assert.Equal(1, run.Results.Bucklings[0].Factors[0] / Critical(2), 1e-3);
    }

    /// <summary>
    /// Balanço de 4 m em blocos hexaédricos (8 × 2 × 3), regular e distorcido, com peso próprio, cargas nodais na ponta e
    /// modal com a massa concentrada. O hexaedro do Reação tem modos incompatíveis; o SSPbrick do OpenSees é de um
    /// ponto, estabilizado: convergem para a mesma solução, mas não são iguais elemento a elemento.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hexaedros(bool distorted)
    {
        var model = new StructuralModel();
        var corners = new[] { new Vector3(0, 0, 0), new Vector3(4, 0, 0), new Vector3(4, 0.4, 0), new Vector3(0, 0.4, 0), new Vector3(0, 0, 0.6), new Vector3(4, 0, 0.6), new Vector3(4, 0.4, 0.6), new Vector3(0, 0.4, 0.6) };
        if (distorted)
        {
            corners[5] = new Vector3(4.3, 0.05, 0.75);
            corners[2] = new Vector3(3.8, 0.45, -0.1);
        }

        SolidMesher.Block(model, corners, 8, 2, 3, PendingFeaturesBridgeTests.Steel);
        foreach (var n in model.Nodes.Where(n => n.X < 1e-9))
        {
            model.AddSupport(Support.Fixed(n));
        }

        var tip = model.Nodes.Where(n => n.X > 3.7).ToArray();
        var load = model.AddLoadCase(new LoadCase("P", includeSelfWeight: true));
        foreach (var n in tip)
        {
            load.Add(new NodalLoad(n, Fy: 2.0 / tip.Length, Fz: -10.0 / tip.Length));
        }

        var (report, reacao, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(3, new ModalOptions { Mass = MassFormulation.Lumped }) }, tolerance: 1e-6);
        Assert.True(opensees.Export.Supported, string.Join(" | ", opensees.Export.Blocking.Select(d => d.Message)));
        Assert.Contains(FormulationCatalog.Hexahedron, report.Explanations);
        Assert.DoesNotContain(report.Diagnostics, d => d.Code is BridgeDiagnostics.AnalysisFailed or BridgeDiagnostics.NotCompared);
        foreach (var s in report.Summaries)
        {
            Assert.InRange(s.MaxRelativeDifference, 0, s.Quantity == ComparedQuantity.ReactionForce ? 2.5e-2 : 1.5e-3);
        }

        // A resultante das reações é a mesma: a diferença está só na divisão entre os nós do engaste.
        var a = reacao.Statics[0].Reactions.Values.Sum(r => r.Fz);
        var b = opensees.Results.Statics[0].Reactions.Values.Sum(r => r.Fz);
        Assert.Equal(a, b, Math.Abs(a) * 1e-9);
    }
}

/// <summary>Recursos desbloqueados no roteiro 7.3c: exportação e bloqueios, sem o OpenSees.</summary>
public class UnblockedExportTests
{
    [Fact]
    public void Duas_restricoes_so_na_estatica()
    {
        var (model, load) = UnblockedBridgeTests.DoublyTied();
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new ModalRequest(2) }).Supported);
        Assert.Contains("set RESTRICOES Lagrange", OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }, ScriptLanguage.Tcl).Script);
        Assert.Contains("RESTRICOES = 'Transformation'", OpenSeesExporter.Export(SpectrumBridgeTests.PlaneFrame(), new EngineAnalysis[] { new ModalRequest(1) }).Script);
    }

    [Fact]
    public void Base_elastica_e_o_que_bloqueia()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 8, 0);
        var beam = model.AddMember(new Member(1, a, b, Section.Plane("v", 0.01, 1e-4), PendingFeaturesBridgeTests.Steel) { Foundation = new ElasticFoundation(Kz: 4000) });
        model.AddSupport(Support.RollerX(a));
        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -10)));
        var python = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.True(python.Supported, string.Join(" | ", python.Blocking.Select(d => d.Message)));
        Assert.Contains("barra 1 sobre base elástica: 128 trechos", python.Script);
        Assert.Equal(129, Regex.Matches(python.Script!, @"ops\.element\('zeroLength', \d").Count);
        Assert.True(OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load) }, ScriptLanguage.Tcl).Supported);
        Assert.True(OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(load, SecondOrder: true), new ModalRequest(2, new ModalOptions { Mass = MassFormulation.Lumped }) }).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new ModalRequest(2, new ModalOptions { Mass = MassFormulation.Consistent }) }).Supported);
        Assert.False(OpenSeesExporter.Export(model, new EngineAnalysis[] { new LargeDisplacementRequest(load) }).Supported);

        var lifted = StructuralModel.Plane();
        var c = lifted.AddPlaneNode(1, 0, 0);
        var d = lifted.AddPlaneNode(2, 8, 0);
        lifted.AddMember(new Member(1, c, d, Section.Plane("v", 0.01, 1e-4), PendingFeaturesBridgeTests.Steel) { Foundation = new ElasticFoundation(Kz: 4000) { Contact = FoundationContact.BelowOnly } });
        lifted.AddSupport(Support.RollerX(c));
        var down = lifted.AddLoadCase(new LoadCase("P").Add(new NodalLoad(d, Fz: -10)));
        Assert.False(OpenSeesExporter.Export(lifted, new EngineAnalysis[] { new StaticAnalysis(down) }).Supported);
    }

    /// <summary>Espessura de flexão própria e fatores de rigidez: a seção do OpenSees tem de devolver E·t, E·t_f³/12 e G·t_f, com os fatores.</summary>
    [Fact]
    public void Secao_da_casca_equivalente_tem_as_tres_rigidezes()
    {
        var model = new StructuralModel();
        var n = new[] { (0, 0), (1, 0), (1, 1), (0, 1) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        model.AddShell(new ShellElement(1, n[0], n[1], n[2], n[3], 0.126, new Material("c", 28e6, 25, 28e6 / 2.4)) { BendingThickness = 0.207, Modifiers = new ShellModifiers(0.9, 0.4, 0.7) });
        model.AddSupport(Support.Fixed(n[0]));
        var export = OpenSeesExporter.Export(model, new EngineAnalysis[] { new StaticAnalysis(model.AddLoadCase(new LoadCase("pp", includeSelfWeight: true))) });
        Assert.True(export.Supported);
        var v = Regex.Match(export.Script!, @"ops\.section\('ElasticMembranePlateSection', 1001, (.*)\)").Groups[1].Value.Split(", ").Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var (e, h, ratio) = (v[0], v[2], v[4]);
        Assert.Equal(28e6 * 0.126 * 0.9, e * h, 1e-3);
        Assert.Equal(28e6 * Math.Pow(0.207, 3) * 0.4, ratio * e * h * h * h, 1e-3);
        Assert.Equal(28e6 * 0.207 * 0.7, ratio * e * h, 1e-3);
    }
}
