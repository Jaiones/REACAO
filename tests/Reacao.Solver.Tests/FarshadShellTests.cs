using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos e problemas de M. Farshad, <i>Design and Analysis of Shell Structures</i>, Kluwer (Springer), 1992,
/// resolvidos com o motor de cascas e comparados com as respostas do livro (teoria de membrana, flexão de borda
/// e flambagem clássica). As unidades seguem o livro: kgf e m (E em kgf/m²). Os dados são parafraseados; o texto
/// do livro não está no repositório. Cada teste escreve a tabela "livro × Reação" na saída.
/// </summary>
public class FarshadShellTests
{
    private readonly ITestOutputHelper _out;

    public FarshadShellTests(ITestOutputHelper output) => _out = output;

    private double Report(string example, string quantity, double book, double reacao)
    {
        var error = book == 0 ? reacao : (reacao - book) / Math.Abs(book);
        _out.WriteLine($"{example} | {quantity} | livro {book:G6} | Reação {reacao:G6} | {error * 100:+0.00;-0.00}%");
        return error;
    }

    private void Check(string example, string quantity, double book, double reacao, double tolerance, double absolute = 0)
    {
        var error = Report(example, quantity, book, reacao);
        Assert.True(Math.Abs(error) <= tolerance || Math.Abs(reacao - book) <= absolute,
            $"{example}, {quantity}: esperado {book}, obtido {reacao} ({error:P2}).");
    }

    private static Vector3 V(double x, double y, double z) => new(x, y, z);

    private static Material Iso(double e, double nu, double weight = 0) => new("isotrópico", e, weight, e / (2 * (1 + nu)));

    // ---------------------------------------------------------------- malhas (as mesmas de GraitecShellTests)

    private sealed record Surface(StructuralModel Model, Node[,] Grid, List<ShellElement> Shells, int Nu, int Nv);

    /// <summary>Malha paramétrica P(u, v); o eixo x local fica ao longo de u. Com <paramref name="pole"/>, i = 0 é um nó só.</summary>
    private static Surface Mesh(int nu, int nv, Func<double, double, Vector3> map, double thickness, Material mat, bool pole = false, bool thin = false)
    {
        var model = new StructuralModel();
        var grid = new Node[nu + 1, nv + 1];
        var id = 0;
        for (var i = 0; i <= nu; i++)
        {
            for (var j = 0; j <= nv; j++)
            {
                if (pole && i == 0 && j > 0)
                {
                    grid[i, j] = grid[0, 0];
                    continue;
                }

                var p = map((double)i / nu, (double)j / nv);
                grid[i, j] = model.AddNode(++id, p.X, p.Y, p.Z);
            }
        }

        var shells = new List<ShellElement>();
        var shellId = 0;
        for (var i = 0; i < nu; i++)
        {
            for (var j = 0; j < nv; j++)
            {
                var shell = pole && i == 0
                    ? new ShellElement(++shellId, grid[0, 0], grid[1, j], grid[1, j + 1], thickness, mat) { ThinPlate = thin }
                    : new ShellElement(++shellId, grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1], thickness, mat) { ThinPlate = thin };
                shells.Add(model.AddShell(shell));
            }
        }

