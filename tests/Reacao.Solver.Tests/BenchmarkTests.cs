using Reacao.Core.Model;
using Reacao.Solver.Frame2D;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Exemplos resolvidos de livros. Cada teste cita a fonte; os valores do livro são arredondados,
/// por isso a tolerância é a do arredondamento publicado.
/// </summary>
public class BenchmarkTests
{
    /// <summary>
    /// Hibbeler, Análise das Estruturas, 8ª ed., Exemplo 14.3 (p. 414–415): treliça de dois membros,
    /// carga de 2 kN para baixo no nó 2. Respostas do livro: D1 = 4,505/AE, D2 = −19,003/AE,
    /// q1 = −1,5 kN, q2 = 2,5 kN, reações Q3 = −1,5, Q4 = 0, Q5 = 1,5 e Q6 = 2,0 kN.
    /// </summary>
    [Fact]
    public void Hibbeler_exemplo_14_3_trelica_de_dois_membros()
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 3, 4);
        var n2 = model.AddNode(2, 0, 0);
        var n3 = model.AddNode(3, 3, 0);
        model.AddMember(Truss(1, n2, n3));
        model.AddMember(Truss(2, n2, n1));
        model.AddSupport(Support.Pinned(n1));
        model.AddSupport(Support.Pinned(n3));
        var lc = model.AddLoadCase(new LoadCase("Exemplo 14.3").Add(new NodalLoad(n2, 0, -2)));

        var r = LinearStaticAnalysis.Run(model, lc);

        // O livro usa coeficientes da matriz arredondados para 3 casas (0,405; 0,096…): os deslocamentos exatos
        // são 4,5/AE e −19,0/AE. Tolerância de 0,2% cobre o arredondamento publicado.
        Near(4.505 / EA, r.Displacement(2).Ux, relative: 2e-3);
        Near(-19.003 / EA, r.Displacement(2).Uy, relative: 2e-3);
        Near(-1.5, r.InternalForcesAt(1, 1.5).N, relative: 1e-9);
        Near(2.5, r.InternalForcesAt(2, 2.5).N, relative: 1e-9);
        Near(-1.5, r.Reaction(3).Fx);
        Near(0, r.Reaction(3).Fy, absolute: 1e-9);
        Near(1.5, r.Reaction(1).Fx);
        Near(2.0, r.Reaction(1).Fy);
        Assert.True(r.Equilibrium.IsSatisfied());
        Assert.Contains(r.Notes, n => n.Contains("travadas automaticamente"));
    }
}
