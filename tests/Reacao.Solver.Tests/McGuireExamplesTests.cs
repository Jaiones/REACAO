using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de McGuire, Gallagher e Ziemian, Matrix Structural Analysis, 2. ed. (2000), com os números do livro:
/// torção com empenamento (cap. 7), flambagem e 2ª ordem (cap. 9), rótulas plásticas (cap. 10), trechos rígidos (cap. 13) e
/// flambagem fora do plano (apêndice A). Unidades do livro (kip e pol., ou kN e mm).
/// </summary>
public class McGuireExamplesTests
{
    private const double Ksi = 29000;
    private static readonly Material Steel = new("aço", Ksi, 0, Ksi / 2.6);
    private static readonly Material Metric = new("aço", 200, 0, 200 / 2.6);

    private static double Critical(StructuralModel m, LoadCase l) => BucklingAnalysis.Run(m, l).Modes[0].Factor;

    /// <summary>Barra reta no eixo X em trechos iguais, com garfos nas pontas ou engastada no início.</summary>
    private static (StructuralModel Model, Member[] Bars, Node[] Nodes) Line(Section s, double length, int parts, bool cantilever = false)
    {
        var m = new StructuralModel();
        var n = Enumerable.Range(0, parts + 1).Select(i => m.AddNode(i + 1, length * i / parts, 0, 0)).ToArray();
        var bars = Enumerable.Range(0, parts).Select(i => m.AddMember(new Member(i + 1, n[i], n[i + 1], s, Steel))).ToArray();
        if (cantilever)
        {
            m.AddSupport(Support.Fixed(n[0]));
        }
        else
        {
            m.AddSupport(new Support(n[0], new[] { true, true, true, true, false, false }));
            m.AddSupport(new Support(n[^1], new[] { false, true, true, true, false, false }));
        }

        return (m, bars, n);
    }

    /// <summary>Exemplo 7.5, p. 193: giro da ponta sob torque unitário, com o empenamento do engaste livre e impedido (θ/T·10³).</summary>
    [Theory]
    [InlineData(5.06, 1440, 2.41, 1.93)] // W8×67
    [InlineData(3.02, 5380, 4.04, 2.08)] // W14×68
    [InlineData(1.87, 9430, 6.52, 1.96)] // W24×68
    public void Ex_7_5_eixo_com_empenamento(double j, double cw, double free, double restrained)
    {
        double Twist(WarpingRestraint w)
        {
            var m = new StructuralModel();
            Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 136, 0, 0);
            m.AddMember(new Member(1, a, b, new Section("W", 20, 700, 100, j, WarpingConstant: cw), Steel) { WarpingRestraint = w });
            m.AddSupport(Support.Fixed(a));
            return 1000 * LinearStaticAnalysis.Run(m, new LoadCase("T").Add(new NodalLoad(b, Mx: 1))).Displacement(2).Rx;
        }

