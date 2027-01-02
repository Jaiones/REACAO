using Reacao.Core;
using Reacao.Core.Model;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Trecho rígido de barra e nó apoiado que segura outros nós (corpo rígido, igualdade de graus, diafragma): casos achados
/// com pórticos sorteados nos dois motores. A referência das reações é o equilíbrio: a soma delas anula a carga.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class OffsetsAndMastersBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private static readonly Material Steel = new("aço", 2e8, 77, 7.7e7, 1.2e-5, 7.85);

    private static Section Profile(bool shear) =>
        new("perfil", 0.01, 2e-5, 5e-5, 1e-5) { ShearAreaY = shear ? 0.005 : 0, ShearAreaZ = shear ? 0.006 : 0 };

    /// <summary>Balanço de 4 m com trecho rígido inclinado nas duas pontas e força espacial na ponta.</summary>
    private static (StructuralModel Model, LoadCase Load) Cantilever(bool shear)
    {
        var model = new StructuralModel();
        var (start, end) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 4, 0, 0));
        model.AddSupport(Support.Fixed(start));
        model.AddMember(new Member(1, start, end, Profile(shear), Steel) { OffsetAtStart = new Vector3(0.3, 0.2, 0.1), OffsetAtEnd = new Vector3(-0.1, 0.3, 0.4) });
        return (model, model.AddLoadCase(new LoadCase("ponta").Add(new NodalLoad(end, -40, 15, 30))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Apoio_de_barra_com_trecho_rigido_recebe_a_carga_inteira(bool shear)
    {
        var (model, load) = Cantilever(shear);
        foreach (var installation in new[] { OpenSeesAvailability.Require(), OpenSeesAvailability.RequireTcl() })
        {
            var run = await OpenSeesBridge.RunAsync(model, [new StaticAnalysis(load), new StaticAnalysis(load, SecondOrder: true)], installation, cancellationToken: Token);
            foreach (var r in run.Results.Statics.Select(s => s.Reactions[1]))
            {
                Assert.Equal(40, r.Fx, 1e-6);
                Assert.Equal(-15, r.Fy, 1e-6);
                Assert.Equal(-30, r.Fz, 1e-6);
            }

            // Engaste na 1ª ordem: M = −r × F, com r = (4, 0, 0).
            var first = run.Results.Statics[0].Reactions[1];
            Assert.Equal(0, first.Mx, 1e-6);
            Assert.Equal(120, first.My, 1e-6);
            Assert.Equal(-60, first.Mz, 1e-6);
        }

        await AssertAgreesAsync(model, [new StaticAnalysis(load)], 1e-8);
    }

    /// <summary>
    /// Achado num prédio: trecho rígido de 0,14 mm numa viga-faixa de 3,5 cm entre dois nós. O elemento 10⁶ vezes mais rígido tinha
    /// 12EI/ℓ³ perto de 10²², o sistema perdia a precisão e a 2ª ordem não convergia. Num pórtico pequeno ela converge dos dois
    /// jeitos, por isso o teste olha o script: o trecho curto vai só no rigidLink, e o de 10 cm segue no elemento.
    /// </summary>
    [Theory]
    [InlineData(0.000137, false)]
    [InlineData(0.1, true)]
    public async Task Trecho_rigido_de_decimo_de_milimetro_em_segunda_ordem(double length, bool element)
    {
        var concrete = new Material("C40", 3.125942e7, 25, 1.3024767e7, 1e-5, 2.5);
        var column = new Section("30x60", 0.18, 3.7e-3, 5.4e-3, 1.35e-3);
        var band = new Section("120x80", 0.96, 1.98e-3, 1.152e-2, 8.192e-2);
        var model = new StructuralModel();
        var nodes = new[] { (0.0, 0.0), (0, 4), (length + 0.035, 4), (4, 4), (8, 4), (8, 0) }.Select((p, i) => model.AddNode(i + 1, p.Item1, 0, p.Item2)).ToArray();
        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[5]));
        model.AddMember(new Member(1, nodes[0], nodes[1], column, concrete));
        model.AddMember(new Member(2, nodes[1], nodes[2], band, concrete) { OffsetAtEnd = new Vector3(-length, 0, 0) });
        model.AddMember(new Member(3, nodes[2], nodes[3], band, concrete));
        model.AddMember(new Member(4, nodes[3], nodes[4], band, concrete));
        model.AddMember(new Member(5, nodes[5], nodes[4], column, concrete));
        var load = model.AddLoadCase(new LoadCase("ELU").Add(new NodalLoad(nodes[3], 60, 20, -900)).Add(new NodalLoad(nodes[1], 0, 0, -1500)));
        EngineAnalysis[] analyses = [new StaticAnalysis(load, SecondOrder: true)];
        Assert.Equal(element, OpenSeesExporter.Export(model, analyses).Script!.Contains("trecho rígido da barra 2, parte ao longo dela"));
        await AssertAgreesAsync(model, analyses, 1e-4);
    }

    /// <summary>
    /// A transformação corrotacional do OpenSees 3.8 não leva o -jntOffset em conta: a ponta saía em Ux = −3,8 mm em vez de
    /// 7,5 mm. O mesmo balanço com barras quase rígidas no lugar dos trechos dá o valor do Reação nos dois motores.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Trecho_rigido_em_grandes_deslocamentos(bool shear)
    {
        var (model, load) = Cantilever(shear);
        var (_, reacao, opensees) = await CompareAsync(model, [new LargeDisplacementRequest(load, 10)]);
        var tcl = await OpenSeesBridge.RunAsync(model, [new LargeDisplacementRequest(load, 10)], OpenSeesAvailability.RequireTcl(), cancellationToken: Token);
        var expected = reacao.Statics[0].Displacements[2];
        foreach (var d in new[] { opensees.Results, tcl.Results }.Select(r => r.Statics[0].Displacements[2]))
        {
            Assert.Equal(expected.Ux, d.Ux, 5e-6);
            Assert.Equal(expected.Uy, d.Uy, 5e-6);
            Assert.Equal(expected.Uz, d.Uz, 5e-6);
        }
    }

    [Theory]
    [InlineData(MassFormulation.Lumped)]
    [InlineData(MassFormulation.Consistent)]
    public async Task Trecho_rigido_na_modal(MassFormulation mass)
    {
        var (model, _) = Cantilever(shear: false);
        await AssertAgreesAsync(model, [new ModalRequest(3, new ModalOptions { Mass = mass })], 1e-7);
    }

    /// <summary>
    /// Nó 1 engastado, primeiro nó de uma restrição com o nó 2, de onde sai outro pilar. Carga total (14, 8, −22) kN.
    /// </summary>
    [Theory]
    [InlineData("corpo rígido")]
    [InlineData("igualdade")]
    [InlineData("diafragma")]
    public async Task Apoio_que_segura_outros_nos_recebe_a_carga_deles(string constraint)
    {
        var model = new StructuralModel();
        var n = new[]
        {
            model.AddNode(1, 0, 0, 0), model.AddNode(2, 1, 0, 0), model.AddNode(3, 0, 0, 3),
            model.AddNode(4, 1, 0, 3), model.AddNode(5, 5, 0, 0), model.AddNode(6, 5, 0, 3),
        };
        model.AddSupport(Support.Fixed(n[0]));
        model.AddSupport(Support.Fixed(n[4]));
        foreach (var (i, j) in new[] { (1, 3), (3, 5), (4, 5), (0, 2), (2, 3) })
        {
            model.AddMember(new Member(model.Members.Count + 1, n[i], n[j], Profile(shear: false), Steel));
        }

        switch (constraint)
        {
            case "corpo rígido":
                model.AddRigidBody("base", n[0], n[1]);
                break;
            case "igualdade":
                model.AddEqualConstraint("base", [true, true, true, true, true, true], n[0], n[1]);
                break;
            default:
                model.AddSupport(new Support(n[1], [false, false, true, true, true, false]));
                model.AddDiaphragm("base", n[0], n[1]);
                break;
        }

        var load = model.AddLoadCase(new LoadCase("Q")
            .Add(new NodalLoad(n[5], 10, 5, -20, 1, 2, 3)).Add(new NodalLoad(n[1], 4, 3, -2, 1, 2, 3)));
        EngineAnalysis[] analyses = [new StaticAnalysis(load), new StaticAnalysis(load, SecondOrder: true), new LargeDisplacementRequest(load, 5)];
        foreach (var installation in new[] { OpenSeesAvailability.Require(), OpenSeesAvailability.RequireTcl() })
        {
            var run = await OpenSeesBridge.RunAsync(model, analyses, installation, cancellationToken: Token);
            Assert.Equal(3, run.Results.Statics.Count);
            Assert.All(run.Results.Statics, s =>
            {
                Assert.Equal(-14, s.Reactions.Values.Sum(r => r.Fx), 1e-4);
                Assert.Equal(-8, s.Reactions.Values.Sum(r => r.Fy), 1e-4);
                Assert.Equal(22, s.Reactions.Values.Sum(r => r.Fz), 1e-4);
            });
        }

        await AssertAgreesAsync(model, [new StaticAnalysis(load)], 1e-8);
        await AssertAgreesAsync(model, analyses, 1e-5);
    }
}