        return new Surface(model, grid, shells, nu, nv);
    }

    private static void Restrain(StructuralModel model, Func<Node, bool[]?> rule)
    {
        foreach (var n in model.Nodes.ToList())
        {
            if (rule(n) is { } fixes && fixes.Any(f => f))
            {
                model.AddSupport(new Support(n, fixes));
            }
        }
    }

    /// <summary>Restrições de simetria nos planos x = 0 e y = 0.</summary>
    private static bool[] Symmetry(Node n, double tolerance = 1e-9)
    {
        var f = new bool[6];
        if (Math.Abs(n.X) < tolerance)
        {
            f[0] = f[4] = f[5] = true;
        }

        if (Math.Abs(n.Y) < tolerance)
        {
            f[1] = f[3] = f[5] = true;
        }

        return f;
    }

    /// <summary>
    /// Apoio de membrana de casca de revolução (eixo z): impede só o deslocamento na tangente ao meridiano
    /// <paramref name="tangent"/>; nos planos de simetria x = 0 e y = 0 também a direção do paralelo e as rotações
    /// no plano de simetria.
    /// </summary>
    private static Support Membrane(Node n, Vector3 tangent)
    {
        var t = tangent.Normalized();
        var hoop = V(-n.Y, n.X, 0).Normalized();
        var normal = Vector3.Cross(t, hoop);
        var symmetric = Math.Abs(n.X) < 1e-9 || Math.Abs(n.Y) < 1e-9;
        return new Support(n, new[] { true, symmetric, false, symmetric, false, symmetric })
        {
            Axes = new[,] { { t.X, t.Y, t.Z }, { hoop.X, hoop.Y, hoop.Z }, { normal.X, normal.Y, normal.Z } },
        };
    }

    /// <summary>Pressão uniforme <paramref name="p"/> no sentido de <paramref name="outward"/> (função do centro do elemento).</summary>
    private static void Pressure(LoadCase lc, IEnumerable<ShellElement> shells, double p, Func<Vector3, Vector3> outward)
    {
        foreach (var s in shells)
        {
            var (_, _, z, center) = s.LocalAxes();
            lc.Add(new ShellPressure(s, Vector3.Dot(z, outward(center)) > 0 ? p : -p));
        }
    }

    /// <summary>Empuxo de líquido γ(H − z) para fora do eixo z, variando linearmente entre os nós.</summary>
    private static void Hydrostatic(LoadCase lc, IEnumerable<ShellElement> shells, double gamma, double level)
    {
        foreach (var s in shells)
        {
            var (_, _, z, center) = s.LocalAxes();
            var sign = Vector3.Dot(z, V(center.X, center.Y, 0)) > 0 ? 1 : -1;
            lc.Add(new ShellPressure(s, 0) { NodeValues = s.Nodes.Select(n => sign * gamma * Math.Max(level - n.Z, 0)).ToArray() });
        }
    }

    /// <summary>Carga vertical para baixo de <paramref name="q"/> por área em projeção horizontal (neve).</summary>
    private static void Projected(LoadCase lc, IEnumerable<ShellElement> shells, double q)
    {
        foreach (var s in shells)
        {
            var (_, _, z, _) = s.LocalAxes();
            lc.Add(new ShellPressure(s, -q * Math.Abs(z.Z), ShellLoadDirection.GlobalZ));
        }
    }

    private static ShellElement Near(IEnumerable<ShellElement> shells, Vector3 point) =>
        shells.MinBy(e => (e.LocalAxes().Center - point).Length)!;

    private static Node NodeAt(StructuralModel model, double x, double y, double z) =>
        model.Nodes.MinBy(n => (n.X - x) * (n.X - x) + (n.Y - y) * (n.Y - y) + (n.Z - z) * (n.Z - z))!;

    // ---------------------------------------------------------------- capítulo 3: abóbadas cilíndricas

    /// <summary>
    /// Exemplo 3.1 (p. 33): abóbada semicircular, a = 9 m, t = 0,10 m, vão l = 20 m entre diafragmas (v = w = 0),
    /// peso próprio de 400 kgf/m² de superfície, E = 2·10⁵ kgf/cm², ν = 0. Membrana: Nφ = −p·a·cos φ,
    /// Nx = −(p/a)(l²/4 − x²)·cos φ e o deslocamento normal no topo do meio do vão
    /// E·t·w = −(p·l²/8)·[5l²/(24a²) + 4 + ν] − p·a² = −1,330·10⁵ (w = −0,665 mm). O livro arredonda para 0,06 cm.
    /// As bordas longitudinais (φ = ±90°) ficam presas só na direção x, onde a membrana dá u = 0 (u ∝ cos φ).
    /// Um quarto com simetria.
    /// </summary>
    [Fact]
    public void E3_1_abobada_semicircular_sob_peso_proprio()
    {
        const double a = 9, l = 20, p = 400;
        var s = Mesh(20, 48, (u, v) => V(l / 2 * u, a * Math.Sin(Math.PI / 2 * v), a * Math.Cos(Math.PI / 2 * v)), 0.1, Iso(2e9, 0, p / 0.1));
        Restrain(s.Model, n =>
        {
            var f = Symmetry(n);
            if (Math.Abs(n.X - l / 2) < 1e-9)
            {
                f[1] = f[2] = true;
            }

            f[0] |= Math.Abs(n.Z) < 1e-9;
            return f;
        });
        var r = LinearStaticAnalysis.Run(s.Model, new LoadCase("pp", includeSelfWeight: true));
        var crown = NodeAt(s.Model, 0, 0, a);
        var exact = -(p * l * l / 8 * (5 * l * l / (24 * a * a) + 4) + p * a * a) / (2e9 * 0.1);
        Report("3.1", "w no topo do meio do vão (mm), valor impresso", -0.6, r.Displacement(crown.Id).Uz * 1000);
        Check("3.1", "w no topo do meio do vão (mm), fórmula do livro", exact * 1000, r.Displacement(crown.Id).Uz * 1000, 0.03);

        var e = Near(s.Shells, V(2.5, a * Math.Sin(0.3), a * Math.Cos(0.3)));
        var c = e.LocalAxes().Center;
        var phi = Math.Atan2(c.Y, c.Z);
        var f = r.Shell(e.Id);
        Check("3.1", $"Nx em x = {c.X:F2}, φ = {phi:F2} (kgf/m)", -p / a * (l * l / 4 - c.X * c.X) * Math.Cos(phi), f.Nx, 0.03);
        Check("3.1", $"Nφ em x = {c.X:F2}, φ = {phi:F2} (kgf/m)", -p * a * Math.Cos(phi), f.Ny, 0.03);
    }

    // ---------------------------------------------------------------- capítulos 4 e 12: reservatórios cilíndricos

    /// <summary>Quarto de cilindro de raio a e altura H com malha mais fina junto à base (z = H·u^1,6).</summary>
    private static Surface Tank(double a, double height, double t, int nu, int nv, Material mat) =>
        Mesh(nu, nv, (u, v) => V(a * Math.Cos(Math.PI / 2 * v), a * Math.Sin(Math.PI / 2 * v), height * Math.Pow(u, 1.6)), t, mat, thin: true);

    /// <summary>
    /// Momento meridiano de flexão do reservatório (ν = 0) com empuxo γ(H − x): M = (γ/2β²)·e^(−βx)(A·sen βx − B·cos βx),
    /// com A = H e B = H − 1/β na base engastada, B = 0 na base articulada.
    /// </summary>
    private static double TankMoment(double gamma, double beta, double a, double b, double x) =>
        gamma / (2 * beta * beta) * Math.Exp(-beta * x) * (a * Math.Sin(beta * x) - b * Math.Cos(beta * x));

    /// <summary>Esforço horizontal na base por metro de perímetro (soma das reações radiais do quarto ÷ comprimento).</summary>
    private static double BaseShear(AnalysisResult r, Surface s, double radius) =>
        Enumerable.Range(0, s.Nv + 1).Select(j => s.Grid[0, j]).Distinct()
            .Sum(n => { var q = r.Reaction(n.Id); return (q.Fx * n.X + q.Fy * n.Y) / radius; }) / (Math.PI / 2 * radius);

    /// <summary>
    /// Exemplo 4.1 (p. 58): reservatório de água engastado na base, a = 2,75 m, t = 0,25 m, H = 3,65 m,
    /// γ = 1000 kgf/m³, ν = 0 (β = 1,59 m⁻¹). Livro: Nθ = 2750·[3,65 − x − 3,65·e^(−βx)·cos βx − 3,02·e^(−βx)·sen βx]
    /// e momento de engastamento Mx(0) = 598,26 kgf·m/m (com β arredondado). O teste compara o momento nos centros
    /// dos elementos junto à base e o esforço de anel no meio da altura com a solução fechada, e o momento na base
    /// (nós, recuperado) com o valor do livro.
    /// </summary>
    [Fact]
    public void E4_1_reservatorio_engastado_na_base()
    {
        const double a = 2.75, t = 0.25, h = 3.65, gamma = 1000;
        var beta = Math.Pow(3 / (a * a * t * t), 0.25);
        var s = Tank(a, h, t, 40, 24, Iso(2e9, 0));
        Restrain(s.Model, n => Math.Abs(n.Z) < 1e-9 ? new[] { true, true, true, true, true, true } : Symmetry(n));
        var lc = new LoadCase("água");
        Hydrostatic(lc, s.Shells, gamma, h);
        var r = LinearStaticAnalysis.Run(s.Model, lc);

        var b = h - 1 / beta;
        Report("4.1", "Mx na base (kgf·m/m), livro × solução fechada", 598.26, -TankMoment(gamma, beta, h, b, 0));
        var foot = Near(s.Shells, V(a, 0.1, 0));
        Check("4.1", "Mx na base (kgf·m/m), extrapolado ao nó", -TankMoment(gamma, beta, h, b, 0), -r.ShellAtNode(foot.Id, 0).Mx, 0.03);
        foreach (var x in new[] { 0.05, 0.5, 1.2 })
        {
            var e = Near(s.Shells, V(a, 0.1, x));
            var z = e.LocalAxes().Center.Z;
            Check("4.1", $"Mx em x = {z:F3} m (kgf·m/m)", TankMoment(gamma, beta, h, b, z), r.Shell(e.Id).Mx, 0.03, 8);
        }

        var mid = Near(s.Shells, V(a, 0.1, 1.2));
        var zm = mid.LocalAxes().Center.Z;
        var ring = gamma * a * (h - zm - Math.Exp(-beta * zm) * (h * Math.Cos(beta * zm) + b * Math.Sin(beta * zm)));
        Check("4.1", $"Nθ em x = {zm:F3} m (kgf/m)", ring, r.Shell(mid.Id).Ny, 0.02);
        Report("4.1", "Nθ em x = 1,2 m pela fórmula impressa (kgf/m)",
            2750 * (3.65 - zm - 3.65 * Math.Exp(-1.59 * zm) * Math.Cos(1.59 * zm) - 3.02 * Math.Exp(-1.59 * zm) * Math.Sin(1.59 * zm)), r.Shell(mid.Id).Ny);
    }

    /// <summary>
    /// Exemplo 12.7 (p. 313): reservatório de concreto, a = 8 m, t = 0,40 m, H = 6 m, γ = 1000 kgf/m³, ν = 0,
    /// E = 2·10⁹ kgf/m² (β = 0,736 m⁻¹). Caso (1), base articulada: Mx = 5542,6·ζ(βx), máximo de 1787 kgf·m/m em
    /// βx = π/4, e reação horizontal γH/(2β). Caso (2), base engastada: X1 = Q0 = −7231 kgf/m e
    /// X2 = M0 = 4286 kgf·m/m. Os casos com a laje de fundo flexível e com a cobertura não foram modelados.
    /// </summary>
    [Fact]
    public void E12_7_reservatorio_de_concreto_base_articulada_e_engastada()
    {
        const double a = 8, t = 0.4, h = 6, gamma = 1000;
        var beta = Math.Pow(3 / (a * a * t * t), 0.25);
        foreach (var hinged in new[] { true, false })
        {
            var s = Tank(a, h, t, 40, 24, Iso(2e9, 0));
            Restrain(s.Model, n =>
            {
                var f = Symmetry(n);
                if (Math.Abs(n.Z) < 1e-9)
                {
                    f[0] = f[1] = f[2] = true;
                    f[3] |= !hinged;
                    f[4] |= !hinged;
                    f[5] |= !hinged;
                }

                return f;
            });
            var lc = new LoadCase("água");
            Hydrostatic(lc, s.Shells, gamma, h);
            var r = LinearStaticAnalysis.Run(s.Model, lc);
            if (hinged)
            {
                var x = Math.PI / 4 / beta;
                var e = Near(s.Shells, V(a, 0.3, x));
                var z = e.LocalAxes().Center.Z;
                Report("12.7", "caso 1: Mx máximo (kgf·m/m), livro × solução fechada", 1787, TankMoment(gamma, beta, h, 0, x));
                Check("12.7", $"caso 1: Mx em x = {z:F3} m (kgf·m/m)", TankMoment(gamma, beta, h, 0, z), r.Shell(e.Id).Mx, 0.02);
                Check("12.7", "caso 1: reação horizontal na base (kgf/m)", gamma * h / (2 * beta), -BaseShear(r, s, a), 0.02);
            }
            else
            {
                var b = h - 1 / beta;
                Check("12.7", "caso 2: M0 (kgf·m/m), solução fechada × livro", 4286, -TankMoment(gamma, beta, h, b, 0), 0.002);
                Check("12.7", "caso 2: M0 (kgf·m/m), extrapolado ao nó", 4286, -r.ShellAtNode(Near(s.Shells, V(a, 0.3, 0)).Id, 0).Mx, 0.03);
                Check("12.7", "caso 2: |Q0| (kgf/m)", 7231, -BaseShear(r, s, a), 0.02);
            }
        }
    }

    // ---------------------------------------------------------------- capítulo 6: cúpulas (membrana)

    /// <summary>
    /// Exemplo 6.1 (p. 111): cúpula em paraboloide de revolução r² = C·z (z medido a partir do topo), flecha
    /// f = 15 m, raio da base r0 = 6 m (C = 2,4 m, inclinação K = 2r0/C = 5 na base), t = 0,10 m, peso próprio e
    /// neve de 100 kgf/m² em projeção horizontal; apoio de membrana (tangente ao meridiano) na base.
    /// Na base, peso próprio: Nφ = −(wC/6K²)·[(1 + K²)² − √(1 + K²)] e Nθ = −wC/2 − Nφ/(1 + K²); neve:
    /// Nφ = −(qC/4)·√(1 + K²) e Nθ = −(qC/4)/√(1 + K²). O livro dá peso específico de 2400 kgf/m³, mas as contas
    /// usam w = 224 kgf/m² (2240 kgf/m³): Nφ = −2404,5 (+ 305,9 da neve) kgf/m. Para Nθ o livro divide Nφ por
    /// √(1 + K²) em vez de (1 + K²) e soma a parcela da neve com o sinal trocado, chegando a uma tração de
    /// 103,1 kgf/m; o equilíbrio dá compressão (−176,3 − 11,8 = −188,1 kgf/m). O teste usa w = 224 e compara com
    /// as fórmulas corretas nos centros dos elementos junto à base.
    /// </summary>
    [Fact]
    public void E6_1_cupula_paraboloide()
    {
        const double c = 2.4, r0 = 6, f = 15, w = 224, q = 100;
        var s = Mesh(40, 24, (u, v) =>
        {
            var r = r0 * u;
            return V(r * Math.Cos(Math.PI / 2 * v), r * Math.Sin(Math.PI / 2 * v), f - r * r / c);
        }, 0.1, Iso(2e9, 0, w / 0.1), pole: true);
        foreach (var n in s.Model.Nodes.ToList())
        {
            if (Math.Abs(n.Z) < 1e-9)
            {
                s.Model.AddSupport(Membrane(n, V(n.X / r0, n.Y / r0, -2 * r0 / c)));
            }
            else if (Symmetry(n) is var sym && sym.Any(b => b))
            {
                s.Model.AddSupport(new Support(n, sym));
            }
        }

        var dead = LinearStaticAnalysis.Run(s.Model, new LoadCase("pp", includeSelfWeight: true));
        var lc = new LoadCase("neve");
        Projected(lc, s.Shells, q);
        var snow = LinearStaticAnalysis.Run(s.Model, lc);

        Report("6.1", "Nφ na base, peso próprio (kgf/m)", -2404.5, -(w * c / 150) * (26 * 26 - Math.Sqrt(26)));
        var e = Near(s.Shells, V(5.9, 0.4, f - 5.9 * 5.9 / c));
        var center = e.LocalAxes().Center;
        var k = 2 * Math.Sqrt(center.X * center.X + center.Y * center.Y) / c;
        var nPhi = -(w * c / (6 * k * k)) * (Math.Pow(1 + k * k, 2) - Math.Sqrt(1 + k * k));
        var fd = dead.Shell(e.Id);
        var fs = snow.Shell(e.Id);
        Check("6.1", $"Nφ peso próprio, K = {k:F3} (kgf/m)", nPhi, fd.Nx, 0.02);
        Check("6.1", $"Nθ peso próprio, K = {k:F3} (kgf/m)", -w * c / 2 - nPhi / (1 + k * k), fd.Ny, 0.03);
        Check("6.1", $"Nφ neve, K = {k:F3} (kgf/m)", -q * c / 4 * Math.Sqrt(1 + k * k), fs.Nx, 0.02);
        Check("6.1", $"Nθ neve, K = {k:F3} (kgf/m)", -q * c / 4 / Math.Sqrt(1 + k * k), fs.Ny, 0.05, 1.5);
        Report("6.1", "Nθ total na base (kgf/m), livro × equilíbrio", 103.1, -w * c / 2 - nPhi / (1 + k * k) - q * c / 4 / Math.Sqrt(1 + k * k));
    }

    /// <summary>
    /// Exemplo 6.2 (p. 127): cúpula esférica, a = 6 m, ângulo de abertura 60°, t = 0,10 m, peso próprio de
    /// 150 kgf/m², E = 2·10⁵ kgf/cm², ν = 0, apoio de membrana na borda (v = 0). Deslocamento vertical do topo
    /// = 0,954·a²q/(Et) = 0,026 mm (coeficiente conferido por integração das deformações de membrana); o livro
    /// imprime 0,03 mm.
    /// </summary>
    [Fact]
    public void E6_2_cupula_esferica_deslocamento_do_topo()
    {
        const double a = 6, q = 150, et = 2e9 * 0.1;
        var edge = Math.PI / 3;
        var s = Mesh(30, 8, (u, v) =>
        {
            double psi = edge * u, theta = Math.PI / 2 * v;
            return V(a * Math.Sin(psi) * Math.Cos(theta), a * Math.Sin(psi) * Math.Sin(theta), a * Math.Cos(psi));
        }, 0.1, Iso(2e9, 0, q / 0.1), pole: true);
        foreach (var n in s.Model.Nodes.ToList())
        {
            if (Math.Abs(n.Z - a * Math.Cos(edge)) < 1e-9)
            {
                var rho = Math.Sqrt(n.X * n.X + n.Y * n.Y);
                s.Model.AddSupport(Membrane(n, V(n.X / rho * Math.Cos(edge), n.Y / rho * Math.Cos(edge), -Math.Sin(edge))));
            }
            else if (Symmetry(n) is var sym && sym.Any(b => b))
            {
                s.Model.AddSupport(new Support(n, sym));
            }
        }

        var r = LinearStaticAnalysis.Run(s.Model, new LoadCase("pp", includeSelfWeight: true));
        var top = s.Grid[0, 0];
        Report("6.2", "deslocamento do topo (mm), valor impresso", -0.03, r.Displacement(top.Id).Uz * 1000);
        Check("6.2", "deslocamento do topo (mm), 0,954·a²q/(Et)", -0.954 * a * a * q / et * 1000, r.Displacement(top.Id).Uz * 1000, 0.02);
    }
    // ---------------------------------------------------------------- capítulo 7: flexão na borda da cúpula

    /// <summary>
    /// Exemplo 7.8 (p. 157): cúpula esférica de concreto engastada na borda, a = 28,4 m, ângulo de abertura 28°,
    /// t = 0,10 m, ν = 1/6, carga de 440 kgf/m² de superfície. O livro resolve a flexão de borda pela aproximação
    /// de Geckeler (λ = 22): cortante horizontal X1 = 347 kgf/m e momento X2 = −113 kgf·m/m, e na borda
    /// Nφ = −6,33 tf/m (membrana −6,64) e Nθ = −1,12 tf/m (membrana −4,40). A casca fina (Kirchhoff) com malha
    /// adensada na borda serve de referência para a aproximação.
    /// </summary>
    [Fact]
    public void E7_8_cupula_engastada_flexao_de_borda()
    {
        const double a = 28.4, q = 440, nu = 1.0 / 6;
        var edge = 28 * Math.PI / 180;
        var s = Mesh(60, 32, (u, v) =>
        {
            double psi = edge * (1 - Math.Pow(1 - u, 2.5)), theta = Math.PI / 2 * v;
            return V(a * Math.Sin(psi) * Math.Cos(theta), a * Math.Sin(psi) * Math.Sin(theta), a * Math.Cos(psi));
        }, 0.1, Iso(2e9, nu, q / 0.1), pole: true, thin: true);
        var zEdge = a * Math.Cos(edge);
        Restrain(s.Model, n => Math.Abs(n.Z - zEdge) < 1e-9 ? new[] { true, true, true, true, true, true } : Symmetry(n));
        var r = LinearStaticAnalysis.Run(s.Model, new LoadCase("pp", includeSelfWeight: true));

        // Elemento da borda junto a θ ≈ 45°: os valores no nó da borda (índices locais 1 e 2 estão na borda).
        var foot = s.Shells[(s.Nu - 1) * s.Nv + s.Nv / 2];
        var atEdge = r.ShellAtNode(foot.Id, 1);
        var membrane = -a * q / (1 + Math.Cos(edge));
        Report("7.8", "Nφ de membrana na borda (kgf/m)", -6640, membrane);
        Check("7.8", "Mφ na borda (kgf·m/m), |X2|", 113, Math.Abs(atEdge.Mx), 0.10);
        Check("7.8", "Nφ na borda (kgf/m)", -6330, atEdge.Nx, 0.03);
        Report("7.8", "Nθ na borda (kgf/m)", -1120, atEdge.Ny);

        // Cortante de borda: reação horizontal por metro menos o empuxo de membrana Nφ·cos α.
        var edgeNodes = Enumerable.Range(0, s.Nv + 1).Select(j => s.Grid[s.Nu, j]).ToList();
        var radius = a * Math.Sin(edge);
        var horizontal = edgeNodes.Sum(n => { var f = r.Reaction(n.Id); return (f.Fx * n.X + f.Fy * n.Y) / radius; }) / (Math.PI / 2 * radius);
        Check("7.8", "X1 = reação horizontal − empuxo de membrana (kgf/m)", 347, Math.Abs(Math.Abs(horizontal) - Math.Abs(membrane * Math.Cos(edge))), 0.10);
    }

    // ---------------------------------------------------------------- capítulo 10: paraboloide hiperbólico

    /// <summary>
    /// Exemplo 10.1 (p. 221): guarda-chuva de quatro paraboloides hiperbólicos em planta de 6 m × 6 m com pilares
    /// nos cantos; cada quadrante z = f·[1 − (1 − x/a)(1 − y/b)], a = b = 3 m, f = 1 m: as cumeeiras horizontais
    /// ficam nas linhas médias e as vigas de borda inclinadas sobem do pilar ao meio do lado; tirantes horizontais
    /// ligam os pilares. Carga de 400 kgf/m² em projeção horizontal. Membrana: Nxy = −p·a·b/(2f) = −1800 kgf/m;
    /// viga de borda com −5,692 tf junto ao pilar; cumeeira com −10,8 tf no centro; tirante +5,4 tf; pilar 3,6 tf.
    /// Modelo de um quadrante com simetria nas cumeeiras (cada cumeeira entra com meia seção e leva metade da
    /// força). Espessura, seção das vigas e concreto (não dados no exemplo): 6 cm, 20 cm × 40 cm e E = 2·10⁹ kgf/m²;
    /// tirante rígido, como supõe a membrana (com um tirante de aço de 10 cm² as vigas de borda, que formam um V
    /// invertido entre os pilares, seguram parte do empuxo e o tirante cai para 3,9 tf).
    /// Reação do pilar, tirante e cisalhamento puro da casca fecham com o livro. A força nas vigas não: a membrana
    /// põe toda a força acumulada nas vigas, mas a casca de 6 cm ao lado delas é rígida no plano e leva a maior
    /// parte (viga de borda −4,4 tf junto ao pilar; cumeeira −2,2 tf no centro, contra −10,8). A soma é a mesma
    /// (o equilíbrio do quadrante amarra a cumeeira ao tirante); o teste mostra as forças nas vigas sem conferir.
    /// </summary>
    [Fact]
    public void E10_1_guarda_chuva_de_paraboloides_hiperbolicos()
    {
        const double a = 3, f = 1, p = 400;
        var concrete = Iso(2e9, 0.2);
        var s = Mesh(16, 16, (u, v) => V(a * u, a * v, f * (1 - (1 - u) * (1 - v))), 0.06, concrete);
        var model = s.Model;
        double area = 0.2 * 0.4, iy = 0.2 * Math.Pow(0.4, 3) / 12, iz = 0.4 * Math.Pow(0.2, 3) / 12;
        var beam = new Section("viga de borda", area, iy, iz, iy + iz);
        var half = new Section("meia cumeeira", area / 2, iy / 2, iz / 2, (iy + iz) / 2);
        var id = 0;
        List<Member> Line(Func<int, Node> at, int count, Section section)
        {
            var list = new List<Member>();
            for (var k = 0; k < count; k++)
            {
                list.Add(model.AddMember(new Member(++id, at(k), at(k + 1), section, concrete)));
            }

            return list;
        }

        var edgeX = Line(k => s.Grid[k, 0], s.Nu, beam);      // y = 0, sobe de (0, 0, 0) a (3, 0, 1)
        Line(k => s.Grid[0, k], s.Nv, beam);                   // x = 0
        var ridge = Line(k => s.Grid[k, s.Nv], s.Nu, half);   // y = 3, horizontal
        Line(k => s.Grid[s.Nu, k], s.Nv, half);               // x = 3

        var column = s.Grid[0, 0];
        var tieEndX = model.AddNode(10001, a, 0, 0);
        var tieEndY = model.AddNode(10002, 0, a, 0);
        var tie = model.AddMember(new Member(++id, column, tieEndX, new Section("tirante", 1, 0, 0, 0), Iso(2e10, 0.3), MemberBehavior.Truss));
        model.AddMember(new Member(++id, column, tieEndY, new Section("tirante", 1, 0, 0, 0), Iso(2e10, 0.3), MemberBehavior.Truss));
        model.AddSupport(new Support(column, new[] { false, false, true, false, false, false }));
        model.AddSupport(new Support(tieEndX, new[] { true, true, true, false, false, false }));
        model.AddSupport(new Support(tieEndY, new[] { true, true, true, false, false, false }));
        Restrain(model, n =>
        {
            if (n == tieEndX || n == tieEndY || n == column)
            {
                return null;
            }

            var r = new bool[6];
            if (Math.Abs(n.X - a) < 1e-9)
            {
                r[0] = r[4] = r[5] = true;
            }

            if (Math.Abs(n.Y - a) < 1e-9)
            {
                r[1] = r[3] = r[5] = true;
            }

            return r;
        });

        var lc = new LoadCase("p");
        Projected(lc, s.Shells, p);
        var res = LinearStaticAnalysis.Run(model, lc);

        Check("10.1", "reação do pilar (kgf)", 3600, res.Reaction(column.Id).Fz, 0.001);
        Check("10.1", "tirante (kgf)", 5400, res.InternalForcesAt(tie.Id, 0).N, 0.05);
        Report("10.1", "viga de borda junto ao pilar (kgf)", -5692, res.InternalForcesAt(edgeX[0].Id, 0).N);
        Report("10.1", "viga de borda no meio (kgf)", -5692 / 2.0, res.InternalForcesAt(edgeX[s.Nu / 2].Id, 0).N);
        Report("10.1", "cumeeira no centro, o dobro da meia seção (kgf)", -10800, 2 * res.InternalForcesAt(ridge[^1].Id, ridge[^1].Length).N);
        var mid = r(res, Near(s.Shells, V(1.5, 1.5, 0.75)));
        Check("10.1", "Nxy no meio do quadrante (kgf/m)", -1800, mid, 0.03);

        static double r(AnalysisResult res, ShellElement e) => res.Shell(e.Id).Nxy;
    }

    // ---------------------------------------------------------------- problemas do capítulo 4

    /// <summary>
    /// Problema P4.1 (p. 60): tubo longo de raio a com carga radial P por unidade de perímetro aplicada num anel no
    /// meio do comprimento. Solução clássica (viga sobre base elástica): M = (P/4β)·e^(−βx)(cos βx − sen βx), com
    /// M0 = P/(4β) sob a carga. O livro imprime M0 = P·a/(4β), dimensionalmente incoerente com P em força por
    /// unidade de largura. Dados escolhidos: a = 1 m, t = 0,02 m, ν = 0,3, P = 1000 N/m; metade do comprimento
    /// (1 m ≈ 9/β) com simetria no plano da carga e um quarto da circunferência.
    /// </summary>
    [Fact]
    public void P4_1_tubo_com_carga_em_anel()
    {
        const double a = 1, t = 0.02, nu = 0.3, load = 1000, half = 1;
        var beta = Math.Pow(3 * (1 - nu * nu) / (a * a * t * t), 0.25);
        var s = Mesh(60, 24, (u, v) => V(a * Math.Cos(Math.PI / 2 * v), a * Math.Sin(Math.PI / 2 * v), half * Math.Pow(u, 1.6)), t, Iso(2e11, nu), thin: true);
        Restrain(s.Model, n =>
        {
            var f = Symmetry(n);
            if (Math.Abs(n.Z) < 1e-9)
            {
                f[2] = f[3] = f[4] = true;
            }

            return f;
        });
        var lc = new LoadCase("P");
        for (var j = 0; j < s.Nv; j++)
        {
            var e = s.Shells[j];
            var c = e.LocalAxes().Center;
            var radial = V(c.X, c.Y, 0).Normalized();
            lc.Add(new ShellEdgeLoad(e, 3, V(-radial.X * load / 2, -radial.Y * load / 2, 0)));
        }

        var r = LinearStaticAnalysis.Run(s.Model, lc);
        var m0 = load / (4 * beta);
        Check("P4.1", "M0 sob a carga (N·m/m), extrapolado ao nó", m0, Math.Abs(r.ShellAtNode(s.Shells[s.Nv / 2].Id, 0).Mx), 0.03);
        foreach (var x in new[] { 0.03, 0.12 })
        {
            var e = Near(s.Shells, V(a, 0.1, x));
            var z = e.LocalAxes().Center.Z;
            Check("P4.1", $"Mx em x = {z:F3} m (N·m/m), em módulo", Math.Abs(m0 * Math.Exp(-beta * z) * (Math.Cos(beta * z) - Math.Sin(beta * z))),
                Math.Abs(r.Shell(e.Id).Mx), 0.03, 0.5);
        }
    }

    // ---------------------------------------------------------------- capítulo 13: flambagem

    /// <summary>
    /// Seção 13.7.2 (p. 362): cilindro com compressão axial e bordas simplesmente apoiadas (w = v = 0). Carga
    /// crítica clássica σcr = E·t/[a·√(3(1 − ν²))]. Com ν = 0 a compressão prévia não expande o tubo e não há
    /// flexão antes da flambagem. Dados: a = 1 m, t = 0,01 m, comprimento de seis meias-ondas axissimétricas
    /// (λ = π·√(a·t)/[12(1 − ν²)]^¼), um quarto da circunferência com simetria.
    /// </summary>
    [Fact]
    public void S13_7_cilindro_com_compressao_axial()
    {
        const double a = 1, t = 0.01, e = 2e11;
        var length = 6 * Math.PI * Math.Sqrt(a * t) / Math.Pow(12, 0.25);
        var s = Mesh(72, 24, (u, v) => V(a * Math.Cos(Math.PI / 2 * v), a * Math.Sin(Math.PI / 2 * v), length * u), t, Iso(e, 0), thin: true);
        Restrain(s.Model, n =>
        {
            var f = Symmetry(n);
            if (Math.Abs(n.Z) < 1e-9 || Math.Abs(n.Z - length) < 1e-9)
            {
                f[0] = f[1] = true;
            }

            f[2] |= Math.Abs(n.Z) < 1e-9;
            return f;
        });
        var lc = new LoadCase("N");
        for (var j = 0; j < s.Nv; j++)
        {
            lc.Add(new ShellEdgeLoad(s.Shells[(s.Nu - 1) * s.Nv + j], 1, V(0, 0, -1)));
        }

        var b = BucklingAnalysis.Run(s.Model, lc);
        Check("13.7.2", "Ncr = σcr·t (N/m)", e * t * t / (a * Math.Sqrt(3)), b.Modes[0].Factor, 0.04);
    }

    /// <summary>Anel ou arco circular plano (plano XZ) de raio R com pressão radial p para dentro, em nós.</summary>
    private static (StructuralModel Model, LoadCase Load, List<Node> Nodes) Ring(double radius, double ei, double from, double to, int count, bool closed)
    {
        var model = StructuralModel.Plane();
        var nodes = new List<Node>();
        var step = (to - from) / count;
        for (var k = 0; k < (closed ? count : count + 1); k++)
        {
            var th = from + k * step;
            nodes.Add(model.AddNode(k + 1, radius * Math.Cos(th), 0, radius * Math.Sin(th)));
        }

        var section = Section.Plane("anel", 1e4 * ei, ei);
        var mat = new Material("anel", 1, 0, 0.4);
        for (var k = 0; k < count; k++)
        {
            model.AddMember(new Member(k + 1, nodes[k], nodes[(k + 1) % nodes.Count], section, mat));
        }

        var lc = new LoadCase("p");
        for (var k = 0; k < nodes.Count; k++)
        {
            var th = from + k * step;
            var share = closed || (k > 0 && k < count) ? step * radius : step * radius / 2;
            lc.Add(new NodalLoad(nodes[k], Fx: -Math.Cos(th) * share, Fz: -Math.Sin(th) * share));
        }

        return (model, lc, nodes);
    }

    /// <summary>
    /// Faixa de anel ou arco (plano XY, eixo z ao longo da largura) em estado plano de deformação: casca de raio R,
    /// espessura t e E tal que E·t³/12 = 1 (rigidez EI = 1 por unidade de largura, ν = 0), entre os ângulos dados,
    /// com pressão radial unitária para dentro.
    /// </summary>
    private static (Surface Surface, LoadCase Load) Strip(double from, double to, int count, bool follower)
    {
        const double t = 0.01, width = 0.05;
        var s = Mesh(1, count, (u, v) =>
        {
            var th = from + (to - from) * v;
            return V(Math.Cos(th), Math.Sin(th), width * u);
        }, t, Iso(12 / (t * t * t), 0), thin: true);
        var lc = new LoadCase("p");
        foreach (var e in s.Shells)
        {
            var (_, _, z, c) = e.LocalAxes();
            lc.Add(new ShellPressure(e, Vector3.Dot(z, V(c.X, c.Y, 0)) > 0 ? -1 : 1) { Follower = follower });
        }

        return (s, lc);
    }

    /// <summary>
    /// Problema P13.1 (p. 372; também a fórmula 13-32 do tubo longo, p. 365): anel de raio R e rigidez EI sob
    /// pressão externa uniforme; o livro pede mostrar que pcr = 3EI/R³ (modo oval). 3EI/R³ é o valor da pressão
    /// que continua normal ao anel deformado (pressão de fluido), e o livro chama a carga de "permanente". A faixa
    /// de casca com pressão seguidora (rigidez de carga na flambagem) dá 3EI/R³; com a pressão de direção fixa dá
    /// 4EI/R³, o valor clássico das cargas que não giram (energia: EI·n²/R³ com n = 2). O anel de barras retas com
    /// a mesma dupla simetria também dá 4EI/R³.
    /// </summary>
    [Fact]
    public void P13_1_anel_sob_pressao_externa()
    {
        var (s, lc) = Strip(0, Math.PI / 2, 32, follower: true);
        Restrain(s.Model, n => { var f = Symmetry(n); f[2] = f[3] = f[4] = true; return f; });
        Check("P13.1", "pcr·R³/EI, casca com pressão seguidora", 3, BucklingAnalysis.Run(s.Model, lc).Modes[0].Factor, 0.02);

        var (fixedShell, fixedLoad) = Strip(0, Math.PI / 2, 32, follower: false);
        Restrain(fixedShell.Model, n => { var f = Symmetry(n); f[2] = f[3] = f[4] = true; return f; });
        Check("P13.1", "pcr·R³/EI, casca com pressão de direção fixa (4EI/R³)", 4, BucklingAnalysis.Run(fixedShell.Model, fixedLoad).Modes[0].Factor, 0.02);

        // Anel de 64 barras com dupla simetria (pontos a 0°, 90°, 180° e 270° sem giro e sem deslocamento tangencial),
        // como a faixa de casca: 4EI/R³.
        var (model, load, nodes) = Ring(1, 1, 0, 2 * Math.PI, 64, closed: true);
        foreach (var k in new[] { 0, 32 })
        {
            model.AddSupport(new Support(nodes[k], new[] { false, false, true, false, true, false }));
        }

        foreach (var k in new[] { 16, 48 })
        {
            model.AddSupport(new Support(nodes[k], new[] { true, false, false, false, true, false }));
        }

        Check("P13.1", "pcr·R³/EI, 64 barras com dupla simetria", 4, BucklingAnalysis.Run(model, load).Modes[0].Factor, 0.01);

        // Com só três apontamentos tangenciais (sem impedir o giro dos nós), o anel sob forças de direção fixa não é
        // neutro ao giro de corpo rígido: as forças, que não giram com ele, dão um binário que desestabiliza. O modo
        // mistura o giro com a ovalização e a carga cai para 3,27EI/R³; a energia exata do anel discretizado, com os
        // mesmos apoios, dá o mesmo (3,18; 3,25; 3,26 com 16, 32 e 48 barras). Não é erro do motor: é o vínculo.
        var (loose, looseLoad, looseNodes) = Ring(1, 1, 0, 2 * Math.PI, 64, closed: true);
        loose.AddSupport(new Support(looseNodes[0], new[] { false, false, true, false, false, false }));
        loose.AddSupport(new Support(looseNodes[16], new[] { true, false, false, false, false, false }));
        loose.AddSupport(new Support(looseNodes[48], new[] { true, false, false, false, false, false }));
        Check("P13.1", "pcr·R³/EI, 64 barras presas em três pontos (giro livre)", 3.27, BucklingAnalysis.Run(loose, looseLoad).Modes[0].Factor, 0.005);
    }

    /// <summary>
    /// Problema P13.2 (p. 372): arco circular biarticulado de raio R e semiabertura α sob pressão radial uniforme.
    /// O livro imprime pcr = (3EI/R³)(π²/α² − 1); a fórmula clássica (Timoshenko e Gere, 1961, § 7.5) é
    /// pcr = (EI/R³)(π²/α² − 1), para pressão que se mantém normal ao eixo; o fator 3 é do anel fechado (P13.1) e
    /// não cabe aqui. Com α = 60°: 8EI/R³ (o livro daria 24). Faixa de casca com pressão seguidora.
    /// </summary>
    [Fact]
    public void P13_2_arco_biarticulado_sob_pressao()
    {
        var alpha = Math.PI / 3;
        var (s, lc) = Strip(Math.PI / 2 - alpha, Math.PI / 2 + alpha, 64, follower: true);
        Restrain(s.Model, n =>
        {
            var end = Math.Abs(Math.Atan2(n.Y, n.X) - Math.PI / 2) > alpha - 1e-6;
            return new[] { end, end, true, true, true, false };
        });
        var result = BucklingAnalysis.Run(s.Model, lc);
        var factor = result.Modes[0].Factor;
        var classic = Math.PI * Math.PI / (alpha * alpha) - 1;
        // Bordas presas: a parte não simétrica da rigidez de carga se anula e não há aviso.
        Assert.DoesNotContain(result.Notes, n => n.Contains("simetrizada"));

        // Arco engastado numa ponta e livre na outra: a rigidez de carga não é simétrica e a análise refaz o autovalor
        // com a matriz completa.
        var (free, freeLoad) = Strip(Math.PI / 2 - alpha, Math.PI / 2 + alpha, 32, follower: true);
        Restrain(free.Model, n =>
        {
            var fixedEnd = Math.Atan2(n.Y, n.X) < Math.PI / 2 - alpha + 1e-6;
            return new[] { fixedEnd, fixedEnd, true, true, true, fixedEnd };
        });
        var open = BucklingAnalysis.Run(free.Model, freeLoad, 3);
        _out.WriteLine(string.Join(" / ", open.Notes));
        // Com a rigidez de carga completa não há autovalor real: o arco em balanço sob pressão seguidora só perde a
        // estabilidade por flutter, como a coluna de Beck (ver Coluna_de_Ziegler_com_forca_parcialmente_seguidora).
        Assert.Contains(open.Notes, n => n.Contains("flutter"));
        Report("P13.2", "pcr·R³/EI, fórmula impressa", 3 * classic, factor);
        Check("P13.2", "pcr·R³/EI, (π²/α² − 1)", classic, factor, 0.02);
    }
    // ---------------------------------------------------------------- problemas dos capítulos 3 e 6 (membrana)

    /// <summary>
    /// Problema P3.4 (p. 38): chaminé cilíndrica engastada na base e livre no topo sob vento p_r = −q·cos θ;
    /// comparar a membrana com a teoria de viga. Membrana (x medido do topo): Nθ = −q·a·cos θ,
    /// Nxθ = −q·x·sen θ e Nx = q·x²·cos θ/(2a), que é a tensão de flexão da viga em balanço (M = π·q·a·x²/2,
    /// W = π·a²·t). Dados escolhidos: a = 2 m, altura de 20 m, t = 0,20 m, q = 100 kgf/m²; meia chaminé com
    /// simetria em y = 0; confere a meia altura, longe do engaste.
    /// </summary>
    [Fact]
    public void P3_4_chamine_sob_vento()
    {
        const double a = 2, height = 20, q = 100;
        var s = Mesh(40, 48, (u, v) => V(a * Math.Cos(Math.PI * v), a * Math.Sin(Math.PI * v), height * u), 0.2, Iso(2e9, 0.2));
        Restrain(s.Model, n =>
        {
            if (Math.Abs(n.Z) < 1e-9)
            {
                return new[] { true, true, true, true, true, true };
            }

            var f = new bool[6];
            if (Math.Abs(n.Y) < 1e-9)
            {
                f[1] = f[3] = f[5] = true;
            }

            return f;
        });
        var lc = new LoadCase("vento");
        foreach (var e in s.Shells)
        {
            var (_, _, z, c) = e.LocalAxes();
            var outward = Vector3.Dot(z, V(c.X, c.Y, 0)) > 0 ? 1 : -1;
            lc.Add(new ShellPressure(e, 0) { NodeValues = e.Nodes.Select(n => -outward * q * n.X / a).ToArray() });
        }

        var r = LinearStaticAnalysis.Run(s.Model, lc);
        var windward = Near(s.Shells, V(a, 0.1, 10));
        var c0 = windward.LocalAxes().Center;
        double x0 = height - c0.Z, th0 = Math.Atan2(c0.Y, c0.X);
        Check("P3.4", $"Nx a {x0:F2} m do topo, θ = {th0:F3} (kgf/m)", q * x0 * x0 * Math.Cos(th0) / (2 * a), r.Shell(windward.Id).Nx, 0.02);
        Check("P3.4", $"Nθ a {x0:F2} m do topo, θ = {th0:F3} (kgf/m)", -q * a * Math.Cos(th0), r.Shell(windward.Id).Ny, 0.03);
        var side = Near(s.Shells, V(0.05, a, 10));
        var c1 = side.LocalAxes().Center;
        double x1 = height - c1.Z, th1 = Math.Atan2(c1.Y, c1.X);
        Check("P3.4", $"|Nxθ| a {x1:F2} m do topo, θ = {th1:F3} (kgf/m)", q * x1 * Math.Sin(th1), Math.Abs(r.Shell(side.Id).Nxy), 0.02);
    }

    /// <summary>
    /// Problema P6.1 (p. 137): cúpula ogival (meridiano em arco de raio a cujo centro fica fora do eixo; a normal
    /// no topo faz o ângulo φ0 com a vertical) sob peso próprio P por área, apoio de membrana contínuo na base.
    /// Fórmulas pedidas: Nφ = −P·a·[(cos φ0 − cos φ) − (φ − φ0)·sen φ0]/[(sen φ − sen φ0)·sen φ] e
    /// Nθ = −(P·a/sen²φ)·[(φ − φ0)·sen φ0 − (cos φ0 − cos φ) + (sen φ − sen φ0)·cos φ·sen φ]. Dados escolhidos:
    /// a = 10 m, φ0 = 15°, base em φ = 75°, t = 0,10 m, P = 250 kgf/m².
    /// </summary>
    [Fact]
    public void P6_1_cupula_ogival()
    {
        const double a = 10, p = 250;
        double phi0 = 15 * Math.PI / 180, phiB = 75 * Math.PI / 180;
        var s = Mesh(40, 24, (u, v) =>
        {
            var phi = phi0 + (phiB - phi0) * u;
            var rho = a * (Math.Sin(phi) - Math.Sin(phi0));
            return V(rho * Math.Cos(Math.PI / 2 * v), rho * Math.Sin(Math.PI / 2 * v), a * Math.Cos(phi));
        }, 0.1, Iso(2e9, 0, p / 0.1), pole: true);
        foreach (var n in s.Model.Nodes.ToList())
        {
            if (Math.Abs(n.Z - a * Math.Cos(phiB)) < 1e-9)
            {
                var rho = Math.Sqrt(n.X * n.X + n.Y * n.Y);
                s.Model.AddSupport(Membrane(n, V(n.X / rho * Math.Cos(phiB), n.Y / rho * Math.Cos(phiB), -Math.Sin(phiB))));
            }
            else if (Symmetry(n) is var sym && sym.Any(b => b))
            {
                s.Model.AddSupport(new Support(n, sym));
            }
        }

        var r = LinearStaticAnalysis.Run(s.Model, new LoadCase("pp", includeSelfWeight: true));
        foreach (var target in new[] { 45.0, 65.0 })
        {
            var t0 = target * Math.PI / 180;
            var rho0 = a * (Math.Sin(t0) - Math.Sin(phi0));
            var e = Near(s.Shells, V(rho0 * Math.Cos(0.7), rho0 * Math.Sin(0.7), a * Math.Cos(t0)));
            var c = e.LocalAxes().Center;
            var phi = Math.Asin(Math.Sqrt(c.X * c.X + c.Y * c.Y) / a + Math.Sin(phi0));
            double sp = Math.Sin(phi), s0 = Math.Sin(phi0), cp = Math.Cos(phi), c0 = Math.Cos(phi0);
            var nPhi = -p * a * ((c0 - cp) - (phi - phi0) * s0) / ((sp - s0) * sp);
            var nTheta = -p * a / (sp * sp) * ((phi - phi0) * s0 - (c0 - cp) + (sp - s0) * cp * sp);
            var f = r.Shell(e.Id);
            Check("P6.1", $"Nφ em φ = {phi * 180 / Math.PI:F1}° (kgf/m)", nPhi, f.Nx, 0.02);
            Check("P6.1", $"Nθ em φ = {phi * 180 / Math.PI:F1}° (kgf/m)", nTheta, f.Ny, 0.03, 10);
        }
    }
}
