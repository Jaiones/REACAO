using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Elemento de casca plano de quatro nós, contra os problemas-padrão de MacNeal e Harder ("A proposed standard set
/// of problems to test finite element accuracy", Finite Elements in Analysis and Design, 1985) — os mesmos dos
/// exemplos 2-001, 2-002, 2-005 e 2-006 do manual de verificação do SAP2000 — e soluções de Timoshenko e
/// Woinowsky-Krieger (Theory of Plates and Shells).
/// </summary>
public class ShellTests
{
    private readonly ITestOutputHelper _out;

    public ShellTests(ITestOutputHelper output) => _out = output;

    private static Material Isotropic(double e, double nu, double density = 0) =>
        new("isotrópico", e, 0, e / (2 * (1 + nu)), MassDensity: density);

    /// <summary>Malha do teste da malha de MacNeal e Harder: retângulo de 0,24 × 0,12 com quatro nós internos fora de esquadro.</summary>
    private static (StructuralModel Model, Node[] Nodes) PatchMesh(Material mat, double thickness)
    {
        var model = new StructuralModel();
        var xy = new[]
        {
            (0.0, 0.0), (0.24, 0.0), (0.24, 0.12), (0.0, 0.12),
            (0.04, 0.02), (0.18, 0.03), (0.16, 0.08), (0.08, 0.08),
        };
        var n = xy.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        var quads = new[] { (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7) };
        var id = 0;
        foreach (var (a, b, c, d) in quads)
        {
            model.AddShell(new ShellElement(++id, n[a], n[b], n[c], n[d], thickness, mat));
        }

        return (model, n);
    }

    /// <summary>
    /// Teste da malha de membrana (MacNeal e Harder; SAP2000, Exemplo 2-001): deslocamentos impostos no contorno,
    /// u = 10⁻³(x + y/2) e v = 10⁻³(y + x/2), com E = 10⁶ e ν = 0,25. Resposta exata: os nós internos seguem o
    /// mesmo campo e as tensões são constantes, σx = σy = 1333 e τxy = 400.
    /// </summary>
    [Fact]
    public void Teste_da_malha_de_membrana()
    {
        const double t = 0.001;
        var (model, n) = PatchMesh(Isotropic(1e6, 0.25), t);
        var lc = new LoadCase("contorno");
        foreach (var node in n.Take(4))
        {
            model.AddSupport(Support.Fixed(node));
            lc.Add(new SupportDisplacement(node, Ux: 1e-3 * (node.X + node.Y / 2), Uy: 1e-3 * (node.Y + node.X / 2)));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        foreach (var node in n.Skip(4))
        {
            Near(1e-3 * (node.X + node.Y / 2), r.Displacement(node.Id).Ux, relative: 1e-9);
            Near(1e-3 * (node.Y + node.X / 2), r.Displacement(node.Id).Uy, relative: 1e-9);
        }

        // Tensões constantes nos eixos globais: N invariantes Nx + Ny e o cisalhamento máximo não dependem do eixo local.
        foreach (var shell in model.Shells)
        {
            var f = r.Shell(shell.Id);
            Near(2 * 1333.333 * t, f.Nx + f.Ny, relative: 1e-6);
            Near(400 * t, Math.Sqrt(Math.Pow((f.Nx - f.Ny) / 2, 2) + f.Nxy * f.Nxy), relative: 1e-6);
        }
    }

    /// <summary>
    /// Teste da malha de flexão (MacNeal e Harder; SAP2000, Exemplo 2-001): w = 10⁻³(x² + xy + y²)/2 imposto no
    /// contorno com as rotações correspondentes. Resposta exata: curvaturas constantes, momentos de 1,111×10⁻⁷ por
    /// unidade de comprimento (tensões de ±0,667 nas faces) e momento de torção de 3,333×10⁻⁸.
    /// </summary>
    [Fact]
    public void Teste_da_malha_de_flexao()
    {
        const double t = 0.001;
        var (model, n) = PatchMesh(Isotropic(1e6, 0.25), t);
        var lc = new LoadCase("contorno");
        double W(Node p) => 1e-3 * (p.X * p.X + p.X * p.Y + p.Y * p.Y) / 2;
        double Rx(Node p) => 1e-3 * (p.Y + p.X / 2);     // θx = ∂w/∂y
        double Ry(Node p) => -1e-3 * (p.X + p.Y / 2);    // θy = −∂w/∂x
        foreach (var node in n.Take(4))
        {
            model.AddSupport(Support.Fixed(node));
            lc.Add(new SupportDisplacement(node, Uz: W(node), Rx: Rx(node), Ry: Ry(node)));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        foreach (var node in n.Skip(4))
        {
            Near(W(node), r.Displacement(node.Id).Uz, relative: 1e-7);
            Near(Rx(node), r.Displacement(node.Id).Rx, relative: 1e-7);
            Near(Ry(node), r.Displacement(node.Id).Ry, relative: 1e-7);
        }

        foreach (var shell in model.Shells)
        {
            var f = r.Shell(shell.Id);
            Near(2 * 1.1111e-7, f.Mx + f.My, relative: 1e-4);
            Near(3.3333e-8, Math.Sqrt(Math.Pow((f.Mx - f.My) / 2, 2) + f.Mxy * f.Mxy), relative: 1e-4);
            Near(0, f.Qx, absolute: 1e-9);
        }
    }

    /// <summary>
    /// Placa quadrada de MacNeal e Harder (SAP2000, Exemplo 2-005): a = 2, t = 0,0001, E = 1,7472×10⁷, ν = 0,3,
    /// carga uniforme de 10⁻⁴ ou concentrada de 4×10⁻⁴ no centro. Flecha no centro (Timoshenko e Woinowsky-Krieger):
    /// apoiada 4,062 e 11,60; engastada 1,26 e 5,60.
    /// </summary>
    [Theory]
    [InlineData(false, true, 4.062, 0.02)]
    [InlineData(false, false, 11.60, 0.02)]
    [InlineData(true, true, 1.26, 0.03)]
    [InlineData(true, false, 5.60, 0.04)]
    public void MacNeal_Harder_placa_quadrada(bool clamped, bool uniform, double expected, double tolerance)
    {
        const int divisions = 8;
        var mat = Isotropic(1.7472e7, 0.3);
        var (model, nodes, shells) = Grid(mat, 1e-4, 2, 2, divisions, divisions);
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                var edge = i == 0 || j == 0 || i == divisions || j == divisions;
                // Só a flexão interessa: Ux, Uy e Rz presos em todos os nós.
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, edge && clamped, edge && clamped, true }));
            }
        }

        var lc = new LoadCase("carga");
        if (uniform)
        {
            foreach (var s in shells)
            {
                lc.Add(new ShellPressure(s, -1e-4));
            }
        }
        else
        {
            lc.Add(new NodalLoad(nodes[divisions / 2, divisions / 2], Fz: -4e-4));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var w = -r.Displacement(nodes[divisions / 2, divisions / 2].Id).Uz;
        _out.WriteLine($"engastada={clamped} uniforme={uniform}: {w} (referência {expected})");
        Near(expected, w, relative: tolerance);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(uniform ? 4e-4 : 4e-4, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
    }

    /// <summary>
    /// Viga reta de MacNeal e Harder (SAP2000, Exemplo 2-002): 6 × 0,2 × 0,1 com seis elementos retangulares,
    /// E = 10⁷, ν = 0,3, engastada, com carga unitária na ponta. Deslocamento da ponta na direção da carga:
    /// tração 3,0×10⁻⁵; cortante no plano 0,1081; cortante fora do plano 0,4321.
    /// </summary>
    [Theory]
    [InlineData("tração", 3.0e-5, 0.005)]
    [InlineData("no plano", 0.1081, 0.02)]
    [InlineData("fora do plano", 0.4321, 0.03)]
    public void MacNeal_Harder_viga_reta(string load, double expected, double tolerance)
    {
        var mat = Isotropic(1e7, 0.3);
        var (model, nodes, _) = Grid(mat, 0.1, 6, 0.2, 6, 1);
        model.AddSupport(Support.Fixed(nodes[0, 0]));
        model.AddSupport(Support.Fixed(nodes[0, 1]));
        var lc = new LoadCase(load);
        foreach (var tip in new[] { nodes[6, 0], nodes[6, 1] })
        {
            lc.Add(load switch
            {
                "tração" => new NodalLoad(tip, Fx: 0.5),
                "no plano" => new NodalLoad(tip, Fy: 0.5),
                _ => new NodalLoad(tip, Fz: 0.5),
            });
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var d = r.Displacement(nodes[6, 0].Id);
        var value = load switch { "tração" => d.Ux, "no plano" => d.Uy, _ => d.Uz };
        _out.WriteLine($"{load}: {value} (referência {expected})");
        Near(expected, value, relative: tolerance);
    }

    /// <summary>
    /// Cobertura de Scordelis-Lo (MacNeal e Harder; SAP2000, Exemplo 2-006): casca cilíndrica de raio 25, comprimento
    /// 50, espessura 0,25 e abertura de 80°, apoiada em diafragmas rígidos nas pontas, com peso de 90 por área;
    /// E = 4,32×10⁸, ν = 0. Flecha vertical no meio da borda livre: 0,3024.
    /// </summary>
    [Theory]
    [InlineData(8, 0.01)]
    [InlineData(16, 0.005)]
    public void Scordelis_Lo(int divisions, double tolerance)
    {
        var mat = Isotropic(4.32e8, 0.0);
        var model = new StructuralModel();
        var nodes = new Node[divisions + 1, divisions + 1];
        var id = 0;
        for (var i = 0; i <= divisions; i++)
        {
            var angle = 40 * Math.PI / 180 * i / divisions;
            for (var j = 0; j <= divisions; j++)
            {
                // Um quarto da casca: i percorre o arco a partir do topo; j vai do diafragma (y = 0) ao meio (y = 25).
                nodes[i, j] = model.AddNode(++id, 25 * Math.Sin(angle), 25.0 * j / divisions, 25 * Math.Cos(angle));
            }
        }

        var lc = new LoadCase("peso");
        var shellId = 0;
        for (var i = 0; i < divisions; i++)
        {
            for (var j = 0; j < divisions; j++)
            {
                var s = model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], 0.25, mat));
                lc.Add(new ShellPressure(s, -90, ShellLoadDirection.GlobalZ));
            }
        }

        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                var diaphragm = j == 0;
                var middle = j == divisions;
                var crown = i == 0;
                var fixes = new[]
                {
                    diaphragm || crown,          // Ux
                    middle,                      // Uy
                    diaphragm,                   // Uz
                    middle,                      // Rx
                    crown || diaphragm,          // Ry
                    crown || middle,             // Rz
                };
                if (fixes.Any(x => x))
                {
                    model.AddSupport(new Support(nodes[i, j], fixes));
                }
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var w = -r.Displacement(nodes[divisions, divisions].Id).Uz;
        _out.WriteLine($"Scordelis-Lo {divisions}×{divisions}: {w} (referência 0,3024)");
        Near(0.3024, w, relative: tolerance);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Frequência fundamental de placa quadrada apoiada: ω = (2π²/a²)·√(D/ρt) (Timoshenko, Vibration Problems in
    /// Engineering; Leissa, Vibration of Plates). Massa concentrada nos nós.
    /// </summary>
    [Fact]
    public void Frequencia_fundamental_de_placa_apoiada()
    {
        const double a = 4, t = 0.1, e = 30e6, nu = 0.2, rho = 2.5;
        const int divisions = 10;
        var (model, nodes, _) = Grid(Isotropic(e, nu, rho), t, a, a, divisions, divisions);
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                var edge = i == 0 || j == 0 || i == divisions || j == divisions;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, false, false, true }));
            }
        }

        var modal = ModalAnalysis.Run(model, 1, new ModalOptions { Mass = MassFormulation.Lumped });

        var d = e * t * t * t / (12 * (1 - nu * nu));
        var exact = 2 * Math.PI * Math.PI / (a * a) * Math.Sqrt(d / (rho * t));
        _out.WriteLine($"ω = {modal.Modes[0].AngularFrequency} (exato {exact})");
        Near(exact, modal.Modes[0].AngularFrequency, relative: 0.02);
        Near(rho * t * a * a, modal.TotalMass, relative: 1e-9);
    }

    /// <summary>
    /// Laje sobre vigas: casca e barras no mesmo modelo, com os mesmos nós. Faixa de laje engastada numa ponta e
    /// apoiada numa viga de borda na outra; a carga da laje chega à viga e o equilíbrio global fecha.
    /// </summary>
    [Fact]
    public void Casca_e_barras_trabalham_no_mesmo_modelo()
    {
        var concrete = Isotropic(25e6, 0.2);
        var (model, nodes, shells) = Grid(concrete, 0.12, 4, 6, 4, 6);
        var beam = new Section("viga", 0.2 * 0.5, 0.2 * 0.5 * 0.5 * 0.5 / 12, 0.5 * 0.2 * 0.2 * 0.2 / 12, 1e-3);
        var memberId = 0;
        for (var j = 0; j < 6; j++)
        {
            model.AddMember(new Member(++memberId, nodes[4, j], nodes[4, j + 1], beam, concrete));
        }

        for (var j = 0; j <= 6; j++)
        {
            model.AddSupport(Support.Fixed(nodes[0, j]));
        }

        model.AddSupport(Support.Pinned(nodes[4, 0]));
        model.AddSupport(Support.Pinned(nodes[4, 6]));
        var lc = new LoadCase("q");
        foreach (var s in shells)
        {
            lc.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        Assert.True(r.Equilibrium.IsSatisfied());
        Near(5 * 4 * 6, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
        // A viga de borda recebe carga da laje: flecha para baixo e momento positivo no meio do vão.
        Assert.True(r.Displacement(nodes[4, 3].Id).Uz < 0);
        Assert.True(r.InternalForcesAt(3, 1.0).My > 0);
        // Sem a viga a borda desce mais.
        var (alone, n2, s2) = Grid(concrete, 0.12, 4, 6, 4, 6);
        for (var j = 0; j <= 6; j++)
        {
            alone.AddSupport(Support.Fixed(n2[0, j]));
        }

        alone.AddSupport(Support.Pinned(n2[4, 0]));
        alone.AddSupport(Support.Pinned(n2[4, 6]));
        var lc2 = new LoadCase("q");
        foreach (var s in s2)
        {
            lc2.Add(new ShellPressure(s, -5, ShellLoadDirection.GlobalZ));
        }

        var free = LinearStaticAnalysis.Run(alone, lc2);
        Assert.True(Math.Abs(free.Displacement(n2[4, 3].Id).Uz) > 1.5 * Math.Abs(r.Displacement(nodes[4, 3].Id).Uz));
    }

    /// <summary>
    /// Malhas maiores (30 × 30 e 60 × 60, 5766 e 22 326 graus de liberdade) para exercitar a montagem esparsa e a
    /// fatoração em perfil com renumeração: placa
    /// apoiada com carga uniforme, flecha no centro de 0,00406·q·a⁴/D (Timoshenko e Woinowsky-Krieger, Tabela 8).
    /// </summary>
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void Placa_apoiada_com_malha_fina(int divisions)
    {
        const double a = 6, t = 0.15, e = 25e6, nu = 0.2, q = 10;
        var (model, nodes, shells) = Grid(Isotropic(e, nu), t, a, a, divisions, divisions);
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                var edge = i == 0 || j == 0 || i == divisions || j == divisions;
                // Apoio simples "rígido": além da flecha, a rotação da normal ao longo da borda é impedida.
                var alongY = i == 0 || i == divisions;
                var alongX = j == 0 || j == divisions;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, alongY, alongX, true }));
            }
        }

        var lc = new LoadCase("q");
        foreach (var s in shells)
        {
            lc.Add(new ShellPressure(s, -q));
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var r = LinearStaticAnalysis.Run(model, lc);
        _out.WriteLine($"{divisions} × {divisions}: {watch.ElapsedMilliseconds} ms");

        var d = e * t * t * t / (12 * (1 - nu * nu));
        // Placa de espessura moderada (a/t = 40): a deformação por cortante acrescenta cerca de 0,3% à flecha fina.
        Near(0.00406 * q * Math.Pow(a, 4) / d, -r.Displacement(nodes[divisions / 2, divisions / 2].Id).Uz, relative: 6e-3);
        // Momento no centro: 0,0479·q·a² para ν = 0,3, isto é, 0,0368·(1 + ν)·q·a² (série de Navier).
        Near(0.0368 * (1 + nu) * q * a * a, r.ShellAtNode(nodes[divisions / 2, divisions / 2].Id).Mx, relative: 5e-3);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// RFEM, exemplo de verificação 0073 (Dlubal, "Analysis of Plates Subjected to Different Load Types"): placa
    /// retangular apoiada de 2 m × 1 m, t = 0,2 m, E = 50 GPa, ν = 0,2, teoria de Kirchhoff. Flecha no centro pela
    /// série de Navier: pressão uniforme de 10 MPa, 2,916 mm; pressão hidrostática de 0 a 20 MPa, 2,916 mm; pressão de
    /// 40 MPa numa área de 0,5 m × 0,25 m centrada em (1,5; 0,75), 0,776 mm; força de 50 MN em (1,5; 0,75), 7,848 mm.
    /// </summary>
    [Theory]
    [InlineData("uniforme", 2.916)]
    [InlineData("hidrostática", 2.916)]
    [InlineData("parcial", 0.776)]
    [InlineData("concentrada", 7.848)]
    public void RFEM_0073_placa_com_varios_tipos_de_carga(string load, double millimetres)
    {
        const int nx = 32, ny = 16;
        var mat = Isotropic(50000, 0.2);
        var model = new StructuralModel();
        var nodes = new Node[nx + 1, ny + 1];
        var id = 0;
        for (var i = 0; i <= nx; i++)
        {
            for (var j = 0; j <= ny; j++)
            {
                nodes[i, j] = model.AddNode(++id, 2.0 * i / nx, 1.0 * j / ny, 0);
                var alongY = i == 0 || i == nx;
                var alongX = j == 0 || j == ny;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, alongX || alongY, alongY, alongX, true }));
            }
        }

        var lc = new LoadCase(load);
        var shellId = 0;
        for (var i = 0; i < nx; i++)
        {
            for (var j = 0; j < ny; j++)
            {
                var shell = model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], 0.2, mat) { ThinPlate = true });
                var x = 2.0 * (i + 0.5) / nx;
                var y = 1.0 * (j + 0.5) / ny;
                var pressure = load switch
                {
                    "uniforme" => 10.0,
                    "hidrostática" => 20.0 * x / 2,
                    "parcial" when Math.Abs(x - 1.5) < 0.25 && Math.Abs(y - 0.75) < 0.125 => 40.0,
                    _ => 0.0,
                };
                if (pressure != 0)
                {
                    lc.Add(new ShellPressure(shell, pressure, ShellLoadDirection.GlobalZ));
                }
            }
        }

        if (load == "concentrada")
        {
            lc.Add(new NodalLoad(nodes[3 * nx / 4, 3 * ny / 4], Fz: 50));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var w = 1000 * r.Displacement(nodes[nx / 2, ny / 2].Id).Uz;
        _out.WriteLine($"{load}: {w} mm (referência {millimetres})");
        Near(millimetres, w, relative: 5e-3);
    }

    /// <summary>
    /// Viga curva de MacNeal e Harder (SAP2000, Exemplo 2-003): arco de 90° com raios 4,12 e 4,32, espessura 0,1,
    /// E = 10⁷, ν = 0,25, seis elementos, engastada numa ponta e com carga unitária na outra. Deslocamento na
    /// direção da carga: 0,08734 no plano e 0,5022 fora do plano. Com a malha do artigo (seis elementos em forma
    /// de trapézio) o elemento fica 12% e 7% abaixo; refinando chega a 1% no plano. Fora do plano a seção é quase
    /// quadrada (0,2 × 0,1) e a torção de seção espessa só é bem representada com vários elementos na largura.
    /// </summary>
    [Theory]
    [InlineData(6, 1, true, 0.08734, 0.13)]
    [InlineData(6, 1, false, 0.5022, 0.08)]
    [InlineData(24, 1, true, 0.08734, 0.015)]
    [InlineData(24, 4, false, 0.5022, 0.04)]
    public void MacNeal_Harder_viga_curva(int count, int across, bool inPlane, double expected, double tolerance)
    {
        var mat = Isotropic(1e7, 0.25);
        var model = new StructuralModel();
        var nodes = new Node[count + 1, across + 1];
        var id = 0;
        for (var i = 0; i <= count; i++)
        {
            var angle = Math.PI / 2 * i / count;
            for (var j = 0; j <= across; j++)
            {
                var radius = 4.12 + 0.2 * j / across;
                nodes[i, j] = model.AddNode(++id, radius * Math.Cos(angle), radius * Math.Sin(angle), 0);
            }
        }

        var shellId = 0;
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < across; j++)
            {
                model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i, j + 1], nodes[i + 1, j + 1], nodes[i + 1, j], 0.1, mat));
            }
        }

        var lc = new LoadCase("ponta");
        for (var j = 0; j <= across; j++)
        {
            model.AddSupport(Support.Fixed(nodes[0, j]));
            var share = (j == 0 || j == across ? 0.5 : 1.0) / across;
            lc.Add(inPlane ? new NodalLoad(nodes[count, j], Fy: share) : new NodalLoad(nodes[count, j], Fz: share));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var d = r.Displacement(nodes[count, 0].Id);
        _out.WriteLine($"viga curva {count}×{across}, no plano = {inPlane}: {(inPlane ? d.Uy : d.Uz)} (referência {expected})");
        Near(expected, inPlane ? d.Uy : d.Uz, relative: tolerance);
    }

    /// <summary>
    /// Viga torcida de MacNeal e Harder (SAP2000, Exemplo 2-004): 12 × 1,1 × 0,32 com 90° de torção ao longo do
    /// comprimento, E = 29×10⁶, ν = 0,22, malha de 12 × 2 elementos empenados. Carga unitária na ponta:
    /// 0,005424 na direção da largura da ponta e 0,001754 na direção perpendicular.
    /// </summary>
    [Theory]
    [InlineData(true, 0.005424, 0.005)]
    [InlineData(false, 0.001754, 0.005)]
    public void MacNeal_Harder_viga_torcida(bool alongWidth, double expected, double tolerance)
    {
        const int nx = 12, ny = 2;
        var mat = Isotropic(29e6, 0.22);
        var model = new StructuralModel();
        var nodes = new Node[nx + 1, ny + 1];
        var id = 0;
        for (var i = 0; i <= nx; i++)
        {
            var twist = Math.PI / 2 * i / nx;
            for (var j = 0; j <= ny; j++)
            {
                var s = 1.1 * ((double)j / ny - 0.5);
                nodes[i, j] = model.AddNode(++id, 12.0 * i / nx, s * Math.Cos(twist), s * Math.Sin(twist));
            }
        }

        var shellId = 0;
        for (var i = 0; i < nx; i++)
        {
            for (var j = 0; j < ny; j++)
            {
                model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], 0.32, mat));
            }
        }

        for (var j = 0; j <= ny; j++)
        {
            model.AddSupport(Support.Fixed(nodes[0, j]));
        }

        // Na ponta a largura está na direção Z.
        var lc = new LoadCase("ponta");
        double[] share = { 0.25, 0.5, 0.25 };
        for (var j = 0; j <= ny; j++)
        {
            lc.Add(alongWidth ? new NodalLoad(nodes[nx, j], Fz: share[j]) : new NodalLoad(nodes[nx, j], Fy: share[j]));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var d = r.Displacement(nodes[nx, 1].Id);
        _out.WriteLine($"viga torcida, na largura = {alongWidth}: {(alongWidth ? d.Uz : d.Uy)} (referência {expected})");
        Near(expected, alongWidth ? d.Uz : d.Uy, relative: tolerance);
        Assert.True(r.Equilibrium.IsSatisfied());
    }

    /// <summary>
    /// Casca hemisférica de MacNeal e Harder (SAP2000, Exemplo 2-007): raio 10, espessura 0,04, abertura de 18° no
    /// topo, E = 6,825×10⁷, ν = 0,3, forças radiais de 2 alternadas no equador (um quadrante com forças de 1).
    /// Deslocamento radial no ponto de carga: 0,0940.
    /// </summary>
    [Theory]
    [InlineData(8, 0.02)]
    [InlineData(16, 0.015)]
    public void MacNeal_Harder_casca_hemisferica(int divisions, double tolerance)
    {
        var mat = Isotropic(6.825e7, 0.3);
        var model = new StructuralModel();
        var nodes = new Node[divisions + 1, divisions + 1];
        var id = 0;
        for (var i = 0; i <= divisions; i++)
        {
            var longitude = Math.PI / 2 * i / divisions;
            for (var j = 0; j <= divisions; j++)
            {
                var latitude = 72 * Math.PI / 180 * j / divisions;
                nodes[i, j] = model.AddNode(
                    ++id,
                    10 * Math.Cos(latitude) * Math.Cos(longitude),
                    10 * Math.Cos(latitude) * Math.Sin(longitude),
                    10 * Math.Sin(latitude));
            }
        }

        var shellId = 0;
        for (var i = 0; i < divisions; i++)
        {
            for (var j = 0; j < divisions; j++)
            {
                model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], 0.04, mat));
            }
        }

        for (var j = 0; j <= divisions; j++)
        {
            // Planos de simetria: y = 0 (longitude 0) e x = 0 (longitude 90°).
            model.AddSupport(new Support(nodes[0, j], new[] { false, true, j == 0, true, false, true }));
            model.AddSupport(new Support(nodes[divisions, j], new[] { true, false, false, false, true, true }));
        }

        var lc = new LoadCase("forças")
            .Add(new NodalLoad(nodes[0, 0], Fx: 1))
            .Add(new NodalLoad(nodes[divisions, 0], Fy: -1));

        var r = LinearStaticAnalysis.Run(model, lc);

        var u = r.Displacement(nodes[0, 0].Id).Ux;
        _out.WriteLine($"hemisfério {divisions}×{divisions}: {u} (referência 0,0940)");
        Near(0.0940, u, relative: tolerance);
    }

    /// <summary>
    /// Esforços nos nós: placa quadrada engastada com carga uniforme. Momento no meio da borda −0,0513·q·a² e no
    /// centro 0,0231·q·a² para ν = 0,3 (Timoshenko e Woinowsky-Krieger, Tabela 35).
    /// </summary>
    [Fact]
    public void Momentos_nos_nos_de_placa_engastada()
    {
        const int divisions = 16;
        const double a = 4, q = 10;
        var (model, nodes, shells) = Grid(Isotropic(30e6, 0.3), 0.02, a, a, divisions, divisions);
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                var edge = i == 0 || j == 0 || i == divisions || j == divisions;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, edge, edge, true }));
            }
        }

        var lc = new LoadCase("q");
        foreach (var s in shells)
        {
            lc.Add(new ShellPressure(s, -q));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var center = r.ShellAtNode(nodes[divisions / 2, divisions / 2].Id);
        var edgeMiddle = r.ShellAtNode(nodes[0, divisions / 2].Id);
        _out.WriteLine($"centro Mx = {center.Mx}; borda Mx = {edgeMiddle.Mx}");
        Near(0.0231 * q * a * a, center.Mx, relative: 0.02);
        Near(center.Mx, center.My, relative: 1e-6);
        Near(-0.0513 * q * a * a, edgeMiddle.Mx, relative: 0.05);
    }

    /// <summary>
    /// Elemento triangular: os dois testes da malha de MacNeal e Harder com cada quadrilátero dividido em dois
    /// triângulos. Campos de deformação e de curvatura constantes precisam sair exatos.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Triangulo_passa_nos_testes_da_malha(bool membrane)
    {
        const double t = 0.001;
        var mat = Isotropic(1e6, 0.25);
        var model = new StructuralModel();
        var xy = new[]
        {
            (0.0, 0.0), (0.24, 0.0), (0.24, 0.12), (0.0, 0.12),
            (0.04, 0.02), (0.18, 0.03), (0.16, 0.08), (0.08, 0.08),
        };
        var n = xy.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0)).ToArray();
        var quads = new[] { (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7) };
        var id = 0;
        foreach (var (a, b, c, d) in quads)
        {
            model.AddShell(new ShellElement(++id, n[a], n[b], n[c], t, mat));
            model.AddShell(new ShellElement(++id, n[a], n[c], n[d], t, mat));
        }

        var lc = new LoadCase("contorno");
        double W(Node p) => 1e-3 * (p.X * p.X + p.X * p.Y + p.Y * p.Y) / 2;
        foreach (var node in n.Take(4))
        {
            model.AddSupport(Support.Fixed(node));
            lc.Add(membrane
                ? new SupportDisplacement(node, Ux: 1e-3 * (node.X + node.Y / 2), Uy: 1e-3 * (node.Y + node.X / 2))
                : new SupportDisplacement(node, Uz: W(node), Rx: 1e-3 * (node.Y + node.X / 2), Ry: -1e-3 * (node.X + node.Y / 2)));
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        foreach (var node in n.Skip(4))
        {
            if (membrane)
            {
                Near(1e-3 * (node.X + node.Y / 2), r.Displacement(node.Id).Ux, relative: 1e-9);
                Near(1e-3 * (node.Y + node.X / 2), r.Displacement(node.Id).Uy, relative: 1e-9);
            }
            else
            {
                Near(W(node), r.Displacement(node.Id).Uz, relative: 1e-7);
                Near(1e-3 * (node.Y + node.X / 2), r.Displacement(node.Id).Rx, relative: 1e-7);
            }
        }

        foreach (var shell in model.Shells)
        {
            var f = r.Shell(shell.Id);
            if (membrane)
            {
                Near(2 * 1333.333 * t, f.Nx + f.Ny, relative: 1e-6);
                Near(400 * t, Math.Sqrt(Math.Pow((f.Nx - f.Ny) / 2, 2) + f.Nxy * f.Nxy), relative: 1e-6);
            }
            else
            {
                Near(2 * 1.1111e-7, f.Mx + f.My, relative: 1e-4);
                Near(3.3333e-8, Math.Sqrt(Math.Pow((f.Mx - f.My) / 2, 2) + f.Mxy * f.Mxy), relative: 1e-4);
            }
        }
    }

    /// <summary>
    /// Placa quadrada de MacNeal e Harder com malha de triângulos (16 × 16 quadrados divididos em dois) e malha mista
    /// de quadriláteros e triângulos. Flecha no centro: apoiada 4,062 (uniforme); engastada 1,26. Nesta placa
    /// extremamente fina (a/t = 20 000) o triângulo fica 2% abaixo na apoiada e 6,5% na engastada; a malha mista, 0,3%.
    /// </summary>
    [Theory]
    [InlineData(false, false, 4.062, 0.03)]
    [InlineData(true, false, 1.26, 0.07)]
    [InlineData(false, true, 4.062, 0.02)]
    public void Placa_quadrada_com_triangulos(bool clamped, bool mixed, double expected, double tolerance)
    {
        const int divisions = 16;
        var mat = Isotropic(1.7472e7, 0.3);
        var model = new StructuralModel();
        var nodes = new Node[divisions + 1, divisions + 1];
        var id = 0;
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                nodes[i, j] = model.AddNode(++id, 2.0 * i / divisions, 2.0 * j / divisions, 0);
                var edge = i == 0 || j == 0 || i == divisions || j == divisions;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, edge && clamped, edge && clamped, true }));
            }
        }

        var lc = new LoadCase("q");
        var shellId = 0;
        for (var i = 0; i < divisions; i++)
        {
            for (var j = 0; j < divisions; j++)
            {
                var (a, b, c, d) = (nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1]);
                var list = new List<ShellElement>();
                if (mixed && (i + j) % 2 == 0)
                {
                    list.Add(new ShellElement(++shellId, a, b, c, d, 1e-4, mat));
                }
                else if ((i + j) % 2 == 0)
                {
                    list.Add(new ShellElement(++shellId, a, b, c, 1e-4, mat));
                    list.Add(new ShellElement(++shellId, a, c, d, 1e-4, mat));
                }
                else
                {
                    list.Add(new ShellElement(++shellId, a, b, d, 1e-4, mat));
                    list.Add(new ShellElement(++shellId, b, c, d, 1e-4, mat));
                }

                foreach (var shell in list)
                {
                    lc.Add(new ShellPressure(model.AddShell(shell), -1e-4));
                }
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var w = -r.Displacement(nodes[divisions / 2, divisions / 2].Id).Uz;
        _out.WriteLine($"triângulos, engastada = {clamped}, mista = {mixed}: {w} (referência {expected})");
        Near(expected, w, relative: tolerance);
        Assert.True(r.Equilibrium.IsSatisfied());
        Near(4e-4, r.Reactions.Sum(x => x.Fz), relative: 1e-9);
    }

    /// <summary>
    /// SAP2000 Verification Manual (edição de 20 exemplos), Exemplo 14: placa retangular de 2 × 10 de MacNeal e
    /// Harder (t = 0,0001, E = 1,7472×10⁷, ν = 0,3). Flecha no centro, teórica: apoiada 12,97 (uniforme) e 16,96
    /// (concentrada); engastada 2,56 e 7,23. Casca do SAP2000: 12,92; 17,74; 2,60; 7,80.
    /// </summary>
    [Theory]
    [InlineData(false, true, 12.97, 0.015)]
    [InlineData(false, false, 16.96, 0.03)]
    [InlineData(true, true, 2.56, 0.02)]
    [InlineData(true, false, 7.23, 0.06)]
    public void SAP2000_exemplo_14_placa_retangular_2_por_10(bool clamped, bool uniform, double expected, double tolerance)
    {
        const int nx = 12, ny = 30;
        var (model, nodes, shells) = Grid(Isotropic(1.7472e7, 0.3), 1e-4, 2, 10, nx, ny);
        for (var i = 0; i <= nx; i++)
        {
            for (var j = 0; j <= ny; j++)
            {
                var edge = i == 0 || j == 0 || i == nx || j == ny;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, edge && clamped, edge && clamped, true }));
            }
        }

        var lc = new LoadCase("carga");
        if (uniform)
        {
            foreach (var shell in shells)
            {
                lc.Add(new ShellPressure(shell, -1e-4));
            }
        }
        else
        {
            lc.Add(new NodalLoad(nodes[nx / 2, ny / 2], Fz: -4e-4));
        }

        var w = -LinearStaticAnalysis.Run(model, lc).Displacement(nodes[nx / 2, ny / 2].Id).Uz;
        _out.WriteLine($"2 × 10, engastada = {clamped}, uniforme = {uniform}: {w} (referência {expected})");
        Near(expected, w, relative: tolerance);
    }

    /// <summary>
    /// SAP2000 Verification Manual (edição de 20 exemplos), Exemplo 10: torção da viga reta de MacNeal e Harder
    /// (momento de torção unitário na ponta, aplicado como binário). Giro da ponta segundo MacNeal e Harder: 0,03208;
    /// pela torção de Saint-Venant da seção maciça de 0,2 × 0,1, T·L/(G·0,229·b·t³) = 0,0341. O manual do SAP2000
    /// imprime 0,00321 (teórico) e 0,00233 (casca do programa, 73% do teórico), dez vezes menores, o que indica outro
    /// valor de momento no arquivo dele. O Reação dá 0,0302 com um elemento na largura (94%) e 0,0334 com seis.
    /// </summary>
    [Theory]
    [InlineData(1, 0.03208, 0.07)]
    [InlineData(6, 0.03208, 0.05)]
    public void SAP2000_exemplo_10_torcao_da_viga_reta(int across, double expected, double tolerance)
    {
        var (model, nodes, _) = Grid(Isotropic(1e7, 0.3), 0.1, 6, 0.2, 6 * Math.Max(1, across / 2), across);
        var nx = nodes.GetLength(0) - 1;
        for (var j = 0; j <= across; j++)
        {
            model.AddSupport(Support.Fixed(nodes[0, j]));
        }

        // Binário unitário em torno do eixo da viga: forças ±1/0,2 nas duas bordas da ponta.
        var lc = new LoadCase("torção")
            .Add(new NodalLoad(nodes[nx, 0], Fz: -1 / 0.2))
            .Add(new NodalLoad(nodes[nx, across], Fz: 1 / 0.2));

        var r = LinearStaticAnalysis.Run(model, lc);

        var twist = (r.Displacement(nodes[nx, across].Id).Uz - r.Displacement(nodes[nx, 0].Id).Uz) / 0.2;
        _out.WriteLine($"torção, {across} na largura: {twist} (referência {expected})");
        Near(expected, twist, relative: tolerance);
    }

    /// <summary>
    /// SAP2000 Verification Manual (edição de 20 exemplos), Exemplo 15: placa quadrada em balanço de 24 in × 24 in × 1 in,
    /// E = 29 500 ksi, massa específica 0,49/1728/386,4 kip·s²/in⁴. Períodos dos cinco primeiros modos com malha de
    /// 10 × 10 no SAP2000: 0,01787; 0,00654; 0,00288; 0,00228; 0,00190 s (Harris e Crede, método de Ritz com modos de
    /// viga: 0,01790; 0,00732; 0,00292; 0,00228; 0,00201). O enunciado não dá o coeficiente de Poisson; usado 0,3.
    /// A comparação principal é com a solução de placa fina de Leissa.
    /// </summary>
    [Fact]
    public void SAP2000_exemplo_15_placa_em_balanco_cinco_modos()
    {
        const int divisions = 10;
        var mat = Isotropic(29500, 0.3, 0.49 / 1728 / 386.4);
        var (model, nodes, _) = Grid(mat, 1, 24, 24, divisions, divisions);
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                // Engaste em y = 0; nos demais nós só a flexão fica livre.
                model.AddSupport(j == 0 ? Support.Fixed(nodes[i, j]) : new Support(nodes[i, j], new[] { true, true, false, false, false, true }));
            }
        }

        var modal = ModalAnalysis.Run(model, 5, new ModalOptions { Mass = MassFormulation.Lumped });

        _out.WriteLine("placa em balanço: " + string.Join("; ", modal.Modes.Select(m => m.Period.ToString("F5"))));
        // Placa fina em balanço, ν = 0,3 (Leissa, Vibration of Plates, 1969): ω·a²·√(ρt/D) = 3,492; 8,525; 21,43;
        // 27,33; 31,11. A malha de 10 × 10 com massa concentrada e deformação por cortante fica 1% a 4% acima.
        var d = 29500 * 1.0 / (12 * (1 - 0.09));
        var unit = Math.Sqrt(d / (0.49 / 1728 / 386.4 * Math.Pow(24, 4)));
        var leissa = new[] { 3.492, 8.525, 21.43, 27.33, 31.11 };
        for (var i = 0; i < 5; i++)
        {
            Near(2 * Math.PI / (leissa[i] * unit), modal.Modes[i].Period, relative: 0.045);
        }

        // SAP2000 com a mesma malha: iguais no 3º e no 4º modo; 3,4% no 1º; o 2º e o 5º do manual ficam 6% e 3% abaixo
        // dos valores de Leissa, e os do Reação 2% e 3% acima.
        Near(0.01787, modal.Modes[0].Period, relative: 0.04);
        Near(0.00288, modal.Modes[2].Period, relative: 0.02);
        Near(0.00228, modal.Modes[3].Period, relative: 0.01);
    }

    /// <summary>
    /// Placa sobre base elástica de Winkler: placa quadrada apoiada nas bordas com carga uniforme. Solução de Navier
    /// (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, art. 59, placa apoiada sobre base elástica):
    /// w = Σ q_mn·sen(mπx/a)·sen(nπy/a) / (D·π⁴·((m² + n²)/a²)² + k), com q_mn = 16q/(π²mn) para m e n ímpares.
    /// </summary>
    [Fact]
    public void Placa_apoiada_sobre_base_elastica()
    {
        const int divisions = 20;
        const double a = 6, t = 0.2, e = 25e6, nu = 0.2, q = 50, k = 20000;
        var mat = Isotropic(e, nu);
        var model = new StructuralModel();
        var nodes = new Node[divisions + 1, divisions + 1];
        var id = 0;
        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                nodes[i, j] = model.AddNode(++id, a * i / divisions, a * j / divisions, 0);
                var alongY = i == 0 || i == divisions;
                var alongX = j == 0 || j == divisions;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, alongX || alongY, alongY, alongX, true }));
            }
        }

        var lc = new LoadCase("q");
        var shellId = 0;
        for (var i = 0; i < divisions; i++)
        {
            for (var j = 0; j < divisions; j++)
            {
                var shell = model.AddShell(new ShellElement(++shellId, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], t, mat)
                {
                    ThinPlate = true, FoundationModulus = k,
                });
                lc.Add(new ShellPressure(shell, -q));
            }
        }

        var r = LinearStaticAnalysis.Run(model, lc);

        var d = e * t * t * t / (12 * (1 - nu * nu));
        double series = 0, without = 0;
        for (var m = 1; m < 200; m += 2)
        {
            for (var n = 1; n < 200; n += 2)
            {
                var load = 16 * q / (Math.PI * Math.PI * m * n) * Math.Sin(m * Math.PI / 2) * Math.Sin(n * Math.PI / 2);
                var bending = d * Math.Pow(Math.PI, 4) * Math.Pow((m * m + n * n) / (a * a), 2);
                series += load / (bending + k);
                without += load / bending;
            }
        }

        var w = -r.Displacement(nodes[divisions / 2, divisions / 2].Id).Uz;
        _out.WriteLine($"placa sobre base elástica: {w} (série {series}; sem base {without})");
        Near(series, w, relative: 8e-3);
        Assert.True(series < 0.7 * without);
        // A base leva parte da carga: reações de borda + reação da base = carga total (conferência de equilíbrio).
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.True(r.Reactions.Sum(x => x.Fz) < 0.8 * q * a * a);
    }

    /// <summary>Malha retangular no plano XY, com origem em (0, 0, 0).</summary>
    private static (StructuralModel Model, Node[,] Nodes, List<ShellElement> Shells) Grid(
        Material mat, double thickness, double lx, double ly, int nx, int ny)
    {
        var model = new StructuralModel();
        var nodes = new Node[nx + 1, ny + 1];
        var id = 0;
        for (var i = 0; i <= nx; i++)
        {
            for (var j = 0; j <= ny; j++)
            {
                nodes[i, j] = model.AddNode(++id, lx * i / nx, ly * j / ny, 0);
            }
        }

        var shells = new List<ShellElement>();
        for (var i = 0; i < nx; i++)
        {
            for (var j = 0; j < ny; j++)
            {
                shells.Add(model.AddShell(new ShellElement(
                    shells.Count + 1, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], thickness, mat)));
            }
        }

        return (model, nodes, shells);
    }
}
