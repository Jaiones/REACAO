using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Dinâmica: espectro de resposta, histórico no tempo e regime harmônico, contra os exemplos de verificação do
/// SAP2000 (COMPUTERS AND STRUCTURES, "Analysis Verification Examples for SAP2000 and CSiBridge", 2016).
/// </summary>
public class DynamicsTests
{
    private readonly ITestOutputHelper _out;

    public DynamicsTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// SAP2000, Exemplo 1-020 (Response Spectrum Analysis of a Two-Dimensional Rigid Frame): pórtico de dois andares de
    /// 120 in e vão de 240 in, pilares e viga do 1º andar com 2EI, do 2º com EI (E = 3000 ksi, I = 1000 in⁴), massas
    /// 2m e m só na direção X (m = 0,5182 kip·s²/in), espectro com 5% de amortecimento, combinação SRSS.
    /// Independente (Chopra, 1995, Exemplo 13.11, p. 521): T = 1,562 e 0,5868 s; Ux = 7,566 e 18,81 in;
    /// momentos de 12 624 e 6792 (pilar do 1º andar), 6024 e 5220 (2º), 9792 (viga do 1º) e 5220 kip·in (viga do 2º).
    /// SAP2000: 7,576 e 18,84 in; 12 636, 6793, 6023, 5222, 9810 e 5222 kip·in.
    /// </summary>
    /// <summary>
    /// Massa concentrada em poucos graus: balanço espacial de 10 m em 10 barras, com 1 t só na ponta (em X e em Y), ao
    /// lado de mil pilaretes sem massa que só aumentam o modelo para 6060 incógnitas; dois modos pedidos. A matriz de
    /// massa tem posto 2 e o subespaço de 10 vetores degenerava: o motor caía na solução completa e, acima de 6000
    /// incógnitas, parava com erro (estudo comparativo com o OpenSees, gap 1). Com a deflação o subespaço fica com as
    /// 2 direções que têm massa. Solução fechada: massa na ponta de balanço sem massa, k = 3·EI/L³ e T = 2π·√(m/k)
    /// (Clough e Penzien, Dynamics of Structures, 2ª ed., cap. 2), em cada direção com a sua inércia.
    /// </summary>
    [Fact]
    public void Modal_com_massa_concentrada_em_poucos_graus()
    {
        const double length = 10, e = 2.0e8, iy = 2.0e-4, iz = 5.0e-5, mass = 1.0;
        var model = new StructuralModel();
        // Área de cisalhamento nula: barra de Euler–Bernoulli, como a solução fechada.
        var section = new Section("balanço", 0.01, iy, iz, 1e-4);
        var material = new Material("aço", e, 0, e / 2.6);
        var nodes = Enumerable.Range(0, 11).Select(k => model.AddNode(k + 1, 0, 0, length * k / 10)).ToArray();
        for (var k = 0; k < 10; k++)
        {
            model.AddMember(new Member(k + 1, nodes[k], nodes[k + 1], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        for (var k = 0; k < 1000; k++)
        {
            var bottom = model.AddNode(100 + 2 * k, 1 + k % 40, 1 + k / 40, 0);
            var top = model.AddNode(101 + 2 * k, 1 + k % 40, 1 + k / 40, 3);
            model.AddMember(new Member(100 + k, bottom, top, section, material));
            model.AddSupport(Support.Fixed(bottom));
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var modes = ModalAnalysis.Run(
            model, 2, new ModalOptions { NodalMasses = new[] { new NodalMass(nodes[^1], mass) { X = mass, Y = mass, Z = 0 } }, MaterialMass = false }).Modes;
        _out.WriteLine($"{sw.Elapsed.TotalSeconds:F2} s: T1 = {modes[0].Period:R} s, T2 = {modes[1].Period:R} s");
        double Period(double inertia) => 2 * Math.PI * Math.Sqrt(mass / (3 * e * inertia / Math.Pow(length, 3)));
        Near(Period(iz), modes[0].Period, relative: 1e-9);
        Near(Period(iy), modes[1].Period, relative: 1e-9);
    }

    [Fact]
    public void SAP2000_1_020_espectro_de_resposta_em_portico_plano()
    {
        var mat = new Material("1-020", 3000);
        var ei = Section.Plane("EI", 1e4, 1000);
        var ei2 = Section.Plane("2EI", 1e4, 2000);
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, 0, 120);
        var n3 = model.AddPlaneNode(3, 0, 240);
        var n4 = model.AddPlaneNode(4, 240, 0);
        var n5 = model.AddPlaneNode(5, 240, 120);
        var n6 = model.AddPlaneNode(6, 240, 240);
        var n7 = model.AddPlaneNode(7, 120, 120);
        var n8 = model.AddPlaneNode(8, 120, 240);
        model.AddMember(new Member(1, n1, n2, ei2, mat));
        model.AddMember(new Member(2, n2, n3, ei, mat));
        model.AddMember(new Member(3, n4, n5, ei2, mat));
        model.AddMember(new Member(4, n5, n6, ei, mat));
        model.AddMember(new Member(5, n2, n7, ei2, mat));
        model.AddMember(new Member(6, n7, n5, ei2, mat));
        model.AddMember(new Member(7, n3, n8, ei, mat));
        model.AddMember(new Member(8, n8, n6, ei, mat));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        const double m = 0.5182;
        var masses = new[]
        {
            new NodalMass(n7, 0) { X = 2 * m },
            new NodalMass(n8, 0) { X = m },
        };

        var modal = ModalAnalysis.Run(model, 2, new ModalOptions { NodalMasses = masses });
        Near(1.562, modal.Modes[0].Period, relative: 3e-4);
        Near(0.5868, modal.Modes[1].Period, relative: 3e-4);
        Near(1.0, modal.Modes.Sum(x => x.MassRatio[0]), relative: 1e-9);

        var spectrum = new ResponseSpectrum(
            new[] { 0, 0.03, 0.125, 0.5868, 0.66, 1.562, 4.12, 10 },
            new[] { 0.5, 0.5, 1.355, 1.355, 1.355, 0.576, 0.218, 0.037 },
            Scale: 386.4);
        var r = ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, ModalCombination.Srss);

        Near(7.576, r.Displacement(2).Ux, relative: 1e-3);
        Near(18.84, r.Displacement(3).Ux, relative: 1e-3);
        Near(12636, r.InternalForcesAt(1, 0).My, relative: 1e-3);
        Near(6793, r.InternalForcesAt(1, 120).My, relative: 1e-3);
        Near(6023, r.InternalForcesAt(2, 0).My, relative: 1e-3);
        Near(5222, r.InternalForcesAt(2, 120).My, relative: 1e-3);
        Near(9810, r.InternalForcesAt(5, 0).My, relative: 1e-3);
        Near(5222, r.InternalForcesAt(7, 0).My, relative: 1e-3);
        // Independente (Chopra), que arredonda as acelerações espectrais.
        Near(7.566, r.Displacement(2).Ux, relative: 3e-3);
        Near(18.81, r.Displacement(3).Ux, relative: 3e-3);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-024 (Response Spectrum Analysis of a Three-Dimensional Moment Frame): pórtico espacial de dois
    /// andares de 13 ft, dois vãos de 35 ft em X e dois de 25 ft em Y, diafragma rígido por andar, massa de
    /// 6,2112 kip·s²/ft em X e Y num nó excêntrico (38; 27) de cada andar, espectro constante de 0,4 g em X,
    /// 4% de amortecimento. Independente (Peterson, 1981): períodos 0,2271; 0,2156; 0,0733; 0,0720 s e Ux do nó 29
    /// de 0,02014 (CQC), 0,02012 (SRSS), 0,02050 (ABS) e 0,02016 ft (10%).
    /// </summary>
    [Fact]
    public void SAP2000_1_024_espectro_de_resposta_em_portico_espacial_com_diafragmas()
    {
        // Só flexão e normal: a torção das barras entra com rigidez desprezível.
        var column = new Section("pilar", 4, 1.25, 1.25, 1e-8);
        var beam = new Section("viga", 5, 2.61, 1.67, 1e-8);
        var columnMaterial = new Material("pilar", 350000, 0, 1);
        var beamMaterial = new Material("viga", 500000, 0, 1);
        var model = new StructuralModel();
        var xs = new[] { 0.0, 35, 70 };
        var ys = new[] { 0.0, 25, 50 };
        var zs = new[] { 0.0, 13, 26 };
        var grid = new Node[3, 3, 3];
        var id = 0;
        for (var k = 0; k < 3; k++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var i = 0; i < 3; i++)
                {
                    grid[i, j, k] = model.AddNode(++id, xs[i], ys[j], zs[k]);
                }
            }
        }

        var memberId = 0;
        for (var j = 0; j < 3; j++)
        {
            for (var i = 0; i < 3; i++)
            {
                model.AddSupport(Support.Fixed(grid[i, j, 0]));
                for (var k = 0; k < 2; k++)
                {
                    model.AddMember(new Member(++memberId, grid[i, j, k], grid[i, j, k + 1], column, columnMaterial));
                }
            }
        }

        for (var k = 1; k < 3; k++)
        {
            for (var j = 0; j < 3; j++)
            {
                for (var i = 0; i < 2; i++)
                {
                    model.AddMember(new Member(++memberId, grid[i, j, k], grid[i + 1, j, k], beam, beamMaterial));
                    model.AddMember(new Member(++memberId, grid[j, i, k], grid[j, i + 1, k], beam, beamMaterial));
                }
            }
        }

        var masses = new List<NodalMass>();
        var centers = new List<Node>();
        for (var k = 1; k < 3; k++)
        {
            var center = model.AddNode(27 + k, 38, 27, zs[k]);
            centers.Add(center);
            // Nó sem barras: só Ux, Uy e Rz, que vêm do diafragma.
            model.AddSupport(new Support(center, new[] { false, false, true, true, true, false }));
            var level = new List<Node> { center };
            for (var j = 0; j < 3; j++)
            {
                for (var i = 0; i < 3; i++)
                {
                    level.Add(grid[i, j, k]);
                }
            }

            model.AddDiaphragm($"andar {k}", level.ToArray());
            masses.Add(new NodalMass(center, 6.2112) { Z = 0 });
        }

        var modal = ModalAnalysis.Run(model, 4, new ModalOptions { NodalMasses = masses });
        _out.WriteLine(string.Join("; ", modal.Modes.Select(m => m.Period.ToString("F5"))));
        Assert.Equal(4, modal.Modes.Count);
        Near(0.2271, modal.Modes[0].Period, relative: 3e-4);
        Near(0.2156, modal.Modes[1].Period, relative: 3e-4);
        Near(0.0733, modal.Modes[2].Period, relative: 8e-4);
        Near(0.0720, modal.Modes[3].Period, relative: 8e-4);

        var spectrum = ResponseSpectrum.Constant(0.4 * 32.2);
        double Ux(ModalCombination c) =>
            ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, c, damping: 0.04).Displacement(29).Ux;
        _out.WriteLine($"{Ux(ModalCombination.Cqc)} {Ux(ModalCombination.Srss)} {Ux(ModalCombination.Absolute)} {Ux(ModalCombination.TenPercent)}");
        Near(0.02014, Ux(ModalCombination.Cqc), relative: 5e-4);
        Near(0.02012, Ux(ModalCombination.Srss), relative: 5e-4);
        Near(0.02050, Ux(ModalCombination.Absolute), relative: 5e-4);
        Near(0.02016, Ux(ModalCombination.TenPercent), relative: 5e-4);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-025 (Response Spectrum Analysis of a Three-Dimensional Braced Frame): edifício em L de três
    /// andares de 12 ft com quatro pórticos contraventados iguais (dois vãos de 20 ft, só pilares e diagonais, tudo
    /// rotulado), diafragma rígido por andar e massa no centro de massa (33 ft 4 in; 33 ft 4 in):
    /// 1,24224 kip·s²/in em X e Y e 174 907,4 kip·in·s² em torno de Z. E = 29 500 ksi, A = 6 in².
    /// Espectro de El Centro (5%) em X, dois modos. Independente (Peterson, 1981): 3,0592 e 3,1188 Hz;
    /// Ux do topo 1,0329 (CQC), 0,7372 (SRSS) e 1,0423 in (ABS); Uy 0,1414 (CQC); Rz 0,000252 rad;
    /// normal no pilar 1: 279,48; 200,55; 281,99 kip; nas diagonais 4 e 6: 194,50; 139,57; 196,25 e
    /// 120,52; 86,48; 121,61 kip.
    /// </summary>
    [Fact]
    public void SAP2000_1_025_espectro_de_resposta_em_edificio_contraventado()
    {
        var mat = new Material("1-025", 29500);
        var sec = new Section("A = 6", 6, 1, 1, 1);
        var model = new StructuralModel();
        var nodeId = 0;
        var memberId = 0;
        var levels = new List<Node>[] { new(), new(), new() };

        // Cada pórtico: origem, direção em planta. Numeração do manual: nós 1 a 12 e barras 1 a 21 por pórtico.
        void Frame(double x0, double y0, double dx, double dy)
        {
            var n = new Node[4, 3];
            for (var level = 0; level < 4; level++)
            {
                for (var i = 0; i < 3; i++)
                {
                    n[level, i] = model.AddNode(++nodeId, x0 + 240 * i * dx, y0 + 240 * i * dy, 144.0 * level);
                    if (level == 0)
                    {
                        model.AddSupport(Support.Pinned(n[level, i]));
                    }
                    else
                    {
                        levels[level - 1].Add(n[level, i]);
                    }
                }
            }

            void Bar(Node a, Node b) => model.AddMember(new Member(++memberId, a, b, sec, mat, MemberBehavior.Truss));
            for (var level = 0; level < 3; level++)
            {
                for (var i = 0; i < 3; i++)
                {
                    Bar(n[level, i], n[level + 1, i]);              // pilares: 1 a 3
                }

                Bar(n[level, 0], n[level + 1, 1]);                  // 4
                Bar(n[level, 1], n[level + 1, 2]);                  // 5
                Bar(n[level, 1], n[level + 1, 0]);                  // 6
                Bar(n[level, 2], n[level + 1, 1]);                  // 7
            }
        }

        Frame(0, 0, 1, 0);          // pórtico 1: Y = 0
        Frame(0, 960, 1, 0);        // pórtico 2: Y = 80 ft
        // Pórtico 3 em X = 0: o pilar do canto é modelado duas vezes (como em Peterson), afastado 0,01 in do pórtico 2.
        Frame(0.01, 480, 0, 1);
        Frame(960, 0, 0, 1);        // pórtico 4: X = 80 ft

        var masses = new List<NodalMass>();
        Node? roof = null;
        for (var level = 0; level < 3; level++)
        {
            var center = model.AddNode(49 + level, 400, 400, 144.0 * (level + 1));
            model.AddSupport(new Support(center, new[] { false, false, true, true, true, false }));
            model.AddDiaphragm($"andar {level + 1}", new[] { center }.Concat(levels[level]).ToArray());
            masses.Add(new NodalMass(center, 1.24224) { Z = 0, InertiaZ = 174907.4 });
            roof = center;
        }

        var all = ModalAnalysis.Run(model, 20, new ModalOptions { NodalMasses = masses });
        Assert.Equal(9, all.Modes.Count);
        var modal = ModalAnalysis.Run(model, 2, new ModalOptions { NodalMasses = masses });
        Near(3.0592, modal.Modes[0].Frequency, relative: 5e-5);
        Near(3.1188, modal.Modes[1].Frequency, relative: 5e-5);

        var spectrum = new ResponseSpectrum(
            new[] { 0.01, 0.320640, 0.326887, 10 },
            new[] { 0.794273, 0.794273, 0.810009, 0.810009 },
            Scale: 386.4);
        ResponseSpectrumResult Run(ModalCombination c) => ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, c);
        var cqc = Run(ModalCombination.Cqc);
        var srss = Run(ModalCombination.Srss);
        var abs = Run(ModalCombination.Absolute);
        var top = roof!.Id;
        _out.WriteLine($"N1 {cqc.InternalForcesAt(1, 0).N} N4 {cqc.InternalForcesAt(4, 0).N} N6 {cqc.InternalForcesAt(6, 0).N}");

        Near(1.0329, cqc.Displacement(top).Ux, relative: 2e-4);
        Near(0.7372, srss.Displacement(top).Ux, relative: 2e-4);
        Near(1.0423, abs.Displacement(top).Ux, relative: 2e-4);
        Near(0.1414, cqc.Displacement(top).Uy, relative: 1e-3);
        Near(0.7372, srss.Displacement(top).Uy, relative: 2e-4);
        Near(1.0423, abs.Displacement(top).Uy, relative: 2e-4);
        Near(0.000252, cqc.Displacement(top).Rz, relative: 3e-3);
        Near(0.000252, srss.Displacement(top).Rz, relative: 3e-3);
        Near(279.48, cqc.InternalForcesAt(1, 0).N, relative: 2e-4);
        Near(200.55, srss.InternalForcesAt(1, 0).N, relative: 2e-4);
        Near(281.99, abs.InternalForcesAt(1, 0).N, relative: 2e-4);
        Near(194.50, cqc.InternalForcesAt(4, 0).N, relative: 2e-4);
        Near(139.57, srss.InternalForcesAt(4, 0).N, relative: 2e-4);
        Near(196.25, abs.InternalForcesAt(4, 0).N, relative: 2e-4);
        Near(120.52, cqc.InternalForcesAt(6, 0).N, relative: 2e-4);
        Near(86.48, srss.InternalForcesAt(6, 0).N, relative: 2e-4);
        Near(121.61, abs.InternalForcesAt(6, 0).N, relative: 2e-4);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-015 (Steady State Harmonic Loads): viga biengastada de 240 in, E = 3×10⁶ psi, I = 1000 in⁴,
    /// massa de 0,1 lb·s²/in² por comprimento, carga uniforme de 200·sen(300t) lb/in. Flecha máxima no meio:
    /// 0,0541 in (Paz, 1985, Exemplo 20.2, p. 434, com cinco modos); SAP2000 em regime permanente: 0,0544 in.
    /// </summary>
    [Fact]
    public void SAP2000_1_015_carga_harmonica_em_regime_permanente()
    {
        const int elements = 16;
        var mat = new Material("1-015", 3e6, MassDensity: 0.1 / 120);
        var sec = Section.Plane("12x10", 120, 1000);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, elements + 1).Select(i => model.AddPlaneNode(i + 1, 240.0 * i / elements, 0)).ToArray();
        var lc = new LoadCase("200 lb/in");
        for (var i = 0; i < elements; i++)
        {
            var m = model.AddMember(new Member(i + 1, nodes[i], nodes[i + 1], sec, mat));
            lc.Add(new MemberUniformLoad(m, LoadDirection.GlobalZ, 200));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[^1]));
        var mid = elements / 2 + 1;

