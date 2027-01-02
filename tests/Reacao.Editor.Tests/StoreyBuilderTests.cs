using Reacao.Codes.Stability;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

// 4.4d: pavimentos e andares do γz e do B2 tirados do resultado. Pórtico plano de dois andares (3 m cada, vão de 6 m),
// pilares engastados: 100 kN e 10 kN no 1º pavimento, 50 kN e 5 kN no 2º. Pela estática (equilíbrio do trecho acima
// de cada corte), o 1º andar leva ΣN = 300 kN e ΣH = 15 kN, o 2º leva 100 kN e 5 kN; as cargas de cada pavimento voltam
// como foram aplicadas.
public sealed class StoreyBuilderTests
{
    private static (StructuralModel Model, CombinedResult Result) Frame(bool brace = false, double base2 = 0)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, base2);
        m.AddNode(3, 0, 0, 3);
        m.AddNode(4, 6, 0, 3);
        m.AddNode(5, 0, 0, 6);
        m.AddNode(6, 6, 0, 6);
        var id = 1;
        foreach (var (a, b) in new[] { (1, 3), (2, 4), (3, 5), (4, 6), (3, 4), (5, 6) })
            m.AddMember(new Member(id++, m.GetNode(a), m.GetNode(b), section, steel));
        if (brace)
            m.AddMember(new Member(id, m.GetNode(1), m.GetNode(4), section, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var lc = new LoadCase("F");
        lc.Add(new NodalLoad(m.GetNode(3), Fz: -100));
        lc.Add(new NodalLoad(m.GetNode(4), Fz: -100));
        lc.Add(new NodalLoad(m.GetNode(5), Fz: -50));
        lc.Add(new NodalLoad(m.GetNode(6), Fz: -50));
        lc.Add(new NodalLoad(m.GetNode(3), Fx: 10));
        lc.Add(new NodalLoad(m.GetNode(5), Fx: 5));
        m.AddLoadCase(lc);
        var c = m.AddCombination("ELU", (lc, 1.0));
        return (m, CombinationAnalysis.Run(m, c));
    }

    [Fact]
    public void Storeys_come_from_the_cuts_and_match_statics()
    {
        var (model, result) = Frame();
        var input = StoreyBuilder.Build(model, result, axis: 0)!;

        Assert.Equal([3.0, 6.0], input.Storeys.Select(s => s.Elevation));
        Assert.Equal(200, input.Storeys[0].VerticalLoad, 6);
        Assert.Equal(100, input.Storeys[1].VerticalLoad, 6);
        Assert.Equal(10, input.Storeys[0].HorizontalForce, 6);
        Assert.Equal(5, input.Storeys[1].HorizontalForce, 6);
        Assert.Equal(300, input.Drifts[0].AxialLoad, 6);
        Assert.Equal(15, input.Drifts[0].StoreyShear, 6);
        Assert.Equal(100, input.Drifts[1].AxialLoad, 6);
        Assert.Equal(5, input.Drifts[1].StoreyShear, 6);
        Assert.Equal(300, input.Drifts[0].FrameAxialLoad, 6); // pórtico sem diagonal: R_s com todos os pilares

        // Sem laje nem diafragma: γz e B2 pelo pórtico, com a média dos topos dele (aqui o pórtico é a estrutura toda).
        double Ux(int node) => result.Displacement(node).Ux;
        var u1 = (Ux(3) + Ux(4)) / 2;
        var u2 = (Ux(5) + Ux(6)) / 2;
        Assert.Equal(u1, input.Storeys[0].Displacement, 12);
        Assert.Equal((Ux(5) - Ux(3) + Ux(6) - Ux(4)) / 2, input.Drifts[1].Drift, 12);

        // γz da NBR 6118 (15.5.3) com os mesmos números, à mão.
        var expected = 1 / (1 - (200 * u1 + 100 * u2) / (10 * 3 + 5 * 6.0));
        Assert.Equal(expected, GlobalStability.GammaZ(input.Storeys).GammaZ, 9);
        Assert.Null(StoreyBuilder.Build(model, result, axis: 1)); // nenhuma força em Y
    }

    /// <summary>
    /// O mesmo pórtico com a base do segundo pilar 0,40 m mais funda: o primeiro andar continua levando ΣN = 300 kN e
    /// ΣH = 15 kN pela estática, e não só o pilar mais fundo. Antes o corte ficava na cota da base mais funda, com
    /// ΣN = 150 e ΣH pela metade, e o γz e o B2 saíam errados (até "instável").
    /// </summary>
    [Theory]
    [InlineData(-0.4)]
    [InlineData(0.4)]
    public void Bases_at_different_levels_all_enter_the_first_storey(double base2)
    {
        var (model, result) = Frame(base2: base2);
        var input = StoreyBuilder.Build(model, result, axis: 0)!;

        Assert.Equal(300, input.VerticalLoad, 6);
        Assert.Equal(15, input.HorizontalForce, 6);
        Assert.Equal(200, input.Storeys[0].VerticalLoad, 6);
        Assert.Equal(10, input.Storeys[0].HorizontalForce, 6);
        Assert.Equal(300, input.Drifts[0].AxialLoad, 6);
        Assert.Equal(15, input.Drifts[0].StoreyShear, 6);
        Assert.Equal(100, input.Drifts[1].AxialLoad, 6);
        var u1 = (result.Displacement(3).Ux + result.Displacement(4).Ux) / 2;
        Assert.Equal(u1, input.Drifts[0].Drift, 12); // pés engastados não andam
        var gz = GlobalStability.GammaZ(input.Storeys).GammaZ;
        Assert.InRange(gz, 1, 1.05);
        Assert.Contains(Reacao.Editor.Session.SafetyFixes.All, f => f.Pr == 1448 && f.Applies(model)); // aviso ao abrir
        Assert.DoesNotContain(Reacao.Editor.Session.SafetyFixes.All, f => f.Pr == 1448 && f.Applies(Frame().Model));
    }

    /// <summary>
    /// O α da NBR 6118 (15.5.2) usa a carga vertical característica N_k: na combinação 1,4·F o primeiro andar leva
    /// ΣN_d = 420 kN e o α recebe 300 kN, a soma do caso com fator 1.
    /// </summary>
    [Fact]
    public void Alpha_gets_the_characteristic_vertical_load()
    {
        var (model, unit) = Frame();
        var lc = model.LoadCases.Single();
        var design = model.AddCombination("ELU 1,4", (lc, 1.4));
        var combined = CombinationAnalysis.Run(model, design);
        var input = StoreyBuilder.Build(model, combined, axis: 0)!;

        Assert.Equal(420, input.VerticalLoad, 6);
        var cases = new Dictionary<string, IResultState> { [lc.Name] = unit };
        Assert.Equal(300, StoreyBuilder.CharacteristicVerticalLoad(model, input, design.Name, combined, cases), 6);
        Assert.Equal(420, StoreyBuilder.CharacteristicVerticalLoad(model, input, design.Name, combined, new Dictionary<string, IResultState>()), 6);
    }

    [Fact]
    public void Diagonal_marks_the_storey_as_braced()
    {
        var (model, result) = Frame(brace: true);
        var input = StoreyBuilder.Build(model, result, axis: 0)!;
        Assert.Equal(0, input.Drifts[0].FrameAxialLoad);
        Assert.Equal(100, input.Drifts[1].FrameAxialLoad, 6);
        Assert.Equal(300, input.Drifts[0].AxialLoad, 6);
    }

    /// <summary>
    /// Galpão de duas tesouras (pilares de 6 m, cumeeira a 7,5 m) com vigas de beiral no topo dos pilares e terças nas
    /// cotas intermediárias das tesouras: só o beiral é pavimento. Com níveis escolhidos, valem os níveis que têm nós.
    /// </summary>
    [Fact]
    public void Purlins_are_not_storeys_and_chosen_levels_win()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("s", 0.01, 2e-4, 2e-4, 1e-6);
        var id = 1;
        var nodes = new Dictionary<(double, double, double), Node>();
        Node N(double x, double y, double z) => nodes.TryGetValue((x, y, z), out var n) ? n : nodes[(x, y, z)] = m.AddNode(nodes.Count + 1, x, y, z);
        void Bar(Node a, Node b) => m.AddMember(new Member(id++, a, b, section, steel));
        foreach (var y in new[] { 0.0, 6.0 })
        {
            Bar(N(0, y, 0), N(0, y, 6));
            Bar(N(10, y, 0), N(10, y, 6));
            Bar(N(0, y, 6), N(5, y, 7.5));
            Bar(N(5, y, 7.5), N(10, y, 6));
            m.AddSupport(Support.Fixed(N(0, y, 0)));
            m.AddSupport(Support.Fixed(N(10, y, 0)));
        }

        Bar(N(0, 0, 6), N(0, 6, 6));
        Bar(N(10, 0, 6), N(10, 6, 6));
        Bar(N(5, 0, 7.5), N(5, 6, 7.5));

        Assert.Equal([6.0], StoreyBuilder.Levels(m).Levels);
        m.AddLevel(new Level("Térreo", 0));
        m.AddLevel(new Level("Cumeeira", 7.5));
        m.AddLevel(new Level("Sem nós", 9));
        Assert.Equal([7.5], StoreyBuilder.Levels(m).Levels);
    }

    /// <summary>
    /// Galpão com tesoura treliçada ligada ao pilar em dois pontos (banzo inferior a 5 m, superior a 5,5 m) e montantes com
    /// vigas longitudinais: um pavimento só, no topo do pilar. Um pilar que nasce numa viga continua valendo.
    /// </summary>
    [Fact]
    public void Truss_chords_and_posts_are_one_storey()
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("s", 0.01, 2e-4, 2e-4, 1e-6);
        var id = 1;
        var nodes = new Dictionary<(double, double, double), Node>();
        Node N(double x, double y, double z) => nodes.TryGetValue((x, y, z), out var n) ? n : nodes[(x, y, z)] = m.AddNode(nodes.Count + 1, x, y, z);
        void Bar(Node a, Node b) => m.AddMember(new Member(id++, a, b, section, steel));
        foreach (var y in new[] { 0.0, 5.0 })
        {
            foreach (var x in new[] { 0.0, 10.0 })
            {
                Bar(N(x, y, 0), N(x, y, 5));
                Bar(N(x, y, 5), N(x, y, 5.5));
                Bar(N(x, y, 5), N(5, y, 5));
                Bar(N(x, y, 5.5), N(5, y, 6));
                m.AddSupport(Support.Fixed(N(x, y, 0)));
            }

            Bar(N(5, y, 5), N(5, y, 6));
        }

        foreach (var (x, z) in new[] { (0.0, 5.0), (0.0, 5.5), (5.0, 6.0), (10.0, 5.0), (10.0, 5.5) })
            Bar(N(x, 0, z), N(x, 5, z));

        Assert.Equal([5.5], StoreyBuilder.Levels(m).Levels);

        Bar(N(5, 0, 5), N(5, 0, 8));
        Bar(N(5, 0, 8), N(8, 0, 8));
        Assert.Equal([5.5, 8.0], StoreyBuilder.Levels(m).Levels);
    }

    /// <summary>
    /// Pilar que passa pelo pavimento sem nó nele (galpão com mezanino): o pilar da esquerda vai inteiro de 0 a 6 m e o
    /// pavimento de 3 m é só o do pilar da direita, com um balanço de 3 m. Pela estática do trecho acima de cada corte,
    /// o 1º andar leva ΣN = 300 kN e ΣH = 15 kN e o 2º, 100 kN e 5 kN, como no pórtico com os dois pilares cortados.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Column_through_the_level_is_cut_by_its_internal_forces(int axis)
    {
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var section = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        var n = new[] { m.AddNode(1, 0, 0, 0), m.AddNode(2, 6, 0, 0), m.AddNode(4, 6, 0, 3), m.AddNode(5, 0, 0, 6), m.AddNode(6, 6, 0, 6), m.AddNode(7, 9, 0, 3) };
        var id = 1;
        foreach (var (a, b) in new[] { (1, 5), (2, 4), (4, 6), (5, 6), (4, 7) })
            m.AddMember(new Member(id++, m.GetNode(a), m.GetNode(b), section, steel));
        m.AddSupport(new Support(n[0], [true, true, true, true, true, true]));
        m.AddSupport(new Support(n[1], [true, true, true, true, true, true]));
        var lc = new LoadCase("F");
        lc.Add(new NodalLoad(m.GetNode(4), Fx: axis == 0 ? 10 : 0, Fy: axis == 1 ? 10 : 0, Fz: -100));
        lc.Add(new NodalLoad(m.GetNode(7), Fz: -100));
        lc.Add(new NodalLoad(m.GetNode(5), Fx: axis == 0 ? 5 : 0, Fy: axis == 1 ? 5 : 0, Fz: -50));
        lc.Add(new NodalLoad(m.GetNode(6), Fz: -50));
        m.AddLoadCase(lc);
        var result = CombinationAnalysis.Run(m, m.AddCombination("ELU", (lc, 1.0)));

        var input = StoreyBuilder.Build(m, result, axis)!;
        if (axis == 1)
        {
            // Em Y cada pilar é um pórtico (x = 0 e x = 6): o 1º andar sai em dois B2 cujas somas são as do corte; no 2º o
            // pórtico de x = 6 quase não leva cortante (o vento de cima está no outro) e fica de fora.
            Assert.Equal(3, input.Drifts.Count);
            Assert.Equal(300, input.Drifts[0].AxialLoad + input.Drifts[1].AxialLoad, 6);
            Assert.Equal(15, input.Drifts[0].StoreyShear + input.Drifts[1].StoreyShear, 6);
        }
        else
        {
            Assert.Equal(300, input.Drifts[0].AxialLoad, 6);
            Assert.Equal(15, input.Drifts[0].StoreyShear, 6);
            Assert.Equal(100, input.Drifts[1].AxialLoad, 6);
            Assert.Equal(5, input.Drifts[1].StoreyShear, 6);
        }

        Assert.Equal(200, input.Storeys[0].VerticalLoad, 6);
        Assert.Equal(10, input.Storeys[0].HorizontalForce, 6);
    }

    /// <summary>
    /// Cobertura sem diafragma: dois pilares em balanço (h = 6 m, EI e 2·EI) ligados no topo por uma escora rotulada
    /// na direção Y, vento H só no primeiro, em X. A escora não acopla os topos em X: u₁ = H·h³/(3·EI) e u₂ = 0 (viga em
    /// balanço, Timoshenko e Gere, Mecânica dos Sólidos, vol. 1). O andar do B2 e o pavimento do γz são os do pórtico
    /// carregado (a média do galpão, u₁/2, daria B2 e γz contra a segurança).
    /// </summary>
    [Fact]
    public void Roof_without_diaphragm_uses_the_most_flexible_frame()
    {
        const double h = 6, H = 10, P = 50;
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var weak = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        var strong = new Section("pilar forte", 0.01, 4e-4, 4e-4, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 6, 0);
        var ta = m.AddNode(3, 0, 0, h);
        var tb = m.AddNode(4, 0, 6, h);
        m.AddMember(new Member(1, a, ta, weak, steel));
        m.AddMember(new Member(2, b, tb, strong, steel));
        // Escora sem rigidez à torção (que, na direção Y, acoplaria os giros dos topos).
        var strut = new Section("escora", 0.01, 2e-4, 2e-4, 1e-12);
        m.AddMember(new Member(3, ta, tb, strut, steel) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var lc = new LoadCase("V").Add(new NodalLoad(ta, Fx: H, Fz: -P)).Add(new NodalLoad(tb, Fz: -P));
        m.AddLoadCase(lc);
        var c = m.AddCombination("ELU", (lc, 1.0));
        var input = StoreyBuilder.Build(m, CombinationAnalysis.Run(m, c), 0)!;

        var u = H * h * h * h / (3 * 200e6 * 2e-4);
        Assert.Equal(u, input.Drifts.Single().Drift, 1e-3 * u);
        Assert.Equal(u, input.Storeys.Single().Displacement, 1e-3 * u);
        Assert.Equal(u, input.TopDisplacement, 1e-3 * u);
        Assert.Equal(H, input.HorizontalForce, 1e-9);
    }

    /// <summary>
    /// Dois pórticos iguais sem diafragma (pilares em balanço de 6 m em y = 0 e y = 6, escora rotulada entre os topos),
    /// a mesma força H em X em cada um, um com o triplo da carga vertical. Cada topo anda u = H·h³/(3·EI) (Timoshenko e
    /// Gere, Mecânica dos Sólidos, vol. 1) e o B2 de cada pórtico é 1/(1 − (u/h)·(N/H)) (ABNT NBR 8800, anexo C, C.2.3,
    /// R_s = 0,85 com só pórtico rígido); o γz do pórtico pesado é 1/(1 − 3P·u/(H·h)) (ABNT NBR 6118, 15.5.3). Com as
    /// somas do galpão (4P e 2H) os dois sairiam os de 2P/H, contra a segurança.
    /// </summary>
    [Fact]
    public void Heavier_frame_governs_the_B2_without_diaphragm()
    {
        const double h = 6, H = 10, P = 400, ei = 200e6 * 2e-4;
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var column = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        var a = m.AddNode(1, 0, 0, 0);
        var b = m.AddNode(2, 0, 6, 0);
        var ta = m.AddNode(3, 0, 0, h);
        var tb = m.AddNode(4, 0, 6, h);
        m.AddMember(new Member(1, a, ta, column, steel));
        m.AddMember(new Member(2, b, tb, column, steel));
        var strut = new Section("escora", 0.01, 2e-4, 2e-4, 1e-12);
        m.AddMember(new Member(3, ta, tb, strut, steel) { ConnectionAtStart = EndConnection.Pinned, ConnectionAtEnd = EndConnection.Pinned });
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var lc = new LoadCase("V").Add(new NodalLoad(ta, Fx: H, Fz: -3 * P)).Add(new NodalLoad(tb, Fx: H, Fz: -P));
        m.AddLoadCase(lc);
        var input = StoreyBuilder.Build(m, CombinationAnalysis.Run(m, m.AddCombination("ELU", (lc, 1.0))), 0)!;

        var u = H * h * h * h / (3 * ei);
        Assert.Equal(2, input.Drifts.Count);
        Assert.All(input.Drifts, d => Assert.Equal(u, d.Drift, 1e-3 * u));
        Assert.Equal(3 * P, input.Drifts.Max(d => d.AxialLoad), 1e-6);
        var b2 = 1 / (1 - u / h * 3 * P / H / 0.85);
        Assert.Equal(b2, GlobalStability.Sway(input.Drifts).B2.Max(), 1e-3 * b2);
        var gz = 1 / (1 - 3 * P * u / (H * h));
        Assert.Equal(gz, GlobalStability.GammaZ(input.Storeys).GammaZ, 1e-3 * gz);
        Assert.Equal(u, input.TopDisplacement, 1e-3 * u);
    }

    /// <summary>
    /// Resultado com P-Delta: pavimentos e andares com o deslocamento de 1ª ordem (soma dos casos) e o de 2ª no andar, e a
    /// classificação pela razão medida (NBR 8800:2024, 4.10.4.8). Pórtico de um andar (h = 3 m, vão 6 m) com a viga rígida
    /// e pilares engastados (EI = 4·10⁴ kN·m²): com uma barra cúbica por pilar e a matriz de rigidez de tensões
    /// consistente, a rigidez lateral de cada pilar é 12EI/h³ − (6/5)·P/h (Cook, Malkus e Plesha, Concepts and
    /// Applications of Finite Element Analysis, 3. ed., 1989, 14.2), e u₂/u₁ = 1/(1 − P·h²/(10·EI)) = 1/0,9 com P = 4.444 kN.
    /// Cortante pequeno (0,5 kN, de duas forças opostas), como no prédio de concreto de cliente em que a fórmula do B2 deu
    /// "instável" com u₂/u₁ real de 1,02 (o andar dele vai no teste da GlobalStability).
    /// </summary>
    [Fact]
    public void Second_order_result_uses_first_order_drifts_and_the_measured_ratio()
    {
        const double h = 3, ei = 4e4, p = 4444.4444444;
        var m = new StructuralModel();
        var steel = new Material("aço", 200e6, 0, 77e6);
        var column = new Section("pilar", 0.01, 2e-4, 2e-4, 1e-6);
        var beam = new Section("viga", 1e4, 10, 10, 10);
        m.AddNode(1, 0, 0, 0);
        m.AddNode(2, 6, 0, 0);
        m.AddNode(3, 0, 0, h);
        m.AddNode(4, 6, 0, h);
        m.AddMember(new Member(1, m.GetNode(1), m.GetNode(3), column, steel));
        m.AddMember(new Member(2, m.GetNode(2), m.GetNode(4), column, steel));
        m.AddMember(new Member(3, m.GetNode(3), m.GetNode(4), beam, steel));
        m.AddSupport(new Support(m.GetNode(1), [true, true, true, true, true, true]));
        m.AddSupport(new Support(m.GetNode(2), [true, true, true, true, true, true]));
        var g = new LoadCase("G");
        g.Add(new NodalLoad(m.GetNode(3), Fz: -p));
        g.Add(new NodalLoad(m.GetNode(4), Fz: -p));
        g.Add(new NodalLoad(m.GetNode(3), Fx: 12));
        g.Add(new NodalLoad(m.GetNode(4), Fx: -11.5)); // andar empurrado de lá e de cá: cortante de 0,5 kN
        m.AddLoadCase(g);
        var c = m.AddCombination("ELU", (g, 1.0));
        Assert.Equal(ei, 200e6 * 2e-4, 6);

        var linear = LinearStaticAnalysis.Run(m, g);
        var second = PDeltaAnalysis.Run(m, LoadCase.FromCombination(c));
        var set = new ResultSet(1, m, [new ResultState("G", ResultKind.Case, linear), new ResultState("ELU", ResultKind.Combination, second)], []) { SecondOrder = true };
        var input = StoreyBuilder.For(set, 0)("ELU", second)!;
        var drift = Assert.Single(input.Drifts);
        Assert.Equal(0.5, drift.StoreyShear, 6);
        Assert.Equal(linear.Displacement(3).Ux, drift.Drift, 1e-4 * drift.Drift);
        Assert.Equal(second.Displacement(3).Ux, drift.SecondOrderDrift!.Value, 1e-4 * drift.Drift);
        Assert.Equal(linear.Displacement(3).Ux, input.Storeys[0].Displacement, 1e-4 * drift.Drift);

        var r = GlobalStability.Sway(input.Drifts);
        Assert.Equal(1 / (1 - p * h * h / (10 * ei)), r.Ratio, 1e-3); // 0,05% acima: o resto do pórtico (viga e pilares) não é ideal
        Assert.Equal(SwayClass.Medium, r.Class);

        // Sem P-Delta, o mesmo caminho devolve os deslocamentos do estado, sem a 2ª ordem.
        var firstOnly = StoreyBuilder.For(new ResultSet(1, m, [new ResultState("ELU", ResultKind.Combination, linear)], []) { SecondOrder = false }, 0)("ELU", linear)!;
        Assert.Null(firstOnly.Drifts[0].SecondOrderDrift);
    }

    /// <summary>
    /// Força horizontal que é resíduo da soma perto da força na outra direção (10⁻⁵ dela) não é força: o andar fica sem B2
    /// nessa direção, em vez de recusar "deslocamento contra a força" por micrômetros (galpão com vento por faixas a 0°:
    /// 3·10⁻⁴ kN em Y contra 51 kN em X).
    /// </summary>
    [Fact]
    public void Horizontal_residue_next_to_the_other_direction_is_not_a_force()
    {
        var (model, _) = Frame();
        var lc = model.LoadCases[0];
        lc.Add(new NodalLoad(model.GetNode(3), Fy: 1.5e-4));
        var result = CombinationAnalysis.Run(model, model.Combinations[0]);
        Assert.Null(StoreyBuilder.Build(model, result, axis: 1));
        Assert.NotNull(StoreyBuilder.Build(model, result, axis: 0));
    }
}
