using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Construção em etapas com fluência e retração (método passo a passo com o módulo efetivo ajustado pela idade),
/// contra soluções fechadas do próprio método: Ghali, Favre e Elbadry, Concrete Structures: Stresses and
/// Deformations, 3ª ed., caps. 4 e 5 (citado de memória; conferir capítulo e página no exemplar).
/// </summary>
public class StagedCreepTests
{
    private const double Chi = 0.8;
    private readonly ITestOutputHelper _out;

    public StagedCreepTests(ITestOutputHelper output) => _out = output;

    /// <summary>Coeficiente de fluência com envelhecimento: menor para carga aplicada mais tarde.</summary>
    private static double Phi(double t, double t0) => t <= t0 ? 0 : 3.0 / (1 + 0.2 * t0) * (1 - Math.Exp(-(t - t0) / 4));

    /// <summary>
    /// Pilar misto (concreto e aço em paralelo) carregado em duas idades, com retração. Solução fechada do método:
    /// em cada intervalo, Δu = k_c'·d/(k_s + k_c'), com k_c' = k_c/(1 + χ·φ) e d a deformação imposta — a fluência
    /// de cada variação de tensão anterior mais a retração do intervalo.
    /// </summary>
    [Fact]
    public void Pilar_misto_carregado_em_duas_idades()
    {
        const double height = 3, p1 = 2000, p2 = 800, t1 = 3, tEnd = 30, shrinkageEnd = -3e-4;
        double Shrinkage(double t) => shrinkageEnd * (1 - Math.Exp(-t / 10));
        var model = StructuralModel.Plane();
        var c1 = model.AddPlaneNode(1, 0, 0);
        var c2 = model.AddPlaneNode(2, 0, height);
        var concrete = model.AddMember(new Member(1, c1, c2, Section.Plane("concreto", 0.16, 1e-3), new Material("concreto", 30e6), MemberBehavior.Truss));
        var steel = model.AddMember(new Member(2, c1, c2, Section.Plane("aço", 8e-3, 1e-5), new Material("aço", 200e6), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(c1));
        model.AddSupport(new Support(c2, new[] { true, false, false, false, false, false }));
        var states = StagedConstructionAnalysis.RunWithCreep(
            model,
            new[]
            {
                new ConstructionStage("P1") { Add = new[] { concrete, steel }, Loads = new LoadCase("P1").Add(new NodalLoad(c2, Fz: -p1)) },
                new ConstructionStage("P2") { Time = t1, Loads = new LoadCase("P2").Add(new NodalLoad(c2, Fz: -p2)) },
            },
            new Dictionary<Member, TimeProperties> { [concrete] = new(Phi) { Shrinkage = Shrinkage } },
            tEnd,
            Chi);

        double kc = 30e6 * 0.16 / height, ks = 200e6 * 8e-3 / height;
        var u0 = -p1 / (kc + ks);
        var k1 = kc / (1 + Chi * Phi(t1, 0));
        var du1 = k1 * (Phi(t1, 0) * u0 + Shrinkage(t1) * height) / (ks + k1);
        var relaxed = -ks * du1; // variação do esforço do concreto no 1º intervalo
        var ub = -p2 / (kc + ks);
        var k2 = kc / (1 + Chi * Phi(tEnd, t1));
        var imposed = u0 * (Phi(tEnd, 0) - Phi(t1, 0))
            + relaxed / kc * (Phi(tEnd, t1 / 2) - Phi(t1, t1 / 2))
            + ub * Phi(tEnd, t1)
            + (Shrinkage(tEnd) - Shrinkage(t1)) * height;
        var du2 = k2 * imposed / (ks + k2);

        Assert.Equal(4, states.Count);
        Near(u0, states[0].State.Displacement(2).Uz, relative: 1e-10);
        Near(u0 + du1, states[1].State.Displacement(2).Uz, relative: 1e-9);
        Near(u0 + du1 + ub, states[2].State.Displacement(2).Uz, relative: 1e-9);
        Near(u0 + du1 + ub + du2, states[3].State.Displacement(2).Uz, relative: 1e-9);
        var steelForce = ks * (u0 + du1 + ub + du2);
        _out.WriteLine($"aço: {ks * u0:F1} → {ks * (u0 + du1):F1} → {ks * (u0 + du1 + ub):F1} → {steelForce:F1}; concreto no fim: {-p1 - p2 - steelForce:F1}");
        Near(steelForce, states[3].State.InternalForcesAt(2, 1).N, relative: 1e-9);
        Near(-p1 - p2 - steelForce, states[3].State.InternalForcesAt(1, 1).N, relative: 1e-9);
        Near(p1 + p2, states[3].State.Reaction(1).Fz, relative: 1e-9);
    }

    /// <summary>
    /// Mudança de esquema estático: viga biapoiada carregada em t0 e engastada nas duas pontas em t1. O momento de
    /// engastamento, que seria q·L²/12 na viga construída de uma vez, aparece aos poucos:
    /// M(t) = q·L²/12·[φ(t, t0) − φ(t1, t0)]/[1 + χ·φ(t, t1)] (Ghali, Favre e Elbadry, 3ª ed., cap. 4, estruturas
    /// com mudança de vinculação). Sem a mudança de esquema, a fluência só aumenta a flecha.
    /// </summary>
    [Fact]
    public void Viga_biapoiada_que_passa_a_engastada_ganha_momento_com_o_tempo()
    {
        const double length = 8, q = 25, t1 = 2, tEnd = 40, stub = 0.05;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, length, 0);
        var left = model.AddPlaneNode(3, -stub, 0);
        var right = model.AddPlaneNode(4, length + stub, 0);
        var beam = model.AddMember(Frame(1, a, b));
        var rigid = new Material("engaste", 1e6 * E);
        var stubLeft = model.AddMember(new Member(2, left, a, PlaneSection, rigid));
        var stubRight = model.AddMember(new Member(3, b, right, PlaneSection, rigid));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(Support.Fixed(left));
        model.AddSupport(Support.Fixed(right));
        var properties = new Dictionary<Member, TimeProperties> { [beam] = new(Phi) };
        var states = StagedConstructionAnalysis.RunWithCreep(
            model,
            new[]
            {
                new ConstructionStage("viga") { Add = new[] { beam }, Loads = new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)) },
                new ConstructionStage("engaste") { Time = t1, Add = new[] { stubLeft, stubRight } },
            },
            properties,
            tEnd,
            Chi);

        var expected = q * length * length / 12 * (Phi(tEnd, 0) - Phi(t1, 0)) / (1 + Chi * Phi(tEnd, t1));
        var last = states[^1].State;
        _out.WriteLine($"momento de engastamento no fim: {Math.Abs(last.InternalForcesAt(1, 0).My):F3} (fórmula {expected:F3}; viga monolítica {q * length * length / 12:F3})");
        Near(0, states[2].State.InternalForcesAt(1, 0).My, absolute: 1e-6);
        Near(expected, Math.Abs(last.InternalForcesAt(1, 0).My), relative: 1e-4);
        Near(expected, Math.Abs(last.InternalForcesAt(1, length).My), relative: 1e-4);
        Near(q * length * length / 8 - expected, Math.Abs(last.InternalForcesAt(1, length / 2).My), relative: 1e-4);
        Near(q * length / 2, last.Reaction(1).Fz + last.Reaction(3).Fz, relative: 1e-6);
        // Até o engastamento a viga é isostática: a rotação da ponta cresce com (1 + φ) e o momento não muda.
        Near((1 + Phi(t1, 0)) * states[0].State.Displacement(1).Ry, states[1].State.Displacement(1).Ry, relative: 1e-9);
        Near(q * length * length / 8, Math.Abs(states[1].State.InternalForcesAt(1, length / 2).My), relative: 1e-9);
    }

    /// <summary>
    /// Relaxação: barra biengastada com encurtamento imposto em t0. Num intervalo só, N(t) = N0·[1 − φ/(1 + χ·φ)]
    /// (módulo efetivo ajustado pela idade; Bažant, 1972). Dividindo o intervalo em passos, o resultado converge.
    /// Uma barra que sai da estrutura leva a sua história, e a que fica passa a carregar tudo.
    /// </summary>
    [Fact]
    public void Relaxacao_de_barra_com_deformacao_imposta_e_remocao_de_barra()
    {
        const double length = 4, shortening = -2e-3, tEnd = 50;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        var bar = model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n2));
        var stage = new[] { new ConstructionStage("encurta") { Add = new[] { bar }, Loads = new LoadCase("δ").Add(new MemberElongation(bar, shortening)) } };
        var properties = new Dictionary<Member, TimeProperties> { [bar] = new(Phi) };
        var n0 = -EA * shortening / length;
        var single = StagedConstructionAnalysis.RunWithCreep(model, stage, properties, tEnd, Chi);
        Near(n0, single[0].State.InternalForcesAt(1, 2).N, relative: 1e-9);
        Near(n0 * (1 - Phi(tEnd, 0) / (1 + Chi * Phi(tEnd, 0))), single[1].State.InternalForcesAt(1, 2).N, relative: 1e-9);
        var refined = StagedConstructionAnalysis.RunWithCreep(model, stage, properties, tEnd, Chi, intervals: 16);
        _out.WriteLine($"relaxação: N0 = {n0:F1}; um intervalo {single[1].State.InternalForcesAt(1, 2).N:F1}; 16 passos {refined[1].State.InternalForcesAt(1, 2).N:F1}");
        // Com o intervalo dividido, cada passo usa a regra do trapézio (χ = 0,5) e o resultado converge com o número
        // de passos; o intervalo único com χ = 0,8 é a estimativa de projeto.
        var finer = StagedConstructionAnalysis.RunWithCreep(model, stage, properties, tEnd, Chi, intervals: 48);
        Near(finer[1].State.InternalForcesAt(1, 2).N, refined[1].State.InternalForcesAt(1, 2).N, relative: 0.03);
        Assert.InRange(finer[1].State.InternalForcesAt(1, 2).N, 0.1 * n0, 0.2 * n0);

        // Duas barras em paralelo com carga; a de concreto é retirada depois de fluir.
        const double p = 500;
        var pair = StructuralModel.Plane();
        var p1 = pair.AddPlaneNode(1, 0, 0);
        var p2 = pair.AddPlaneNode(2, length, 0);
        var concrete = pair.AddMember(Truss(1, p1, p2));
        var steel = pair.AddMember(Truss(2, p1, p2));
        pair.AddSupport(Support.Pinned(p1));
        pair.AddSupport(Support.RollerZ(p2));
        var removed = StagedConstructionAnalysis.RunWithCreep(
            pair,
            new[]
            {
                new ConstructionStage("carga") { Add = new[] { concrete, steel }, Loads = new LoadCase("P").Add(new NodalLoad(p2, Fx: p)) },
                new ConstructionStage("retira") { Time = 10, Remove = new[] { concrete } },
            },
            new Dictionary<Member, TimeProperties> { [concrete] = new(Phi) },
            tEnd,
            Chi);
        Near(p, removed[^1].State.InternalForcesAt(2, 1).N, relative: 1e-9);
        Near(0, removed[^1].State.InternalForcesAt(1, 1).N, absolute: 1e-12);
        Near(p * length / EA, removed[^1].State.Displacement(2).Ux, relative: 1e-9);
        Assert.True(removed[1].State.InternalForcesAt(2, 1).N > p / 2 * 1.2);
    }

    /// <summary>
    /// Fluência em cascas e em sólidos: chapa de concreto (cascas, ν = 0) e bloco de concreto (sólido, ν = 0), cada
    /// um em paralelo com tirantes de aço, sob força axial mantida. É o mesmo pilar misto das barras:
    /// Δu = k_c'·(φ·u0 + ε_cs·L)/(k_s + k_c'), com k_c' = k_c/(1 + χ·φ), e a carga migra do concreto para o aço. Com
    /// retração, ε_cs é a deformação livre do concreto no intervalo (nas cascas, no plano; nos sólidos, nas três
    /// direções, com as laterais presas e ν = 0).
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Fluencia_em_cascas_e_em_solidos_em_paralelo_com_aco(bool solid, bool shrinks)
    {
        const double shrinkageEnd = -3e-4;
        double Shrinkage(double t) => shrinks ? shrinkageEnd * (1 - Math.Exp(-t / 10)) : 0;
        const double length = 3, width = 0.4, thickness = 0.2, p = 2000, tEnd = 20, ec = 30e6;
        var concrete = new Material("concreto", ec, 0, ec / 2);
        var steel = new Material("aço", 200e6);
        var tie = Section.Plane("tirante", 2e-3, 1e-8);
        var model = new StructuralModel();
        var shellProps = new Dictionary<ShellElement, TimeProperties>();
        var solidProps = new Dictionary<SolidElement, TimeProperties>();
        var ties = new List<Member>();
        var loaded = new List<Node>();
        int shellId = 0, solidId = 0;
        if (!solid)
        {
            var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, length, 0, 0), model.AddNode(3, length, width, 0), model.AddNode(4, 0, width, 0) };
            var shell = model.AddShell(new ShellElement(++shellId, n[0], n[1], n[2], n[3], thickness, concrete));
            shellProps[shell] = new TimeProperties(Phi) { Shrinkage = Shrinkage };
            foreach (var node in n)
            {
                model.AddSupport(new Support(node, new[] { node.X == 0, true, true, true, true, true }));
            }

            ties.Add(model.AddMember(new Member(1, n[0], n[1], tie, steel, MemberBehavior.Truss)));
            ties.Add(model.AddMember(new Member(2, n[3], n[2], tie, steel, MemberBehavior.Truss)));
            loaded.AddRange(new[] { n[1], n[2] });
        }
        else
        {
            var n = new Node[8];
            for (var i = 0; i < 8; i++)
            {
                n[i] = model.AddNode(i + 1, (i & 1) == 0 ? 0 : length, (i & 2) == 0 ? 0 : width, (i & 4) == 0 ? 0 : thickness);
                model.AddSupport(new Support(n[i], new[] { n[i].X == 0, true, true, false, false, false }));
            }

            var block = model.AddSolid(new SolidElement(++solidId, new[] { n[0], n[1], n[3], n[2], n[4], n[5], n[7], n[6] }, concrete));
            solidProps[block] = new TimeProperties(Phi) { Shrinkage = Shrinkage };
            for (var i = 0; i < 8; i += 2)
            {
                ties.Add(model.AddMember(new Member(i / 2 + 1, n[i], n[i + 1], Section.Plane("tirante", 1e-3, 1e-8), steel, MemberBehavior.Truss)));
                loaded.Add(n[i + 1]);
            }
        }

        var lc = new LoadCase("P");
        foreach (var node in loaded)
        {
            lc.Add(new NodalLoad(node, Fx: -p / loaded.Count));
        }

        var states = StagedConstructionAnalysis.RunWithCreep(
            model, new[] { new ConstructionStage("carga") { Add = ties, Loads = lc } }, new Dictionary<Member, TimeProperties>(), tEnd, Chi,
            shellProperties: shellProps, solidProperties: solidProps);
        double kc = ec * width * thickness / length, ks = 200e6 * 4e-3 / length, phi = Phi(tEnd, 0);
        var u0 = -p / (kc + ks);
        var kca = kc / (1 + Chi * phi);
        var du = kca * (phi * u0 + Shrinkage(tEnd) * length) / (ks + kca);
        var last = states[^1].State;
        Near(u0, states[0].State.Displacement(loaded[0].Id).Ux, relative: 1e-9);
        Near(u0 + du, last.Displacement(loaded[0].Id).Ux, relative: 1e-9);
        var steelForce = ks * (u0 + du);
        Near(steelForce / ties.Count, last.InternalForcesAt(1, 1).N, relative: 1e-9);
        var concreteStress = (-p - steelForce) / (width * thickness);
        _out.WriteLine($"{(solid ? "sólido" : "casca")}: tensão no concreto {-p / (kc + ks) * kc / (width * thickness):F1} → {concreteStress:F1}; aço {ks * u0:F1} → {steelForce:F1}");
        if (solid)
        {
            Near(concreteStress, last.Solid(1).Sx, relative: 1e-9);
        }
        else
        {
            Near(concreteStress * thickness, last.Shell(1).Nx, relative: 1e-9);
        }
    }

    /// <summary>
    /// Fluência numa viga biengastada de material homogêneo com carga uniforme: os esforços não mudam (não há
    /// redistribuição) e os deslocamentos crescem (1 + φ) vezes, inclusive dentro do vão de cada barra (Ghali, Favre e
    /// Elbadry, cap. 4, citado de memória). Viga em duas barras; a flecha no meio do vão de cada barra vem de
    /// <c>DeflectionAt</c>: nos nós e dentro das barras, qL⁴/384EI no centro da viga.
    /// </summary>
    [Fact]
    public void Fluencia_em_viga_biengastada_com_carga_ao_longo_das_barras()
    {
        const double span = 6, q = 10, e = 30e6, inertia = 1e-3, tEnd = 40;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, span / 2, 0);
        var c = model.AddPlaneNode(3, span, 0);
        var sec = Section.Plane("viga", 0.1, inertia);
        var mat = new Material("concreto", e);
        var m1 = model.AddMember(new Member(1, a, b, sec, mat));
        var m2 = model.AddMember(new Member(2, b, c, sec, mat));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(c));
        var lc = new LoadCase("q").Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -q)).Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -q));
        var states = StagedConstructionAnalysis.RunWithCreep(
            model, new[] { new ConstructionStage("q") { Add = new[] { m1, m2 }, Loads = lc } },
            new Dictionary<Member, TimeProperties> { [m1] = new(Phi), [m2] = new(Phi) }, tEnd, Chi);
        var phi = Phi(tEnd, 0);
        var first = states[0].State;
        var last = states[^1].State;
        var center = -q * Math.Pow(span, 4) / (384 * e * inertia);
        _out.WriteLine($"biengastada: flecha no centro {first.Displacement(2).Uz:E5} → {last.Displacement(2).Uz:E5} ((1 + φ) = {1 + phi:F3}); M no engaste {first.InternalForcesAt(1, 0).My:F3} → {last.InternalForcesAt(1, 0).My:F3}; M a L/4 {first.InternalForcesAt(1, span / 4).My:F4} → {last.InternalForcesAt(1, span / 4).My:F4}");
        Near(center, first.Displacement(2).Uz, relative: 1e-9);
        Near((1 + phi) * center, last.Displacement(2).Uz, relative: 1e-9);
        Near(first.InternalForcesAt(1, 0).My, last.InternalForcesAt(1, 0).My, relative: 1e-9);
        Near(first.InternalForcesAt(1, span / 4).My, last.InternalForcesAt(1, span / 4).My, relative: 1e-9, absolute: 1e-9);
        Near(first.InternalForcesAt(2, span / 4).My, last.InternalForcesAt(2, span / 4).My, relative: 1e-9, absolute: 1e-9);
        Near(first.InternalForcesAt(1, 0.7).My, last.InternalForcesAt(1, 0.7).My, relative: 1e-9, absolute: 1e-9);

        // Dentro da barra: w(x) = q·x²·(L − x)²/(24·EI) a L/4 do apoio (meio da barra 1).
        var quarter = -q * Math.Pow(span / 4, 2) * Math.Pow(3 * span / 4, 2) / (24 * e * inertia);
        _out.WriteLine($"  a L/4: {first.DeflectionAt(1, span / 4).Uz:E5} → {last.DeflectionAt(1, span / 4).Uz:E5} ((1 + φ)·{quarter:E5})");
        Near(quarter, first.DeflectionAt(1, span / 4).Uz, relative: 1e-6);
        Near((1 + phi) * quarter, last.DeflectionAt(1, span / 4).Uz, relative: 1e-4);
        Near((1 + phi) * quarter, last.DeflectionAt(2, span / 4).Uz, relative: 1e-4);
        Near(first.InternalForcesAt(1, 0.7).Vz, last.InternalForcesAt(1, 0.7).Vz, relative: 1e-9, absolute: 1e-9);
    }
}
