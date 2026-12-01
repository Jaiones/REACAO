using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Casos de validação da AFNOR ("Guide de validation des progiciels de calcul de structures", 1990), série SSLL
/// (estruturas de barras, estática linear), com os valores de referência reproduzidos no
/// "Autodesk Robot Structural Analysis Verification Manual — Comparison with AFNOR benchmarks" (2025), p. 6–20.
/// Unidades: N e m. Onde o manual só mostra a figura, os dados de entrada estão indicados em cada teste.
/// </summary>
public class AfnorBenchmarkTests
{
    private readonly ITestOutputHelper _out;

    public AfnorBenchmarkTests(ITestOutputHelper output) => _out = output;

    // Tubo dos casos de arco: raio externo 10 mm, espessura 2 mm.
    private const double TubeE = 2e11;
    private static readonly double TubeI = Math.PI / 4 * (Math.Pow(0.010, 4) - Math.Pow(0.008, 4));

    /// <summary>
    /// SSLL01 (manual, p. 6): viga biengastada de 1 m, EI = 2,1e11 × 1,7e-8. Cargas da figura: −24 000 N/m em todo o
    /// vão; em x = 0,3 m, força axial de 30 000 N e momento de 3000 N·m; em x = 0,7 m, força axial de 10 000 N e
    /// força vertical de −20 000 N. Referência no meio do vão: cortante 540 N, momento 2800 N·m, flecha −4,90196e-2 m;
    /// reação horizontal no apoio esquerdo −24 000 N.
    /// </summary>
    [Fact]
    public void SSLL01_viga_biengastada_com_cargas_variadas()
    {
        var mat = new Material("SSLL01", 2.1e11);
        var sec = Section.Plane("SSLL01", 1e-3, 1.7e-8);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var g = model.AddPlaneNode(3, 0.5, 0);
        var b = model.AddPlaneNode(2, 1, 0);
        var m1 = model.AddMember(new Member(1, a, g, sec, mat));
        var m2 = model.AddMember(new Member(2, g, b, sec, mat));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var lc = model.AddLoadCase(new LoadCase("SSLL01")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -24000))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -24000))
            .Add(new MemberPointLoad(m1, LoadDirection.GlobalX, 30000, 0.3))
            .Add(new MemberPointMoment(m1, LoadDirection.GlobalY, 3000, 0.3))
            .Add(new MemberPointLoad(m2, LoadDirection.GlobalX, 10000, 0.2))
            .Add(new MemberPointLoad(m2, LoadDirection.GlobalZ, -20000, 0.2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        var mid = r.InternalForcesAt(1, 0.5);
        Near(540, mid.Vz, relative: 1e-9);
        Near(2800, mid.My, relative: 1e-9);
        Near(-4.90196e-2, r.Displacement(3).Uz, relative: 1e-6);
        Near(-24000, r.Reaction(1).Fx, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SSLL02 (manual, p. 7): viga de Timoshenko biapoiada, L = 1,44 m, −100 000 N/m, Iy = 2810e-8 m⁴, A = 31e-4 m²,
    /// área de cisalhamento A/2,42, E = 2e11, ν = 0,3. Referência: flecha no meio de −1,25926e-3 m.
    /// </summary>
    [Fact]
    public void SSLL02_viga_de_Timoshenko_biapoiada()
    {
        const double e = 2e11, l = 1.44, area = 31e-4;
        var mat = new Material("SSLL02", e, 0, e / (2 * (1 + 0.3)));
        var sec = Section.Plane("SSLL02", area, 2810e-8, area / 2.42);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(2, l / 2, 0);
        var b = model.AddPlaneNode(3, l, 0);
        var m1 = model.AddMember(new Member(1, a, c, sec, mat));
        var m2 = model.AddMember(new Member(2, c, b, sec, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        var lc = model.AddLoadCase(new LoadCase("SSLL02")
            .Add(new MemberUniformLoad(m1, LoadDirection.GlobalZ, -1e5))
            .Add(new MemberUniformLoad(m2, LoadDirection.GlobalZ, -1e5)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-1.25926e-3, r.Displacement(2).Uz, relative: 1e-5);
    }

    /// <summary>
    /// SSLL03 (manual, p. 8): viga de 12 m apoiada nas pontas e sobre mola de 2,1e6 N/m no meio; −42 000 N a 3 m de
    /// cada apoio; Iy = 6,3e-4 m⁴, E = 2,1e11. Referência no meio: momento 63 000 N·m, flecha −0,010 m, reação 21 000 N.
    /// </summary>
    [Fact]
    public void SSLL03_viga_com_apoio_elastico_no_meio()
    {
        var mat = new Material("SSLL03", 2.1e11);
        var sec = Section.Plane("SSLL03", 1e-2, 6.3e-4);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var c = model.AddPlaneNode(3, 6, 0);
        var b = model.AddPlaneNode(5, 12, 0);
        var m1 = model.AddMember(new Member(1, a, c, sec, mat));
        var m2 = model.AddMember(new Member(2, c, b, sec, mat));
        model.AddSupport(Support.Pinned(a));
        model.AddSupport(Support.RollerZ(b));
        model.AddSupport(new Support(c, new bool[6], new[] { 0, 0, 2.1e6, 0, 0, 0 }));
        var lc = model.AddLoadCase(new LoadCase("SSLL03")
            .Add(new MemberPointLoad(m1, LoadDirection.GlobalZ, -42000, 3))
            .Add(new MemberPointLoad(m2, LoadDirection.GlobalZ, -42000, 3)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(63000, r.InternalForcesAt(1, 6).My, relative: 1e-9);
        Near(-0.010, r.Displacement(3).Uz, relative: 1e-9);
        Near(21000, r.Reaction(3).Fz, relative: 1e-9);
    }

    /// <summary>
    /// SSLL05 (manual, p. 11): duas vigas em balanço de 2 m, afastadas 0,2 m, com as pontas livres unidas por ligação
    /// rígida; −1000 N na ponta; I = (4/3)e-8 m⁴, A = 1 m², E = 2e11. Referência: flecha −0,125 m, reação vertical
    /// 500 N e momento 500 N·m em cada engaste. A ligação rígida é modelada com trecho rígido (offset) na barra de baixo.
    /// A referência supõe barras incompressíveis; com A = 1 m² a diferença fica abaixo de 0,01%.
    /// </summary>
    [Fact]
    public void SSLL05_vigas_unidas_por_ligacao_rigida()
    {
        var mat = new Material("SSLL05", 2e11);
        var sec = Section.Plane("SSLL05", 1.0, 4.0 / 3 * 1e-8);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2, 0);
        var n3 = model.AddPlaneNode(3, 0, -0.2);
        model.AddMember(new Member(1, n1, n2, sec, mat));
        model.AddMember(new Member(2, n3, n2, sec, mat) { OffsetAtEnd = new Vector3(0, 0, -0.2) });
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n3));
        var lc = model.AddLoadCase(new LoadCase("SSLL05").Add(new NodalLoad(n2, Fz: -1000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-0.125, r.Displacement(2).Uz, relative: 1e-4);
        Near(500, r.Reaction(1).Fz, relative: 1e-4);
        Near(500, r.Reaction(3).Fz, relative: 1e-4);
        Near(500, Math.Abs(r.InternalForcesAt(1, 0).My), relative: 1e-4);
        Near(500, Math.Abs(r.InternalForcesAt(2, 0).My), relative: 1e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SSLL06 (manual, p. 12): quarto de círculo de raio 3 m, engastado em cima, tubo de 20 mm × 2 mm, E = 2e11, barras
    /// incompressíveis. Cargas na ponta livre (enunciado da AFNOR; a figura do manual mostra os valores arredondados em
    /// kN): 10 N horizontal, 5 N vertical e momento de 8 N·m. Referência na ponta: 0,3791 m, 0,2417 m e 0,1654 rad.
    /// O arco é lançado como poligonal de 90 barras retas, como no modelo do manual (nó 91 na ponta).
    /// </summary>
    [Fact]
    public void SSLL06_arco_de_quarto_de_circulo_engastado()
    {
        var r = SolveArc(radius: 3, startDeg: 90, endDeg: 0, segments: 90,
            configure: (model, nodes) =>
            {
                model.AddSupport(Support.Fixed(nodes[0]));
                return new LoadCase("SSLL06").Add(new NodalLoad(nodes[^1], Fx: 10, Fz: 5, My: -8));
            });

        var tip = r.Displacement(91);
        _out.WriteLine(tip.ToString());
        Near(0.3791, tip.Ux, relative: 5e-4);
        Near(0.2417, tip.Uz, relative: 5e-4);
        Near(0.1654, Math.Abs(tip.Ry), relative: 5e-4);
    }

    /// <summary>
    /// SSLL08 (manual, p. 14): semicírculo de raio 1 m (figura), apoio fixo numa ponta e móvel na outra, −100 N no
    /// fecho; mesmo tubo. Referência: rotações ∓3,0774e-2 rad nos apoios, flecha −1,9206e-2 m no fecho e deslocamento
    /// horizontal 5,3912e-2 m no apoio móvel. Poligonal de 180 barras, como no manual (nó 181).
    /// </summary>
    [Fact]
    public void SSLL08_arco_semicircular_biapoiado()
    {
        var r = SolveArc(radius: 1, startDeg: 180, endDeg: 0, segments: 180,
            configure: (model, nodes) =>
            {
                model.AddSupport(Support.Pinned(nodes[0]));
                model.AddSupport(Support.RollerZ(nodes[^1]));
                return new LoadCase("SSLL08").Add(new NodalLoad(nodes[90], Fz: -100));
            });

        _out.WriteLine($"{r.Displacement(1)} | {r.Displacement(91)} | {r.Displacement(181)}");
        Near(3.0774e-2, Math.Abs(r.Displacement(1).Ry), relative: 5e-4);
        Near(-r.Displacement(1).Ry, r.Displacement(181).Ry, relative: 1e-4);
        Near(-1.9206e-2, r.Displacement(91).Uz, relative: 5e-4);
        Near(5.3912e-2, r.Displacement(181).Ux, relative: 5e-4);
    }

    /// <summary>
    /// SSLL07 (manual, p. 13): quarto de círculo de raio 1 m engastado numa ponta, carga de 100 N perpendicular ao
    /// plano do arco na ponta livre; mesmo tubo, ν = 0,3. Referência: deslocamento da ponta 0,13462 m; a 15° do engaste,
    /// momento de torção 74,118 N·m e momento fletor 96,592 N·m.
    /// O arco fica no plano horizontal e a carga é vertical. Na poligonal, os esforços são a média das duas barras
    /// vizinhas do nó, como o manual indica ("mean").
    /// </summary>
    [Fact]
    public void SSLL07_arco_com_carga_fora_do_plano()
    {
        var mat = new Material("Tubo", TubeE, 0, TubeE / 2.6);
        var area = Math.PI * (0.010 * 0.010 - 0.008 * 0.008);
        var sec = new Section("Tubo 20x2", area, TubeI, TubeI, 2 * TubeI);
        var model = new StructuralModel();
        const int segments = 90;
        var nodes = new Node[segments + 1];
        for (var i = 0; i <= segments; i++)
        {
            var t = Math.PI / 2 * i / segments; // nó 1 no engaste
            nodes[i] = model.AddNode(i + 1, Math.Cos(t), Math.Sin(t), 0);
        }

        for (var i = 0; i < segments; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var lc = model.AddLoadCase(new LoadCase("SSLL07").Add(new NodalLoad(nodes[^1], Fz: 100)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.13462, r.Displacement(91).Uz, relative: 5e-4);
        // Nó 16 = 15° a partir do engaste: fim da barra 15 e início da barra 16.
        var before = r.InternalForcesAt(15, model.GetMember(15).Length);
        var after = r.InternalForcesAt(16, 0);
        Near(74.118, (Math.Abs(before.T) + Math.Abs(after.T)) / 2, relative: 5e-4);
        Near(96.592, (Math.Abs(before.My) + Math.Abs(after.My)) / 2, relative: 5e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SSLL09 (manual, p. 15): treliça de duas barras de 4,5 m a 30° com a horizontal, −21 000 N no nó de baixo.
    /// Dados do enunciado da AFNOR: E = 2,1e11, A = 3e-4 m². Referência: flecha −3,000e-3 m e tração de 21 000 N em cada barra.
    /// </summary>
    [Fact]
    public void SSLL09_trelica_de_duas_barras()
    {
        var mat = new Material("SSLL09", 2.1e11);
        var sec = Section.Plane("SSLL09", 3e-4, 0);
        var half = 4.5 * Math.Cos(Math.PI / 6);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 2 * half, 0);
        var n3 = model.AddPlaneNode(3, half, -2.25);
        model.AddMember(new Member(1, n1, n3, sec, mat, MemberBehavior.Truss));
        model.AddMember(new Member(2, n2, n3, sec, mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var lc = model.AddLoadCase(new LoadCase("SSLL09").Add(new NodalLoad(n3, Fz: -21000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(-3.000e-3, r.Displacement(3).Uz, relative: 1e-9);
        Near(21000, r.InternalForcesAt(1, 1).N, relative: 1e-9);
        Near(21000, r.InternalForcesAt(2, 1).N, relative: 1e-9);
    }

    /// <summary>
    /// SSLL11 (manual, p. 17): treliça de quatro barras, nós (0; 0), (1; 0), (0,5; 0,5) e (2; 1), apoios fixos nos dois
    /// primeiros, −9810 N no nó 4. Dados do enunciado da AFNOR: E = 1,962e11; A = 2e-4 m² nas barras 1 e 2 e 1e-4 m²
    /// nas barras 3 e 4. Referência: nó 3 (0,26517e-3; 0,08839e-3) m; nó 4 (3,47902e-3; −5,60084e-3) m.
    /// O Robot obtém −5,60035e-3 no último valor (diferença de 0,008% registrada no manual); o Reação também.
    /// </summary>
    [Fact]
    public void SSLL11_trelica_de_quatro_barras()
    {
        var mat = new Material("SSLL11", 1.962e11);
        Section Bar(double area) => Section.Plane($"A = {area}", area, 0);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 1, 0);
        var n3 = model.AddPlaneNode(3, 0.5, 0.5);
        var n4 = model.AddPlaneNode(4, 2, 1);
        model.AddMember(new Member(1, n1, n3, Bar(2e-4), mat, MemberBehavior.Truss));
        model.AddMember(new Member(2, n3, n2, Bar(2e-4), mat, MemberBehavior.Truss));
        model.AddMember(new Member(3, n2, n4, Bar(1e-4), mat, MemberBehavior.Truss));
        model.AddMember(new Member(4, n3, n4, Bar(1e-4), mat, MemberBehavior.Truss));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n2));
        var lc = model.AddLoadCase(new LoadCase("SSLL11").Add(new NodalLoad(n4, Fz: -9810)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.26517e-3, r.Displacement(3).Ux, relative: 2e-5);
        Near(0.08839e-3, r.Displacement(3).Uz, relative: 2e-5);
        Near(3.47902e-3, r.Displacement(4).Ux, relative: 2e-5);
        Near(-5.60084e-3, r.Displacement(4).Uz, relative: 1e-4);
        Near(-5.60035e-3, r.Displacement(4).Uz, relative: 2e-6); // valor do Robot
    }

    /// <summary>
    /// SSLL14 (manual, p. 20): pórtico de duas águas, rotulado nos pés: vão de 20 m, pilares de 8 m, cumeeira a 12 m.
    /// Cargas da figura: −3000 N/m (projetada) na água esquerda, −20 000 N na cumeeira, e no topo do pilar esquerdo
    /// uma força horizontal de 10 000 N e um momento de 100 000 N·m. Dados do enunciado da AFNOR: E = 2,1e11,
    /// I = 5e-4 m⁴ nos pilares e 2,5e-4 m⁴ nas águas, barras incompressíveis.
    /// Referência: reação vertical 31 500 N e horizontal 20 239,4 N no apoio esquerdo; flecha da cumeeira −0,03072 m.
    /// </summary>
    [Fact]
    public void SSLL14_portico_de_duas_aguas_rotulado_nos_pes()
    {
        var mat = new Material("SSLL14", 2.1e11);
        var column = Section.Plane("Pilar", 1e3, 5e-4);   // área grande: barras incompressíveis
        var rafter = Section.Plane("Água", 1e3, 2.5e-4);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 8);
        var n3 = model.AddPlaneNode(3, 10, 12);
        var n4 = model.AddPlaneNode(4, 20, 8);
        var n5 = model.AddPlaneNode(5, 20, 0);
        model.AddMember(new Member(1, n1, n2, column, mat));
        model.AddMember(new Member(2, n5, n4, column, mat));
        var left = model.AddMember(new Member(3, n2, n3, rafter, mat));
        model.AddMember(new Member(4, n3, n4, rafter, mat));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n5));
        var lc = model.AddLoadCase(new LoadCase("SSLL14")
            .Add(new MemberUniformLoad(left, LoadDirection.GlobalZ, -3000, Projected: true))
            .Add(new NodalLoad(n3, Fz: -20000))
            .Add(new NodalLoad(n2, Fx: -10000, My: 100000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(31500.0, r.Reaction(1).Fz, relative: 1e-6);
        Near(20239.4, r.Reaction(1).Fx, relative: 1e-5);
        Near(-0.03072, r.Displacement(3).Uz, relative: 5e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SSLL15 (manual, p. 21): viga livre sobre base elástica de Winkler, com −10 000 N nas duas pontas e no meio.
    /// Dados do enunciado da AFNOR: L = π·√10/2 m, E = 2,1e11, I = 1e-4 m⁴, K = 840 000 N/m².
    /// Referência AFNOR: momento no meio 5759 N·m, flecha no meio −0,006844 m, flecha na ponta −0,007854 m e rotação
    /// na ponta −0,000706 rad. O Robot, com elemento exato de Winkler, dá −0,0068434 e −0,0078588 nas flechas
    /// (0,06% da AFNOR na ponta, registrado no manual); o Reação reproduz os valores do Robot.
    /// </summary>
    [Fact]
    public void SSLL15_viga_livre_sobre_base_elastica()
    {
        var (model, nodes, _) = WinklerBeam();
        // Sem apoios verticais: só se impede o deslocamento ao longo do eixo.
        model.AddSupport(new Support(nodes[0], new[] { true, false, false, false, false, false }));
        var lc = model.AddLoadCase(new LoadCase("SSLL15")
            .Add(new NodalLoad(nodes[0], Fz: -10000))
            .Add(new NodalLoad(nodes[1], Fz: -10000))
            .Add(new NodalLoad(nodes[2], Fz: -10000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(5759, Math.Abs(r.InternalForcesAt(1, model.GetMember(1).Length).My), relative: 2e-4);
        Near(-0.0068434, r.Displacement(2).Uz, relative: 2e-5);
        Near(-0.0078588, r.Displacement(1).Uz, relative: 2e-5);
        Near(-0.006844, r.Displacement(2).Uz, relative: 2e-4);
        Near(-0.007854, r.Displacement(1).Uz, relative: 1e-3);
        Near(-0.000706, r.Displacement(1).Ry, relative: 1e-3);

        // Toda a carga vai para a base.
        Near(30000, r.FoundationReaction(1).Fz + r.FoundationReaction(2).Fz, relative: 1e-9);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// SSLL16 (manual, p. 23): a mesma viga sobre base elástica, agora com apoios simples nas pontas, −5000 N/m em todo
    /// o vão, −10 000 N no meio e momentos de 15 000 N·m nas pontas (enunciado da AFNOR). Referência: rotação no apoio
    /// 0,003045 rad, reação vertical 11 674 N, flecha no meio −0,00423326 m e momento no meio 33 840 N·m.
    /// </summary>
    [Fact]
    public void SSLL16_viga_biapoiada_sobre_base_elastica()
    {
        var (model, nodes, members) = WinklerBeam();
        model.AddSupport(Support.Pinned(nodes[0]));
        model.AddSupport(Support.RollerZ(nodes[2]));
        var lc = model.AddLoadCase(new LoadCase("SSLL16")
            .Add(new MemberUniformLoad(members[0], LoadDirection.GlobalZ, -5000))
            .Add(new MemberUniformLoad(members[1], LoadDirection.GlobalZ, -5000))
            .Add(new NodalLoad(nodes[1], Fz: -10000))
            .Add(new NodalLoad(nodes[0], My: 15000))
            .Add(new NodalLoad(nodes[2], My: -15000)));

        var r = LinearStaticAnalysis.Run(model, lc);

        Near(0.003045, Math.Abs(r.Displacement(1).Ry), relative: 2e-4);
        Near(11674, r.Reaction(1).Fz, relative: 1e-4);
        Near(-0.00423326, r.Displacement(2).Uz, relative: 1e-5);
        Near(33840, Math.Abs(r.InternalForcesAt(1, members[0].Length).My), relative: 1e-4);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>Viga dos casos SSLL15 e SSLL16: duas barras sobre base elástica, com nó no meio do vão.</summary>
    private static (StructuralModel Model, Node[] Nodes, Member[] Members) WinklerBeam()
    {
        var l = Math.PI * Math.Sqrt(10) / 2;
        var mat = new Material("SSLL15", 2.1e11);
        var sec = Section.Plane("SSLL15", 1e-2, 1e-4);
        var foundation = new ElasticFoundation(Kz: 840000);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var d = model.AddPlaneNode(2, l / 2, 0);
        var b = model.AddPlaneNode(3, l, 0);
        var m1 = model.AddMember(new Member(1, a, d, sec, mat) { Foundation = foundation });
        var m2 = model.AddMember(new Member(2, d, b, sec, mat) { Foundation = foundation });
        return (model, new[] { a, d, b }, new[] { m1, m2 });
    }

    /// <summary>Arco no plano XZ com centro na origem, lançado como poligonal; nó 1 no ângulo inicial.</summary>
    private static AnalysisResult SolveArc(
        double radius, double startDeg, double endDeg, int segments,
        Func<StructuralModel, Node[], LoadCase> configure)
    {
        var mat = new Material("Tubo", TubeE);
        var sec = Section.Plane("Tubo 20x2", 1.0, TubeI); // A = 1 m²: barras incompressíveis, como no manual
        var model = StructuralModel.Plane();
        var nodes = new Node[segments + 1];
        for (var i = 0; i <= segments; i++)
        {
            var t = (startDeg + (endDeg - startDeg) * i / segments) * Math.PI / 180;
            nodes[i] = model.AddPlaneNode(i + 1, radius * Math.Cos(t), radius * Math.Sin(t));
        }

        for (var i = 0; i < segments; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
        }

        var lc = model.AddLoadCase(configure(model, nodes));
        return LinearStaticAnalysis.Run(model, lc);
    }
}
