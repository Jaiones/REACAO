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
    [InlineData(8, 0.04)]
    [InlineData(16, 0.02)]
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
