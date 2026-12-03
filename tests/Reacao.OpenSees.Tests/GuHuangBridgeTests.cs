using System.Text.Json;
using Reacao.Core.Model;
using Reacao.OpenSees;
using Reacao.Solver;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Exemplos do livro de Q. Gu e S. Huang, A Practical Guide to OpenSees (World Scientific, 2023; modelos em
/// https://github.com/OpenSeesXMU/A-practical-guide-to-OpenSees---examples), pela ponte: a parte estática e o 1º modo
/// dos exemplos do cap. 2 (treliça de três barras), da seção 4.1 (pilar elástico) e da seção 4.2 (pórtico de um vão
/// com carga na viga). O modelo do Reação é exportado e resolvido no OpenSees, e o resultado é conferido de duas
/// formas: com o Reação (10⁻⁹) e com as respostas dos modelos .tcl do livro registradas em Data/GuHuang (10⁻⁶, que é o
/// arredondamento do registro). O histórico no tempo desses exemplos não passa pela ponte (fica em
/// <c>GuHuangOpenSeesTests</c>, nos testes do motor).
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class GuHuangBridgeTests : BridgeTestBase
{
    public GuHuangBridgeTests(ITestOutputHelper output)
        : base(output)
    {
    }

    private static JsonElement Reference(string example)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "GuHuang", "referencias.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty(example);
    }

    private static double[] Values(JsonElement e, string name) => e.GetProperty(name).EnumerateArray().Select(v => v.GetDouble()).ToArray();

    private static void Near(double expected, double actual, double relative = 1e-6) =>
        Assert.InRange(actual, expected - Math.Abs(expected) * relative - 1e-300, expected + Math.Abs(expected) * relative + 1e-300);

    /// <summary>Cap. 2: treliça de três barras (E = 3000, áreas 10, 5 e 5; kip e polegada) com carga (100; −50) no nó livre.</summary>
    [Fact]
    public async Task Cap2_trelica_estatica()
    {
        var reference = Reference("ch02");
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 144, 0);
        var n3 = model.AddPlaneNode(3, 168, 0);
        var n4 = model.AddPlaneNode(4, 72, 96);
        var material = new Material("elástico", 3000);
        model.AddMember(new Member(1, n1, n4, Section.Plane("A = 10", 10, 1), material, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n4, Section.Plane("A = 5", 5, 1), material, MemberBehavior.Truss));
        model.AddMember(new Member(3, n3, n4, Section.Plane("A = 5", 5, 1), material, MemberBehavior.Truss));
        foreach (var n in new[] { n1, n2, n3 })
        {
            model.AddSupport(Support.Pinned(n));
        }

        var load = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n4, Fx: 100, Fz: -50)));
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load) });
        Assert.True(report.Agrees);
        var result = Assert.Single(opensees.Results.Statics);
        var s = Values(reference, "static");
        Near(s[0], result.Displacements[4].Ux);
        Near(s[1], result.Displacements[4].Uz);
        var reactions = reference.GetProperty("reactions").EnumerateArray().Select(x => x.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        for (var k = 0; k < 3; k++)
        {
            Near(reactions[k][0], result.Reactions[k + 1].Fx);
            Near(reactions[k][1], result.Reactions[k + 1].Fz);
        }
    }

    /// <summary>
    /// Seção 4.1: pilar de concreto em balanço com dois elementos de 3 m (A = 0,25 m², E = 3·10¹⁰ Pa, I = 5,2·10⁻³ m⁴),
    /// cargas verticais de 10⁵ N nos dois nós e massas horizontais de 10⁴ kg: deslocamentos estáticos e 1ª frequência.
    /// </summary>
    [Fact]
    public async Task Secao_4_1_pilar_elastico()
    {
        var reference = Reference("ch041");
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 3);
        var n3 = model.AddPlaneNode(3, 0, 6);
        var section = Section.Plane("pilar", 0.25, 5.2e-3);
        var concrete = new Material("concreto", 3.0e10);
        model.AddMember(new Member(1, n1, n2, section, concrete));
        model.AddMember(new Member(2, n2, n3, section, concrete));
        model.AddSupport(Support.Fixed(n1));
        var load = model.AddLoadCase(new LoadCase("G").Add(new NodalLoad(n2, Fz: -1e5)).Add(new NodalLoad(n3, Fz: -1e5)));
        var masses = new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(n2, 1e4) { X = 1e4, Y = 0, Z = 0 }, new NodalMass(n3, 1e4) { X = 1e4, Y = 0, Z = 0 } },
            MaterialMass = false,
        };
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(1, masses) });
        Assert.True(report.Agrees);
        var s = Values(reference, "static");
        Near(s[0], opensees.Results.Statics[0].Displacements[2].Uz);
        Near(s[1], opensees.Results.Statics[0].Displacements[3].Uz);
        Near(reference.GetProperty("omega1").GetDouble(), 2 * Math.PI / opensees.Results.Modals[0].Modes[0].Period, 1e-9);
    }

    /// <summary>
    /// Seção 4.2: pórtico de concreto de um vão (12,8 m × 10,97 m; kN, m, t), pilares com rigidez axial 4,62·10⁷ e à
    /// flexão 5,74·10⁶, viga elástica (E = 2,49·10⁷, A = 3,72, I = 1,8413), carga de 122,5 kN/m na viga e massas de
    /// 80 t nos nós do topo. O sinal da rotação e do momento troca em relação ao registro: no plano XZ do Reação o giro
    /// positivo em torno de Y é o oposto do giro em torno de Z do modelo plano XY do livro.
    /// </summary>
    [Fact]
    public async Task Secao_4_2_portico_de_concreto()
    {
        var reference = Reference("ch042");
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 12.8, 0);
        var n3 = model.AddPlaneNode(3, 0, 10.97);
        var n4 = model.AddPlaneNode(4, 12.8, 10.97);
        var unit = new Material("rigidez dada", 1);
        var column = Section.Plane("pilar (EA, EI)", 4.62e7, 5.74e6);
        model.AddMember(new Member(1, n1, n3, column, unit));
        model.AddMember(new Member(2, n2, n4, column, unit));
        var beam = model.AddMember(new Member(3, n3, n4, Section.Plane("viga", 3.72, 1.8413), new Material("concreto", 2.49e7)));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n2));
        var load = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -122.5)));
        var masses = new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(n3, 80) { X = 80, Y = 0, Z = 0 }, new NodalMass(n4, 80) { X = 80, Y = 0, Z = 0 } },
            MaterialMass = false,
        };
        var (report, _, opensees) = await CompareAsync(model, new EngineAnalysis[] { new StaticAnalysis(load), new ModalRequest(1, masses) });
        Assert.True(report.Agrees);
        var result = opensees.Results.Statics[0];
        var s = Values(reference, "static3");
        var reaction = Values(reference, "reaction1");
        Near(s[0], result.Displacements[3].Ux);
        Near(s[1], result.Displacements[3].Uz);
        Near(s[2], -result.Displacements[3].Ry);
        Near(reaction[0], result.Reactions[1].Fx);
        Near(reaction[1], result.Reactions[1].Fz);
        Near(reaction[2], -result.Reactions[1].My);
        Near(reference.GetProperty("omega1").GetDouble(), 2 * Math.PI / opensees.Results.Modals[0].Modes[0].Period, 1e-9);
    }
}
