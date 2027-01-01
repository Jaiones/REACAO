using Reacao.Core.Diagnostics;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Construção em etapas, rótulas plásticas e grandes deslocamentos, contra os exemplos de verificação do SAP2000
/// (COMPUTERS AND STRUCTURES, "Analysis Verification Examples for SAP2000 and CSiBridge", 2016) e soluções fechadas.
/// </summary>
public class NonlinearTests
{
    private readonly ITestOutputHelper _out;

    public NonlinearTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// SAP2000, Exemplo 1-027 (Construction Sequence Loading): balanço W36X150 de 144 in (I = 9040 in⁴,
    /// Av = 22,4375 in², E = 29 900 ksi, G = 11 500 ksi) e dois pendurais W4X13 de 72 in (A = 3,83 in²) em linha até
    /// um apoio. Etapa 1: só o balanço, 100 kip na ponta. Etapa 2: entram os pendurais e 25 kip no nó entre eles.
    /// Etapa 3: sai o pendural de baixo. Cálculo manual do exemplo: flecha da ponta −0,42404; −0,43617; −0,53005 in;
    /// reação vertical no engaste 100; 102,859; 125 kip.
    /// </summary>
    [Fact]
    public void SAP2000_1_027_construcao_em_etapas()
    {
        var mat = new Material("1-027", 29900, 0, 11500);
        var beamSection = Section.Plane("W36X150", 44.2, 9040, 22.4375);
        // Pendurais só com rigidez axial, como no cálculo manual: inércia desprezível.
        var hangerSection = Section.Plane("W4X13", 3.83, 0.01);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 144);
        var n2 = model.AddPlaneNode(2, 144, 144);
        var n3 = model.AddPlaneNode(3, 144, 72);
        var n4 = model.AddPlaneNode(4, 144, 0);
        var beam = model.AddMember(new Member(1, n1, n2, beamSection, mat));
        var upper = model.AddMember(new Member(2, n2, n3, hangerSection, mat));
        var lower = model.AddMember(new Member(3, n3, n4, hangerSection, mat));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Pinned(n4));

        var stages = StagedConstructionAnalysis.Run(model, new[]
        {
            new ConstructionStage("1") { Add = new[] { beam }, Loads = new LoadCase("100").Add(new NodalLoad(n2, Fz: -100)) },
            new ConstructionStage("2") { Add = new[] { upper, lower }, Loads = new LoadCase("25").Add(new NodalLoad(n3, Fz: -25)) },
            new ConstructionStage("3") { Remove = new[] { lower } },
        });

        Near(-0.42404, stages[0].Displacement(2).Uz, relative: 1e-5);
        Near(100, stages[0].Reaction(1).Fz, relative: 1e-9);
        Near(-0.43617, stages[1].Displacement(2).Uz, relative: 1e-5);
        Near(102.859, stages[1].Reaction(1).Fz, relative: 1e-5);
        Near(-0.53005, stages[2].Displacement(2).Uz, relative: 1e-5);
        Near(125, stages[2].Reaction(1).Fz, relative: 1e-9);

        // Esforços acumulados: o pendural de baixo levava 22,141 kip ao apoio na etapa 2 e sai na etapa 3.
        Near(-22.14104, stages[1].InternalForcesAt(3, 36).N, relative: 1e-5);
        Near(22.14104, stages[1].Reaction(4).Fz, relative: 1e-5);
        Near(0, stages[2].InternalForcesAt(3, 36).N, absolute: 1e-12);
        Near(0, stages[2].Reaction(4).Fz, absolute: 1e-9);
        Near(25, stages[2].InternalForcesAt(2, 36).N, relative: 1e-9);
        Near(-125 * 144, stages[2].InternalForcesAt(1, 0).My, relative: 1e-9);
        Assert.Contains(3, stages[2].InactiveMembers);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-026 (Moment and Shear Hinges): balanço de 24 in, seção de 12 in × 18 in (I = 5832 in⁴,
    /// Av = 180 in², E = 3600 ksi, G = 1500 ksi), com rótula de momento (1440 kip·in no escoamento, 1920 com 0,04 rad,
    /// queda para 480) e rótula de cortante (70 kip, 80 com 0,4 in) no engaste. A carga P na ponta cresce até a
    /// flecha chegar a 2 in. Cálculo manual do exemplo (carga unitária): ponto 1, P = 60 kip, Uz = 0,01850 in,
    /// Ry = 0,00082 rad; ponto 2, P = 80 kip, Uz = 1,38467 in, Ry = 0,04110 rad; ponto 3, depois da queda,
    /// P = 20 kip, Uz = 1,36617 in, Ry = 0,04027 rad.
    /// </summary>
    [Fact]
    public void SAP2000_1_026_rotulas_plasticas_de_momento_e_de_cortante()
    {
        var mat = new Material("1-026", 3600, 0, 1500);
        var sec = Section.Plane("12x18", 216, 5832, 180);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 24, 0);
        var beam = model.AddMember(new Member(1, a, b, sec, mat));
        model.AddSupport(Support.Fixed(a));
        var hinges = new[]
        {
            new PlasticHinge(beam, MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, 1440.0), (0.04, 1920.0), (0.04, 480.0) }),
            new PlasticHinge(beam, MemberEnd.Start, HingeComponent.ShearZ, new[] { (0.0, 70.0), (0.4, 80.0) }),
        };
        var pattern = new LoadCase("P").Add(new NodalLoad(b, Fz: 1));

        var steps = PushoverAnalysis.Run(model, pattern, hinges, new PushoverOptions
        {
            ControlNode = b, ControlComponent = 2, TargetDisplacement = 2,
        });

        foreach (var step in steps)
        {
            _out.WriteLine($"{step.LoadFactor:F4} Uz={step.ControlDisplacement:F5} Ry={step.State.Displacement(2).Ry:F5} | {step.Event}");
        }

        PushoverStep At(double factor, string text) =>
            steps.First(x => Math.Abs(x.LoadFactor - factor) < 1e-6 && x.Event.Contains(text));
        var p1 = At(60, "Escoamento");
        Near(0.01850, p1.ControlDisplacement, relative: 3e-4);
        Near(0.00082, Math.Abs(p1.State.Displacement(2).Ry), relative: 5e-3);
        var yieldShear = At(70, "Escoamento");
        Assert.Contains("ShearZ", yieldShear.Event);

        var p2 = At(80, "Resistência máxima");
        Near(1.38467, p2.ControlDisplacement, relative: 1e-5);
        Near(0.04110, Math.Abs(p2.State.Displacement(2).Ry), relative: 2e-4);
        Near(1920, Math.Abs(p2.State.InternalForcesAt(1, 0).My), relative: 1e-9);

        var p3 = At(20, "Queda de resistência");
        Near(1.36617, p3.ControlDisplacement, relative: 1e-5);
        Near(0.04027, Math.Abs(p3.State.Displacement(2).Ry), relative: 2e-4);
        Near(480, Math.Abs(p3.State.InternalForcesAt(1, 0).My), relative: 1e-9);
        Near(20, p3.State.Reaction(1).Fz * -1, relative: 1e-9);

        // Depois da queda a rótula gira com 480 kip·in constantes até a flecha de 2 in.
        var last = steps[^1];
        Near(2.0, last.ControlDisplacement, relative: 1e-9);
        Near(20, last.LoadFactor, relative: 1e-6);
        Assert.Contains("controle", last.Event);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-028 (Large Axial Displacements): arco triarticulado de 20 ft de vão e 3 ft de flecha,
    /// W14X90 (A = 26,5 in², E = 29 000 ksi), com o nó central levado 1 ft para baixo. Reação vertical em cada apoio
    /// pela estática na posição deformada: 3497 kip.
    /// </summary>
    [Fact]
    public void SAP2000_1_028_grandes_deslocamentos_axiais_em_arco_triarticulado()
    {
        var mat = new Material("1-028", 29000);
        var sec = Section.Plane("W14X90", 26.5, 999);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 120, 36);
        var n3 = model.AddPlaneNode(3, 240, 0);
        model.AddMember(new Member(1, n1, n2, sec, mat, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n3, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        // Controle de deslocamento: apoio vertical no nó central com deslocamento imposto de −12 in.
        model.AddSupport(Support.RollerZ(n2));
        var lc = new LoadCase("1 ft").Add(new SupportDisplacement(n2, Uz: -12));

        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 4);

        var last = steps[^1];
        Near(3497, last.Reactions[1].Fz, relative: 2e-4);
        Near(3497, last.Reactions[3].Fz, relative: 2e-4);
        // Estática na posição deformada: N = EA·(L − L0)/L0 e componente vertical N·(24/L).
        var l0 = Math.Sqrt(120 * 120 + 36 * 36);
        var l = Math.Sqrt(120 * 120 + 24 * 24);
        var axial = 29000 * 26.5 * (l - l0) / l0;
        Near(axial, last.Members[1].Axial, relative: 1e-9);
        Near(-axial * 24 / l, last.Reactions[1].Fz, relative: 1e-9);
        Near(2 * axial * 24 / l, last.Reactions[2].Fz, relative: 1e-9);
        Near(-12, last.Displacements[2].Uz, relative: 1e-12);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-029 (Large Bending Displacements): pilar em balanço de 100 in, W4X13 (I = 11,3 in⁴,
    /// E = 29 000 ksi), com momento no topo até a rotação do topo chegar a π. O pilar vira um semicírculo:
    /// Ux = 2L/π = 63,662 in, Uz = −100 in e M = π·EI/L = 10 295 kip·in (Roark e Young, 1975, p. 91).
    /// SAP2000: Ux = 65,328; 63,764; 63,668 in com 4, 16 e 64 elementos.
    /// </summary>
    [Theory]
    [InlineData(4, 65.328)]
    [InlineData(16, 63.764)]
    [InlineData(64, 63.668)]
    public void SAP2000_1_029_grandes_deslocamentos_de_flexao(int elements, double ux)
    {
        var mat = new Material("1-029", 29000);
        var sec = Section.Plane("W4X13", 3.83, 11.3);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, 0, 100.0 * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        // Controle de rotação no topo: só Ry impedido, com rotação imposta de π.
        var top = nodes[^1];
        model.AddSupport(new Support(top, new[] { false, false, false, false, true, false }));
        var lc = new LoadCase("π").Add(new SupportDisplacement(top, Ry: Math.PI));

        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 40);

        var last = steps[^1];
        _out.WriteLine($"{elements}: Ux={last.Displacements[top.Id].Ux} Uz={last.Displacements[top.Id].Uz} M={last.Reactions[top.Id].My}");
        Near(ux, last.Displacements[top.Id].Ux, relative: 2e-4);
        Near(-100, last.Displacements[top.Id].Uz, relative: 1e-6);
        Near(10295, last.Reactions[top.Id].My, relative: 1e-4);
        Near(Math.PI * 29000 * 11.3 / 100, last.Reactions[top.Id].My, relative: 1e-8);
        // Momento constante ao longo do pilar e esforço normal nulo.
        Near(last.Members[1].MomentStart, last.Members[elements].MomentEnd, relative: 1e-8);
        Near(0, last.Members[1].Axial, absolute: 1e-6);
        if (elements == 64)
        {
            Near(2 * 100 / Math.PI, last.Displacements[top.Id].Ux, relative: 2e-4);
        }
    }

    /// <summary>
    /// Treliça de von Mises (duas barras abatidas) com carga no vértice: solução fechada do equilíbrio na posição
    /// deformada, P = −2·N·(h + w)/L com N = EA·(L − L0)/L0 (Crisfield, vol. 1, cap. 1). Com carga pequena o
    /// resultado volta ao da análise linear.
    /// </summary>
    [Fact]
    public void Trelica_abatida_confere_com_o_equilibrio_na_posicao_deformada()
    {
        const double half = 2.0, rise = 0.2;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, -half, 0);
        var n2 = model.AddPlaneNode(2, 0, rise);
        var n3 = model.AddPlaneNode(3, half, 0);
        model.AddMember(Truss(1, n1, n2));
        model.AddMember(Truss(2, n2, n3));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));

        double Load(double w)
        {
            var l0 = Math.Sqrt(half * half + rise * rise);
            var l = Math.Sqrt(half * half + (rise + w) * (rise + w));
            return 2 * EA * (l - l0) / l0 * (rise + w) / l;
        }

        // Carga que leva o vértice 40% da flecha para baixo (antes do ponto limite, em w ≈ −0,42·h).
        var target = -0.4 * rise;
        var p = Load(target);
        var steps = LargeDisplacementAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n2, Fz: p)), steps: 8);
        Near(target, steps[^1].Displacements[2].Uz, relative: 1e-7);
        Near(-p / 2, steps[^1].Reactions[1].Fz, relative: 1e-9);

        var linear = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(n2, Fz: p)));
        Assert.True(Math.Abs(linear.Displacement(2).Uz) < 0.7 * Math.Abs(target));
        var small = LargeDisplacementAnalysis.Run(model, new LoadCase("p").Add(new NodalLoad(n2, Fz: p * 1e-6)), steps: 1);
        Near(linear.Displacement(2).Uz * 1e-6, small[^1].Displacements[2].Uz, relative: 1e-4);
    }

    /// <summary>
    /// Balanço com deformação por cortante e fatores de rigidez (0,8 no axial, 0,4 e 0,5 na flexão, 0,3 na torção), carga
    /// pequena: grandes deslocamentos dão a estática de 1ª ordem, e a flecha é P·L³/(3·f·E·I) + P·L/(G·A_v) (viga de
    /// Timoshenko; Timoshenko e Gere, Mechanics of Materials). Os fatores entravam duas vezes (0,4 virava 0,16) quando a barra
    /// tinha cortante, seção variável ou liberação de cortante (relato da ponte com o OpenSees).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_cortante_usam_os_fatores_de_rigidez_uma_vez()
    {
        const double e = 200e6, g = 77e6, l = 3, p = 1e-3;
        var mat = new Material("aço", e, 0, g);
        var sec = new Section("I", 5e-3, 8e-5, 2e-5, 3e-7, ShearAreaY: 2e-3, ShearAreaZ: 2.5e-3);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, l, 0, 0);
        model.AddMember(new Member(1, a, b, sec, mat) { Modifiers = new StiffnessModifiers(Axial: 0.8, BendingY: 0.4, BendingZ: 0.5, Torsion: 0.3) });
        model.AddSupport(Support.Fixed(a));
        var lc = new LoadCase("P").Add(new NodalLoad(b, Fx: p, Fy: p, Fz: -p, Mx: p));
        var linear = LinearStaticAnalysis.Run(model, lc).Displacement(2);
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 1)[^1].Displacements[2];
        Near(-p * l * l * l / (3 * 0.4 * e * 8e-5) - p * l / (g * 2.5e-3), linear.Uz, relative: 1e-6);
        Near(linear.Ux, large.Ux, relative: 1e-4);
        Near(linear.Uy, large.Uy, relative: 1e-4);
        Near(linear.Uz, large.Uz, relative: 1e-4);
        Near(linear.Rx, large.Rx, relative: 1e-4);
    }

    /// <summary>
    /// Balanço espacial sobre seis molas, com carga pequena: grandes deslocamentos dão o resultado de 1ª ordem. Os giros
    /// do nó das molas ficam perto de 1e-9 rad, onde o arco cosseno do traço perdia o ângulo (relato da ponte OpenSees).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_em_balanco_sobre_molas_com_carga_pequena_dao_a_1a_ordem()
    {
        const double p = 1e-3;
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 2, 1.5, 1);
        model.AddMember(new Member(1, a, b, new Section("I", 5e-3, 8e-5, 2e-5, 3e-7), new Material("aço", 200e6, 0, 77e6)));
        model.AddSupport(new Support(a, [false, false, false, false, false, false], [1e6, 2e6, 3e6, 4e5, 5e5, 6e5]));
        var lc = new LoadCase("P").Add(new NodalLoad(b, Fx: p, Fy: -2 * p, Fz: -p, Mx: p, Mz: -p));
        var linear = LinearStaticAnalysis.Run(model, lc);
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 1)[^1].Displacements;
        foreach (var id in new[] { 1, 2 })
        {
            var (x, y) = (linear.Displacement(id), large[id]);
            var scale = new[] { x.Ux, x.Uy, x.Uz, x.Rx, x.Ry, x.Rz }.Max(Math.Abs);
            foreach (var (u, v) in new[] { (x.Ux, y.Ux), (x.Uy, y.Uy), (x.Uz, y.Uz), (x.Rx, y.Rx), (x.Ry, y.Ry), (x.Rz, y.Rz) })
            {
                Near(u, v, absolute: 1e-3 * scale);
            }
        }
    }

    /// <summary>
    /// Rótulas com interação N–M num pórtico de um vão com carga lateral (viga sem rótulas, rótulas no pé e no topo
    /// dos pilares). Diagrama linear, Mp(N) = M0·(1 − |N|/Ny). No colapso por deslocamento lateral as quatro rótulas
    /// escoam com o mesmo |N| = V = 2·Mp/L (cortante da viga), o que dá Mp = M0/(1 + 2·M0/(L·Ny)) e H = 4·Mp/h
    /// (análise limite com esforço normal; Neal, The Plastic Methods of Structural Analysis, 3ª ed., cap. 5 e 6).
    /// Em todos os eventos, cada rótula em escoamento está sobre o diagrama.
    /// </summary>
    [Fact]
    public void Rotulas_com_interacao_N_M_em_portico_com_carga_lateral()
    {
        const double height = 3, span = 4, m0 = 100, ny = 500;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, height);
        var n3 = model.AddPlaneNode(3, span, height);
        var n4 = model.AddPlaneNode(4, span, 0);
        var left = model.AddMember(Frame(1, n1, n2));
        model.AddMember(Frame(2, n2, n3));
        var right = model.AddMember(Frame(3, n4, n3));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));

        var diagram = new[] { (-ny, 0.0), (0.0, 1.0), (ny, 0.0) };
        var curve = new[] { (0.0, m0) };
        var hinges = new[]
        {
            new PlasticHinge(left, MemberEnd.Start, HingeComponent.MomentY, curve) { Interaction = diagram },
            new PlasticHinge(left, MemberEnd.End, HingeComponent.MomentY, curve) { Interaction = diagram },
            new PlasticHinge(right, MemberEnd.Start, HingeComponent.MomentY, curve) { Interaction = diagram },
            new PlasticHinge(right, MemberEnd.End, HingeComponent.MomentY, curve) { Interaction = diagram },
        };
        var pattern = new LoadCase("H").Add(new NodalLoad(n2, Fx: 1));
        var steps = PushoverAnalysis.Run(model, pattern, hinges, new PushoverOptions
        {
            ControlNode = n2, ControlComponent = 0, TargetDisplacement = 0.08,
        });

        foreach (var step in steps)
        {
            _out.WriteLine($"{step.Event} λ = {step.LoadFactor:F4}, u = {step.ControlDisplacement:E4}");
            foreach (var h in step.Hinges.Where(h => h.Yielding))
            {
                Near(m0 * (1 - Math.Abs(h.Axial) / ny), Math.Abs(h.Force), relative: 1e-7);
            }

            foreach (var h in step.Hinges)
            {
                Assert.True(Math.Abs(h.Force) <= m0 * (1 - Math.Abs(h.Axial) / ny) * (1 + 1e-7));
            }
        }

        var plastic = m0 / (1 + 2 * m0 / (span * ny));
        var last = steps[^1];
        Assert.All(last.Hinges, h => Assert.True(h.Yielding));
        Near(4 * plastic / height, last.LoadFactor, relative: 1e-6);
        Assert.All(last.Hinges, h => Near(plastic, Math.Abs(h.Force), relative: 1e-6));
        Assert.All(last.Hinges, h => Near(2 * plastic / span, Math.Abs(h.Axial), relative: 1e-6));
        Near(0.08, last.ControlDisplacement, relative: 1e-9);
        // Equilíbrio do estado final: as reações horizontais somam a carga e o binário das verticais fecha o momento.
        Near(-last.LoadFactor, last.State.Reaction(1).Fx + last.State.Reaction(4).Fx, relative: 1e-7);
        // Sem interação a carga de colapso é 4·M0/h, maior.
        var plain = PushoverAnalysis.Run(
            model, pattern, hinges.Select(h => h with { Interaction = null }).ToArray(),
            new PushoverOptions { ControlNode = n2, ControlComponent = 0, TargetDisplacement = 0.08 });
        Near(4 * m0 / height, plain[^1].LoadFactor, relative: 1e-6);
    }

    /// <summary>
    /// Escoamento com interação num pilar em balanço com carga inclinada (H = λ, V = −λ·v): M = λ·h e N = −λ·v na
    /// base; com o diagrama em dois trechos na compressão, o escoamento acontece no segundo trecho, onde
    /// f(N) = 1,2·(1 − |N|/Ny). Solução fechada: λ = 1,2·M0/(h + 1,2·M0·v/Ny) (mesma forma da interação
    /// clássica de perfis I, M/Mp = 1,18·(1 − N/Ny), aqui com 1,2 para ter números redondos).
    /// </summary>
    [Fact]
    public void Escoamento_com_interacao_em_pilar_com_carga_inclinada()
    {
        const double height = 3, m0 = 100, ny = 500, v = 4;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, height);
        var column = model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Fixed(n1));
        // f = 1 até |N| = Ny/6 e depois 1,2·(1 − |N|/Ny), dos dois lados.
        var diagram = new[] { (-ny, 0.0), (-ny / 6, 1.0), (ny / 6, 1.0), (ny, 0.0) };
        var hinge = new PlasticHinge(column, MemberEnd.Start, HingeComponent.MomentY, new[] { (0.0, m0) }) { Interaction = diagram };
        var pattern = new LoadCase("H + V").Add(new NodalLoad(n2, Fx: 1, Fz: -v));
        var steps = PushoverAnalysis.Run(model, pattern, new[] { hinge }, new PushoverOptions
        {
            ControlNode = n2, ControlComponent = 0, TargetDisplacement = 0.2,
        });

        var expected = 1.2 * m0 / (height + 1.2 * m0 * v / ny);
        Assert.True(expected * v > ny / 6); // o escoamento cai mesmo no segundo trecho
        var yield = steps.First(x => x.Hinges[0].Yielding);
        Near(expected, yield.LoadFactor, relative: 1e-9);
        Near(-expected * v, yield.Hinges[0].Axial, relative: 1e-9);
        Near(expected, steps[^1].LoadFactor, relative: 1e-6); // isostático: vira mecanismo e a carga não sobe mais
    }

    /// <summary>
    /// Salto dinâmico da treliça de von Mises seguido por comprimento de arco: a curva passa pela carga máxima, desce
    /// até a carga mínima (negativa) e volta a subir com a treliça invertida. Cada ponto convergido está sobre a
    /// solução fechada P(w) = 2·EA·(L − L0)/L0·(h + w)/L (Crisfield, vol. 1, cap. 1) e a carga máxima confere com
    /// o máximo da solução fechada.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Trelica_abatida_passa_do_ponto_limite_por_comprimento_de_arco(bool plane)
    {
        const double half = 2.0, rise = 0.2;
        var model = plane ? StructuralModel.Plane() : new StructuralModel();
        var n1 = model.AddNode(1, -half, 0, 0);
        var n2 = model.AddNode(2, 0, 0, rise);
        var n3 = model.AddNode(3, half, 0, 0);
        model.AddMember(Truss(1, n1, n2));
        model.AddMember(Truss(2, n2, n3));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        if (!plane)
        {
            model.AddSupport(new Support(n2, new[] { false, true, false, false, false, false }));
        }

        double Load(double w)
        {
            var l0 = Math.Sqrt(half * half + rise * rise);
            var l = Math.Sqrt(half * half + (rise + w) * (rise + w));
            return 2 * EA * (l - l0) / l0 * (rise + w) / l;
        }

        // Carga máxima (em módulo) da solução fechada, por varredura fina entre w = 0 e w = −h.
        var limit = Enumerable.Range(0, 200001).Max(i => -Load(-rise * i / 200000.0));
        var lc = new LoadCase("P").Add(new NodalLoad(n2, Fz: -limit));
        var steps = LargeDisplacementAnalysis.RunArcLength(model, lc, new ArcLengthOptions
        {
            InitialLoadFactor = 0.2,
            MaxLoadFactor = 1.5,
            MaxSteps = 200,
            MaxGrowth = 1.0,
        });

        foreach (var step in steps)
        {
            Near(Load(step.Displacements[2].Uz), -step.LoadFactor * limit, relative: 1e-7, absolute: 1e-9 * limit);
            Near(0, step.Displacements[2].Ux, absolute: 1e-9);
        }

        var factors = steps.Select(x => x.LoadFactor).ToList();
        _out.WriteLine($"{steps.Count} passos; λ mín {factors.Min():F4}, w final {steps[^1].Displacements[2].Uz:F4}");
        var trough = factors.IndexOf(factors.Min());
        Assert.InRange(factors.Take(trough).Max(), 0.97, 1.0 + 1e-9);  // chega perto do ponto limite sem passar dele
        Assert.InRange(factors.Min(), -1.0 - 1e-9, -0.97);              // carga mínima no trecho descendente
        Assert.True(steps[^1].LoadFactor >= 1.5);                       // volta a subir com a treliça invertida
        Assert.True(steps[^1].Displacements[2].Uz < -2 * rise);
    }

    /// <summary>
    /// Pórtico espacial com grandes rotações: o pilar do Exemplo 1-029 no modelo espacial, dobrado por um giro de π
    /// no topo em torno de Y e, girando o problema, em torno de X. Semicírculo: deslocamento lateral de 2L/π,
    /// vertical de −L e momento de π·EI/L (com a inércia do eixo de flexão).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Portico_espacial_dobra_o_pilar_em_semicirculo(bool aboutY)
    {
        const int elements = 16;
        var mat = new Material("1-029", 29000, 0, 11200);
        // Coluna vertical: y local = Y global e z local = −X. Flexão em torno de Y usa Iy; em torno de X usa Iz.
        var sec = new Section("W4X13", 3.83, 11.3, 3.86, 0.151);
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddNode(i + 1, 0, 0, 100.0 * i / elements)).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var top = nodes[^1];
        model.AddSupport(new Support(top, new[] { false, false, false, true, true, true }));
        var lc = new LoadCase("π").Add(aboutY ? new SupportDisplacement(top, Ry: Math.PI) : new SupportDisplacement(top, Rx: Math.PI));

        if (aboutY)
        {
            // No eixo forte, o W4X13 solto flamba lateralmente com torção muito antes do semicírculo
            // (M_cr ≈ (π/L)·√(E·Iz·G·J) ≈ 430 contra π·E·Iy/L ≈ 10 300): o controle de carga acusa e para.
            var unstable = Assert.Throws<InvalidOperationException>(() => LargeDisplacementAnalysis.Run(model, lc, steps: 40));
            Assert.Equal("GRANDES_EQUILIBRIO_INSTAVEL", unstable.GetDiagnostic().Code);
            // Travado fora do plano, como o modelo plano do SAP2000.
            foreach (var node in nodes[1..^1])
            {
                model.AddSupport(new Support(node, new[] { false, true, false, true, false, true }));
            }
        }

        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 40)[^1];

        var d = last.Displacements[top.Id];
        _out.WriteLine($"espacial em torno de {(aboutY ? "Y" : "X")}: Ux={d.Ux} Uy={d.Uy} Uz={d.Uz} M=({last.Reactions[top.Id].Mx}; {last.Reactions[top.Id].My})");
        Near(-100, d.Uz, relative: 1e-5);
        if (aboutY)
        {
            Near(63.764, d.Ux, relative: 2e-3);     // SAP2000 com 16 elementos (modelo plano)
            Near(0, d.Uy, absolute: 1e-6);
            Near(Math.PI * 29000 * 11.3 / 100, last.Reactions[top.Id].My, relative: 1e-7);
        }
        else
        {
            Near(-63.764, d.Uy, relative: 2e-3);
            Near(0, d.Ux, absolute: 1e-6);
            Near(Math.PI * 29000 * 3.86 / 100, last.Reactions[top.Id].Mx, relative: 1e-7);
        }
    }

    /// <summary>
    /// Viga curva em balanço de 45° com carga fora do plano (Bathe e Bolourchi, 1979, "Large displacement analysis
    /// of three-dimensional beam structures", IJNME): raio 100, seção 1 × 1, E = 10⁷, ν = 0, oito barras retas.
    /// Posição da ponta: (22,33; 58,84; 40,08) com P = 300 e (15,79; 47,23; 53,37) com P = 600 (valores de
    /// Simo e Vu-Quoc, 1986, usados como referência na literatura; os autores variam em cerca de 1%: a formulação
    /// corrotacional de Crisfield, 1990, dá (22,16; 58,53; 40,53) e (15,61; 46,84; 53,71), e o Reação dá
    /// (22,13; 58,56; 40,50) e (15,57; 46,89; 53,68)).
    /// </summary>
    [Fact]
    public void Bathe_Bolourchi_viga_curva_de_45_graus()
    {
        const int elements = 8;
        var mat = new Material("viga", 1e7, 0, 5e6);
        var sec = new Section("1x1", 1, 1.0 / 12, 1.0 / 12, 0.1406);
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, elements + 1).Select(i =>
        {
            var angle = Math.PI / 4 * i / elements;
            return model.AddNode(i + 1, 100 * (1 - Math.Cos(angle)), 100 * Math.Sin(angle), 0);
        }).ToArray();
        for (var i = 0; i < elements; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var tip = nodes[^1];
        var lc = new LoadCase("P").Add(new NodalLoad(tip, Fz: 600));

        var steps = LargeDisplacementAnalysis.Run(model, lc, steps: 20);

        (double X, double Y, double Z) Position(LargeDisplacementStep step)
        {
            var d = step.Displacements[tip.Id];
            return (tip.X + d.Ux, tip.Y + d.Uy, tip.Z + d.Uz);
        }

        var half = Position(steps[9]);
        var full = Position(steps[^1]);
        _out.WriteLine($"P=300: {half}; P=600: {full}");
        Near(22.33, half.X, relative: 0.015);
        Near(58.84, half.Y, relative: 0.01);
        Near(40.08, half.Z, relative: 0.015);
        Near(15.79, full.X, relative: 0.025);
        Near(47.23, full.Y, relative: 0.015);
        Near(53.37, full.Z, relative: 0.015);
    }

    /// <summary>
    /// Cabo com catenária entre dois apoios no mesmo nível, só com o peso próprio: a componente horizontal H satisfaz
    /// a equação da catenária elástica, h = H·L0/EA + (2H/w)·asenh(w·L0/(2H)) (Irvine, Cable Structures, 1981, cap. 1),
    /// resolvida aqui por bissecção, e cada apoio recebe metade do peso. Com apoios desnivelados, as reações
    /// verticais somam o peso e o momento em torno de um apoio fecha.
    /// </summary>
    [Fact]
    public void Cabo_com_catenaria_entre_dois_apoios()
    {
        const double span = 100, l0 = 105, w = 0.5, ea = 2.0e5;
        var mat = new Material("cabo", 2.0e8);
        var sec = Section.Plane("cabo", 1e-3, 1e-9);
        (StructuralModel, Member) Build(double rise)
        {
            var model = new StructuralModel();
            var a = model.AddNode(1, 0, 0, 0);
            var b = model.AddNode(2, span, 0, rise);
            var cable = model.AddMember(new Member(1, a, b, sec, mat, MemberBehavior.Truss));
            model.AddSupport(Support.Pinned(a));
            model.AddSupport(Support.Pinned(b));
            return (model, cable);
        }

        var (level, member) = Build(0);
        var r = LargeDisplacementAnalysis.Run(level, new LoadCase("pp"), steps: 1, cables: new[] { new CableElement(member, l0, w) })[^1];
        double lo = 1e-3, hi = 1e4;
        for (var i = 0; i < 200; i++)
        {
            var mid = (lo + hi) / 2;
            var h = mid * l0 / ea + 2 * mid / w * Math.Asinh(w * l0 / (2 * mid));
            if (h < span)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        _out.WriteLine($"H = {r.Reactions[1].Fx:F5} (catenária elástica {-lo:F5}); V = {r.Reactions[1].Fz:F4}; T máx = {r.Members[1].Axial:F4}");
        Near(-lo, r.Reactions[1].Fx, relative: 1e-9);
        Near(lo, r.Reactions[2].Fx, relative: 1e-9);
        Near(w * l0 / 2, r.Reactions[1].Fz, relative: 1e-9);
        Near(Math.Sqrt(lo * lo + Math.Pow(w * l0 / 2, 2)), r.Members[1].Axial, relative: 1e-9);

        var (sloped, member2) = Build(20);
        var rs = LargeDisplacementAnalysis.Run(sloped, new LoadCase("pp"), steps: 1, cables: new[] { new CableElement(member2, l0, w) })[^1];
        Near(w * l0, rs.Reactions[1].Fz + rs.Reactions[2].Fz, relative: 1e-10);
        Near(0, rs.Reactions[1].Fx + rs.Reactions[2].Fx, absolute: 1e-9);
        Assert.True(rs.Reactions[2].Fz > rs.Reactions[1].Fz); // o apoio mais alto carrega mais
    }

    /// <summary>
    /// Dois cabos com um nó no meio e carga concentrada P nesse nó (cabos leves e quase inextensíveis): o nó desce
    /// até o triângulo de forças fechar. Com peso desprezível, cada cabo é reto e de comprimento L0: flecha
    /// f = √(L0² − (L/2)²) e tração T = P·L0/(2·f) (estática do cabo com carga concentrada; Hibbeler, Análise das
    /// Estruturas, 8ª ed., seção 5.2).
    /// </summary>
    [Fact]
    public void Dois_cabos_com_carga_concentrada_no_meio()
    {
        const double span = 20, l0 = 10.5, p = 50;
        var mat = new Material("cabo", 2.0e8);
        var sec = Section.Plane("cabo", 5e-3, 1e-9);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var m = model.AddNode(2, span / 2, 0, -3.25);
        var b = model.AddNode(3, span, 0, 0);
        var c1 = model.AddMember(new Member(1, a, m, sec, mat, MemberBehavior.Truss));
        var c2 = model.AddMember(new Member(2, m, b, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.Pinned(b));
        model.AddSupport(new Support(m, new[] { false, true, false, false, false, false }));
        var cables = new[] { new CableElement(c1, l0, 0.01), new CableElement(c2, l0, 0.01) };
        var r = LargeDisplacementAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(m, Fz: -p)), steps: 4, cables: cables)[^1];
        var sag = Math.Sqrt(l0 * l0 - span * span / 4);
        var tension = p * l0 / (2 * sag);
        _out.WriteLine($"flecha {3.25 - r.Displacements[2].Uz:F4} (teoria {sag:F4}); T = {r.Members[1].Axial:F3} (teoria {tension:F3})");
        Near(-sag, -3.25 + r.Displacements[2].Uz, relative: 2e-3);
        Near(tension, r.Members[1].Axial, relative: 2e-3);
        Near(p / 2 + 0.01 * l0, r.Reactions[1].Fz, relative: 1e-6);
    }

    /// <summary>
    /// Fluência pelo módulo efetivo ajustado pela idade (Bažant, 1972). Estrutura homogênea: os deslocamentos crescem
    /// por (1 + φ) e os esforços não mudam. Barra biengastada com retração: N = E·A·|ε_cs|/(1 + χ·φ). Pilar misto
    /// (concreto com fluência e aço sem, em paralelo): a carga migra do concreto para o aço, com
    /// Δu = k_c'·(φ·u0 − ε_cs·L)/(k_s + k_c'), k_c' = k_c/(1 + χ·φ) (Ghali, Favre e Elbadry, Concrete Structures:
    /// Stresses and Deformations, 3ª ed., cap. 2 e 3, seção composta sob carga mantida).
    /// </summary>
    [Fact]
    public void Fluencia_e_retracao_pelo_modulo_efetivo_ajustado()
    {
        const double phi = 2.5, chi = 0.8, shrinkage = -3e-4;

        // (1) Pórtico homogêneo com carga distribuída e lateral.
        var frame = StructuralModel.Plane();
        var n = new[] { frame.AddPlaneNode(1, 0, 0), frame.AddPlaneNode(2, 0, 3), frame.AddPlaneNode(3, 5, 3), frame.AddPlaneNode(4, 5, 0) };
        var members = new[] { frame.AddMember(Frame(1, n[0], n[1])), frame.AddMember(Frame(2, n[1], n[2])), frame.AddMember(Frame(3, n[3], n[2])) };
        frame.AddSupport(Support.Fixed(n[0]));
        frame.AddSupport(Support.Pinned(n[3]));
        var lc = new LoadCase("g").Add(new MemberUniformLoad(members[1], LoadDirection.GlobalZ, -20)).Add(new NodalLoad(n[1], Fx: 15));
        var all = members.ToDictionary(m => m, _ => new CreepProperties(phi));
        var creep = CreepAnalysis.Run(frame, lc, all, chi);
        Near((1 + phi) * creep.Initial.Displacement(2).Ux, creep.Displacement(2).Ux, relative: 1e-9);
        Near((1 + phi) * creep.Initial.Displacement(3).Ry, creep.Displacement(3).Ry, relative: 1e-9);
        Near(creep.Initial.InternalForcesAt(2, 2.5).My, creep.InternalForcesAt(2, 2.5).My, relative: 1e-9);
        Near(creep.Initial.InternalForcesAt(1, 0).My, creep.InternalForcesAt(1, 0).My, relative: 1e-9);
        Near(creep.Initial.Reaction(4).Fz, creep.Reaction(4).Fz, relative: 1e-9);

        // (2) Barra biengastada com retração.
        var bar = StructuralModel.Plane();
        var b1 = bar.AddPlaneNode(1, 0, 0);
        var b2 = bar.AddPlaneNode(2, 4, 0);
        var tie = bar.AddMember(Frame(1, b1, b2));
        bar.AddSupport(Support.Fixed(b1));
        bar.AddSupport(Support.Fixed(b2));
        var restrained = CreepAnalysis.Run(bar, new LoadCase("nada"), new Dictionary<Member, CreepProperties> { [tie] = new(phi, shrinkage) }, chi);
        Near(EA * -shrinkage / (1 + chi * phi), restrained.InternalForcesAt(1, 2).N, relative: 1e-9);

        // (3) Pilar misto: concreto e aço em paralelo entre os mesmos nós.
        const double height = 3, p = 2000;
        var concrete = new Material("concreto", 30e6);
        var steel = new Material("aço", 200e6);
        var column = StructuralModel.Plane();
        var c1 = column.AddPlaneNode(1, 0, 0);
        var c2 = column.AddPlaneNode(2, 0, height);
        var cc = column.AddMember(new Member(1, c1, c2, Section.Plane("concreto", 0.16, 1e-3), concrete, MemberBehavior.Truss));
        column.AddMember(new Member(2, c1, c2, Section.Plane("aço", 8e-3, 1e-5), steel, MemberBehavior.Truss));
        column.AddSupport(Support.Pinned(c1));
        column.AddSupport(new Support(c2, new[] { true, false, false, false, false, false }));
        var mixed = CreepAnalysis.Run(
            column, new LoadCase("P").Add(new NodalLoad(c2, Fz: -p)), new Dictionary<Member, CreepProperties> { [cc] = new(phi, shrinkage) }, chi);
        double kc = 30e6 * 0.16 / height, ks = 200e6 * 8e-3 / height, kca = kc / (1 + chi * phi);
        var u0 = -p / (kc + ks);
        var du = kca * (phi * u0 + shrinkage * height) / (ks + kca);
        _out.WriteLine($"u0 = {u0:E4}; Δu = {du:E4}; N aço: {ks * u0:F1} → {ks * (u0 + du):F1}; N concreto: {kc * u0:F1} → {-p - ks * (u0 + du):F1}");
        Near(u0, mixed.Initial.Displacement(2).Uz, relative: 1e-10);
        Near(u0 + du, mixed.Displacement(2).Uz, relative: 1e-9);
        Near(ks * (u0 + du), mixed.InternalForcesAt(2, 1).N, relative: 1e-9);
        Near(-p - ks * (u0 + du), mixed.InternalForcesAt(1, 1).N, relative: 1e-9);
        Near(p, mixed.Reaction(1).Fz, relative: 1e-9);
    }

    /// <summary>
    /// Grandes deslocamentos com peso próprio: corrente de barras muito flexíveis presa nas duas pontas, partindo de
    /// uma parábola, acomoda-se na catenária de mesmo comprimento — flecha f = c·(cosh(h/2c) − 1), com 2c·senh(h/2c) = S, e tração horizontal
    /// H = w·c (Irvine, Cable Structures, MIT Press, 1981, cap. 1, catenária inextensível).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_peso_proprio_corrente_vira_catenaria()
    {
        const double span = 10, initialSag = 3, weight = 0.5; // peso por comprimento
        const int n = 48;
        var material = new Material("corrente", 2e8, weight / 1e-3);
        var section = Section.Plane("fio", 1e-3, 1e-10);
        var model = StructuralModel.Plane();
        var nodes = new Node[n + 1];
        for (var i = 0; i <= n; i++)
        {
            var t = (double)i / n;
            nodes[i] = model.AddPlaneNode(i + 1, span * t, -initialSag * 4 * t * (1 - t));
        }

        var length = 0.0;
        for (var i = 0; i < n; i++)
        {
            length += model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], section, material)).Length;
        }

        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.Pinned(nodes[n]));
        var steps = LargeDisplacementAnalysis.Run(model, new LoadCase("g", includeSelfWeight: true), steps: 20, maxIterations: 300);
        var last = steps[^1];

        // 2c·senh(h/2c) = S por bisseção.
        double lo = 0.5, hi = 100;
        for (var it = 0; it < 200; it++)
        {
            var c = 0.5 * (lo + hi);
            if (2 * c * Math.Sinh(span / (2 * c)) > length)
            {
                lo = c;
            }
            else
            {
                hi = c;
            }
        }

        var catenary = 0.5 * (lo + hi);
        var sag = catenary * (Math.Cosh(span / (2 * catenary)) - 1);
        Near(-sag, nodes[n / 2].Z + last.Displacements[n / 2 + 1].Uz, relative: 2e-3);
        Near(weight * catenary, Math.Abs(last.Reactions[1].Fx), relative: 2e-3);
        Near(weight * length, last.Reactions[1].Fz + last.Reactions[n + 1].Fz, relative: 1e-6);
    }

    /// <summary>
    /// Variação uniforme de temperatura em grandes deslocamentos: treliça de duas barras (von Mises) aquecida sobe
    /// sem esforço até a altura √(L0²·(1 + α·ΔT)² − a²); com o topo impedido, a normal é −E·A·α·ΔT nas barras
    /// deitadas (dilatação impedida; Timoshenko e Gere, Mecânica dos Sólidos, vol. 1, tensões térmicas).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_variacao_de_temperatura()
    {
        const double a = 4, h = 0.5, alpha = 1.2e-5, dt = 400;
        var material = new Material("aço", E, 0, 0, alpha);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, -a, 0);
        var n2 = model.AddPlaneNode(2, 0, h);
        var n3 = model.AddPlaneNode(3, a, 0);
        var b1 = model.AddMember(new Member(1, n1, n2, PlaneSection, material, MemberBehavior.Truss));
        var b2 = model.AddMember(new Member(2, n2, n3, PlaneSection, material, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        var lc = new LoadCase("ΔT").Add(new MemberTemperatureLoad(b1, dt)).Add(new MemberTemperatureLoad(b2, dt));
        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 4)[^1];
        var l0 = Math.Sqrt(a * a + h * h);
        Near(Math.Sqrt(Math.Pow(l0 * (1 + alpha * dt), 2) - a * a) - h, last.Displacements[2].Uz, relative: 1e-8);
        Near(0, last.Members[1].Axial, absolute: 1e-5);

        var flat = StructuralModel.Plane();
        var f1 = flat.AddPlaneNode(1, 0, 0);
        var f2 = flat.AddPlaneNode(2, a, 0);
        var bar = flat.AddMember(new Member(1, f1, f2, PlaneSection, material));
        flat.AddSupport(Support.Fixed(f1));
        flat.AddSupport(Support.Fixed(f2));
        var held = LargeDisplacementAnalysis.Run(flat, new LoadCase("ΔT").Add(new MemberTemperatureLoad(bar, dt)), steps: 2)[^1];
        Near(-EA * alpha * dt, held.Members[1].Axial, relative: 1e-9);
    }

    /// <summary>
    /// Apoio inclinado em grandes deslocamentos: barra de treliça horizontal com a ponta num apoio que desliza numa
    /// reta a φ da barra, puxada por F ao longo da reta. Com s o deslizamento, l(s) = √((L + s·cos φ)² + (s·sen φ)²),
    /// N = E·A·(l − L)/L e o equilíbrio na direção livre dá F = N·(L·cos φ + s)/l; a reação normal à reta é
    /// N·L·sen φ/l (equilíbrio do nó na posição deformada; solução fechada).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_apoio_inclinado()
    {
        const double length = 3, phi = 0.6, slide = 0.4, ea = 5000;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        model.AddMember(new Member(1, n1, n2, Section.Plane("s", 1, 1), new Material("m", ea), MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(new Support(n2, new[] { false, false, true, false, false, false }) { Axes = Support.AxesInclinedInPlaneXZ(phi) });
        var l = Math.Sqrt(Math.Pow(length + slide * Math.Cos(phi), 2) + Math.Pow(slide * Math.Sin(phi), 2));
        var axial = ea * (l - length) / length;
        var force = axial * (length * Math.Cos(phi) + slide) / l;
        var lc = new LoadCase("F").Add(new NodalLoad(n2, Fx: force * Math.Cos(phi), Fz: force * Math.Sin(phi)));
        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 5)[^1];
        Near(slide * Math.Cos(phi), last.Displacements[2].Ux, relative: 1e-8);
        Near(slide * Math.Sin(phi), last.Displacements[2].Uz, relative: 1e-8);
        Near(axial, last.Members[1].Axial, relative: 1e-8);
        Near(axial * length * Math.Sin(phi) / l, Math.Abs(last.Reactions[2].Fz), relative: 1e-8);
        Near(0, last.Reactions[2].Fx, absolute: 1e-9);
    }

    /// <summary>
    /// Corpo rígido e diafragma em grandes deslocamentos, com rotação finita: braço rígido de comprimento r preso a um
    /// nó com mola de giro k e força P de direção fixa na ponta. O equilíbrio na posição girada é k·θ = P·r·cos θ, e
    /// a ponta fica em r·(cos θ − 1) e r·sen θ (barra rígida com mola de rotação; Timoshenko e Gere, Theory of
    /// Elastic Stability, 2ª ed., cap. 2, sistemas de barras rígidas com molas).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_corpo_rigido_e_diafragma()
    {
        const double r = 2, k = 300, p = 200;
        var theta = 0.0;
        for (var it = 0; it < 200; it++)
        {
            theta = p * r * Math.Cos(theta) / k * 0.5 + 0.5 * theta;
        }

        // Plano XZ: corpo rígido, força para baixo.
        var plane = StructuralModel.Plane();
        var m = plane.AddPlaneNode(1, 0, 0);
        var s = plane.AddPlaneNode(2, r, 0);
        var d1 = plane.AddPlaneNode(3, 0, 5);
        var d2 = plane.AddPlaneNode(4, 1, 5);
        plane.AddMember(Truss(1, d1, d2));
        plane.AddSupport(Support.Pinned(d1));
        plane.AddSupport(Support.Pinned(d2));
        plane.AddSupport(new Support(m, new[] { true, true, true, false, false, false }, new[] { 0, 0, 0, 0, k, 0.0 }));
        plane.AddRigidBody("braço", m, s);
        var last = LargeDisplacementAnalysis.Run(plane, new LoadCase("P").Add(new NodalLoad(s, Fz: -p)), steps: 10)[^1];
        Near(theta, last.Displacements[1].Ry, relative: 1e-8);
        Near(r * (Math.Cos(theta) - 1), last.Displacements[2].Ux, relative: 1e-8);
        Near(-r * Math.Sin(theta), last.Displacements[2].Uz, relative: 1e-8);
        Near(p, last.Reactions[1].Fz, relative: 1e-9);

        // Comprimento de arco com corpo rígido: cada ponto da curva satisfaz λ·P·r·cos θ = k·θ.
        var arc = LargeDisplacementAnalysis.RunArcLength(plane, new LoadCase("P").Add(new NodalLoad(s, Fz: -p)), new ArcLengthOptions { MaxSteps = 8 });
        foreach (var point in arc.Skip(2))
        {
            var angle = point.Displacements[1].Ry;
            Near(k * angle, point.LoadFactor * p * r * Math.Cos(angle), relative: 1e-7);
        }

        // Espaço: diafragma no plano XY, força em Y.
        var space = new StructuralModel();
        var sm = space.AddNode(1, 0, 0, 0);
        var ss = space.AddNode(2, r, 0, 0);
        var e1 = space.AddNode(3, 0, 0, 5);
        var e2 = space.AddNode(4, 1, 0, 5);
        space.AddMember(Truss(1, e1, e2));
        space.AddSupport(Support.Pinned(e1));
        space.AddSupport(Support.Pinned(e2));
        space.AddSupport(new Support(sm, new[] { true, true, true, false, false, false }, new[] { 0, 0, 0, 0, 0, k }));
        space.AddSupport(new Support(ss, new[] { false, false, true, false, false, false }));
        space.AddDiaphragm("piso", sm, ss);
        var lastSpace = LargeDisplacementAnalysis.Run(space, new LoadCase("P").Add(new NodalLoad(ss, Fy: p)), steps: 10)[^1];
        Near(theta, lastSpace.Displacements[1].Rz, relative: 1e-8);
        Near(r * (Math.Cos(theta) - 1), lastSpace.Displacements[2].Ux, relative: 1e-8);
        Near(r * Math.Sin(theta), lastSpace.Displacements[2].Uy, relative: 1e-8);
    }

    /// <summary>
    /// Comprimento de arco com carga distribuída na barra: cada ponto da curva tem de ser um estado de equilíbrio,
    /// igual ao da análise por passos de carga com a mesma carga multiplicada pelo fator do ponto (as duas usam as
    /// cargas nodais equivalentes da geometria inicial). Balanço com carga uniforme, w·L³/(E·I) = 6.
    /// </summary>
    [Fact]
    public void Comprimento_de_arco_com_carga_distribuida_na_barra()
    {
        const double length = 3;
        const int n = 12;
        var w = 6 * EI / Math.Pow(length, 3);
        StructuralModel Build(out List<Member> members)
        {
            var model = StructuralModel.Plane();
            members = new List<Member>();
            var previous = model.AddPlaneNode(1, 0, 0);
            model.AddSupport(Support.Fixed(previous));
            for (var i = 1; i <= n; i++)
            {
                var node = model.AddPlaneNode(i + 1, length * i / n, 0);
                members.Add(model.AddMember(Frame(i, previous, node)));
                previous = node;
            }

            return model;
        }

        var arcModel = Build(out var arcMembers);
        var lc = new LoadCase("w");
        foreach (var m in arcMembers)
        {
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w));
        }

        var arc = LargeDisplacementAnalysis.RunArcLength(arcModel, lc, new ArcLengthOptions { MaxSteps = 12 });
        var point = arc.Last(st => st.LoadFactor > 0.3);
        var stepModel = Build(out var stepMembers);
        var scaled = new LoadCase("w");
        foreach (var m in stepMembers)
        {
            scaled.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, -w * point.LoadFactor));
        }

        var byStep = LargeDisplacementAnalysis.Run(stepModel, scaled, steps: 8)[^1];
        Near(byStep.Displacements[n + 1].Uz, point.Displacements[n + 1].Uz, relative: 1e-6);
        Near(byStep.Displacements[n + 1].Ux, point.Displacements[n + 1].Ux, relative: 1e-6);
        // Grande deslocamento de fato: a ponta encurta a projeção horizontal.
        Assert.True(point.Displacements[n + 1].Ux < -0.01 * length);
    }

    /// <summary>
    /// Cabo vertical com peso próprio e carga na ponta: alongamento P·L/(E·A) + w·L²/(2·E·A) e reação P + w·L (barra
    /// pendurada sob o peso próprio; Timoshenko e Gere, Mecânica dos Sólidos, vol. 1, cap. 1). Com uma força
    /// horizontal H na ponta, a inclinação à altura s é H/(P + w·s) e o desvio é (H/w)·ln(1 + w·L/P) (equilíbrio do
    /// fio pesado; Irvine, Cable Structures, 1981, cap. 1); com H maior o cabo sai do prumo e passa à catenária geral.
    /// </summary>
    [Fact]
    public void Cabo_vertical_com_peso_proprio()
    {
        const double length = 20, w = 0.08, p = 30, h = 0.002;
        var model = new StructuralModel();
        var top = model.AddNode(1, 0, 0, length);
        var bottom = model.AddNode(2, 0, 0, 0);
        var bar = model.AddMember(Truss(1, top, bottom));
        model.AddSupport(Support.Pinned(top));
        var cables = new[] { new CableElement(bar, length, w) };
        var plumb = LargeDisplacementAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(bottom, Fz: -p)), steps: 2, cables: cables)[^1];
        Near(-(p * length / EA + w * length * length / (2 * EA)), plumb.Displacements[2].Uz, relative: 1e-9);
        Near(p + w * length, plumb.Reactions[1].Fz, relative: 1e-9);
        Near(p + w * length, plumb.Members[1].Axial, relative: 1e-9);
        var lc = new LoadCase("P").Add(new NodalLoad(bottom, Fx: h, Fz: -p));
        var last = LargeDisplacementAnalysis.Run(model, lc, steps: 2, cables: cables)[^1];
        Near(h / w * Math.Log(1 + w * length / p), last.Displacements[2].Ux, relative: 1e-6);

        const double strong = 2.4;
        var inclined = LargeDisplacementAnalysis.Run(
            model, new LoadCase("H").Add(new NodalLoad(bottom, Fx: strong, Fz: -p)), steps: 4, cables: cables)[^1];
        Assert.True(inclined.Displacements[2].Ux > 0.05 * length);
        Near(strong / w * Math.Log(1 + w * length / p), inclined.Displacements[2].Ux, relative: 0.01);
        Near(-strong, inclined.Reactions[1].Fx, relative: 1e-8);
        Near(p + w * length, inclined.Reactions[1].Fz, relative: 1e-8);
    }

    /// <summary>
    /// Grandes deslocamentos com ligação semirrígida, rótula e gradiente de temperatura: com ações pequenas o
    /// resultado tem de ser o da análise linear (pórtico plano e espacial). Com ação grande, barra muito rígida
    /// presa por ligação de rigidez c e força P de direção fixa na ponta: c·θ = P·L·cos θ (barra rígida com mola
    /// de rotação; Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., cap. 2).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_ligacao_semirrigida_rotula_e_gradiente()
    {
        var material = new Material("aço", E, 0, G, 1.2e-5);

        // Pórtico plano: pilar, viga com ligação semirrígida no pilar e rótula na outra ponta.
        var plane = StructuralModel.Plane();
        var p1 = plane.AddPlaneNode(1, 0, 0);
        var p2 = plane.AddPlaneNode(2, 0, 3);
        var p3 = plane.AddPlaneNode(3, 4, 3);
        var p4 = plane.AddPlaneNode(4, 4, 0);
        plane.AddMember(new Member(1, p1, p2, PlaneSection, material));
        var beam = plane.AddMember(new Member(2, p2, p3, PlaneSection, material)
        {
            ConnectionAtStart = new EndConnection(My: 3000), ConnectionAtEnd = EndConnection.Pinned,
        });
        plane.AddMember(new Member(3, p4, p3, PlaneSection, material));
        plane.AddSupport(Support.Fixed(p1));
        plane.AddSupport(Support.Fixed(p4));
        var small = new LoadCase("pequeno")
            .Add(new NodalLoad(p2, Fx: 1e-3))
            .Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -2e-3))
            .Add(new MemberTemperatureLoad(beam, 0, GradientZ: 1e-3))
            .Add(new MemberTemperatureLoad(plane.Members.First(), 1e-3, GradientZ: -2e-3));
        var linear = LinearStaticAnalysis.Run(plane, small);
        var large = LargeDisplacementAnalysis.Run(plane, small, steps: 1)[^1];
        foreach (var id in new[] { 2, 3 })
        {
            Near(linear.Displacement(id).Ux, large.Displacements[id].Ux, relative: 1e-5);
            Near(linear.Displacement(id).Uz, large.Displacements[id].Uz, relative: 1e-5);
            Near(linear.Displacement(id).Ry, large.Displacements[id].Ry, relative: 1e-5);
        }

        Near(linear.Reaction(1).My, large.Reactions[1].My, relative: 1e-5);

        // Pórtico espacial: mesma conferência, com gradiente nos dois eixos e ligação semirrígida nos dois planos.
        var space = new StructuralModel();
        var s1 = space.AddNode(1, 0, 0, 0);
        var s2 = space.AddNode(2, 0, 0, 3);
        var s3 = space.AddNode(3, 4, 0, 3);
        var s4 = space.AddNode(4, 4, 2, 3);
        space.AddMember(new Member(1, s1, s2, SpaceSection, material));
        var girder = space.AddMember(new Member(2, s2, s3, SpaceSection, material)
        {
            ConnectionAtStart = new EndConnection(My: 2000, Mz: 900), ConnectionAtEnd = new EndConnection(Mx: 500),
        });
        var arm = space.AddMember(new Member(3, s3, s4, SpaceSection, material) { ConnectionAtEnd = EndConnection.Pinned });
        space.AddSupport(Support.Fixed(s1));
        space.AddSupport(Support.Pinned(s4));
        var smallSpace = new LoadCase("pequeno")
            .Add(new NodalLoad(s3, Fy: 1e-3, Fz: -2e-3))
            .Add(new MemberTemperatureLoad(girder, 0, GradientY: 1.5e-3, GradientZ: -1e-3))
            .Add(new MemberTemperatureLoad(arm, 5e-4, GradientY: -1e-3, GradientZ: 2e-3));
        var linearSpace = LinearStaticAnalysis.Run(space, smallSpace);
        var largeSpace = LargeDisplacementAnalysis.Run(space, smallSpace, steps: 1)[^1];
        foreach (var id in new[] { 2, 3 })
        {
            var a = linearSpace.Displacement(id);
            var b = largeSpace.Displacements[id];
            var scale = new[] { a.Ux, a.Uy, a.Uz }.Max(Math.Abs);
            Near(a.Ux, b.Ux, relative: 1e-4, absolute: 1e-5 * scale);
            Near(a.Uy, b.Uy, relative: 1e-4, absolute: 1e-5 * scale);
            Near(a.Uz, b.Uz, relative: 1e-4, absolute: 1e-5 * scale);
            Near(a.Rx, b.Rx, relative: 1e-4, absolute: 1e-5 * scale);
            Near(a.Ry, b.Ry, relative: 1e-4, absolute: 1e-5 * scale);
        }

        // Rotação finita: barra quase rígida com ligação semirrígida no engaste.
        const double length = 2, spring = 300, load = 200;
        var theta = 0.0;
        for (var it = 0; it < 200; it++)
        {
            theta = 0.5 * theta + 0.5 * load * length * Math.Cos(theta) / spring;
        }

        var rigid = StructuralModel.Plane();
        var r1 = rigid.AddPlaneNode(1, 0, 0);
        var r2 = rigid.AddPlaneNode(2, length, 0);
        rigid.AddMember(new Member(1, r1, r2, Section.Plane("rígida", 1, 1), new Material("rígido", 1e12))
        {
            ConnectionAtStart = new EndConnection(My: spring),
        });
        rigid.AddSupport(Support.Fixed(r1));
        var turned = LargeDisplacementAnalysis.Run(rigid, new LoadCase("P").Add(new NodalLoad(r2, Fz: -load)), steps: 10)[^1];
        Near(length * (Math.Cos(theta) - 1), turned.Displacements[2].Ux, relative: 1e-6);
        Near(-length * Math.Sin(theta), turned.Displacements[2].Uz, relative: 1e-6);
    }

    /// <summary>
    /// Grandes deslocamentos com base elástica e com barras de um só sentido. Viga sobre base de Winkler com carga
    /// pequena: igual à análise linear, a menos da concentração das molas nos nós (48 barras). Base que só reage
    /// para baixo com carga para cima: igual à viga sem base. Nó entre dois tirantes que só resistem à tração,
    /// puxado para um lado: só o tirante esticado trabalha, u = F·L/(E·A) (o dobro do caso com as duas barras).
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_base_elastica_e_barras_de_um_so_sentido()
    {
        const double length = 6, kz = 5000;
        const int n = 48;
        (StructuralModel Model, Node Middle) Beam(ElasticFoundation? foundation)
        {
            var model = StructuralModel.Plane();
            var previous = model.AddPlaneNode(1, 0, 0);
            model.AddSupport(Support.Pinned(previous));
            for (var i = 1; i <= n; i++)
            {
                var node = model.AddPlaneNode(i + 1, length * i / n, 0);
                model.AddMember(new Member(i, previous, node, PlaneSection, Steel) { Foundation = foundation });
                previous = node;
            }

            model.AddSupport(Support.RollerZ(previous));
            return (model, model.GetNode(n / 2 + 1));
        }

        var (onBase, middle) = Beam(new ElasticFoundation(Kz: kz));
        var down = new LoadCase("P").Add(new NodalLoad(middle, Fz: -1e-2));
        Near(
            LinearStaticAnalysis.Run(onBase, down).Displacement(middle.Id).Uz,
            LargeDisplacementAnalysis.Run(onBase, down, steps: 1)[^1].Displacements[middle.Id].Uz,
            relative: 2e-3);

        var (oneSided, middleOne) = Beam(new ElasticFoundation(Kz: kz) { Contact = FoundationContact.BelowOnly });
        var (bare, middleBare) = Beam(null);
        Near(
            LargeDisplacementAnalysis.Run(bare, new LoadCase("P").Add(new NodalLoad(middleBare, Fz: 5)), steps: 2)[^1].Displacements[middleBare.Id].Uz,
            LargeDisplacementAnalysis.Run(oneSided, new LoadCase("P").Add(new NodalLoad(middleOne, Fz: 5)), steps: 2)[^1].Displacements[middleOne.Id].Uz,
            relative: 1e-9);
        Near(
            LargeDisplacementAnalysis.Run(onBase, new LoadCase("P").Add(new NodalLoad(middle, Fz: -5)), steps: 2)[^1].Displacements[middle.Id].Uz,
            LargeDisplacementAnalysis.Run(oneSided, new LoadCase("P").Add(new NodalLoad(middleOne, Fz: -5)), steps: 2)[^1].Displacements[middleOne.Id].Uz,
            relative: 1e-9);

        const double span = 3, force = 50;
        var ties = StructuralModel.Plane();
        var t1 = ties.AddPlaneNode(1, 0, 0);
        var t2 = ties.AddPlaneNode(2, span, 0);
        var t3 = ties.AddPlaneNode(3, 2 * span, 0);
        ties.AddMember(new Member(1, t1, t2, PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        ties.AddMember(new Member(2, t2, t3, PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        ties.AddSupport(Support.Pinned(t1));
        ties.AddSupport(Support.Pinned(t3));
        ties.AddSupport(Support.RollerZ(t2));
        var pulled = LargeDisplacementAnalysis.Run(ties, new LoadCase("F").Add(new NodalLoad(t2, Fx: force)), steps: 2)[^1];
        Near(force * span / EA, pulled.Displacements[2].Ux, relative: 1e-8);
        Near(force, pulled.Members[1].Axial, relative: 1e-8);
        Near(0, pulled.Members[2].Axial, absolute: 1e-12);
    }

    /// <summary>
    /// Comprimento de arco com temperatura e com deslocamento imposto, que crescem com o fator de carga. Treliça de
    /// duas barras aquecida: em cada ponto da curva o topo está em √(L0²·(1 + α·λ·ΔT)² − a²), sem esforço. Balanço com
    /// a ponta levada por deslocamento imposto: cada ponto é o equilíbrio da análise por passos com o mesmo
    /// deslocamento.
    /// </summary>
    [Fact]
    public void Comprimento_de_arco_com_temperatura_e_com_deslocamento_imposto()
    {
        const double a = 4, h = 0.5, alpha = 1.2e-5, dt = 400;
        var material = new Material("aço", E, 0, 0, alpha);
        var truss = StructuralModel.Plane();
        var n1 = truss.AddPlaneNode(1, -a, 0);
        var n2 = truss.AddPlaneNode(2, 0, h);
        var n3 = truss.AddPlaneNode(3, a, 0);
        var b1 = truss.AddMember(new Member(1, n1, n2, PlaneSection, material, MemberBehavior.Truss));
        var b2 = truss.AddMember(new Member(2, n2, n3, PlaneSection, material, MemberBehavior.Truss));
        truss.AddSupport(Support.Pinned(n1));
        truss.AddSupport(Support.Pinned(n3));
        var heat = new LoadCase("ΔT").Add(new MemberTemperatureLoad(b1, dt)).Add(new MemberTemperatureLoad(b2, dt));
        var heated = LargeDisplacementAnalysis.RunArcLength(truss, heat, new ArcLengthOptions { MaxSteps = 12 });
        var l0 = Math.Sqrt(a * a + h * h);
        Assert.True(heated[^1].LoadFactor >= 1);
        foreach (var point in heated)
        {
            Near(Math.Sqrt(Math.Pow(l0 * (1 + alpha * point.LoadFactor * dt), 2) - a * a) - h, point.Displacements[2].Uz, relative: 1e-7);
            Near(0, point.Members[1].Axial, absolute: 1e-4);
        }

        const double length = 3, imposed = -1.2;
        const int n = 10;
        StructuralModel Cantilever(out Node tip)
        {
            var model = StructuralModel.Plane();
            var previous = model.AddPlaneNode(1, 0, 0);
            model.AddSupport(Support.Fixed(previous));
            for (var i = 1; i <= n; i++)
            {
                var node = model.AddPlaneNode(i + 1, length * i / n, 0);
                model.AddMember(Frame(i, previous, node));
                previous = node;
            }

            model.AddSupport(new Support(previous, new[] { false, false, true, false, false, false }));
            tip = previous;
            return model;
        }

        var arcModel = Cantilever(out var arcTip);
        var arc = LargeDisplacementAnalysis.RunArcLength(
            arcModel, new LoadCase("δ").Add(new SupportDisplacement(arcTip, Uz: imposed)), new ArcLengthOptions { MaxSteps = 10 });
        var chosen = arc.Last(st => st.LoadFactor > 0.4);
        Near(chosen.LoadFactor * imposed, chosen.Displacements[n + 1].Uz, relative: 1e-12);
        var stepModel = Cantilever(out var stepTip);
        var byStep = LargeDisplacementAnalysis.Run(
            stepModel, new LoadCase("δ").Add(new SupportDisplacement(stepTip, Uz: chosen.LoadFactor * imposed)), steps: 8)[^1];
        Near(byStep.Displacements[n + 1].Ux, chosen.Displacements[n + 1].Ux, relative: 1e-6);
        Near(byStep.Reactions[n + 1].Fz, chosen.Reactions[n + 1].Fz, relative: 1e-6);
        Assert.True(chosen.Displacements[n + 1].Ux < -0.01 * length);
    }

    /// <summary>
    /// Grandes deslocamentos com barra de seção variável e com liberação de cortante na extremidade: com ações
    /// pequenas o resultado é o da análise linear. Com rotação finita, barra de seção variável com as duas pontas
    /// girando o mesmo ângulo θ (corpo rígido) não tem esforço: balanço muito rígido preso por mola de giro,
    /// c·θ = P·L·cos θ.
    /// </summary>
    [Fact]
    public void Grandes_deslocamentos_com_secao_variavel_e_liberacao_de_cortante()
    {
        var material = new Material("aço", E, 0, G);
        var slim = Section.Plane("ponta", A / 2, I / 8);
        var model = StructuralModel.Plane();
        var p1 = model.AddPlaneNode(1, 0, 0);
        var p2 = model.AddPlaneNode(2, 0, 3);
        var p3 = model.AddPlaneNode(3, 4, 3);
        var p4 = model.AddPlaneNode(4, 4, 0);
        model.AddMember(new Member(1, p1, p2, PlaneSection, material) { SectionAtEnd = slim });
        model.AddMember(new Member(2, p2, p3, PlaneSection, material) { SectionAtEnd = slim, ConnectionAtEnd = new EndConnection(Fz: 0) });
        model.AddMember(new Member(3, p4, p3, PlaneSection, material));
        model.AddSupport(Support.Fixed(p1));
        model.AddSupport(Support.Fixed(p4));
        var small = new LoadCase("pequeno").Add(new NodalLoad(p2, Fx: 1e-3, Fz: -2e-3)).Add(new NodalLoad(p3, Fx: 5e-4));
        var linear = LinearStaticAnalysis.Run(model, small);
        var large = LargeDisplacementAnalysis.Run(model, small, steps: 1)[^1];
        foreach (var id in new[] { 2, 3 })
        {
            Near(linear.Displacement(id).Ux, large.Displacements[id].Ux, relative: 1e-5);
            Near(linear.Displacement(id).Uz, large.Displacements[id].Uz, relative: 1e-5);
            Near(linear.Displacement(id).Ry, large.Displacements[id].Ry, relative: 1e-5);
        }

        Near(linear.Reaction(1).My, large.Reactions[1].My, relative: 1e-5);
        Near(linear.Reaction(4).Fx, large.Reactions[4].Fx, relative: 1e-5);

        const double length = 2, spring = 300, load = 200;
        var theta = 0.0;
        for (var it = 0; it < 200; it++)
        {
            theta = 0.5 * theta + 0.5 * load * length * Math.Cos(theta) / spring;
        }

        var rigid = StructuralModel.Plane();
        var r1 = rigid.AddPlaneNode(1, 0, 0);
        var r2 = rigid.AddPlaneNode(2, length, 0);
        var stiff = new Material("rígido", 1e12);
        rigid.AddMember(new Member(1, r1, r2, Section.Plane("grossa", 1, 1), stiff) { SectionAtEnd = Section.Plane("fina", 0.5, 0.2) });
        rigid.AddSupport(new Support(r1, new[] { true, true, true, false, false, false }, new[] { 0, 0, 0, 0, spring, 0.0 }));
        var turned = LargeDisplacementAnalysis.Run(rigid, new LoadCase("P").Add(new NodalLoad(r2, Fz: -load)), steps: 10)[^1];
        Near(length * (Math.Cos(theta) - 1), turned.Displacements[2].Ux, relative: 1e-6);
        Near(-length * Math.Sin(theta), turned.Displacements[2].Uz, relative: 1e-6);
    }

    /// <summary>
    /// Deslocamentos ao longo da barra (linha elástica). (1) Viga biapoiada com carga uniforme: 5qL⁴/384EI no meio e
    /// q·x·(L³ − 2Lx² + x³)/24EI a L/4. (2) Balanço com força na ponta e área de cortante: no meio,
    /// P·a²·(3L − a)/(6EI) + P·a/(G·As) com a = L/2, nos dois planos de flexão do pórtico espacial. (3) Barra com
    /// rótula na ponta (viga apoiada-engastada com carga uniforme): q·x·(L³ − 3Lx² + 2x³)/(48EI) (Gere, Mecânica dos
    /// Materiais, cap. 9 e apêndice G, citado de memória).
    /// </summary>
    [Fact]
    public void Deslocamentos_ao_longo_da_barra()
    {
        const double length = 6, q = 10, e = 200e6, inertia = 8e-5;
        var mat = new Material("aço", e, 0, 77e6);

        var simple = StructuralModel.Plane();
        var a = simple.AddPlaneNode(1, 0, 0);
        var b = simple.AddPlaneNode(2, length, 0);
        var beam = simple.AddMember(new Member(1, a, b, Section.Plane("viga", 0.01, inertia), mat));
        simple.AddSupport(Support.Pinned(a));
        simple.AddSupport(Support.RollerZ(b));
        var r = LinearStaticAnalysis.Run(simple, new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)));
        double Simple(double x) => -q * x * (Math.Pow(length, 3) - 2 * length * x * x + x * x * x) / (24 * e * inertia);
        Near(-5 * q * Math.Pow(length, 4) / (384 * e * inertia), r.DeflectionAt(1, length / 2).Uz, relative: 1e-7);
        Near(Simple(length / 4), r.DeflectionAt(1, length / 4).Uz, relative: 1e-7);
        Near(0, r.DeflectionAt(1, length).Uz, absolute: 1e-14);

        // (2) Balanço espacial, força inclinada na ponta, com área de cortante nos dois planos.
        const double p = 3, shearArea = 4e-4;
        var space = new StructuralModel();
        var c = space.AddNode(1, 0, 0, 0);
        var d = space.AddNode(2, length, 0, 0);
        var sec = new Section("perfil", 0.01, inertia, inertia / 2, 1e-5, shearArea, shearArea);
        space.AddMember(new Member(1, c, d, sec, mat));
        space.AddSupport(Support.Fixed(c));
        var rs = LinearStaticAnalysis.Run(space, new LoadCase("P").Add(new NodalLoad(d, Fy: p, Fz: -p)));
        double Tip(double force, double i, double at) => force * at * at * (3 * length - at) / (6 * e * i) + force * at / (77e6 * shearArea);
        var middle = rs.DeflectionAt(1, length / 2);
        _out.WriteLine($"balanço: meio Uy = {middle.Uy:E6} ({Tip(p, inertia / 2, length / 2):E6}); Uz = {middle.Uz:E6} ({Tip(-p, inertia, length / 2):E6})");
        Near(Tip(p, inertia / 2, length / 2), middle.Uy, relative: 1e-7);
        Near(Tip(-p, inertia, length / 2), middle.Uz, relative: 1e-7);

        // (3) Rótula na ponta inicial: apoiada-engastada.
        var propped = StructuralModel.Plane();
        var f = propped.AddPlaneNode(1, 0, 0);
        var g = propped.AddPlaneNode(2, length, 0);
        var hinged = propped.AddMember(new Member(1, f, g, Section.Plane("viga", 0.01, inertia), mat) { ConnectionAtStart = EndConnection.Pinned });
        propped.AddSupport(Support.Fixed(f));
        propped.AddSupport(Support.Fixed(g));
        var rp = LinearStaticAnalysis.Run(propped, new LoadCase("q").Add(new MemberUniformLoad(hinged, LoadDirection.GlobalZ, -q)));
        double Propped(double x) => -q * x * (Math.Pow(length, 3) - 3 * length * x * x + 2 * x * x * x) / (48 * e * inertia);
        Near(Propped(length / 3), rp.DeflectionAt(1, length / 3).Uz, relative: 1e-7);
    }

    /// <summary>
    /// Deslocamento ao longo da barra com trecho rígido (Martha, Métodos Básicos da Análise de Estruturas, seção 7.4:
    /// a barra infinitamente rígida só se move como corpo rígido). (1) Balanço engastado com trecho rígido de 0,5 m na
    /// ponta do engaste e força na ponta livre: a parte deformável é um balanço de comprimento L, com
    /// w(x) = P·x²·(3L − x)/(6EI). (2) Viga biapoiada nos nós, com trechos rígidos de 0,4 m nas duas pontas e carga
    /// uniforme só na parte deformável, comparada com o mesmo modelo em que os trechos rígidos são barras com EI 10⁶
    /// vezes maior (os nós giram, e a ponta da parte deformável sobe e desce com o giro). (3) Trecho rígido vertical
    /// (excentricidade de viga sob laje): o deslocamento horizontal da ponta inclui θ·e.
    /// </summary>
    [Fact]
    public void Deslocamentos_ao_longo_da_barra_com_trecho_rigido()
    {
        const double length = 4, e = 200e6, inertia = 8e-5, p = 5, q = 10;
        var mat = new Material("aço", e, 0, 77e6);
        var sec = Section.Plane("viga", 0.01, inertia);

        var cantilever = StructuralModel.Plane();
        var a = cantilever.AddPlaneNode(1, 0, 0);
        var b = cantilever.AddPlaneNode(2, 0.5 + length, 0);
        cantilever.AddMember(new Member(1, a, b, sec, mat) { OffsetAtStart = new Vector3(0.5, 0, 0) });
        cantilever.AddSupport(Support.Fixed(a));
        var rc = LinearStaticAnalysis.Run(cantilever, new LoadCase("P").Add(new NodalLoad(b, Fz: -p)));
        foreach (var x in new[] { 0.0, length / 3, length })
        {
            Near(-p * x * x * (3 * length - x) / (6 * e * inertia), rc.DeflectionAt(1, x).Uz, relative: 1e-7, absolute: 1e-15);
        }

        // (2) Biapoiada com trechos rígidos de 0,4 m: offsets × barras muito rígidas.
        const double arm = 0.4;
        var withOffsets = StructuralModel.Plane();
        var c = withOffsets.AddPlaneNode(1, 0, 0);
        var d = withOffsets.AddPlaneNode(2, length + 2 * arm, 0);
        var span = withOffsets.AddMember(new Member(1, c, d, sec, mat) { OffsetAtStart = new Vector3(arm, 0, 0), OffsetAtEnd = new Vector3(-arm, 0, 0) });
        withOffsets.AddSupport(Support.Pinned(c));
        withOffsets.AddSupport(Support.RollerZ(d));
        var ro = LinearStaticAnalysis.Run(withOffsets, new LoadCase("q").Add(new MemberUniformLoad(span, LoadDirection.GlobalZ, -q)));

        var withBars = StructuralModel.Plane();
        var n1 = withBars.AddPlaneNode(1, 0, 0);
        var n2 = withBars.AddPlaneNode(2, arm, 0);
        var n3 = withBars.AddPlaneNode(3, arm + length, 0);
        var n4 = withBars.AddPlaneNode(4, length + 2 * arm, 0);
        var stiff = Section.Plane("rígida", 0.01 * 1e6, inertia * 1e6);
        withBars.AddMember(new Member(1, n1, n2, stiff, mat));
        var middle = withBars.AddMember(new Member(2, n2, n3, sec, mat));
        withBars.AddMember(new Member(3, n3, n4, stiff, mat));
        withBars.AddSupport(Support.Pinned(n1));
        withBars.AddSupport(Support.RollerZ(n4));
        var rb = LinearStaticAnalysis.Run(withBars, new LoadCase("q").Add(new MemberUniformLoad(middle, LoadDirection.GlobalZ, -q)));
        foreach (var x in new[] { 0.0, length / 4, length / 2 })
        {
            var expected = rb.DeflectionAt(2, x);
            var got = ro.DeflectionAt(1, x);
            _out.WriteLine($"trechos rígidos, x = {x}: Uz = {got.Uz:E6} (barras rígidas {expected.Uz:E6}), Ux = {got.Ux:E6} ({expected.Ux:E6})");
            Near(expected.Uz, got.Uz, relative: 1e-5);
            Near(expected.Ux, got.Ux, relative: 1e-4, absolute: 1e-12);
        }

        // (3) Excentricidade vertical: viga engastada com trecho rígido vertical na ponta livre e força horizontal.
        const double ecc = 0.3, h = 2;
        var eccentric = StructuralModel.Plane();
        var f = eccentric.AddPlaneNode(1, 0, 0);
        var g = eccentric.AddPlaneNode(2, length, 0);
        eccentric.AddMember(new Member(1, f, g, sec, mat) { OffsetAtEnd = new Vector3(0, 0, -ecc) });
        eccentric.AddSupport(Support.Fixed(f));
        var re = LinearStaticAnalysis.Run(eccentric, new LoadCase("H").Add(new NodalLoad(g, Fx: h)));
        var tip = re.Displacement(g.Id);
        var end = re.DeflectionAt(1, re.InternalForcesAt(1, 0).X + eccentric.GetMember(1).Length);
        Near(tip.Ux + tip.Ry * -ecc, end.Ux, relative: 1e-9);
        Near(tip.Uz, end.Uz, relative: 1e-9, absolute: 1e-15);
    }

    /// <summary>
    /// Tolerância abaixo do arredondamento (estudo com o OpenSees, gap 4). Balanço de comprimento L = 1 com EI = 1 e
    /// EA = 10⁴ em 32 elementos, com momento na ponta M = 2π·EI/L: a curvatura M/EI é constante e a barra enrola num
    /// círculo de raio EI/M = L/(2π), com a ponta de volta ao engaste (solução fechada da flexão pura, válida para
    /// qualquer rotação). Com tolerância 10⁻¹² o resíduo para no arredondamento desta malha (~10⁻¹¹ da escala): a
    /// análise diz que é a tolerância e sugere 10⁻⁹, em vez de mandar aumentar os passos. Com a sugestão, fecha.
    /// </summary>
    [Fact]
    public void Tolerancia_abaixo_do_arredondamento_tem_mensagem_propria()
    {
        const int n = 32;
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, n + 1).Select(k => model.AddPlaneNode(k + 1, 1.0 * k / n, 0)).ToArray();
        for (var k = 0; k < n; k++)
        {
            model.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], Section.Plane("p", 1e4, 1), new Material("m", 1)));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var load = new LoadCase("M").Add(new NodalLoad(nodes[^1], My: -2 * Math.PI));

        var error = Assert.Throws<InvalidOperationException>(() => LargeDisplacementAnalysis.Run(model, load, steps: 40, tolerance: 1e-12, maxIterations: 100));
        var diagnostic = error.GetDiagnostic();
        Assert.Equal("GRANDES_TOLERANCIA_ABAIXO_DO_ARREDONDAMENTO", diagnostic.Code);
        var suggestion = Convert.ToDouble(diagnostic.Arguments.Single(a => a.Name == "sugestao").Value);
        Assert.InRange(Convert.ToDouble(diagnostic.Arguments.Single(a => a.Name == "residuo").Value), 1e-12, 1e-8);

        var tip = LargeDisplacementAnalysis.Run(model, load, steps: 40, tolerance: suggestion, maxIterations: 100)[^1].Displacements[n + 1];
        Near(-1, tip.Ux, absolute: 1e-6);
        Near(0, tip.Uz, absolute: 1e-6);
    }

    /// <summary>
    /// Balanço perfeito com carga axial (Timoshenko e Gere, Theory of Elastic Stability, 2ª ed., art. 2.1:
    /// P_cr = π²·EI/(4L²)). Abaixo da crítica, o controle de carga devolve o pilar reto. Acima dela, o Newton ainda acha o
    /// pilar reto, que é equilíbrio instável: a análise para com GRANDES_EQUILIBRIO_INSTAVEL e diz entre quais fatores de
    /// carga está a crítica (achado da ponte OpenSees nas terças Ue: resultado acima da crítica sem aviso).
    /// </summary>
    [Theory]
    [InlineData(0.9, false)]
    [InlineData(1.3, true)]
    public void Equilibrio_acima_da_carga_critica_para_com_aviso(double ratio, bool unstable)
    {
        const int n = 8;
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, n + 1).Select(k => model.AddPlaneNode(k + 1, 0, 1.0 * k / n)).ToArray();
        for (var k = 0; k < n; k++)
        {
            model.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], Section.Plane("p", 1e4, 1), new Material("m", 1)));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var critical = Math.PI * Math.PI / 4;
        var load = new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -ratio * critical));

        if (!unstable)
        {
            var steps = LargeDisplacementAnalysis.Run(model, load, steps: 5);
            Near(0, steps[^1].Displacements[n + 1].Ux, absolute: 1e-9);
            return;
        }

        var error = Assert.Throws<InvalidOperationException>(() => LargeDisplacementAnalysis.Run(model, load, steps: 5));
        var diagnostic = error.GetDiagnostic();
        Assert.Equal("GRANDES_EQUILIBRIO_INSTAVEL", diagnostic.Code);
        double Arg(string name) => Convert.ToDouble(diagnostic.Arguments.Single(a => a.Name == name).Value);
        // Crítica em 1/1,3 = 0,77 da carga: entre o 3º passo (0,6) e o 4º (0,8).
        Assert.InRange(1 / ratio, Arg("fatorEstavel"), Arg("fator"));
        Assert.Equal(1.0, Arg("direcoes"));
    }
}
