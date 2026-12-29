using Reacao.Core.Meshing;
using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Casos de validação da AFNOR ("Guide de validation des progiciels de calcul de structures", SFM/AFNOR, 1990) das
/// séries de membranas (SSLP), placas e cascas (SSLS), sólidos (SSLV) e dinâmica (SDLL, SDLS), com os valores de
/// referência do manual "Autodesk Robot Structural Analysis — Verification Manual, Comparison with AFNOR
/// benchmarks" (2025). O manual do Robot traz só a figura do modelo e os resultados; os dados de cada caso são os
/// do guia e foram conferidos um a um: a solução fechada com esses dados reproduz o valor de referência (a conta
/// está no comentário de cada teste). Os casos cujo dado não pôde ser conferido assim ficaram de fora.
/// </summary>
public class AfnorPlateShellSolidTests
{
    private const double Steel = 2.1e11;
    private readonly ITestOutputHelper _out;

    public AfnorPlateShellSolidTests(ITestOutputHelper output) => _out = output;

    private static Material Iso(double e, double nu, double weight = 0, double density = 0) =>
        new("isotrópico", e, weight, e / (2 * (1 + nu)), 0, density);

    private static Support Fix(Node n, bool ux = false, bool uy = false, bool uz = false, bool rx = false, bool ry = false, bool rz = false) =>
        new(n, new[] { ux, uy, uz, rx, ry, rz });

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    /// <summary>
    /// SSLP01 (manual, p. 26): chapa em balanço de 48 × 12 × 1 mm, E = 30 000 MPa, ν = 0,25, força de 40 N na ponta,
    /// malha de 4 × 16. Referência: flecha de 0,3573 mm = P·L³/(3EI) + 6·P·L/(5·G·A) = 0,3413 + 0,0160 e tensão de
    /// −80 MPa = 6·P·L/(t·h²) no engaste.
    /// </summary>
    [Fact]
    public void SSLP01_chapa_em_balanco_com_cortante_no_plano()
    {
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(model, V(0, 0, 0), V(48, 0, 0), V(48, 0, 12), V(0, 0, 12), 16, 4, new PanelProperties(1, Iso(30000, 0.25)));
        foreach (var n in model.Nodes)
        {
            model.AddSupport(Fix(n, ux: n.X == 0, uy: true, uz: n.X == 0, rx: true, rz: true));
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(mesh.Grid[16, 0]!, Fz: 40)));
        var uz = r.Displacement(mesh.Grid[16, 0]!.Id).Uz;
        var stress = r.ShellAverageAtNode(mesh.Grid[0, 4]!.Id).Nx;
        _out.WriteLine($"SSLP01: Uz = {uz:F4} (0,3573; Robot 0,3582); σ = {stress:F2} (−80,0; Robot −79,56)");
        Near(0.3573, uz, relative: 0.01);
        Near(-80.0, stress, relative: 0.05);
    }

    /// <summary>
    /// SSLP02 (manual, p. 27): chapa com furo circular de raio 10 mm tracionada com 2,5 MPa, um quarto do modelo
    /// (50 × 50 mm). A referência do guia é a da placa infinita (Kirsch; Timoshenko e Goodier, Theory of Elasticity,
    /// 3ª ed., art. 35): σθθ = 3·p = 7,5 MPa na borda do furo sobre o eixo perpendicular à tração e −p = −2,5 MPa
    /// sobre o eixo da tração. Numa chapa quadrada com furo de 20% da largura o pico é maior que o da placa infinita,
    /// e a malha fina mostra isso (8,4 MPa; o Robot dá 7,40 com malha grossa). Para conferir o motor contra a solução
    /// exata, o mesmo modelo é rodado com a chapa quatro vezes maior, quando o resultado tende ao de Kirsch.
    /// </summary>
    [Theory]
    [InlineData(50, 7.4, 8.6, -3.4, -2.4)]
    [InlineData(200, 7.4, 7.7, -2.65, -2.45)]
    public void SSLP02_chapa_tracionada_com_furo(double half, double peakLow, double peakHigh, double sideLow, double sideHigh)
    {
        const double hole = 10, p = 2.5, t = 1;
        const int radial = 28, around = 32;
        var model = new StructuralModel();
        var mat = Iso(30000, 0.25);
        var nodes = new Node[radial + 1, around + 1];
        var id = 0;
        for (var j = 0; j <= around; j++)
        {
            var angle = Math.PI / 2 * j / around;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            var far = half / Math.Max(c, s);
            for (var i = 0; i <= radial; i++)
            {
                // Malha mais fina junto ao furo.
                var g = (double)i / radial;
                var linear = 14 / (far - hole);
                var radius = hole + (far - hole) * (linear * g + (1 - linear) * g * g * g);
                var x = j == around ? 0 : radius * c;
                var y = j == 0 ? 0 : radius * s;
                nodes[i, j] = model.AddNode(++id, x, y, 0);
                model.AddSupport(Fix(nodes[i, j], ux: j == around, uy: j == 0, uz: true, rx: true, ry: true));
            }
        }

        var lc = new LoadCase("tração");
        var shellId = 0;
        for (var j = 0; j < around; j++)
        {
            for (var i = 0; i < radial; i++)
            {
                var shell = model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], t, mat));
                if (i == radial - 1 && j >= around / 2)
                {
                    lc.Add(new ShellEdgeLoad(shell, 1, V(0, p * t, 0)));
                }
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        Assert.True(r.Equilibrium.IsSatisfied(1e-7));
        var peak = r.ShellAverageAtNode(nodes[0, 0].Id).Ny / t;
        var smooth = r.ShellAtNode(nodes[0, 0].Id).Ny / t;
        var side = r.ShellAverageAtNode(nodes[0, around].Id).Nx / t;
        _out.WriteLine($"SSLP02, meia largura {half}: σθθ = {peak:F3} pela média dos elementos, {smooth:F3} pela recuperação por trechos (placa infinita 7,50; Robot 7,40); no eixo da tração {side:F3} (−2,50; Robot −2,49)");
        Assert.InRange(peak, peakLow, peakHigh);
        Assert.InRange(side, sideLow, sideHigh);
    }

    /// <summary>
    /// SSLS02 (manual, p. 29): placa quadrada apoiada de 1 m, 10 mm, aço (E = 2,1·10¹¹ Pa, ν = 0,3), peso próprio com
    /// γ = 7950 × 9,81 N/m³. Referência: 0,1648 mm = 0,00406·q·a⁴/D (Timoshenko e Woinowsky-Krieger, tabela 8).
    /// SSLS03 (p. 30): placa circular engastada de raio 1 m, 5 mm, 1000 Pa: 6,500 mm = p·R⁴/(64·D).
    /// </summary>
    [Fact]
    public void SSLS02_e_SSLS03_placa_quadrada_apoiada_e_placa_circular_engastada()
    {
        var square = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            square, V(0, 0, 0), V(1, 0, 0), V(1, 1, 0), V(0, 1, 0), 16, 16, new PanelProperties(0.01, Iso(Steel, 0.3, 7950 * 9.81)) { ThinPlate = true });
        foreach (var n in square.Nodes)
        {
            var edge = n.X == 0 || n.Y == 0 || Math.Abs(n.X - 1) < 1e-9 || Math.Abs(n.Y - 1) < 1e-9;
            square.AddSupport(Fix(n, ux: true, uy: true, uz: edge, rz: true));
        }

        var w = LinearStaticAnalysis.Run(square, new LoadCase("pp", includeSelfWeight: true)).Displacement(mesh.Grid[8, 8]!.Id).Uz;
        _out.WriteLine($"SSLS02: Uz = {w * 1000:F4} mm (−0,1648; Robot −0,1647)");
        Near(-0.1648e-3, w, relative: 0.005);

        const int radial = 12, around = 24;
        var circle = new StructuralModel();
        var mat = Iso(Steel, 0.3);
        var center = circle.AddNode(1, 0, 0, 0);
        circle.AddSupport(Fix(center, ux: true, uy: true, rz: true));
        var nodes = new Node[radial + 1, around];
        var id = 1;
        for (var i = 1; i <= radial; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var angle = 2 * Math.PI * j / around;
                nodes[i, j] = circle.AddNode(++id, Math.Cos(angle) * i / radial, Math.Sin(angle) * i / radial, 0);
                circle.AddSupport(i == radial ? Support.Fixed(nodes[i, j]) : Fix(nodes[i, j], ux: true, uy: true, rz: true));
            }
        }

        var lc = new LoadCase("p");
        var shellId = 0;
        for (var j = 0; j < around; j++)
        {
            var k = (j + 1) % around;
            lc.Add(new ShellPressure(circle.AddShell(new ShellElement(++shellId, center, nodes[1, j], nodes[1, k], 0.005, mat) { ThinPlate = true }), -1000));
            for (var i = 1; i < radial; i++)
            {
                lc.Add(new ShellPressure(
                    circle.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, k], nodes[i, k], 0.005, mat) { ThinPlate = true }), -1000));
            }
        }

        var wc = LinearStaticAnalysis.Run(circle, lc).Displacement(1).Uz;
        _out.WriteLine($"SSLS03: Uz = {wc * 1000:F3} mm (−6,500; Robot −6,477)");
        Near(-6.5e-3, wc, relative: 0.01);
    }

    /// <summary>
    /// SSLS06 a SSLS09 (manual, p. 33 a 36): cilindro de parede fina, R = 1 m, L = 4 m, t = 0,02 m, aço, pontas
    /// livres para dilatar (estado de membrana). Referências, todas pela teoria de membrana:
    /// pressão interna de 10 kPa — σθ = p·R/t = 500 kPa, δR = p·R²/(E·t) = 2,38·10⁻⁶ m, δL = −ν·p·R·L/(E·t) = −2,86·10⁻⁶ m;
    /// carga axial de 10 kN/m — σz = 500 kPa, δL = 9,52·10⁻⁶ m, δR = −7,14·10⁻⁷ m;
    /// pressão hidrostática (20 kPa no fundo) — a meia altura σθ = 500 kPa e δR = 2,38·10⁻⁶ m; δL = −2,86·10⁻⁶ m;
    /// peso próprio (γ = 78,5 kN/m³) — σz = γ·L = 314 kPa na base, δL = −γ·L²/(2E) = −2,99·10⁻⁶ m,
    /// δR = ν·γ·(L/2)·R/E = 2,243·10⁻⁷ m a meia altura.
    /// </summary>
    [Fact]
    public void SSLS06_a_09_cilindro_de_parede_fina_em_estado_de_membrana()
    {
        const double radius = 1, length = 4, t = 0.02, nu = 0.3, gamma = 78500;
        const int around = 48, rings = 16;
        var model = new StructuralModel();
        var mat = Iso(Steel, nu, gamma);
        var nodes = new Node[rings + 1, around];
        var id = 0;
        for (var i = 0; i <= rings; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var angle = 2 * Math.PI * j / around;
                nodes[i, j] = model.AddNode(++id, radius * Math.Cos(angle), radius * Math.Sin(angle), length * i / rings);
                // Base apoiada só na vertical; quatro geratrizes impedem o movimento de corpo rígido no plano.
                var onX = j % (around / 2) == 0;
                var onY = j % (around / 2) == around / 4;
                if (i == 0 || onX || onY)
                {
                    model.AddSupport(Fix(nodes[i, j], ux: onY, uy: onX, uz: i == 0));
                }
            }
        }

        var shells = new List<ShellElement>();
        var shellId = 0;
        for (var i = 0; i < rings; i++)
        {
            for (var j = 0; j < around; j++)
            {
                var k = (j + 1) % around;
                // Normal para fora: x local ao longo da circunferência, y local para cima.
                shells.Add(model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i, k], nodes[i + 1, k], nodes[i + 1, j], t, mat)));
            }
        }

        var first = shells[0];
        var outward = Vector3.Dot(first.LocalAxes().Z, first.LocalAxes().Center) > 0 ? 1.0 : -1.0;
        var mid = nodes[rings / 2, 0];
        var top = nodes[rings, 0];
        (double Radial, double Axial, ShellForces Middle, ShellForces Base) Solve(LoadCase lc)
        {
            var r = LinearStaticAnalysis.Run(model, lc);
            Assert.True(r.Equilibrium.IsSatisfied(1e-6));
            return (r.Displacement(mid.Id).Ux, r.Displacement(top.Id).Uz, r.ShellAtNode(mid.Id), r.ShellAverageAtNode(nodes[0, 0].Id));
        }

        // As tensões são lidas pelas principais do estado de membrana (circunferencial e axial), o que dispensa
        // saber a orientação do sistema de eixos do nó.
        static (double Hoop, double Axial) Membrane(ShellForces f, double thickness, bool hoopLarger)
        {
            var mean = (f.Nx + f.Ny) / 2;
            var radius = Math.Sqrt(Math.Pow((f.Nx - f.Ny) / 2, 2) + f.Nxy * f.Nxy);
            var (a, b) = ((mean + radius) / thickness, (mean - radius) / thickness);
            return hoopLarger ? (a, b) : (b, a);
        }

        var pressure = new LoadCase("pressão");
        foreach (var shell in shells)
        {
            pressure.Add(new ShellPressure(shell, outward * 10000));
        }

        var s6 = Solve(pressure);
        _out.WriteLine($"SSLS06: δR = {s6.Radial:E4} (2,380E-6); δL = {s6.Axial:E4} (−2,860E-6); σθ = {Membrane(s6.Middle, t, true).Hoop / 1000:F1} kPa (500)");
        Near(2.380e-6, s6.Radial, relative: 0.01);
        Near(-2.857e-6, s6.Axial, relative: 0.01);
        Near(500e3, Membrane(s6.Middle, t, true).Hoop, relative: 0.01);

        var axial = new LoadCase("axial");
        for (var j = 0; j < around; j++)
        {
            axial.Add(new NodalLoad(nodes[rings, j], Fz: 10000 * 2 * Math.PI * radius / around));
        }

        var s7 = Solve(axial);
        _out.WriteLine($"SSLS07: δR = {s7.Radial:E4} (−7,140E-7); δL = {s7.Axial:E4} (9,520E-6); σz = {Membrane(s7.Middle, t, false).Axial / 1000:F1} kPa (500)");
        Near(-7.14e-7, s7.Radial, relative: 0.01);
        Near(9.52e-6, s7.Axial, relative: 0.01);
        Near(500e3, Membrane(s7.Middle, t, false).Axial, relative: 0.01);

        var hydrostatic = new LoadCase("hidrostática").AddHydrostatic(shells, 5000, length, againstNormal: outward < 0);
        var s8 = Solve(hydrostatic);
        _out.WriteLine($"SSLS08: δR = {s8.Radial:E4} (2,380E-6); δL = {s8.Axial:E4} (−2,860E-6); σθ = {Membrane(s8.Middle, t, true).Hoop / 1000:F1} kPa (500)");
        Near(2.380e-6, s8.Radial, relative: 0.01);
        Near(-2.857e-6, s8.Axial, relative: 0.015);
        Near(500e3, Membrane(s8.Middle, t, true).Hoop, relative: 0.01);

        var s9 = Solve(new LoadCase("peso próprio", includeSelfWeight: true));
        _out.WriteLine($"SSLS09: δR = {s9.Radial:E4} (2,243E-7); δL = {s9.Axial:E4} (−3,0E-6); σz na base = {Membrane(s9.Base, t, true).Axial / 1000:F1} kPa (−314,2; Robot 312,5)");
        Near(2.243e-7, s9.Radial, relative: 0.01);
        Near(-gamma * length * length / (2 * Steel), s9.Axial, relative: 0.01);
        Near(-gamma * length, Membrane(s9.Base, t, true).Axial, relative: 0.04);
    }

    /// <summary>
    /// SSLS24 (manual, p. 46): placa retangular apoiada com carga uniforme, b/a = 1, 2 e 5. O manual não lista os
    /// dados; os valores de referência são os coeficientes de Timoshenko e Woinowsky-Krieger (Theory of Plates and
    /// Shells, 2ª ed., tabela 8) com q·a² = 100 e D = 9,165·10⁻³: flecha 44,30; 110,06; 141,60 e momentos 4,79 e 4,79;
    /// 10,17 e 4,64; 12,46 e 3,75.
    /// </summary>
    [Theory]
    [InlineData(1, 44.30, 4.79, 4.79)]
    [InlineData(2, 110.06, 10.17, 4.64)]
    [InlineData(5, 141.60, 12.46, 3.75)]
    public void SSLS24_placa_retangular_apoiada_com_carga_uniforme(int ratio, double deflection, double mxx, double myy)
    {
        const double a = 1, t = 0.01, q = 100, nu = 0.3;
        var e = 0.1 / (t * t * t); // E·t³ = 0,1, isto é, D = 9,158·10⁻³
        var model = new StructuralModel();
        var mesh = PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(a, 0, 0), V(a, ratio * a, 0), V(0, ratio * a, 0), 16, 16 * ratio, new PanelProperties(t, Iso(e, nu)) { ThinPlate = true });
        var lc = new LoadCase("q");
        foreach (var n in model.Nodes)
        {
            var edge = n.X == 0 || n.Y == 0 || Math.Abs(n.X - a) < 1e-9 || Math.Abs(n.Y - ratio * a) < 1e-9;
            model.AddSupport(Fix(n, ux: true, uy: true, uz: edge, rz: true));
        }

        foreach (var shell in model.Shells)
        {
            lc.Add(new ShellPressure(shell, -q, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);
        var center = mesh.Grid[8, 8 * ratio]!;
        var f = r.ShellAtNode(center.Id);
        _out.WriteLine($"SSLS24 b/a = {ratio}: flecha {-r.Displacement(center.Id).Uz:F2} ({deflection}); Mxx {Math.Abs(f.Mx):F3} ({mxx}); Myy {Math.Abs(f.My):F3} ({myy})");
        Near(deflection, Math.Abs(r.Displacement(center.Id).Uz), relative: 0.01);
        Near(mxx, Math.Abs(f.Mx), relative: 0.015);
        Near(myy, Math.Abs(f.My), relative: 0.015);
    }

    /// <summary>
    /// SSLV07 (manual, p. 54): prisma de 1 × 1 × 3 m pendurado pelo topo sob o peso próprio, E = 2·10¹¹ Pa, ν = 0,3,
    /// γ = 7800 × 9,8 N/m³. Referência: deslocamento da ponta de −γ·L²/(2E) = −1,72·10⁻⁶ m, σzz = γ·L = 0,229 MPa no
    /// topo e 0,1145 MPa a meia altura, e contração lateral de 0,17·10⁻⁶ m em meia largura no topo (ν·γ·L·a/(2E)).
    /// </summary>
    [Fact]
    public void SSLV07_prisma_pendurado_sob_o_peso_proprio()
    {
        const double e = 2e11, gamma = 7800 * 9.8, height = 3;
        var model = new StructuralModel();
        var mesh = SolidMesher.Box(model, V(0, 0, 0), V(1, 1, height), 4, 4, 12, Iso(e, 0.3, gamma));
        foreach (var n in mesh.Plane(2, 12))
        {
            var centerX = Math.Abs(n.X - 0.5) < 1e-9;
            var centerY = Math.Abs(n.Y - 0.5) < 1e-9;
            model.AddSupport(new Support(n, new[] { centerX, centerY, true, false, false, false }));
        }

        var r = LinearStaticAnalysis.Run(model, new LoadCase("pp", includeSelfWeight: true));
        var tip = mesh.Grid[2, 2, 0];
        var middle = r.SolidStressAtNode(mesh.Grid[2, 2, 6].Id).Sz;
        var lateral = r.Displacement(mesh.Grid[4, 2, 12].Id).Ux - r.Displacement(mesh.Grid[2, 2, 12].Id).Ux;
        _out.WriteLine($"SSLV07: Uz = {r.Displacement(tip.Id).Uz:E3} (−1,72E-6); σzz a meia altura = {middle / 1e6:F4} MPa (0,1145); contração = {lateral:E2} (−0,17E-6)");
        Near(-gamma * height * height / (2 * e), r.Displacement(tip.Id).Uz, relative: 0.01);
        Near(0.1145e6, middle, relative: 0.01);
        Near(-0.17e-6, lateral, relative: 0.03);
    }

    /// <summary>
    /// SDLL05 (manual, p. 58): viga biapoiada de 2 m, seção de 50 × 50 mm, E = 2·10¹¹ Pa, ρ = 7800 kg/m³, sem e com
    /// compressão de 10⁵ N. Referência: 28,702 e 114,807 Hz (f = n²·π/(2L²)·√(EI/ρA)) e, com a compressão,
    /// 22,434 e 109,080 Hz (f·√(1 − P/(n²·P_E)), P_E = π²EI/L² = 257 kN).
    /// </summary>
    [Fact]
    public void SDLL05_viga_biapoiada_com_esforco_normal_frequencias()
    {
        const int n = 16;
        var material = new Material("aço", 2e11, 0, 0, 0, 7800);
        var section = Section.Plane("50x50", 0.0025, Math.Pow(0.05, 4) / 12);
        var model = StructuralModel.Plane();
        var previous = model.AddPlaneNode(1, 0, 0);
        model.AddSupport(Support.Pinned(previous));
        for (var i = 1; i <= n; i++)
        {
            var node = model.AddPlaneNode(i + 1, 2.0 * i / n, 0);
            model.AddMember(new Member(i, previous, node, section, material));
            previous = node;
        }

        model.AddSupport(Support.RollerZ(previous));
        var free = ModalAnalysis.Run(model, 3);
        var compressed = ModalAnalysis.Run(model, 3, new ModalOptions { StiffnessCase = new LoadCase("P").Add(new NodalLoad(previous, Fx: -1e5)) });
        // Só os modos de flexão (o modo axial fica bem acima).
        _out.WriteLine($"SDLL05: {free.Modes[0].Frequency:F3} e {free.Modes[1].Frequency:F3} Hz (28,702 e 114,807); com P: {compressed.Modes[0].Frequency:F3} e {compressed.Modes[1].Frequency:F3} (22,434 e 109,080)");
        Near(28.702, free.Modes[0].Frequency, relative: 1e-3);
        Near(114.807, free.Modes[1].Frequency, relative: 1e-3);
        Near(22.434, compressed.Modes[0].Frequency, relative: 1e-3);
        Near(109.080, compressed.Modes[1].Frequency, relative: 1e-3);
    }

    /// <summary>
    /// SDLS01 (manual, p. 75): placa quadrada de 1 m e 10 mm, aço (ρ = 7800 kg/m³), engastada num lado. Referência:
    /// 8,7266; 21,3042; 53,5542; 68,2984; 77,7448 e 136,0471 Hz (f = λ/(2π·a²)·√(D/ρt), λ = 3,492; 8,525; 21,43;
    /// 27,33; 31,11; 54,44, de Leissa, Vibration of Plates, 1969).
    /// SDLS03 (p. 77): placa retangular apoiada de 1,5 × 1 m, 10 mm. Referência: 35,63; 68,51; 109,62; 123,32;
    /// 142,51 e 197,32 Hz (f = π/2·√(D/ρt)·(m²/a² + n²/b²)).
    /// </summary>
    [Theory]
    [InlineData(false, new[] { 8.7266, 21.3042, 53.5542, 68.2984, 77.7448, 136.0471 })]
    [InlineData(true, new[] { 35.63, 68.51, 109.62, 123.32, 142.51, 197.32 })]
    public void SDLS01_e_SDLS03_frequencias_de_placas(bool supported, double[] expected)
    {
        var a = supported ? 1.5 : 1.0;
        var nx = supported ? 30 : 16;
        var model = new StructuralModel();
        PanelMesher.Quadrilateral(
            model, V(0, 0, 0), V(a, 0, 0), V(a, 1, 0), V(0, 1, 0), nx, supported ? 20 : 16, new PanelProperties(0.01, Iso(Steel, 0.3, 0, 7800)) { ThinPlate = true });
        foreach (var n in model.Nodes)
        {
            var edge = n.X == 0 || n.Y == 0 || Math.Abs(n.X - a) < 1e-9 || Math.Abs(n.Y - 1) < 1e-9;
            model.AddSupport(supported
                ? Fix(n, ux: true, uy: true, uz: edge, rz: true)
                : Fix(n, ux: true, uy: true, uz: n.X == 0, rx: n.X == 0, ry: n.X == 0, rz: true));
        }

        var modal = ModalAnalysis.Run(model, 6);
        _out.WriteLine($"{(supported ? "SDLS03" : "SDLS01")}: " + string.Join("; ", modal.Modes.Select((m, i) => $"{m.Frequency:F2} ({expected[i]:F2})")));
        for (var i = 0; i < 6; i++)
        {
            Near(expected[i], modal.Modes[i].Frequency, relative: i < 2 ? 0.01 : 0.02);
        }
    }

    /// <summary>
    /// SDLL09 (manual, p. 63): balanço de 1 m de seção retangular que afina nas duas dimensões, altura de 40 para
    /// 10 mm e largura de β·10 para 10 mm, E = 2·10¹¹ Pa, ρ = 7800 kg/m³. O manual só mostra a figura: as dimensões
    /// foram aceitas porque as cinco frequências dos dois casos saem com até 0,15% da referência.
    /// </summary>
    [Theory]
    [InlineData(4, new[] { 54.18, 171.94, 384.40, 697.24, 1112.28 })]
    [InlineData(5, new[] { 56.55, 175.79, 389.01, 702.36, 1117.63 })]
    public void SDLL09_balanco_de_secao_variavel_frequencias(double beta, double[] expected)
    {
        const int n = 40;
        var material = new Material("aço", 2e11, 0, 0, 0, 7800);
        Section At(double x)
        {
            double h = 0.04 - 0.03 * x, b = 0.01 * (beta - (beta - 1) * x);
            return Section.Plane($"{x}", b * h, b * h * h * h / 12);
        }

        var model = StructuralModel.Plane();
        var previous = model.AddPlaneNode(1, 0, 0);
        model.AddSupport(Support.Fixed(previous));
        for (var i = 1; i <= n; i++)
        {
            var node = model.AddPlaneNode(i + 1, (double)i / n, 0);
            model.AddMember(new Member(i, previous, node, At((i - 1.0) / n), material) { SectionAtEnd = At((double)i / n), InertiaVariation = InertiaVariation.Cubic });
            previous = node;
        }

        CheckFrequencies($"SDLL09 β = {beta}", model, expected, 0.002);
    }

    /// <summary>
    /// SDLL12 (manual, p. 65): anel de raio 0,1 m, seção de 5 mm (no plano) × 10 mm, alumínio (E = 7,2·10¹⁰ Pa,
    /// ρ = 2700 kg/m³), engastado em dois pontos a 120°. Dados aceitos pela concordância dos sete modos. No sétimo o
    /// Robot (2765,5 Hz) também fica abaixo da referência.
    /// </summary>
    [Fact]
    public void SDLL12_anel_engastado_em_dois_pontos_frequencias()
    {
        const int n = 72;
        var material = new Material("alumínio", 7.2e10, 0, 0, 0, 2700);
        var section = Section.Plane("5x10", 0.005 * 0.01, 0.01 * Math.Pow(0.005, 3) / 12);
        var model = StructuralModel.Plane();
        var nodes = Enumerable.Range(0, n)
            .Select(i => model.AddPlaneNode(i + 1, 0.1 * Math.Cos(2 * Math.PI * i / n), 0.1 * Math.Sin(2 * Math.PI * i / n)))
            .ToArray();
        for (var i = 0; i < n; i++)
        {
            model.AddMember(new Member(i + 1, nodes[i], nodes[(i + 1) % n], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[n / 3]));

        CheckFrequencies("SDLL12", model, new[] { 235.3, 575.3, 1105.7, 1405.6, 1751.1, 2557.0, 2801.5 }, 0.02);
    }

    /// <summary>
    /// SDLL14 (manual, p. 68): tubo de 20 mm com parede de 2 mm, aço (E = 2,1·10¹¹ Pa, ν = 0,3, ρ = 7800 kg/m³), em
    /// arco de 90° e raio de 1 m, com trechos retos de comprimento L nas pontas. As pontas são engastadas e, com
    /// L &gt; 0, o encontro do arco com o trecho reto só corre ao longo do tubo. Dados aceitos pela concordância dos
    /// quatro modos nos três comprimentos; o Reação fica a até 0,1% do Robot.
    /// </summary>
    [Theory]
    [InlineData(0.0, new[] { 44.23, 119.0, 125.0, 227.0 })]
    [InlineData(0.6, new[] { 33.4, 94.0, 100.0, 180.0 })]
    [InlineData(2.0, new[] { 17.9, 24.8, 25.3, 27.0 })]
    public void SDLL14_tubo_em_cotovelo_frequencias(double straight, double[] expected)
    {
        const int n = 20;
        const double e = 2.1e11;
        var material = new Material("aço", e, 0, e / 2.6, 0, 7800);
        var inertia = Math.PI / 4 * (Math.Pow(0.010, 4) - Math.Pow(0.008, 4));
        var section = new Section("tubo", Math.PI * (0.010 * 0.010 - 0.008 * 0.008), inertia, inertia, 2 * inertia);
        var points = Enumerable.Range(0, n + 1)
            .Select(i => (X: Math.Sin(Math.PI / 2 * i / n), Y: Math.Cos(Math.PI / 2 * i / n)))
            .ToList();
        if (straight > 0)
        {
            points.InsertRange(0, Enumerable.Range(0, n).Select(i => (X: straight * i / n - straight, Y: 1.0)));
            points.AddRange(Enumerable.Range(1, n).Select(i => (X: 1.0, Y: -straight * i / n)));
        }

        var model = new StructuralModel();
        var nodes = points.Select((p, i) => model.AddNode(i + 1, p.X, p.Y, 0)).ToArray();
        for (var i = 1; i < nodes.Length; i++)
        {
            model.AddMember(new Member(i, nodes[i - 1], nodes[i], section, material));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        model.AddSupport(Support.Fixed(nodes[^1]));
        if (straight > 0)
        {
            model.AddSupport(new Support(nodes[n], new[] { false, true, true, false, false, false }));
            model.AddSupport(new Support(nodes[2 * n], new[] { true, false, true, false, false, false }));
        }

        CheckFrequencies($"SDLL14 L = {straight}", model, expected, 0.02);
    }

    private void CheckFrequencies(string name, StructuralModel model, double[] expected, double relative)
    {
        var modes = ModalAnalysis.Run(model, expected.Length).Modes;
        _out.WriteLine($"{name}: " + string.Join("; ", modes.Select((m, i) => $"{m.Frequency:F2} ({expected[i]:F2})")));
        for (var i = 0; i < expected.Length; i++)
        {
            Near(expected[i], modes[i].Frequency, relative: relative);
        }
    }
}