        TestModels.Near(free, Twist(WarpingRestraint.None), relative: 0.005);
        TestModels.Near(restrained, Twist(WarpingRestraint.Start), relative: 0.006);
    }

    /// <summary>Exemplo 9.1, p. 247: duas barras de treliça, P para baixo e αP na horizontal; bifurcação e ponto limite.</summary>
    [Fact]
    public void Ex_9_1_bifurcacao_e_ponto_limite()
    {
        var m = StructuralModel.Plane();
        Node a = m.AddPlaneNode(1, 0, 4000), b = m.AddPlaneNode(2, 4000, 4000), c = m.AddPlaneNode(3, 4000, 0);
        m.AddMember(new Member(1, a, b, Section.Plane("tirante", 2, 1), Metric, MemberBehavior.Truss));
        m.AddMember(new Member(2, b, c, Section.Plane("coluna", 5000, 1), Metric, MemberBehavior.Truss));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.Pinned(c));
        TestModels.Near(400, Critical(m, new LoadCase("P").Add(new NodalLoad(b, Fz: -1))), relative: 0.001);

        var path = LargeDisplacementAnalysis.RunArcLength(m, new LoadCase("P").Add(new NodalLoad(b, Fx: 0.05, Fz: -1)),
            new ArcLengthOptions { InitialLoadFactor = 5, MaxLoadFactor = 1000, MaxSteps = 400, MaxGrowth = 1.2, Stop = s => s.Displacements[2].Ux > 2600 });
        TestModels.Near(340, path.Max(s => s.LoadFactor), relative: 0.005);
    }

    /// <summary>Exemplo 9.2, p. 248: treliça abatida com pendural de área crescente (carga limite, kN).</summary>
    [Theory]
    [InlineData(0, 2564)]
    [InlineData(15, 4066)]
    [InlineData(30, 6104)]
    public void Ex_9_2_trelica_abatida(double hanger, double limit)
    {
        var m = StructuralModel.Plane();
        Node a = m.AddPlaneNode(1, 0, 0), b = m.AddPlaneNode(2, 1500, 500), c = m.AddPlaneNode(3, 3000, 0), d = m.AddPlaneNode(4, 1500, 1000);
        var s = Section.Plane("banzo", 1000, 1);
        m.AddMember(new Member(1, a, b, s, Metric, MemberBehavior.Truss));
        m.AddMember(new Member(2, b, c, s, Metric, MemberBehavior.Truss));
        if (hanger > 0)
        {
            m.AddMember(new Member(3, b, d, Section.Plane("pendural", hanger, 1), Metric, MemberBehavior.Truss));
        }

        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.Pinned(c));
        m.AddSupport(Support.Pinned(d));
        m.AddSupport(new Support(b, new[] { true, true, false, true, false, true }));
        var path = LargeDisplacementAnalysis.RunArcLength(m, new LoadCase("P").Add(new NodalLoad(b, Fz: -1)),
            new ArcLengthOptions { InitialLoadFactor = 100, MaxLoadFactor = 13000, MaxSteps = 400, MaxGrowth = 1.0, Stop = q => q.Displacements[2].Uz < -900 });
        // Primeiro máximo do caminho: depois do salto a carga volta a crescer.
        var peak = 1;
        while (path[peak].LoadFactor >= path[peak - 1].LoadFactor)
        {
            peak++;
        }

        TestModels.Near(limit, path[peak - 1].LoadFactor, relative: 0.003);
    }

    /// <summary>
    /// Exemplo 9.5, p. 251: coluna de dois lances com vigas. O livro usa um elemento por barra e geometria atualizada; em
    /// grandes deslocamentos o Reação fica até 3% dele (momentos em kN·m).
    /// </summary>
    [Fact]
    public void Ex_9_5_coluna_de_dois_lances()
    {
        var m = StructuralModel.Plane();
        var steel = new Material("aço", 200e6);
        Node a = m.AddPlaneNode(1, 0, 0), b = m.AddPlaneNode(2, 0, 6), c = m.AddPlaneNode(3, 0, 10), d = m.AddPlaneNode(4, 4, 6), e = m.AddPlaneNode(5, 4, 10);
        Section col = Section.Plane("coluna", 2.5e-2, 6.36e-4), beam = Section.Plane("viga", 1.76e-2, 8.61e-4);
        m.AddMember(new Member(1, a, b, col, steel));
        m.AddMember(new Member(2, b, c, col, steel));
        m.AddMember(new Member(3, b, d, beam, steel));
        m.AddMember(new Member(4, c, e, beam, steel));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.RollerZ(d));
        m.AddSupport(Support.RollerZ(e));
        TestModels.Near(6630, Critical(m, new LoadCase("P").Add(new NodalLoad(c, Fz: -1))), relative: 0.001);

        const double p = 3978;
        var load = new LoadCase("P").Add(new NodalLoad(c, Fx: 0.01 * p, Fz: -p)).Add(new NodalLoad(b, Fx: 0.01 * p));
        var first = LinearStaticAnalysis.Run(m, load);
        TestModels.Near(175, Math.Abs(first.InternalForcesAt(4, 0).My), relative: 0.005);
        TestModels.Near(461, Math.Abs(first.InternalForcesAt(3, 0).My), relative: 0.005);
        TestModels.Near(477, Math.Abs(first.InternalForcesAt(1, 6).My), relative: 0.005);
        var second = LargeDisplacementAnalysis.Run(m, load, 4)[^1];
        TestModels.Near(272, Math.Abs(second.Members[4].MomentStart), relative: 0.03);
        TestModels.Near(869, Math.Abs(second.Members[3].MomentStart), relative: 0.03);
        TestModels.Near(932, Math.Abs(second.Members[1].MomentEnd), relative: 0.03);
    }

    private static (StructuralModel Model, LoadCase Load) Portal()
    {
        var m = StructuralModel.Plane();
        Node a = m.AddPlaneNode(1, 0, 0), b = m.AddPlaneNode(2, 0, 288), c = m.AddPlaneNode(3, 240, 288), d = m.AddPlaneNode(4, 720, 288), e = m.AddPlaneNode(5, 720, 0),
            left = m.AddPlaneNode(6, 0, 144), right = m.AddPlaneNode(7, 720, 144);
        Section w10 = Section.Plane("W10×45", 13.3, 248), w27 = Section.Plane("W27×84", 24.8, 2850);
        m.AddMember(new Member(1, a, left, w10, Steel));
        m.AddMember(new Member(2, left, b, w10, Steel));
        m.AddMember(new Member(3, b, c, w27, Steel));
        m.AddMember(new Member(4, c, d, w27, Steel));
        m.AddMember(new Member(5, e, right, w10, Steel));
        m.AddMember(new Member(6, right, d, w10, Steel));
        m.AddSupport(Support.Pinned(a));
        m.AddSupport(Support.Pinned(e));
        return (m, new LoadCase("P").Add(new NodalLoad(b, Fx: 6)).Add(new NodalLoad(c, Fz: -60)).Add(new NodalLoad(d, Fz: -120)));
    }

    /// <summary>Exemplo 9.6, p. 252: pórtico de bases rotuladas; na 2ª ordem o momento em b troca de sinal (kip·pol).</summary>
    [Fact]
    public void Ex_9_6_portico_com_inversao_de_momento()
    {
        var (m, load) = Portal();
        TestModels.Near(2.20, Critical(m, load), relative: 0.005);
        var first = LinearStaticAnalysis.Run(m, load);
        var second = PDeltaAnalysis.Run(m, load);
        TestModels.Near(8708, first.InternalForcesAt(3, 240).My, relative: 0.001);
        TestModels.Near(-2044, first.InternalForcesAt(4, 480).My, relative: 0.001);
        TestModels.Near(9078, second.InternalForcesAt(3, 240).My, relative: 0.005);
        TestModels.Near(-2661, second.InternalForcesAt(4, 480).My, relative: 0.005);
        Assert.True(first.InternalForcesAt(3, 0).My * second.InternalForcesAt(3, 0).My < 0);
    }

    /// <summary>Exemplo 9.7, p. 252-253: treliça com nós rígidos, banzo de baixo em dois elementos por painel (lb).</summary>
    [Fact]
    public void Ex_9_7_trelica_de_nos_rigidos()
    {
        var m = StructuralModel.Plane();
        var s = Section.Plane("barra", 9.3482e-2, 6.9542e-4);
        (double X, double Z)[] at = [(0, 20), (20, 20), (40, 20), (60, 20), (0, 0), (10, 0), (20, 0), (30, 0), (40, 0), (50, 0), (60, 0)];
        var n = at.Select((p, i) => m.AddPlaneNode(i + 1, p.X, p.Z)).ToArray();
        (int I, int J)[] bars = [(1, 2), (2, 3), (3, 4), (5, 6), (6, 7), (7, 8), (8, 9), (9, 10), (10, 11), (1, 5), (5, 2), (2, 7), (2, 9), (9, 3), (9, 4), (4, 11)];
        foreach (var (bar, id) in bars.Select((b, i) => (b, i + 1)))
        {
            m.AddMember(new Member(id, n[bar.I - 1], n[bar.J - 1], s, Steel));
        }

        m.AddSupport(Support.Pinned(n[0]));
        m.AddSupport(Support.RollerX(n[4]));
        var load = new LoadCase("P").Add(new NodalLoad(n[3], Fx: 3e-3)).Add(new NodalLoad(n[10], Fx: -3e-3, Fz: -1e-3));
        TestModels.Near(210, Critical(m, load), relative: 0.005);
    }

    /// <summary>Exemplo 9.8, p. 254: área mínima da escora no meio da coluna para ela flambar em duas meias ondas (kip).</summary>
    [Theory]
    [InlineData(1e-9, 53.5)]
    [InlineData(0.0115, 215.7)]
    public void Ex_9_8_escora_minima(double brace, double critical)
    {
        var m = StructuralModel.Plane();
        var n = Enumerable.Range(0, 5).Select(i => m.AddPlaneNode(i + 1, 0, 78 * i)).ToArray();
        for (var i = 0; i < 4; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[i + 1], Section.Plane("coluna", 7.08, 18.2), Steel));
        }

        var d = m.AddPlaneNode(6, 120, 156);
        m.AddMember(new Member(5, n[2], d, Section.Plane("escora", brace, 1), Steel, MemberBehavior.Truss));
        m.AddSupport(Support.Pinned(n[0]));
        m.AddSupport(Support.RollerX(n[4]));
        m.AddSupport(Support.Pinned(d));
        TestModels.Near(critical, Critical(m, new LoadCase("P").Add(new NodalLoad(n[4], Fz: -1))), relative: 0.003);
    }

    /// <summary>Exemplos 9.9 (p. 256-257, cruciforme por torção), 9.10 (p. 259, momento uniforme) e 9.11 (p. 260, balanço).</summary>
    [Fact]
    public void Ex_9_9_a_9_11_torcao_e_flexo_torcao()
    {
        var (cross, bars, n) = Line(new Section("cruciforme", 48, 1152, 1152, 16), 240, 2);
        TestModels.Near(3718, LateralBucklingAnalysis.Run(bars, LinearStaticAnalysis.Run(cross, new LoadCase("P").Add(new NodalLoad(n[^1], Fx: -1)))).Factor, relative: 0.001);

        var plate = new Section("2×10", 20, 166.67, 6.67, 26.67);
        var (beam, beamBars, bn) = Line(plate, 120, 8);
        var uniform = new LoadCase("M").Add(new NodalLoad(bn[0], My: 1)).Add(new NodalLoad(bn[^1], My: -1));
        TestModels.Near(6280, LateralBucklingAnalysis.Run(beamBars, LinearStaticAnalysis.Run(beam, uniform)).CriticalMoment, relative: 0.001);

        var (cantilever, cBars, cn) = Line(plate, 60, 4, cantilever: true);
        var tip = LinearStaticAnalysis.Run(cantilever, new LoadCase("P").Add(new NodalLoad(cn[^1], Fz: -1)));
        TestModels.Near(267, LateralBucklingAnalysis.Run(cBars, tip, new LateralBucklingOptions { Restraints = new[] { new LateralRestraint(0, LateralRotation: true) } }).Factor, relative: 0.003);
    }

    /// <summary>
    /// Viga-coluna W24×76 com M = ρ·P·L nas pontas: Exemplo 9.12 (p. 261, sem empenamento) e A.3 (p. 440-441, com empenamento,
    /// momentos iguais e numa ponta só; valores dos elementos do livro, 170 e 225).
    /// </summary>
    [Theory]
    [InlineData(0, 0.034274, 1, 147.7)]
    [InlineData(11100, 0.05, 1, 170)]
    [InlineData(11100, 0.05, 0, 225)]
    public void Ex_9_12_e_A_3_viga_coluna(double cw, double ratio, double other, double critical)
    {
        var (m, bars, n) = Line(new Section("W24×76", 22.4, 2100, 82.5, 2.68, WarpingConstant: cw), 288, 4);
        var load = new LoadCase("P").Add(new NodalLoad(n[^1], Fx: -1, My: -ratio * 288)).Add(new NodalLoad(n[0], My: ratio * other * 288));
        TestModels.Near(critical, LateralBucklingAnalysis.Run(bars, LinearStaticAnalysis.Run(m, load)).Factor, relative: 0.005);
    }

    /// <summary>Exemplo 9.13, p. 262: quadro com X; a diagonal tracionada segura a comprimida fora do plano se for contínua (kip).</summary>
    [Theory]
    [InlineData(true, false, 86.0)]
    [InlineData(false, true, 150.0)]
    public void Ex_9_13_diagonais_cruzadas(bool tensionPinned, bool compressionPinned, double critical)
    {
        var m = new StructuralModel();
        Section w10 = new("W10×33", 9.71, 170, 36.6, 0.583), w16 = new("W16×26", 7.68, 301, 9.59, 0.262), hss = new("HSS4×4×3/8", 5.08, 10.7, 10.7, 17.5);
        Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 0, 0, 180), c = m.AddNode(3, 300, 0, 0), d = m.AddNode(4, 300, 0, 180), e = m.AddNode(5, 150, 0, 90);
        m.AddMember(new Member(1, a, b, w10, Steel));
        m.AddMember(new Member(2, c, d, w10, Steel));
        m.AddMember(new Member(3, b, d, w16, Steel));
        var id = 3;
        foreach (var (corner, pinned) in new[] { (a, tensionPinned), (d, tensionPinned), (b, compressionPinned), (c, compressionPinned) })
        {
            var half = m.AddNode(6 + id, (corner.X + e.X) / 2, 0, (corner.Z + e.Z) / 2);
            m.AddMember(new Member(++id, corner, half, hss, Steel) { ConnectionAtStart = EndConnection.Pinned });
            m.AddMember(new Member(++id, half, e, hss, Steel) { ConnectionAtEnd = pinned ? EndConnection.Pinned : EndConnection.Rigid });
        }

        m.AddSupport(new Support(a, new[] { true, true, true, true, false, true }));
        m.AddSupport(new Support(c, new[] { true, true, true, true, false, true }));
        m.AddSupport(new Support(b, new[] { false, true, false, true, false, true }));
        m.AddSupport(new Support(d, new[] { false, true, false, true, false, true }));
        TestModels.Near(critical, Critical(m, new LoadCase("H").Add(new NodalLoad(b, Fx: 1))), relative: 0.003);
    }

    /// <summary>Exemplo 9.14, p. 263: quatro barras no espaço num nó carregado (kN).</summary>
    [Fact]
    public void Ex_9_14_portico_espacial()
    {
        var m = new StructuralModel();
        Section big = new("ab, ac, ad", 2000, 3e6, 3e6, 6e6), small = new("ae", 200, 3e5, 3e5, 3e5);
        var a = m.AddNode(1, 5000, 0, -1000);
        var id = 0;
        foreach (var (y, z, s) in new[] { (0.0, 2000.0, big), (4000, 0, big), (-4000, 0, big), (0, -4000, small) })
        {
            var n = m.AddNode(10 + id, 0, y, z);
            var half = m.AddNode(30 + id, 2500, y / 2, (z - 1000) / 2);
            m.AddMember(new Member(++id, n, half, s, Metric));
            m.AddMember(new Member(++id, half, a, s, Metric));
            m.AddSupport(Support.Fixed(n));
        }

        TestModels.Near(116.1, Critical(m, new LoadCase("P").Add(new NodalLoad(a, Fz: -1))), relative: 0.001);
    }

    /// <summary>Problema 9.16, p. 267: coluna com o trecho central mais rígido, P_cr = 6,68·E·I2/L².</summary>
    [Fact]
    public void Pr_9_16_coluna_escalonada()
    {
        var m = StructuralModel.Plane();
        var n = new double[] { 0, 1200, 2400, 4000, 5600, 6800, 8000 }.Select((z, i) => m.AddPlaneNode(i + 1, 0, z)).ToArray();
        Section s1 = Section.Plane("1", 1.27e4, 3.66e7), s2 = Section.Plane("2", 3.175e4, 9.15e7);
        for (var i = 0; i < 6; i++)
        {
            m.AddMember(new Member(i + 1, n[i], n[i + 1], i is 2 or 3 ? s2 : s1, Metric));
        }

        m.AddSupport(Support.Pinned(n[0]));
        m.AddSupport(Support.RollerX(n[^1]));
        TestModels.Near(6.68 * 200 * 9.15e7 / 64e6, Critical(m, new LoadCase("P").Add(new NodalLoad(n[^1], Fz: -1))), relative: 0.001);
    }

    /// <summary>Rótula com a superfície de escoamento do livro, p² + m² + 3,5·p²·m² = 1 (eq. 10.18, eixo forte).</summary>
    private static PlasticHinge Hinge(Member m, MemberEnd e, double py, double mp) => new(m, e, HingeComponent.MomentY, new[] { (0.0, mp) })
    {
        Interaction = Enumerable.Range(-100, 201).Select(i => i / 100.0).Select(p => (p * py, Math.Sqrt((1 - p * p) / (1 + 3.5 * p * p)))).ToArray(),
    };

    /// <summary>Exemplo 10.4, p. 282-283: viga-coluna W12×65; primeira rótula e carga limite em 1ª ordem (kip).</summary>
    [Fact]
    public void Ex_10_4_viga_coluna_plastica()
    {
        var m = StructuralModel.Plane();
        Node a = m.AddPlaneNode(1, 0, 0), b = m.AddPlaneNode(2, 96, 0), c = m.AddPlaneNode(3, 288, 0);
        var s = Section.Plane("W12×65", 19.1, 533);
        var ab = m.AddMember(new Member(1, a, b, s, Steel));
        m.AddMember(new Member(2, b, c, s, Steel));
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.RollerZ(c));
        var load = new LoadCase("P").Add(new NodalLoad(b, Fz: -0.3)).Add(new NodalLoad(c, Fx: -1));
        var steps = PushoverAnalysis.Run(m, load, new[] { Hinge(ab, MemberEnd.Start, 955, 4840), Hinge(ab, MemberEnd.End, 955, 4840) },
            new PushoverOptions { ControlNode = b, ControlComponent = 2, TargetDisplacement = -5 });
        TestModels.Near(259.7, steps.First(q => q.Event.StartsWith("Escoamento", StringComparison.Ordinal)).LoadFactor, relative: 0.002);
        TestModels.Near(331, steps[^1].LoadFactor, relative: 0.002);
    }

    /// <summary>Exemplo 10.5, p. 284-285: o pórtico do 9.6 até o mecanismo, em 1ª ordem (σy = 36 ksi).</summary>
    [Fact]
    public void Ex_10_5_portico_plastico()
    {
        var (m, load) = Portal();
        PlasticHinge[] hinges =
        [
            Hinge(m.GetMember(2), MemberEnd.End, 478.8, 1976), Hinge(m.GetMember(6), MemberEnd.End, 478.8, 1976),
            Hinge(m.GetMember(3), MemberEnd.Start, 892.8, 8784), Hinge(m.GetMember(3), MemberEnd.End, 892.8, 8784),
            Hinge(m.GetMember(4), MemberEnd.Start, 892.8, 8784), Hinge(m.GetMember(4), MemberEnd.End, 892.8, 8784),
        ];
        var steps = PushoverAnalysis.Run(m, load, hinges, new PushoverOptions { ControlNode = m.GetNode(4), ControlComponent = 0, TargetDisplacement = 12 });
        TestModels.Near(0.972, steps[^1].LoadFactor, relative: 0.002);
    }

    /// <summary>
    /// Exemplo 13.9, p. 402: pórtico com e sem os trechos rígidos do nó. A figura cota a coluna com 12 pés, mas os
    /// resultados são os de 10 pés: com 12, H·h = 14400 não fecha com a soma dos momentos das colunas (cerca de 12000).
    /// Com trechos rígidos, a carga crítica também precisa ser a do modelo com elos quase rígidos no lugar deles.
    /// </summary>
    [Theory]
    [InlineData(false, 0.630, 3869, 2232, 0.659, 4020, 2338, 21.15)]
    [InlineData(true, 0.543, 3603, 2302, 0.564, 3723, 2394, 24.58)]
    public void Ex_13_9_trechos_rigidos(bool rigid, double u1, double column1, double beam1, double u2, double column2, double beam2, double critical)
    {
        var (m, load) = RigidEndPortal(rigid, links: false);
        var first = LinearStaticAnalysis.Run(m, load);
        var second = PDeltaAnalysis.Run(m, load);
        TestModels.Near(u1, first.Displacement(2).Ux, relative: 0.002);
        TestModels.Near(column1, Math.Abs(first.InternalForcesAt(1, 0).My), relative: 0.001);
        TestModels.Near(beam1, Math.Abs(first.InternalForcesAt(2, 0).My), relative: 0.001);
        TestModels.Near(u2, second.Displacement(2).Ux, relative: 0.003);
        TestModels.Near(column2, Math.Abs(second.InternalForcesAt(1, 0).My), relative: 0.001);
        TestModels.Near(beam2, Math.Abs(second.InternalForcesAt(2, 0).My), relative: 0.002);
        TestModels.Near(critical, Critical(m, load), relative: 0.01);
    }

    [Fact]
    public void Trecho_rigido_da_o_mesmo_que_elo_quase_rigido()
    {
        var (offsets, load) = RigidEndPortal(true, links: false, vertical: 4000);
        var (links, linkLoad) = RigidEndPortal(true, links: true, vertical: 4000);
        TestModels.Near(Critical(links, linkLoad), Critical(offsets, load), relative: 0.001);
        AnalysisResult a = PDeltaAnalysis.Run(links, linkLoad), b = PDeltaAnalysis.Run(offsets, load);
        TestModels.Near(a.Displacement(2).Ux, b.Displacement(2).Ux, relative: 0.001);
        TestModels.Near(a.InternalForcesAt(1, 0).My, b.InternalForcesAt(1, 0).My, relative: 0.001);
        Assert.True(b.Equilibrium.IsSatisfied());

        // A combinação que parte dos casos lineares (carga fictícia) chega ao mesmo equilíbrio.
        var factors = new LinearStaticAnalysis.FactorCache();
        var solved = LinearStaticAnalysis.Run(offsets, load, factors);
        var combined = PDeltaAnalysis.Run(offsets, LoadCase.FromCombination(new LoadCombination("C", [(load, 0.8)])), CancellationToken.None, null, 1e-9, 50, factors, [(solved, 0.8)]);
        var alone = PDeltaAnalysis.Run(offsets, LoadCase.FromCombination(new LoadCombination("C", [(load, 0.8)])), tolerance: 1e-10);
        Assert.Equal(1, factors.Factored);
        TestModels.Near(alone.Displacement(2).Ux, combined.Displacement(2).Ux, relative: 1e-6);
        TestModels.Near(alone.Reaction(1).My, combined.Reaction(1).My, relative: 1e-6);
        Assert.True(combined.Equilibrium.IsSatisfied());
    }

    private static (StructuralModel, LoadCase) RigidEndPortal(bool rigid, bool links, double vertical = 400)
    {
        const double beamEnd = 7.02, columnEnd = 8.85;
        var m = StructuralModel.Plane();
        Section col = Section.Plane("W14×68", 20, 723), beam = Section.Plane("W18×35", 10.3, 510);
        Node a = m.AddPlaneNode(1, 0, 0), b = m.AddPlaneNode(2, 0, 120), c = m.AddPlaneNode(3, 180, 120), d = m.AddPlaneNode(4, 180, 0);
        if (links)
        {
            var stiff = new Material("elo", Ksi * 1000);
            Node i = m.AddPlaneNode(5, 0, 120 - columnEnd), j = m.AddPlaneNode(6, beamEnd, 120), k = m.AddPlaneNode(7, 180 - beamEnd, 120), l = m.AddPlaneNode(8, 180, 120 - columnEnd);
            m.AddMember(new Member(1, a, i, col, Steel));
            m.AddMember(new Member(2, j, k, beam, Steel));
            m.AddMember(new Member(3, d, l, col, Steel));
            m.AddMember(new Member(4, i, b, col, stiff));
            m.AddMember(new Member(5, b, j, beam, stiff));
            m.AddMember(new Member(6, k, c, beam, stiff));
            m.AddMember(new Member(7, l, c, col, stiff));
        }
        else
        {
            var (x, z) = rigid ? (beamEnd, columnEnd) : (0, 0);
            m.AddMember(new Member(1, a, b, col, Steel) { OffsetAtEnd = new Vector3(0, 0, -z) });
            m.AddMember(new Member(2, b, c, beam, Steel) { OffsetAtStart = new Vector3(x, 0, 0), OffsetAtEnd = new Vector3(-x, 0, 0) });
            m.AddMember(new Member(3, d, c, col, Steel) { OffsetAtEnd = new Vector3(0, 0, -z) });
        }

        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(d));
        return (m, new LoadCase("P").Add(new NodalLoad(b, Fx: 100, Fz: -vertical)).Add(new NodalLoad(c, Fz: -vertical)));
    }

    /// <summary>
    /// Exemplo A.1, p. 437: pórtico em ângulo reto de chapa fina, P para cima na ponta. Flamba para fora do plano em 1,093 N
    /// (1,088 a 1,18 em outros elementos citados no livro). A flambagem linear só vê o esforço normal e não acha esse modo; em
    /// grandes deslocamentos, com 1% de força lateral, o patamar aparece.
    /// </summary>
    [Fact]
    public void Ex_A_1_portico_em_angulo_reto()
    {
        var m = new StructuralModel();
        var s = new Section("30×0,6", 18, 0.6 * 27000 / 12, 30 * 0.216 / 12, 30 * 0.216 / 3);
        var mat = new Material("chapa", 71240, 0, 71240 / 2.6);
        Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, 0, 0, 240), c = m.AddNode(3, 240, 0, 240);
        m.AddMember(new Member(1, a, b, s, mat));
        m.AddMember(new Member(2, b, c, s, mat));
        m.AddSupport(Support.Fixed(a));
        var load = new LoadCase("P").Add(new NodalLoad(c, Fy: 0.01, Fz: 1));
        Assert.Contains(BucklingAnalysis.Run(m, load).Diagnostics, d => d.Code == "FLAMBAGEM_SEM_FATOR_POSITIVO" && d.Message.Contains("flambagem lateral"));
        var path = LargeDisplacementAnalysis.RunArcLength(m, load,
            new ArcLengthOptions { InitialLoadFactor = 0.2, MaxLoadFactor = 5, MaxSteps = 60, Stop = q => q.Displacements[3].Uy > 25 }, memberDivisions: 4);
        TestModels.Near(1.093, path[^1].LoadFactor, relative: 0.02);
    }

    /// <summary>Exemplo A.2, p. 439-440: momento crítico clássico de duas vigas de 20 pés (kip·pol).</summary>
    [Theory]
    [InlineData(29.4, 623, 207, 10.9, 5150, 12300)] // W10×100
    [InlineData(30.0, 3620, 139, 5.29, 24000, 11100)] // W27×102
    public void Ex_A_2_momento_uniforme(double area, double iy, double iz, double j, double cw, double critical)
    {
        var (m, bars, n) = Line(new Section("W", area, iy, iz, j, WarpingConstant: cw), 240, 4);
        var load = new LoadCase("M").Add(new NodalLoad(n[0], My: 1)).Add(new NodalLoad(n[^1], My: -1));
        TestModels.Near(critical, LateralBucklingAnalysis.Run(bars, LinearStaticAnalysis.Run(m, load)).CriticalMoment, relative: 0.002);
    }
}
