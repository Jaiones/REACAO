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
}
