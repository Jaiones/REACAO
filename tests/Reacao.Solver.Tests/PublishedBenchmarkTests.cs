using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Problemas publicados que faltavam na comparação: casca em malha distorcida (placa esconsa de Morley, placa torcida
/// sobre três cantos), flambagem de placa por cisalhamento e tirante só de tração em 2ª ordem.
/// </summary>
public class PublishedBenchmarkTests
{
    private readonly ITestOutputHelper _out;

    public PublishedBenchmarkTests(ITestOutputHelper output) => _out = output;

    private static Material Isotropic(double e, double nu) => new("isotrópico", e, 0, e / (2 * (1 + nu)));

    /// <summary>Malha de quadriláteros pelo mapeamento bilinear dos quatro cantos (ξ ao longo de c0→c1, η de c0→c3).</summary>
    private static (StructuralModel Model, Node[,] Nodes) Mapped(
        (double X, double Y) c0, (double X, double Y) c1, (double X, double Y) c2, (double X, double Y) c3,
        int n, double thickness, Material mat, Func<int, int, (double Dx, double Dy)>? shift = null)
    {
        var model = new StructuralModel();
        var nodes = new Node[n + 1, n + 1];
        var id = 0;
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j <= n; j++)
            {
                var (s, t) = ((double)i / n, (double)j / n);
                var x = (1 - s) * (1 - t) * c0.X + s * (1 - t) * c1.X + s * t * c2.X + (1 - s) * t * c3.X;
                var y = (1 - s) * (1 - t) * c0.Y + s * (1 - t) * c1.Y + s * t * c2.Y + (1 - s) * t * c3.Y;
                var (dx, dy) = shift?.Invoke(i, j) ?? (0, 0);
                nodes[i, j] = model.AddNode(++id, x + dx, y + dy, 0);
            }
        }

        var e = 0;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                model.AddShell(new ShellElement(++e, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], thickness, mat));
            }
        }

        return (model, nodes);
    }

    /// <summary>
    /// Placa esconsa de Morley (Morley, L. S. D., Skew Plates and Structures, Pergamon, 1963): losango de lado L com
    /// ângulo de 30°, apoiada nas quatro bordas só na flecha, carga uniforme q, ν = 0,3, L/t = 1000. Flecha no centro:
    /// w = 0,4083·10⁻³·q·L⁴/D. Os elementos são paralelogramos de 30°, e o canto obtuso tem singularidade. O MITC4
    /// converge devagar e por baixo: −16% com 16 × 16 e −7% com 64 × 64, os mesmos números do ShellMITC4 do OpenSees
    /// 3.8 na mesma malha (0,3431; 0,3616; 0,3807·10⁻³); o ShellDKGQ (Kirchhoff) dá 0,443; 0,425; 0,418.
    /// </summary>
    [Theory]
    [InlineData(16, 0.3431e-3)]
    [InlineData(32, 0.3616e-3)]
    [InlineData(64, 0.3807e-3)]
    public void Placa_esconsa_de_Morley(int n, double openSees)
    {
        const double l = 100, t = 0.1, nu = 0.3, q = 1;
        var e = 12 * (1 - nu * nu) / (t * t * t); // D = 1
        var (c, s) = (Math.Cos(Math.PI / 6), Math.Sin(Math.PI / 6));
        var (model, nodes) = Mapped((0, 0), (l, 0), (l + l * c, l * s), (l * c, l * s), n, t, Isotropic(e, nu));
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j <= n; j++)
            {
                var edge = i == 0 || j == 0 || i == n || j == n;
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, edge, false, false, true }));
            }
        }

        var lc = new LoadCase("q");
        foreach (var sh in model.Shells)
            lc.Add(new ShellPressure(sh, -q, ShellLoadDirection.GlobalZ));
        var w = -LinearStaticAnalysis.Run(model, lc).Displacement(nodes[n / 2, n / 2].Id).Uz;
        _out.WriteLine($"Morley {n}×{n}: {w / (q * Math.Pow(l, 4)):E4} (0,4083E-003)");
        Near(openSees * q * Math.Pow(l, 4), w, relative: 1e-3);
        Assert.InRange(w / (0.4083e-3 * q * Math.Pow(l, 4)), 0.83, 1.0);
    }

    /// <summary>
    /// Placa quadrada apoiada em três cantos, com força P no quarto: torção pura, M_xy = P/2 constante e
    /// w = P·a²/(2·D·(1 − ν)) no canto carregado (Timoshenko e Woinowsky-Krieger, Theory of Plates and Shells, 2ª ed.,
    /// art. 11). Com os nós internos fora de esquadro, o elemento que passa no teste da malha de flexão dá o valor exato.
    /// </summary>
    [Fact]
    public void Placa_torcida_em_malha_distorcida()
    {
        const int n = 8;
        const double a = 1, t = 0.01, e = 200e6, nu = 0.3, p = 1;
        var h = a / n;
        (double, double) Shift(int i, int j) => i == 0 || j == 0 || i == n || j == n
            ? (0, 0)
            : (0.25 * h * Math.Sin(2.1 * i + 1.3 * j), 0.25 * h * Math.Cos(1.7 * i - 0.9 * j));
        var (model, nodes) = Mapped((0, 0), (a, 0), (a, a), (0, a), n, t, Isotropic(e, nu), Shift);
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j <= n; j++)
            {
                var corner = (i == 0 || i == n) && (j == 0 || j == n) && !(i == n && j == n);
                model.AddSupport(new Support(nodes[i, j], new[] { true, true, corner, false, false, true }));
            }
        }

        var w = -LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(nodes[n, n], Fz: -p))).Displacement(nodes[n, n].Id).Uz;
        var d = e * t * t * t / (12 * (1 - nu * nu));
        _out.WriteLine($"placa torcida: {w} ({p * a * a / (2 * d * (1 - nu))})");
        Near(p * a * a / (2 * d * (1 - nu)), w, relative: 0.005);
    }

    /// <summary>
    /// Flambagem de placa quadrada apoiada sob cisalhamento puro: N_xy,cr = k·π²·D/a² com k = 9,34 (Timoshenko e Gere,
    /// Theory of Elastic Stability, 2ª ed., art. 9.7). Com 32 × 32 dá 9,39 (+0,5%); com 20 × 20, 9,52.
    /// </summary>
    [Theory]
    [InlineData(32)]
    public void Flambagem_de_placa_por_cisalhamento(int n)
    {
        const double a = 2, t = 0.01, e = 200e6, nu = 0.3;
        var (model, nodes) = Mapped((0, 0), (a, 0), (a, a), (0, a), n, t, Isotropic(e, nu));
        var lc = new LoadCase("cisalhamento");
        var share = a / n;
        for (var i = 0; i <= n; i++)
        {
            for (var j = 0; j <= n; j++)
            {
                var edge = i == 0 || j == 0 || i == n || j == n;
                model.AddSupport(new Support(nodes[i, j], new[] { i == 0 && j == 0, j == 0 && (i == 0 || i == n), edge, false, false, i == 0 && j == 0 }));
            }
        }

        // N_xy = 1 nas quatro bordas: em x = a, força em +y; em x = 0, em −y; em y = a, em +x; em y = 0, em −x.
        for (var k = 0; k <= n; k++)
        {
            var f = share * (k == 0 || k == n ? 0.5 : 1.0);
            lc.Add(new NodalLoad(nodes[n, k], Fy: f)).Add(new NodalLoad(nodes[0, k], Fy: -f));
            lc.Add(new NodalLoad(nodes[k, n], Fx: f)).Add(new NodalLoad(nodes[k, 0], Fx: -f));
        }

        var factor = BucklingAnalysis.Run(model, lc).Modes[0].Factor;
        var d = e * t * t * t / (12 * (1 - nu * nu));
        var k_ = factor * a * a / (Math.PI * Math.PI * d);
        _out.WriteLine($"cisalhamento {n}: k = {k_:F3} (9,34)");
        Near(9.34, k_, relative: 0.01);
    }

    /// <summary>
    /// Quadro rotulado contraventado por X de tirantes só de tração, com força lateral H e P em cada pilar, em P-Delta:
    /// só a diagonal que estica trabalha, e o deslocamento é Δ = H/(k − 2P/h), com k = E·A·cos²θ/d a rigidez lateral
    /// da diagonal (rigidez do andar menos a perda P·Δ/h dos pilares; Galambos e Surovek, Structural Stability of Steel,
    /// 2008, cap. 2, pórtico contraventado). Pilares e viga axialmente rígidos para o encurtamento não entrar.
    /// </summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.8)]
    public void Tirante_so_de_tracao_em_segunda_ordem(double ratio)
    {
        const double b = 4, hgt = 3, at = 5e-4, horizontal = 10;
        var d = Math.Sqrt(b * b + hgt * hgt);
        var k = E * at * b * b / (d * d * d);
        var p = ratio * k * hgt / 2;
        var rigid = Section.Plane("rígida", 1e3, 1e-2);
        var tie = Section.Plane("tirante", at, 1e-10);
        var model = StructuralModel.Plane();
        var nd = new[] { model.AddPlaneNode(1, 0, 0), model.AddPlaneNode(2, 0, hgt), model.AddPlaneNode(3, b, hgt), model.AddPlaneNode(4, b, 0) };
        model.AddMember(new Member(1, nd[0], nd[1], rigid, Steel));
        model.AddMember(new Member(2, nd[1], nd[2], rigid, Steel, MemberBehavior.Truss));
        model.AddMember(new Member(3, nd[3], nd[2], rigid, Steel));
        model.AddMember(new Member(4, nd[0], nd[2], tie, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddMember(new Member(5, nd[3], nd[1], tie, Steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        model.AddSupport(Support.Pinned(nd[0]));
        model.AddSupport(Support.Pinned(nd[3]));
        var lc = new LoadCase("H+P").Add(new NodalLoad(nd[1], Fx: horizontal, Fz: -p)).Add(new NodalLoad(nd[2], Fz: -p));

        var r = PDeltaAnalysis.Run(model, lc);
        var expected = horizontal / (k - 2 * p / hgt);
        _out.WriteLine($"tirante em 2ª ordem, P/P_cr = {ratio}: Δ = {r.Displacement(2).Ux} (exato {expected}), N = {r.InternalForcesAt(4, 1).N}");
        Near(expected, r.Displacement(2).Ux, relative: 0.005);
        Assert.Equal(0, r.InternalForcesAt(5, 1).N);
        // A diagonal ativa equilibra H mais o P·Δ dos dois pilares.
        Near((horizontal + 2 * p * expected / hgt) * d / b, r.InternalForcesAt(4, 1).N, relative: 0.005);
    }
}
