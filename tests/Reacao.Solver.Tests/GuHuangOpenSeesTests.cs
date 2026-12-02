using System.Text.Json;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos do livro de Q. Gu e S. Huang, A Practical Guide to OpenSees (World Scientific, 2023), com os modelos .tcl
/// publicados em https://github.com/OpenSeesXMU/A-practical-guide-to-OpenSees---examples. Os modelos foram transcritos
/// para o OpenSeesPy 3.8, que deu as respostas de referência (Data/GuHuang/referencias.json, com os registros de
/// aceleração do repositório). Os três exemplos aqui são os que o Reação resolve com os mesmos recursos: treliça
/// elástica (cap. 2), pilar elástico de concreto (seção 4.1) e treliça de aço com material bilinear (cap. 11). Em
/// todos, a integração é a de Newmark com aceleração média constante, nos dois programas.
/// </summary>
public class GuHuangOpenSeesTests
{
    private readonly ITestOutputHelper _out;

    public GuHuangOpenSeesTests(ITestOutputHelper output) => _out = output;

    private static JsonElement Reference(string example)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "GuHuang", "referencias.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty(example);
    }

    private static double[] Values(JsonElement e, string name) => e.GetProperty(name).EnumerateArray().Select(v => v.GetDouble()).ToArray();

    /// <summary>Maior diferença entre as séries, relativa ao pico da referência.</summary>
    private double Compare(string label, double[] reference, double[] actual)
    {
        var peak = reference.Max(Math.Abs);
        var worst = reference.Zip(actual).Max(p => Math.Abs(p.First - p.Second)) / peak;
        _out.WriteLine($"{label}: pico OpenSees {peak:E6}, pico Reação {actual.Max(Math.Abs):E6}, maior diferença {worst:E2} do pico");
        return worst;
    }

    /// <summary>
    /// Cap. 2: treliça de três barras (E = 3000, áreas 10, 5 e 5, unidades kip e polegada) com carga (100, −50) no nó
    /// livre e, mantida a carga, o registro de El Centro vezes 3 na direção X, massa 100 nas duas direções, sem
    /// amortecimento, 2000 passos de 0,01 s. O histórico é linear: o do OpenSees é o deslocamento estático mais o
    /// dinâmico.
    /// </summary>
    [Fact]
    public void Cap2_trelica_estatica_e_El_Centro()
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

        var load = new LoadCase("P").Add(new NodalLoad(n4, Fx: 100, Fz: -50));
        var r = LinearStaticAnalysis.Run(model, load);
        var s = Values(reference, "static");
        _out.WriteLine($"estático: Reação ({r.Displacement(4).Ux:F6}; {r.Displacement(4).Uz:F6}), OpenSees ({s[0]:F6}; {s[1]:F6})");
        Near(s[0], r.Displacement(4).Ux, relative: 1e-6);
        Near(s[1], r.Displacement(4).Uz, relative: 1e-6);
        var reactions = reference.GetProperty("reactions").EnumerateArray().Select(x => x.EnumerateArray().Select(v => v.GetDouble()).ToArray()).ToArray();
        for (var k = 0; k < 3; k++)
        {
            Near(reactions[k][0], r.Reaction(k + 1).Fx, relative: 1e-6);
            Near(reactions[k][1], r.Reaction(k + 1).Fz, relative: 1e-6);
        }

        var record = TimeFunction.Uniform(0.01, Values(reference, "record").Select(a => 3 * a).ToArray());
        var history = TimeHistoryAnalysis.RunDirect(
            model,
            new TimeHistoryOptions { TimeStep = 0.01, Duration = 20, GroundAcceleration = record },
            new ModalOptions { NodalMasses = new[] { new NodalMass(n4, 100) }, MaterialMass = false });
        var ux = history.History(a => a.Displacement(4).Ux).Skip(1).Take(2000).Select(u => u + s[0]).ToArray();
        var uz = history.History(a => a.Displacement(4).Uz).Skip(1).Take(2000).Select(u => u + s[1]).ToArray();
        Assert.True(Compare("Ux do nó 4", Values(reference, "ux"), ux) < 1e-5);
        Assert.True(Compare("Uz do nó 4", Values(reference, "uy"), uz) < 1e-5);
    }

    /// <summary>
    /// Seção 4.1: pilar de concreto em balanço com dois elementos de 3 m (A = 0,25 m², E = 3·10¹⁰ Pa, I = 5,2·10⁻³ m⁴),
    /// cargas verticais de 10⁵ N nos dois nós, massas horizontais de 10⁴ kg, registro de Tabas vezes 9,8 (passo
    /// 0,02 s, 1000 passos) e amortecimento proporcional à rigidez inicial, 2% no 1º modo (a1 = 2·0,02/ω1).
    /// </summary>
    [Fact]
    public void Secao_4_1_pilar_elastico_sob_Tabas()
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

        var r = LinearStaticAnalysis.Run(model, new LoadCase("G").Add(new NodalLoad(n2, Fz: -1e5)).Add(new NodalLoad(n3, Fz: -1e5)));
        var s = Values(reference, "static");
        Near(s[0], r.Displacement(2).Uz, relative: 1e-9);
        Near(s[1], r.Displacement(3).Uz, relative: 1e-9);

        var masses = new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(n2, 1e4) { X = 1e4, Y = 0, Z = 0 }, new NodalMass(n3, 1e4) { X = 1e4, Y = 0, Z = 0 } },
            MaterialMass = false,
        };
        var modal = ModalAnalysis.Run(model, 1, masses);
        var omega = 2 * Math.PI / modal.Modes[0].Period;
        var omegaOpenSees = reference.GetProperty("omega1").GetDouble();
        _out.WriteLine($"ω1: Reação {omega:F6} rad/s, OpenSees {omegaOpenSees:F6} rad/s");
        Near(omegaOpenSees, omega, relative: 1e-9);

        var record = TimeFunction.Uniform(0.02, Values(reference, "record").Select(a => 9.8 * a).ToArray());
        var history = TimeHistoryAnalysis.RunDirect(
            model,
            new TimeHistoryOptions { TimeStep = 0.02, Duration = 20, GroundAcceleration = record, StiffnessProportional = 2 * 0.02 / omegaOpenSees },
            masses);
        var ux = history.History(a => a.Displacement(3).Ux).Skip(1).Take(1000).ToArray();
        // Momento de reação: no plano XZ do Reação o giro positivo em torno de Y é o oposto do giro em torno de Z do
        // OpenSees no plano XY.
        var my = history.History(a => -a.Reaction(1).My).Skip(1).Take(1000).ToArray();
        Assert.True(Compare("Ux do topo", Values(reference, "ux3"), ux) < 1e-5);
        Assert.True(Compare("Momento na base", Values(reference, "m1"), my) < 1e-5);
    }

    /// <summary>
    /// Seção 4.2: pórtico de concreto de um vão (12,8 m × 10,97 m; unidades kN, m, t, s), pilares com rigidez axial
    /// 4,62·10⁷ e à flexão 5,74·10⁶ e viga elástica (E = 2,49·10⁷, A = 3,72, I = 1,8413), carga de 122,5 kN/m na viga,
    /// massas de 80 t nos nós do topo e registro de Tabas vezes 9,8 com 2% de amortecimento proporcional à rigidez. No
    /// livro a flexão dos pilares é bilinear (Steel01 com My = 1,47·10⁴ kN·m), e o pico do registro passa o
    /// escoamento em 0,2%: a referência dinâmica é a do mesmo modelo no OpenSees com a flexão elástica (a resposta
    /// com escoamento difere dela em até 2,6% do pico, pelo deslocamento residual). A parte estática e o 1º modo são os
    /// do livro.
    /// </summary>
    [Fact]
    public void Secao_4_2_portico_de_concreto_sob_Tabas()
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
        var beam = new Member(3, n3, n4, Section.Plane("viga", 3.72, 1.8413), new Material("concreto", 2.49e7));
        model.AddMember(beam);
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n2));

        var r = LinearStaticAnalysis.Run(model, new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -122.5)));
        var s = Values(reference, "static3");
        var reaction = Values(reference, "reaction1");
        _out.WriteLine($"estático: Reação ({r.Displacement(3).Ux:E6}; {r.Displacement(3).Uz:E6}; {r.Displacement(3).Ry:E6}), OpenSees ({s[0]:E6}; {s[1]:E6}; {s[2]:E6})");
        Near(s[0], r.Displacement(3).Ux, relative: 1e-6);
        Near(s[1], r.Displacement(3).Uz, relative: 1e-6);
        Near(s[2], -r.Displacement(3).Ry, relative: 1e-6);
        Near(reaction[0], r.Reaction(1).Fx, relative: 1e-6);
        Near(reaction[1], r.Reaction(1).Fz, relative: 1e-6);
        Near(reaction[2], -r.Reaction(1).My, relative: 1e-6);

        var masses = new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(n3, 80) { X = 80, Y = 0, Z = 0 }, new NodalMass(n4, 80) { X = 80, Y = 0, Z = 0 } },
            MaterialMass = false,
        };
        var omega = 2 * Math.PI / ModalAnalysis.Run(model, 1, masses).Modes[0].Period;
        var omegaOpenSees = reference.GetProperty("omega1").GetDouble();
        _out.WriteLine($"ω1: Reação {omega:F6} rad/s, OpenSees {omegaOpenSees:F6} rad/s");
        Near(omegaOpenSees, omega, relative: 1e-9);

        var record = TimeFunction.Uniform(0.02, Values(Reference("ch041"), "record").Select(a => 9.8 * a).ToArray());
        var history = TimeHistoryAnalysis.RunDirect(
            model,
            new TimeHistoryOptions { TimeStep = 0.02, Duration = 20, GroundAcceleration = record, StiffnessProportional = 2 * 0.02 / omegaOpenSees },
            masses);
        var ux = history.History(a => a.Displacement(3).Ux).Skip(1).Take(1000).ToArray();
        // O histórico relativo do OpenSees inclui o pequeno deslocamento estático horizontal do nó 3.
        Assert.True(Compare("Ux do nó 3", Values(reference, "ux3"), ux.Select(u => u + s[0]).ToArray()) < 1e-5);
    }

    /// <summary>
    /// Cap. 11: duas barras de aço em série (E = 2·10⁸, fy = 248200, A = 0,1, L = 10, encruamento cinemático de 5%,
    /// Steel01) com 2·10⁴ na ponta, mantida, e depois o registro de El Centro vezes 300 (passo 0,01 s, 100 passos,
    /// massas de 100 nos nós, sem amortecimento). No OpenSees o histórico começa no tempo 1,0 em que terminou a
    /// análise estática, e a série de aceleração é lida a partir daí (pontos 100 a 200 do registro). As barras entram
    /// no Reação como ligações elastoplásticas bilineares (k = EA/L, Fy = fy·A).
    /// </summary>
    [Fact]
    public void Cap11_barras_de_aco_bilinear_sob_El_Centro()
    {
        var reference = Reference("ch11");
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 10, 0);
        var n3 = model.AddPlaneNode(3, 20, 0);
        // Barras de rigidez desprezível, só para os nós pertencerem à estrutura; quem resiste são as ligações.
        var wire = new Material("fio", 1e-6);
        model.AddMember(new Member(1, n1, n2, PlaneSection, wire, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n3, PlaneSection, wire, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        model.AddSupport(Support.RollerZ(n3));
        var law = LinkLaw.Plastic(2.0e8 * 0.1 / 10, 248200 * 0.1, 0.05);
        var links = new[] { new NonlinearLink(n1, n2, new Vector3(1, 0, 0), law), new NonlinearLink(n2, n3, new Vector3(1, 0, 0), law) };
        var masses = new ModalOptions
        {
            NodalMasses = new[] { new NodalMass(n2, 100) { X = 100, Y = 0, Z = 0 }, new NodalMass(n3, 100) { X = 100, Y = 0, Z = 0 } },
            MaterialMass = false,
        };

        var record = Values(reference, "record");
        // O OpenSees começa o histórico com aceleração nula (estado da análise estática), embora a aceleração do
        // terreno no tempo 1,0 não seja nula; o Reação parte do repouso em equilíbrio com a excitação do instante
        // inicial. Para partir do mesmo estado, o primeiro ponto do registro deslocado é zerado (os demais passos de
        // Newmark só usam a excitação no fim de cada passo).
        var shifted = TimeFunction.Uniform(0.01, record.Skip(100).Select((a, k) => k == 0 ? 0 : 300 * a).ToArray());
        var history = NonlinearLinkAnalysis.RunTimeHistory(
            model,
            new TimeHistoryOptions { TimeStep = 0.01, Duration = 1.0, GroundAcceleration = shifted },
            links,
            masses,
            initialLoad: new LoadCase("P").Add(new NodalLoad(n3, Fx: 2e4)));
        var s = Values(reference, "static");
        var u2 = history.Displacement(n2, 0);
        var u3 = history.Displacement(n3, 0);
        _out.WriteLine($"estático: Reação ({u2[0]:E6}; {u3[0]:E6}), OpenSees ({s[0]:E6}; {s[1]:E6})");
        Near(s[0], u2[0], relative: 1e-6);
        Near(s[1], u3[0], relative: 1e-6);
        Assert.True(Compare("Ux do nó 2", Values(reference, "ux2"), u2.Skip(1).Take(100).ToArray()) < 1e-5);
        Assert.True(Compare("Ux do nó 3", Values(reference, "ux3"), u3.Skip(1).Take(100).ToArray()) < 1e-5);
        Assert.True(Compare("Força na barra 1", Values(reference, "n1"), history.LinkForces[0].Skip(1).Take(100).ToArray()) < 1e-5);
    }
}
