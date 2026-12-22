using Reacao.Core.Model;
using Reacao.Solver.Linear;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Conferência da rigidez de 2ª ordem sem fatorar: Lanczos com partida ao acaso (Kuczyński e Woźniakowski, SIAM J.
/// Matrix Anal. Appl. 13(4), 1992). Vale nos sistemas grandes; os pequenos continuam na fatoração direta.
/// </summary>
public class DefinitenessTests
{
    /// <summary>
    /// K = P − s·I, com P = tridiagonal(−1, 2, −1) de ordem n, cujo menor autovalor é 2 − 2·cos(π/(n+1)) (Golub e Van
    /// Loan, Matrix Computations, 4ª ed., seção 4.8): K é positiva definida só enquanto s fica abaixo dele.
    /// </summary>
    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.5, true)]
    [InlineData(1.01, false)]
    [InlineData(3.0, false)]
    public void Acusa_a_matriz_que_deixou_de_ser_positiva(double ratio, bool positive)
    {
        const int n = 400;
        var smallest = 2 - 2 * Math.Cos(Math.PI / (n + 1));
        SparseMatrix Build(double shift)
        {
            var k = new SparseMatrix(n);
            for (var i = 0; i < n; i++)
            {
                k.Add(i, i, 2 - shift);
                if (i > 0)
                {
                    k.Add(i, i - 1, -1);
                    k.Add(i - 1, i, -1);
                }
            }

            return k;
        }

        var nearby = Cholesky.TryFactor(Build(0), out _)!;
        Assert.Equal(positive, Definiteness.Confirm(Build(ratio * smallest), nearby));
    }

    /// <summary>
    /// Pilar perfeito em balanço, só com carga axial, com mais de 5000 incógnitas: a flambagem não é excitada pela carga e
    /// só a conferência a enxerga. Passa abaixo da carga de Euler π²·EI/(4·L²) (Timoshenko e Gere, Theory of Elastic
    /// Stability, 2ª ed., seção 2.1) e é acusado acima dela.
    /// </summary>
    [Theory]
    [InlineData(0.5, false)]
    [InlineData(1.5, true)]
    public void Pilar_perfeito_com_muitas_incognitas(double ratio, bool buckles)
    {
        const double length = 4;
        const int parts = 900;
        var model = new StructuralModel();
        var nodes = Enumerable.Range(0, parts + 1).Select(i => model.AddNode(i + 1, 0, 0, length * i / parts)).ToArray();
        for (var i = 0; i < parts; i++)
        {
            model.AddMember(Frame3(i + 1, nodes[i], nodes[i + 1]));
        }

        model.AddSupport(Support.Fixed(nodes[0]));
        var critical = Math.PI * Math.PI * E * Math.Min(Iy, Iz) / (4 * length * length);
        var axial = model.AddLoadCase(new LoadCase("P").Add(new NodalLoad(nodes[^1], Fz: -ratio * critical)));

        if (!buckles)
        {
            var factors = new LinearStaticAnalysis.FactorCache();
            Assert.True(PDeltaAnalysis.Run(model, axial, CancellationToken.None, factors: factors).Displacement(parts + 1).Uz < 0);
            Assert.Equal(1, factors.Factored);
            return;
        }

        var error = Assert.Throws<InvalidOperationException>(() => PDeltaAnalysis.Run(model, axial));
        Assert.Equal("PDELTA_PERDA_DE_RIGIDEZ", Reacao.Core.Diagnostics.DiagnosticExceptions.GetDiagnostic(error).Code);
    }
}
