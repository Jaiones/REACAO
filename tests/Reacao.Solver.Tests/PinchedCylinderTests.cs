using Reacao.Core.Model;
using Xunit;
using Xunit.Abstractions;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Cilindro beliscado com diafragmas rígidos nas pontas (MacNeal e Harder, 1985, "A proposed standard set of problems to
/// test finite element accuracy", Finite Elements in Analysis and Design 1, p. 3–20): raio 300, comprimento 600,
/// espessura 3, E = 3×10⁶, ν = 0,3, duas forças radiais P = 1 opostas no meio do comprimento. Deslocamento radial sob a
/// carga: 1,8248×10⁻⁵ (valor de referência adotado por MacNeal e Harder). Um oitavo do cilindro, com simetria.
/// </summary>
public sealed class PinchedCylinderTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(8, 0.25)]
    [InlineData(16, 0.08)]
    [InlineData(24, 0.035)]
    public void Cilindro_beliscado(int divisions, double tolerance)
    {
        const double r = 300, half = 300, t = 3, p = 1;
        var mat = new Material("isotrópico", 3e6, 0, 3e6 / (2 * 1.3));
        var model = new StructuralModel();
        var nodes = new Node[divisions + 1, divisions + 1];
        var id = 0;
        for (var i = 0; i <= divisions; i++) // ao longo do eixo x, do diafragma (x = 0) ao meio (x = 300)
        {
            for (var j = 0; j <= divisions; j++) // ângulo de 0 (y) a 90° (z, onde está a carga)
            {
                var angle = Math.PI / 2 * j / divisions;
                nodes[i, j] = model.AddNode(++id, half * i / divisions, r * Math.Cos(angle), r * Math.Sin(angle));
            }
        }

        var shell = 0;
        for (var i = 0; i < divisions; i++)
            for (var j = 0; j < divisions; j++)
                model.AddShell(new ShellElement(++shell, nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1], t, mat));

        for (var i = 0; i <= divisions; i++)
        {
            for (var j = 0; j <= divisions; j++)
            {
                // Ux Uy Uz Rx Ry Rz. Diafragma em x = 0: Uy = Uz = 0 (e Rx, giro no plano do diafragma).
                // Meio, x = 300: Ux = 0, Ry = Rz = 0. Plano y = 0 (topo, j = divisões): Uy = 0, Rx = Rz = 0.
                // Plano z = 0 (j = 0): Uz = 0, Rx = Ry = 0.
                var f = new bool[6];
                if (i == 0)
                {
                    f[1] = f[2] = f[3] = true;
                }

                if (i == divisions)
                {
                    f[0] = f[4] = f[5] = true;
                }

                if (j == divisions)
                {
                    f[1] = f[3] = f[5] = true;
                }

                if (j == 0)
                {
                    f[2] = f[3] = f[4] = true;
                }

                if (f.Any(x => x))
                    model.AddSupport(new Support(nodes[i, j], f));
            }
        }

        var top = nodes[divisions, divisions];
        var result = LinearStaticAnalysis.Run(model, new LoadCase("P").Add(new NodalLoad(top, Fz: -p / 4)));
        var w = -result.Displacement(top.Id).Uz;
        output.WriteLine($"cilindro beliscado {divisions}×{divisions}: {w:G6} (referência 1,8248e-5, razão {w / 1.8248e-5:0.000})");
        Near(1.8248e-5, w, relative: tolerance);
    }
}