        var r = HarmonicAnalysis.Run(model, lc, 300);

        Near(0.0544, r.Amplitude(x => x.Displacement(mid).Uz), relative: 2e-3);
        Near(0.0541, r.Amplitude(x => x.Displacement(mid).Uz), relative: 8e-3);

        // Mesma resposta pelo histórico modal com 1% de amortecimento depois de passar o transitório... e sem
        // amortecimento a parcela em quadratura é nula.
        Near(0, r.Quadrature.Displacement(mid).Uz, absolute: 1e-15);

        // Frequência bem abaixo da primeira natural: resposta quase estática.
        var slow = HarmonicAnalysis.Run(model, lc, 1e-3);
        var stat = LinearStaticAnalysis.Run(model, lc);
        Near(stat.Displacement(mid).Uz, slow.InPhase.Displacement(mid).Uz, relative: 1e-6);
        Near(stat.InternalForcesAt(1, 0).My, slow.InPhase.InternalForcesAt(1, 0).My, relative: 1e-6);
    }

    /// <summary>
    /// Regime permanente com amortecimento e histórico no tempo: oscilador de um grau de liberdade (balanço sem massa
    /// com massa na ponta) sob força F·sen(Ωt). Solução fechada (Chopra, Dynamics of Structures, cap. 3):
    /// amplitude = (F/k)/√((1 − r²)² + (2ζr)²), com r = Ω/ω. Os três métodos precisam dar o mesmo.
    /// </summary>
    [Fact]
    public void Oscilador_amortecido_harmonico_modal_e_direto_conferem_com_a_solucao_fechada()
    {
        const double l = 3, mass = 2.5, force = 10, zeta = 0.05;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerX(b));
        var k = 3 * EI / (l * l * l);
        var w = Math.Sqrt(k / mass);
        var omega = 0.8 * w;
        var ratio = omega / w;
        var exact = force / k / Math.Sqrt(Math.Pow(1 - ratio * ratio, 2) + Math.Pow(2 * zeta * ratio, 2));
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, mass) } };
        var lc = new LoadCase("F").Add(new NodalLoad(b, Fz: force));
        // Rayleigh só com a parcela de massa: ζ = a/(2ω).
        var alpha = 2 * zeta * w;

        var harmonic = HarmonicAnalysis.Run(model, lc, omega, masses, massProportional: alpha);
        Near(exact, harmonic.Amplitude(x => x.Displacement(2).Uz), relative: 1e-9);
        Near(exact * k * l, harmonic.Amplitude(x => x.Reaction(1).My), relative: 1e-9);

        var period = 2 * Math.PI / omega;
        var dt = period / 200;
        var sine = TimeFunction.Uniform(dt, Enumerable.Range(0, 200 * 61).Select(i => Math.Sin(omega * i * dt)).ToArray());
        var options = new TimeHistoryOptions
        {
            TimeStep = dt, Duration = 60 * period, Load = lc, LoadFunction = sine, MassProportional = alpha,
        };
        var modal = TimeHistoryAnalysis.RunModal(ModalAnalysis.Run(model, 1, masses), options);
        var direct = TimeHistoryAnalysis.RunDirect(model, options, masses);
        // Depois de 50 períodos o transitório já sumiu (e^(−ζωt) < 1e-6).
        double Steady(TimeHistoryResult r) => r.History(x => x.Displacement(2).Uz).Skip(200 * 50).Max(Math.Abs);
        Near(exact, Steady(modal), relative: 2e-4);
        Near(exact, Steady(direct), relative: 2e-3);
    }

    /// <summary>
    /// Carga aplicada de repente e mantida, sem amortecimento: u(t) = (F/k)·(1 − cos ωt), com máximo de 2F/k
    /// (Chopra, cap. 4; Logan, 4ª ed., seção 16.3). A integração modal é exata nos instantes calculados.
    /// </summary>
    [Fact]
    public void Carga_subita_dobra_o_deslocamento_estatico()
    {
        const double l = 3, mass = 2.5, force = 10;
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, l, 0);
        model.AddMember(new Member(1, a, b, PlaneSection, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.RollerX(b));
        var k = 3 * EI / (l * l * l);
        var w = Math.Sqrt(k / mass);
        var period = 2 * Math.PI / w;
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, mass) } };
        var options = new TimeHistoryOptions
        {
            TimeStep = period / 40,
            Duration = 2 * period,
            Load = new LoadCase("F").Add(new NodalLoad(b, Fz: force)),
            LoadFunction = new TimeFunction(new[] { 0.0, 10 * period }, new[] { 1.0, 1.0 }),
        };

        var modal = TimeHistoryAnalysis.RunModal(ModalAnalysis.Run(model, 1, masses), options);
        var u = modal.History(x => x.Displacement(2).Uz);
        for (var i = 0; i < u.Length; i += 7)
        {
            Near(force / k * (1 - Math.Cos(w * modal.Times[i])), u[i], relative: 1e-9, absolute: 1e-12);
        }

        Near(2 * force / k, u.Max(), relative: 1e-9);
        // Newmark com Δt = T/40: erro de período de cerca de 0,2%.
        var direct = TimeHistoryAnalysis.RunDirect(model, options, masses);
        Near(2 * force / k, direct.PeakAbsolute(x => x.Displacement(2).Uz), relative: 2e-3);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-022 (Two-Dimensional Moment Frame with Static and Dynamic Loads): pórtico de sete andares
    /// e dois vãos de 30 ft, E = 29 500 ksi, piso indeformável em cada nível e massa de 0,49 kip·s²/in por nível só em X.
    /// Referência (Engineering/Analysis Corporation e Computers/Structures International) e SAP2000:
    /// estático: Ux do topo 1,45076 in, normal de 69,99 kip e momento de 2324,68 kip·in na base do pilar 1;
    /// períodos: 1,2732; 0,4313; 0,2420; 0,1602; 0,1190; 0,0951; 0,0795 s (massa participante de 0,800 e 0,113 nos dois
    /// primeiros); espectro SRSS: 5,436 in, 261,7 kip, 9864 kip·in (referência 5,438; 261,8; 9868); CQC: 5,431; 261,5; 9916.
    /// Histórico com El Centro (8 s): o manual mostra que o modal e o direto, com o mesmo amortecimento de Rayleigh
    /// (0,3686 e 0,005127) e passo de 0,001 s, dão resultados idênticos; o teste confere essa identidade. Os valores
    /// absolutos do manual (5,486 in etc.) dependem do arquivo de registro do SAP2000, que não é público.
    /// </summary>
    [Fact]
    public void SAP2000_1_022_portico_de_sete_andares_estatico_espectro_e_historico()
    {
        var mat = new Material("1-022", 29500);
        Section S(string name, double area, double inertia) => Section.Plane(name, area, inertia);
        var w14x176 = S("W14X176", 51.7, 2150);
        var w14x211 = S("W14X211", 62.1, 2670);
        var w14x246 = S("W14X246", 72.3, 3230);
        var w14x287 = S("W14X287", 84.4, 3910);
        var w24x110 = S("W24X110", 32.5, 3330);
        var w24x130 = S("W24X130", 38.3, 4020);
        var w24x160 = S("W24X160", 47.1, 5120);
        var exterior = new[] { w14x246, w14x246, w14x246, w14x211, w14x211, w14x176, w14x176 };
        var interior = new[] { w14x287, w14x287, w14x287, w14x246, w14x246, w14x211, w14x211 };
        var beams = new[] { w24x160, w24x160, w24x130, w24x130, w24x110, w24x110, w24x110 };
        var heights = new[] { 0.0, 162, 324, 480, 636, 792, 948, 1104 };
        var lateral = new[] { 2.5, 5, 7.5, 10, 12.5, 15, 20 };

        var model = StructuralModel.Plane();
        var n = new Node[8, 3];
        for (var level = 0; level < 8; level++)
        {
            for (var i = 0; i < 3; i++)
            {
                n[level, i] = model.AddPlaneNode(3 * level + i + 1, 360.0 * i, heights[level]);
            }
        }

        var lat = new LoadCase("LAT");
        var masses = new List<NodalMass>();
        for (var i = 0; i < 3; i++)
        {
            model.AddSupport(Support.Fixed(n[0, i]));
            for (var story = 0; story < 7; story++)
            {
                // Numeração do manual: pilares 1 a 7, 8 a 14 e 15 a 21.
                model.AddMember(new Member(7 * i + story + 1, n[story, i], n[story + 1, i], i == 1 ? interior[story] : exterior[story], mat));
            }
        }

        for (var level = 1; level < 8; level++)
        {
            model.AddMember(new Member(21 + level, n[level, 0], n[level, 1], beams[level - 1], mat));
            model.AddMember(new Member(28 + level, n[level, 1], n[level, 2], beams[level - 1], mat));
            model.AddDiaphragm($"nível {level}", n[level, 1], n[level, 0], n[level, 2]);
            lat.Add(new NodalLoad(n[level, 0], Fx: lateral[level - 1]));
            masses.Add(new NodalMass(n[level, 1], 0) { X = 0.49 });
        }

        const int top = 22;
        double Ux(AnalysisResult r) => r.Displacement(top).Ux;
        double Axial(AnalysisResult r) => r.InternalForcesAt(1, 0).N;
        double Moment(AnalysisResult r) => r.InternalForcesAt(1, 0).My;

        var st = LinearStaticAnalysis.Run(model, lat);
        Near(1.45076, Ux(st), relative: 1e-5);
        Near(69.99, Math.Abs(Axial(st)), relative: 1e-4);
        Near(2324.68, Math.Abs(Moment(st)), relative: 1e-5);
        Assert.True(st.Equilibrium.IsSatisfied());

        var modal = ModalAnalysis.Run(model, 7, new ModalOptions { NodalMasses = masses });
        var periods = new[] { 1.2732, 0.4313, 0.2420, 0.1602, 0.1190, 0.0951, 0.0795 };
        Assert.Equal(7, modal.Modes.Count);
        for (var i = 0; i < 7; i++)
        {
            Near(periods[i], modal.Modes[i].Period, relative: 4e-4);
        }

        Near(0.800, modal.Modes[0].MassRatio[0], relative: 1e-3);
        Near(0.113, modal.Modes[1].MassRatio[0], relative: 5e-3);

        const double g = 386.4;
        var spectrum = new ResponseSpectrum(
            new[]
            {
                0.0769, 0.0795, 0.0800, 0.0833, 0.0870, 0.0909, 0.0951, 0.0952, 0.1000, 0.1053, 0.1111, 0.1176, 0.1190,
                0.1250, 0.1333, 0.1429, 0.1538, 0.1602, 0.1667, 0.1818, 0.2000, 0.2222, 0.2420, 0.2500, 0.2857, 0.3333,
                0.4000, 0.4313, 0.5000, 0.6667, 1.0000, 1.2730, 2.0000,
            },
            new[]
            {
                0.505311, 0.519598, 0.520045, 0.518093, 0.493366, 0.477599, 0.527825, 0.530631, 0.581609, 0.564412,
                0.523663, 0.572438, 0.588211, 0.627807, 0.665413, 0.636531, 0.905796, 0.804605, 0.787220, 0.943909,
                1.005620, 0.746135, 0.704753, 0.798052, 0.718264, 0.880624, 0.882996, 0.921167, 1.046620, 0.641750,
                0.482251, 0.258617, 0.160189,
            },
            Scale: g);
        var srss = ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, ModalCombination.Srss);
        var cqc = ResponseSpectrumAnalysis.Run(modal, spectrum, GroundDirection.X, ModalCombination.Cqc);
        _out.WriteLine($"SRSS {srss.Combine(Ux)} {srss.Combine(Axial)} {srss.Combine(Moment)}");
        _out.WriteLine($"CQC  {cqc.Combine(Ux)} {cqc.Combine(Axial)} {cqc.Combine(Moment)}");
        Near(5.436, srss.Combine(Ux), relative: 5e-4);
        Near(261.7, srss.Combine(Axial), relative: 5e-4);
        Near(9864, srss.Combine(Moment), relative: 5e-4);
        Near(5.431, cqc.Combine(Ux), relative: 5e-4);
        Near(261.5, cqc.Combine(Axial), relative: 5e-4);
        Near(9916, cqc.Combine(Moment), relative: 5e-4);

        // Histórico no tempo: El Centro N-S, 8 s.
        var record = TimeFunction.Uniform(ElCentro.Step, ElCentro.NorthSouth.Select(a => a * g).ToArray());
        var modalDamped = TimeHistoryAnalysis.RunModal(modal, new TimeHistoryOptions
        {
            TimeStep = 0.02, Duration = 8, GroundAcceleration = record, ModalDamping = 0.05,
        });
        _out.WriteLine($"MHIST1 {modalDamped.PeakAbsolute(Ux)} {modalDamped.PeakAbsolute(Axial)} {modalDamped.PeakAbsolute(Moment)}");

        var rayleigh = new TimeHistoryOptions
        {
            TimeStep = 0.001, Duration = 8, GroundAcceleration = record, MassProportional = 0.3686, StiffnessProportional = 0.005127,
        };
        var modalRayleigh = TimeHistoryAnalysis.RunModal(modal, rayleigh);
        var direct = TimeHistoryAnalysis.RunDirect(model, rayleigh, new ModalOptions { NodalMasses = masses });
        _out.WriteLine($"MHIST2 {modalRayleigh.PeakAbsolute(Ux)} {modalRayleigh.PeakAbsolute(Axial)} {modalRayleigh.PeakAbsolute(Moment)}");
        _out.WriteLine($"DHIST2 {direct.PeakAbsolute(Ux)} {direct.PeakAbsolute(Axial)} {direct.PeakAbsolute(Moment)}");

        // Modal e direto com o mesmo amortecimento e passo fino dão o mesmo (como MHIST2 e DHIST2 do manual).
        Near(modalRayleigh.PeakAbsolute(Ux), direct.PeakAbsolute(Ux), relative: 1e-4);
        Near(modalRayleigh.PeakAbsolute(Axial), direct.PeakAbsolute(Axial), relative: 1e-4);
        Near(modalRayleigh.PeakAbsolute(Moment), direct.PeakAbsolute(Moment), relative: 2e-4);
        // O arquivo ELCENTRO do SAP2000 é outra digitalização do registro: o espectro tabelado no exemplo fica 13%
        // acima do espectro do registro de Chopra no 1º modo (0,2586 g contra 0,2285 g em T = 1,273 s). Por isso o
        // histórico é conferido pela razão entre pico e espectro, que no manual é 5,486/5,436 = 1,01.
        var ownSpectrum = 0.2285 / 0.258617;
        Near(5.486 / 5.436, modalDamped.PeakAbsolute(Ux) / (srss.Combine(Ux) * ownSpectrum), relative: 0.02);
    }

    /// <summary>
    /// Histórico no tempo com movimento da base: osciladores de um grau de liberdade com 2% de amortecimento sob o
    /// registro de El Centro. Chopra, Dynamics of Structures, Figura 6.4.1: deformação máxima de 2,67 in para
    /// Tn = 0,5 s e de 5,97 in para Tn = 1 s.
    /// </summary>
    [Theory]
    [InlineData(0.5, 2.67)]
    [InlineData(1.0, 5.97)]
    public void Chopra_figura_6_4_1_oscilador_sob_El_Centro(double period, double peak)
    {
        const double l = 100, mass = 1;
        var w = 2 * Math.PI / period;
        var stiffness = mass * w * w;
        var mat = new Material("oscilador", 3 * 1.0);
        // Balanço com k = 3EI/L³ = rigidez pedida.
        var sec = Section.Plane("oscilador", 1e6, stiffness * l * l * l / 9);
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 0, l);
        model.AddMember(new Member(1, a, b, sec, mat));
        model.AddSupport(Support.Fixed(a));
        var masses = new ModalOptions { NodalMasses = new[] { new NodalMass(b, 0) { X = mass } } };
        var modal = ModalAnalysis.Run(model, 1, masses);
        Near(period, modal.Modes[0].Period, relative: 1e-6);
        var record = TimeFunction.Uniform(ElCentro.Step, ElCentro.NorthSouth.Select(x => x * 386.4).ToArray());

        var modalHistory = TimeHistoryAnalysis.RunModal(modal, new TimeHistoryOptions
        {
            TimeStep = 0.002, Duration = 8, GroundAcceleration = record, ModalDamping = 0.02,
        });
        Near(peak, modalHistory.PeakAbsolute(r => r.Displacement(2).Ux), relative: 8e-3);

        // Integração direta com o amortecimento de Rayleigh equivalente (só massa) e passo de 0,002 s.
        var direct = TimeHistoryAnalysis.RunDirect(
            model,
            new TimeHistoryOptions { TimeStep = 0.002, Duration = 8, GroundAcceleration = record, MassProportional = 2 * 0.02 * w },
            masses);
        Near(modalHistory.PeakAbsolute(r => r.Displacement(2).Ux), direct.PeakAbsolute(r => r.Displacement(2).Ux), relative: 2e-3);
    }

    /// <summary>
    /// SAP2000, Exemplo 1-023 (ASME Eigenvalue Problem): pórtico espacial de tubos de 2 in (diâmetro externo 2,375 in,
    /// parede 0,154 in) com 27,25 in × 17,25 in em planta e 18,625 in de altura, bases engastadas, massas nos 14 nós
    /// livres (25,35533E-03 lb·s²/in nos quatro cantos, 8,942228E-03 nos demais). Problema nº 1 da biblioteca de
    /// verificação da ASME (1972). Frequências independentes (Peterson, 1981; DeSalvo e Swanson, 1977), em Hz:
    /// 112, 116, 138, 218, 404, 423, 452, 554, 736, 762, 853, 894; SAP2000: 112, 117, 138, 218, 415, 434, 463, 561,
    /// 752, 777, 873, 914 (o manual aceita até 3% entre os dois). O Reação fica dentro de 1% das independentes.
    /// E = 27,9×10⁶ psi (o enunciado imprime 27 900), ν = 0,3; deformação por cortante com área de metade da seção.
    /// </summary>
    [Fact]
    public void SAP2000_1_023_portico_espacial_da_ASME()
    {
        const double outer = 2.375, wall = 0.154, e = 27.9e6;
        var inner = outer - 2 * wall;
        var area = Math.PI / 4 * (outer * outer - inner * inner);
        var inertia = Math.PI / 64 * (Math.Pow(outer, 4) - Math.Pow(inner, 4));
        var mat = new Material("ASME", e, 0, e / 2.6);
        // Tubo de parede fina: área de cisalhamento de metade da área.
        var sec = new Section("tubo 2 in", area, inertia, inertia, 2 * inertia, area / 2, area / 2);
        var model = new StructuralModel();
        var nodeId = 0;
        var memberId = 0;
        var masses = new List<NodalMass>();
        Node Add(double x, double y, double z, double mass)
        {
            var node = model.AddNode(++nodeId, x, y, z);
            if (mass > 0)
            {
                masses.Add(new NodalMass(node, mass));
            }

            return node;
        }

        void Bar(Node a, Node b) => model.AddMember(new Member(++memberId, a, b, sec, mat));
        const double corner = 25.35533e-3, other = 8.942228e-3;
        var tops = new Node[2, 2];
        for (var i = 0; i < 2; i++)
        {
            for (var j = 0; j < 2; j++)
            {
                var x = 27.25 * i;
                var y = 17.25 * j;
                var baseNode = Add(x, y, 0, 0);
                var mid = Add(x, y, 10, other);
                tops[i, j] = Add(x, y, 18.625, corner);
                model.AddSupport(Support.Fixed(baseNode));
                Bar(baseNode, mid);
                Bar(mid, tops[i, j]);
            }
        }

        for (var j = 0; j < 2; j++)
        {
            var a = Add(8.625, 17.25 * j, 18.625, other);
            var b = Add(18.625, 17.25 * j, 18.625, other);
            Bar(tops[0, j], a);
            Bar(a, b);
            Bar(b, tops[1, j]);
        }

        for (var i = 0; i < 2; i++)
        {
            var a = Add(27.25 * i, 8.625, 18.625, other);
            Bar(tops[i, 0], a);
            Bar(a, tops[i, 1]);
        }

        var modal = ModalAnalysis.Run(model, 24, new ModalOptions { NodalMasses = masses });
        _out.WriteLine(string.Join("; ", modal.Modes.Select(m => m.Frequency.ToString("F1"))));
        // Independente (Peterson; DeSalvo e Swanson), com três algarismos.
        var independent = new[] { 112.0, 116, 138, 218, 404, 423, 452, 554, 736, 762, 853, 894 };
        var sap = new[] { 112.0, 117, 138, 218, 415, 434, 463, 561, 752, 777, 873, 914 };
        for (var i = 0; i < independent.Length; i++)
        {
            Near(independent[i], modal.Modes[i].Frequency, relative: 1.1e-2);
            Near(sap[i], modal.Modes[i].Frequency, relative: 3e-2);
        }
    }

    /// <summary>
    /// Vibração em torno de um caso de rigidez com barras de um só sentido: massa entre dois tirantes que só
    /// resistem à tração, puxada para um lado pelo caso de rigidez. O tirante frouxo sai da estrutura também na
    /// dinâmica: ω² = E·A/(L·m), e não 2·E·A/(L·m); na resposta harmônica, u = F/(k − Ω²·m) com k = E·A/L
    /// (oscilador de um grau de liberdade; Chopra, Dynamics of Structures, 4ª ed., cap. 3).
    /// </summary>
    [Fact]
    public void Vibracao_e_resposta_harmonica_com_barra_frouxa_fora_da_estrutura()
    {
        const double span = 3, mass = 40, force = 5;
        var model = StructuralModel.Plane();
        var n1 = model.AddPlaneNode(1, 0, 0);
        var n2 = model.AddPlaneNode(2, span, 0);
        var n3 = model.AddPlaneNode(3, 2 * span, 0);
        model.AddMember(new Member(1, n1, n2, PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(2, n2, n3, PlaneSection, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        model.AddSupport(Support.RollerZ(n2));
        var pull = new LoadCase("puxa").Add(new NodalLoad(n2, Fx: 100));
        var options = new ModalOptions { NodalMasses = new[] { new NodalMass(n2, mass) }, MaterialMass = false, StiffnessCase = pull };
        var k = EA / span;
        var omega = ModalAnalysis.Run(model, 1, options).Modes[0].AngularFrequency;
        Near(Math.Sqrt(k / mass), omega, relative: 1e-9);

        var excitation = 0.6 * omega;
        var harmonic = HarmonicAnalysis.Run(model, new LoadCase("F").Add(new NodalLoad(n2, Fx: force)), excitation, options);
        Near(force / (k - excitation * excitation * mass), harmonic.Amplitude(r => r.Displacement(2).Ux), relative: 1e-9);
        Near(0, harmonic.InPhase.InternalForcesAt(2, span / 2).N, absolute: 1e-9);

        var spectrum = ResponseSpectrumAnalysis.Run(ModalAnalysis.Run(model, 1, options), ResponseSpectrum.Constant(2.0), GroundDirection.X);
        Near(2.0 / (omega * omega), Math.Abs(spectrum.Displacement(2).Ux), relative: 1e-9);
    }
}
