using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Combinações e envoltórias, fatores de rigidez, massa a partir das cargas, corte em cascas e restrições gerais
/// (igualdade de graus de liberdade e corpo rígido), contra soluções fechadas.
/// </summary>
public class CombinationAndConstraintTests
{
    private readonly ITestOutputHelper _out;

    public CombinationAndConstraintTests(ITestOutputHelper output) => _out = output;

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false, bool rx = false, bool ry = false, bool rz = false) =>
        new(n, new[] { ux, uy, uz, rx, ry, rz });

    /// <summary>
    /// Viga biapoiada com carga permanente g e acidental q em casos separados: combinação 1,4·g + 1,4·q (coeficientes
    /// da ABNT NBR 8681:2003, tabelas 1 e 4, dados pelo usuário) e envoltória com uma combinação de vento que inverte
    /// o momento. M = p·L²/8 e flecha 5·p·L⁴/(384·E·I) (Hibbeler, Análise das Estruturas, 8ª ed., contracapa).
    /// </summary>
    [Fact]
    public void Combinacoes_e_envoltoria_em_viga_biapoiada()
    {
        const double span = 6, g = 10, q = 5, w = 12;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, span, 0);
        var beam = model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.RollerZ(n2));
        var dead = model.AddLoadCase(new LoadCase("g").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -g)));
        var live = model.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -q)));
        var wind = model.AddLoadCase(new LoadCase("vento de sucção").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, w)));
        var c1 = model.AddCombination("1,4g + 1,4q", (dead, 1.4), (live, 1.4));
        var c2 = model.AddCombination("1,0g + 1,4w", (dead, 1.0), (wind, 1.4));

        var results = CombinationAnalysis.Run(model, model.Combinations);
        Near(1.4 * (g + q) * span * span / 8, results[0].InternalForcesAt(1, span / 2).My, relative: 1e-12);
        Near(-5 * 1.4 * (g + q) * Math.Pow(span, 4) / (384 * EI), MidDeflection(), relative: 1e-9);
        Near(1.4 * (g + q) * span / 2, results[0].Reaction(1).Fz, relative: 1e-12);
        Near((g - 1.4 * w) * span * span / 8, results[1].InternalForcesAt(1, span / 2).My, relative: 1e-12);

        var envelope = new ResultEnvelope(results);
        var (max, min) = envelope.InternalForcesAt(1, span / 2);
        Near(1.4 * (g + q) * span * span / 8, max.My, relative: 1e-12);
        Near((g - 1.4 * w) * span * span / 8, min.My, relative: 1e-12);
        var reaction = envelope.Extremes(s => s.Reaction(2).Fz);
        Assert.Equal(c1.Name, reaction.MaxState);
        Assert.Equal(c2.Name, reaction.MinState);
        Near((g - 1.4 * w) * span / 2, reaction.Min, relative: 1e-12);

        double MidDeflection()
        {
            // Flecha no meio do vão: o mesmo problema com um nó no meio.
            var m2 = StructuralModel.Plane();
            var a = m2.AddPlaneNode(1, 0, 0);
            var b = m2.AddPlaneNode(2, span / 2, 0);
            var c = m2.AddPlaneNode(3, span, 0);
            var e1 = m2.AddMember(Frame(1, a, b));
            var e2 = m2.AddMember(Frame(2, b, c));
            m2.AddSupport(Support.Pinned(a));
            m2.AddSupport(Support.RollerZ(c));
            var d = m2.AddLoadCase(new LoadCase("g").Add(new MemberUniformLoad(e1, LoadDirection.GlobalZ, -g)).Add(new MemberUniformLoad(e2, LoadDirection.GlobalZ, -g)));
            var l = m2.AddLoadCase(new LoadCase("q").Add(new MemberUniformLoad(e1, LoadDirection.GlobalZ, -q)).Add(new MemberUniformLoad(e2, LoadDirection.GlobalZ, -q)));
            return CombinationAnalysis.Run(m2, m2.AddCombination("c", (d, 1.4), (l, 1.4))).Displacement(2).Uz;
        }
    }

    /// <summary>
    /// Fatores de rigidez: pórtico de um vão com 0,4·E·I na viga e 0,8·E·I nos pilares (ABNT NBR 6118:2014, item
    /// 15.7.3, consideração aproximada da não linearidade física) dá os mesmos resultados do pórtico com as inércias
    /// já multiplicadas; o peso próprio não muda. Numa casca em balanço, o fator de flexão 0,5 dobra a flecha.
    /// </summary>
    [Fact]
    public void Fatores_de_rigidez_em_barras_e_cascas()
    {
        StructuralModel Portal(bool modifiers)
        {
            var mat = new Material("C30", 27e6, 25);
            var beam = Section.Plane("V", 0.12, 3.6e-3);
            var column = Section.Plane("P", 0.09, 6.75e-4);
            var reducedBeam = Section.Plane("V", 0.12, 0.4 * 3.6e-3);
            var reducedColumn = Section.Plane("P", 0.09, 0.8 * 6.75e-4);
            var model = StructuralModel.Plane();
            var n = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, 3), model.AddPlaneNode(3, 5, 3), model.AddPlaneNode(4, 5, 0) };
            Member Make(int id, Node a, Node b, Section full, Section reduced, double factor) => modifiers
                ? new Member(id, a, b, full, mat) { Modifiers = StiffnessModifiers.Bending(factor) }
                : new Member(id, a, b, reduced, mat);
            model.AddMember(Make(1, n[0], n[1], column, reducedColumn, 0.8));
            model.AddMember(Make(2, n[1], n[2], beam, reducedBeam, 0.4));
            model.AddMember(Make(3, n[3], n[2], column, reducedColumn, 0.8));
            model.AddSupport(Support.Fixed(n[0]));
            model.AddSupport(Support.Fixed(n[3]));
            model.AddLoadCase(new LoadCase("H + pp", includeSelfWeight: true).Add(new NodalLoad(n[1], Fx: 30)));
            return model;
        }

        var a = Portal(true);
        var b = Portal(false);
        var ra = LinearStaticAnalysis.Run(a, a.LoadCases[0]);
        var rb = LinearStaticAnalysis.Run(b, b.LoadCases[0]);
        Near(rb.Displacement(2).Ux, ra.Displacement(2).Ux, relative: 1e-12);
        Near(rb.InternalForcesAt(2, 0).My, ra.InternalForcesAt(2, 0).My, relative: 1e-12);
        Near(25 * (0.12 * 5 + 2 * 0.09 * 3), ra.Reactions.Sum(r => r.Fz), relative: 1e-12);

        double Tip(ShellModifiers? modifiers)
        {
            var model = new StructuralModel();
            var mat = new Material("m", 30e6, 0, 15e6);
            var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(3, 0, 0), V(3, 1, 0), V(0, 1, 0), 12, 2, new PanelProperties(0.2, mat) { Modifiers = modifiers });
            foreach (var node in mesh.Edge(3))
            {
                model.AddSupport(Support.Fixed(node));
            }

            var lc = new LoadCase("P");
            double[] share = { 0.25, 0.5, 0.25 };
            var edge = mesh.Edge(1);
            for (var i = 0; i < 3; i++)
            {
                lc.Add(new NodalLoad(edge[i], Fz: -3 * share[i], Fx: 90 * share[i]));
            }

            var r = LinearStaticAnalysis.Run(model, lc);
            var d = r.Displacement(mesh.Edge(1)[1].Id);
            return modifiers is { Membrane: not 1.0 } ? d.Ux : -d.Uz;
        }

        Near(2 * Tip(null), Tip(new ShellModifiers(Bending: 0.5, Shear: 0.5)), relative: 1e-9);
        Near(90 * 3 / (30e6 * 0.2 * 1.0) / 0.25, Tip(new ShellModifiers(Membrane: 0.25)), relative: 1e-6);
    }

    /// <summary>
    /// Massa a partir das cargas: pilar em balanço sem massa própria com carga vertical P no topo. A massa P/g no topo
    /// dá ω = √(3·E·I/(m·L³)) (Chopra, Dynamics of Structures, 4ª ed., cap. 1, sistema de um grau de liberdade).
    /// Com carga distribuída numa viga, a massa total é a carga total sobre g.
    /// </summary>
    [Fact]
    public void Massa_a_partir_das_cargas()
    {
        const double height = 4, p = 200, gravity = 9.80665;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, height);
        model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Fixed(n1));
        var dead = new LoadCase("g").Add(new NodalLoad(n2, Fz: -0.75 * p));
        var live = new LoadCase("q").Add(new NodalLoad(n2, Fz: -p)).Add(new NodalLoad(n2, Fx: 40));
        var masses = MassSource.FromLoads(model, new[] { (dead, 1.0), (live, 0.25) }, gravity);
        Assert.Single(masses);
        Near(p / gravity, masses[0].Mass, relative: 1e-12);
        var modal = ModalAnalysis.Run(model, 1, new ModalOptions { NodalMasses = masses, MaterialMass = false });
        // A massa vale nas três translações: o primeiro modo é o lateral.
        Near(Math.Sqrt(3 * EI / (p / gravity * Math.Pow(height, 3))), modal.Modes[0].AngularFrequency, relative: 1e-9);

        var beamModel = StructuralModel.Plane();
        var a = beamModel.AddPlaneNode(1, 0, 0);
        var b = beamModel.AddPlaneNode(2, 3, 0);
        var c = beamModel.AddPlaneNode(3, 6, 0);
        var e1 = beamModel.AddMember(Frame(1, a, b));
        var e2 = beamModel.AddMember(Frame(2, b, c));
        beamModel.AddSupport(Support.Pinned(a));
        beamModel.AddSupport(Support.RollerZ(c));
        var load = new LoadCase("q").Add(new MemberUniformLoad(e1, LoadDirection.GlobalZ, -8)).Add(new MemberUniformLoad(e2, LoadDirection.GlobalZ, -8));
        var distributed = MassSource.FromLoads(beamModel, new[] { (load, 1.0) }, gravity);
        Near(8 * 6 / gravity, distributed.Sum(m => m.Mass), relative: 1e-12);
        Near(8 * 3 / gravity, distributed.Single(m => m.Node.Id == 2).Mass, relative: 1e-12);
    }

    /// <summary>
    /// Corte num pilar-parede de cascas em balanço (6 m de altura, 2 m de largura) com força lateral H, força
    /// vertical N excêntrica no topo e pressão de vento na face. O esforço no corte à cota z fecha com a estática do
    /// trecho acima dele: normal, cortante e momentos, em qualquer malha.
    /// </summary>
    [Fact]
    public void Corte_em_pilar_parede_fecha_com_a_estatica()
    {
        const double height = 6, width = 2, t = 0.2, h = 50, n = 300, wind = 1.5, zCut = 2;
        var model = new StructuralModel();
        var mat = new Material("C30", 27e6, 25, 27e6 / 2.4);
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(width, 0, 0), V(width, 0, height), V(0, 0, height), 4, 12, new PanelProperties(t, mat));
        foreach (var node in mesh.Edge(0))
        {
            model.AddSupport(Support.Fixed(node));
        }

        var top = mesh.Edge(2);
        var lc = new LoadCase("H + N + vento + pp", includeSelfWeight: true)
            .Add(new NodalLoad(top[^1], Fx: h, Fz: -n));
        foreach (var s in mesh.Shells)
        {
            lc.Add(new ShellPressure(s, wind, ShellLoadDirection.GlobalY));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied());
        var cutNodes = mesh.Nodes.Where(node => Math.Abs(node.Z - zCut) < 1e-9).ToList();
        var above = mesh.Shells.Where(s => s.LocalAxes().Center.Z > zCut).ToList();
        var cut = r.SectionCut(cutNodes, above, about: V(width / 2, 0, zCut));

        var free = height - zCut;
        var weight = 25 * t * width * free;
        _out.WriteLine($"corte: Fx {cut.Fx:F3}, Fy {cut.Fy:F3}, Fz {cut.Fz:F3}, Mx {cut.Mx:F3}, My {cut.My:F3}, Mz {cut.Mz:F3}");
        Near(-h, cut.Fx, relative: 1e-9);
        Near(-wind * width * free, cut.Fy, relative: 1e-9);
        Near(n + weight, cut.Fz, relative: 1e-9);
        // Momentos das cargas acima do corte em torno do centro do corte, com o sinal trocado.
        Near(wind * width * free * free / 2, cut.Mx, relative: 1e-8);
        Near(-(free * h + width / 2 * n), cut.My, relative: 1e-8);
        Near(0, cut.Mz, absolute: 1e-6);

        // O mesmo corte numa combinação é a soma dos casos.
        var doubled = CombinationAnalysis.Run(model, new LoadCombination("2×", new[] { (lc, 2.0) }));
        Near(2 * cut.My, doubled.SectionCut(cutNodes, above, about: V(width / 2, 0, zCut)).My, relative: 1e-12);
    }

    /// <summary>
    /// Corpo rígido: viga em balanço ligada a uma parede de cascas por um nó no eixo, com as cascas da ponta presas
    /// ao nó como corpo rígido. Barra rígida equivalente: um balanço (ν = 0) carregado por um nó afastado de um braço
    /// rígido a recebe a força e o momento F·a; a flecha no nó carregado é a da ponta mais a rotação vezes o braço.
    /// </summary>
    [Fact]
    public void Corpo_rigido_transmite_forca_e_momento_com_o_braco()
    {
        const double length = 3, arm = 0.8, force = 10;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, length, 0);
        var n3 = model.AddPlaneNode(3, length + arm, 0);
        model.AddMember(Frame(1, n1, n2));
        model.AddSupport(Support.Fixed(n1));
        model.AddRigidBody("braço", n2, n3);
        var r = LinearStaticAnalysis.Run(model, new LoadCase("F").Add(new NodalLoad(n3, Fz: -force)));
        Assert.True(r.Equilibrium.IsSatisfied());
        // Convenção do plano XZ: giro no sentido horário no desenho (ponta para baixo) é Ry positivo.
        var tip = -(force * Math.Pow(length, 3) / (3 * EI) + force * arm * length * length / (2 * EI));
        var rotation = force * length * length / (2 * EI) + force * arm * length / EI;
        Near(tip, r.Displacement(2).Uz, relative: 1e-10);
        Near(rotation, r.Displacement(2).Ry, relative: 1e-10);
        Near(tip - rotation * arm, r.Displacement(3).Uz, relative: 1e-10);
        Near(rotation, r.Displacement(3).Ry, relative: 1e-10);
        Near(force, r.Reaction(1).Fz, relative: 1e-10);
        Near(-force * (length + arm), r.Reaction(1).My, relative: 1e-10);
        Near(-force * length, r.InternalForcesAt(1, 0).My + force * arm, relative: 1e-10);
    }

    /// <summary>
    /// Igualdade de graus de liberdade: duas vigas em balanço de frente uma para a outra, com as pontas no mesmo ponto
    /// e só o deslocamento vertical igualado (rótula de cortante). A carga P numa ponta divide-se pelas rigidezes
    /// 3·E·I/L³ e as rotações ficam independentes; igualando também a rotação, vira uma viga biengastada contínua,
    /// com flecha P·L³/(192·E·I) para o vão total (Hibbeler, Análise das Estruturas, contracapa).
    /// </summary>
    [Fact]
    public void Igualdade_de_graus_de_liberdade()
    {
        const double la = 2, lb = 3, p = 12;
        StructuralModel Build(bool rotation, double a, double b)
        {
            var model = StructuralModel.Plane();
            var n1 = model.AddPlaneNode(1, 0, 0);
            var n2 = model.AddPlaneNode(2, a, 0);
            var n3 = model.AddPlaneNode(3, a, 0);
            var n4 = model.AddPlaneNode(4, a + b, 0);
            model.AddMember(Frame(1, n1, n2));
            model.AddMember(Frame(2, n3, n4));
            model.AddSupport(Support.Fixed(n1));
            model.AddSupport(Support.Fixed(n4));
            model.AddEqualConstraint("junta", new[] { true, false, true, false, rotation, false }, n2, n3);
            model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(n3, Fz: -p)));
            return model;
        }

        var hinge = Build(false, la, lb);
        var r = LinearStaticAnalysis.Run(hinge, hinge.LoadCases[0]);
        double ka = 3 * EI / Math.Pow(la, 3), kb = 3 * EI / Math.Pow(lb, 3);
        Near(-p / (ka + kb), r.Displacement(2).Uz, relative: 1e-10);
        Near(r.Displacement(2).Uz, r.Displacement(3).Uz, relative: 1e-14);
        Near(p * ka / (ka + kb), r.Reaction(1).Fz, relative: 1e-10);
        Assert.True(Math.Abs(r.Displacement(2).Ry - r.Displacement(3).Ry) > 1e-6);
        Assert.True(r.Equilibrium.IsSatisfied());

        var continuous = Build(true, 2.5, 2.5);
        var rc = LinearStaticAnalysis.Run(continuous, continuous.LoadCases[0]);
        Near(-p * Math.Pow(5, 3) / (192 * EI), rc.Displacement(3).Uz, relative: 1e-10);

        // Restrição encadeada ou nó dependente apoiado: erro na verificação do modelo.
        var bad = Build(false, la, lb);
        bad.AddEqualConstraint("outra", new[] { true, false, true, false, false, false }, bad.GetNode(3), bad.GetNode(2));
        Assert.Contains(bad.Validate(), i => i.Code == "RESTRICAO_INVALIDA");
    }

    /// <summary>
    /// Combinação como caso único nas análises não lineares. Na estrutura linear dá o mesmo que a superposição
    /// (inclusive com peso próprio majorado). Em 2ª ordem, pilar em balanço com N = 1,4·(g + q) e força lateral
    /// 1,4·H: flecha amplificada u = H·L³/(3·E·I)·3·(tan k·L − k·L)/(k·L)³, k² = N/(E·I) (Timoshenko e Gere, Theory
    /// of Elastic Stability, 2ª ed., cap. 1, viga-coluna em balanço), que a soma dos casos em 2ª ordem não reproduz.
    /// </summary>
    [Fact]
    public void Combinacao_como_caso_unico_em_analises_nao_lineares()
    {
        const double height = 4, g = 300, q = 150, h = 10;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, height / 2);
        var n3 = model.AddPlaneNode(3, 0, height);
        var mat = new Material("aço", E, 78.5);
        model.AddMember(new Member(1, n1, n2, PlaneSection, mat));
        model.AddMember(new Member(2, n2, n3, PlaneSection, mat));
        model.AddSupport(Support.Fixed(n1));
        var dead = model.AddLoadCase(new LoadCase("g", includeSelfWeight: true).Add(new NodalLoad(n3, Fz: -g)));
        var live = model.AddLoadCase(new LoadCase("q").Add(new NodalLoad(n3, Fz: -q)));
        var wind = model.AddLoadCase(new LoadCase("vento").Add(new NodalLoad(n3, Fx: h)));
        var combination = model.AddCombination("1,4g + 1,4q + 1,4w", (dead, 1.4), (live, 1.4), (wind, 1.4));

        var superposed = CombinationAnalysis.Run(model, combination);
        var single = CombinationAnalysis.RunAsSingleCase(model, combination);
        Near(superposed.Displacement(3).Ux, single.Displacement(3).Ux, relative: 1e-12);
        Near(superposed.Reaction(1).Fz, single.Reaction(1).Fz, relative: 1e-12);
        Near(1.4 * (g + q + 78.5 * A * height), single.Reaction(1).Fz, relative: 1e-12);

        // 2ª ordem sem o peso próprio (para a solução fechada com N constante).
        var light = StructuralModel.Plane();
        var a = light.AddPlaneNode(1, 0, 0);
        var b = light.AddPlaneNode(2, 0, height / 2);
        var c = light.AddPlaneNode(3, 0, height);
        light.AddMember(Frame(1, a, b));
        light.AddMember(Frame(2, b, c));
        light.AddSupport(Support.Fixed(a));
        var gl = new LoadCase("g").Add(new NodalLoad(c, Fz: -g));
        var ql = new LoadCase("q").Add(new NodalLoad(c, Fz: -q));
        var wl = new LoadCase("vento").Add(new NodalLoad(c, Fx: h));
        var second = CombinationAnalysis.RunSecondOrder(light, new LoadCombination("ELU", new[] { (gl, 1.4), (ql, 1.4), (wl, 1.4) }));
        var axial = 1.4 * (g + q);
        var kl = Math.Sqrt(axial / EI) * height;
        var first = 1.4 * h * Math.Pow(height, 3) / (3 * EI);
        var exact = first * 3 * (Math.Tan(kl) - kl) / Math.Pow(kl, 3);
        Near(exact, second.Displacement(3).Ux, relative: 2e-4);
        Assert.True(second.Displacement(3).Ux > first);
    }
}
