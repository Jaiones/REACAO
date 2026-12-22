using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Pórtico espacial com barras bastantes para a montagem em paralelo (lotes de 64 ou mais por núcleo): com carga
/// pequena, os grandes deslocamentos coincidem com a análise linear, o limite de pequenos deslocamentos (Crisfield,
/// Non-linear Finite Element Analysis of Solids and Structures, vol. 1, seção 1.1).
/// </summary>
public class LargeDisplacementParallelTests
{
    [Fact]
    public void Portico_grande_em_paralelo_coincide_com_o_linear_na_carga_pequena()
    {
        var model = new StructuralModel();
        const int nx = 6, ny = 6, nz = 3;
        var nodes = new Dictionary<(int, int, int), Node>();
        var id = 1;
        for (var k = 0; k <= nz; k++)
        for (var j = 0; j <= ny; j++)
        for (var i = 0; i <= nx; i++)
        {
            var n = nodes[(i, j, k)] = model.AddNode(id++, 5.0 * i, 5.0 * j, 3.0 * k);
            if (k == 0)
                model.AddSupport(Support.Fixed(n));
        }

        id = 1;
        var lc = new LoadCase("P");
        for (var k = 1; k <= nz; k++)
        for (var j = 0; j <= ny; j++)
        for (var i = 0; i <= nx; i++)
        {
            model.AddMember(Frame3(id++, nodes[(i, j, k - 1)], nodes[(i, j, k)]));
            if (i < nx)
                model.AddMember(Frame3(id++, nodes[(i, j, k)], nodes[(i + 1, j, k)]));
            if (j < ny)
                model.AddMember(Frame3(id++, nodes[(i, j, k)], nodes[(i, j + 1, k)]));
            lc.Add(new NodalLoad(nodes[(i, j, k)], Fx: 1, Fy: 0.5, Fz: -1));
        }

        Assert.True(model.Members.Count >= 4 * 64);
        var top = nodes[(nx, ny, nz)];
        var linear = LinearStaticAnalysis.Run(model, lc).Displacement(top.Id);
        var large = LargeDisplacementAnalysis.Run(model, lc, steps: 1, tolerance: 1e-6)[^1].Displacements[top.Id];
        Assert.Equal(linear.Ux, large.Ux, Math.Abs(linear.Ux) * 1e-3);
        Assert.Equal(linear.Uy, large.Uy, Math.Abs(linear.Uy) * 1e-3);
    }
}
