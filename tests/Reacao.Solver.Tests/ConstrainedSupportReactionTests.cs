using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Apoio no nó mestre de uma restrição (corpo rígido, diafragma, igualdade de graus): a soma das reações é a carga
/// aplicada (equilíbrio global da estrutura), também com carga nos nós dependentes. A força que os dependentes passam
/// ao mestre ficava fora da reação: num pórtico com 14 kN de Fx, a soma dava −5,81 (relato da ponte com o OpenSees).
/// </summary>
public class ConstrainedSupportReactionTests
{
    /// <summary>Pórtico de dois pilares; o pé do primeiro (nó 2) depende do nó 1, engastado, a 1 m.</summary>
    private static (StructuralModel Model, LoadCase Case) Frame(string kind)
    {
        var model = new StructuralModel();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 1, 0, 0);
        var n3 = model.AddNode(3, 1, 0, 3);
        var n4 = model.AddNode(4, 6, 0, 0);
        var n5 = model.AddNode(5, 6, 0, 3);
        model.AddMember(Frame3(1, n2, n3));
        model.AddMember(Frame3(2, n4, n5));
        model.AddMember(Frame3(3, n3, n5));
        model.AddSupport(Support.Fixed(n1));
        model.AddSupport(Support.Fixed(n4));
        switch (kind)
        {
            case "corpo":
                model.AddRigidBody("base", n1, n2);
                break;
            case "diafragma":
                model.AddDiaphragm("base", n1, n2);
                model.AddSupport(new Support(n2, [false, false, true, true, true, false]));
                break;
            default:
                model.AddEqualConstraint("base", [true, true, false, false, false, true], n1, n2);
                model.AddSupport(new Support(n2, [false, false, true, true, true, false]));
                break;
        }

        var lc = new LoadCase("H").Add(new NodalLoad(n3, Fx: 10, Fy: 3, Fz: -50)).Add(new NodalLoad(n2, Fx: 4, Fy: -2, Mz: 1.5)).Add(new NodalLoad(n5, Fz: -50));
        model.AddLoadCase(lc);
        return (model, lc);
    }

    [Theory]
    [InlineData("corpo")]
    [InlineData("diafragma")]
    [InlineData("igualdade")]
    public void Soma_das_reacoes_e_a_carga_aplicada(string kind)
    {
        var (model, lc) = Frame(kind);
        var first = LinearStaticAnalysis.Run(model, lc);
        foreach (var result in new[] { first, PDeltaAnalysis.Run(model, lc, tolerance: 1e-10) })
        {
            var reactions = model.Supports.Select(s => s.Node.Id).Distinct().Select(result.Reaction).ToList();
            Near(-14, reactions.Sum(r => r.Fx), absolute: 1e-6);
            Near(-1, reactions.Sum(r => r.Fy), absolute: 1e-6);
            Near(100, reactions.Sum(r => r.Fz), absolute: 1e-6);
            // A igualdade de graus passa a força sem o braço (como o equalDOF do OpenSees): o momento global não fecha.
            // Na 2ª ordem, o momento das cargas na posição deformada também não fecha na geometria inicial.
            if (kind == "igualdade" || !ReferenceEquals(result, first))
            {
                continue;
            }

            Assert.True(result.Equilibrium.IsSatisfied());

            // Momento em z em torno da origem: cargas e reações com o braço de cada nó.
            var applied = 1.5 + 1 * 3 - 1 * 2;
            var reacted = model.Supports.Select(s => s.Node).DistinctBy(n => n.Id).Sum(n => result.Reaction(n.Id) is var r ? r.Mz + n.X * r.Fy - n.Y * r.Fx : 0);
            Near(-applied, reacted, absolute: 1e-6);
        }
    }

    /// <summary>Combinação tirada dos casos (cargas fictícias): a reação no mestre é a mesma da análise direta.</summary>
    [Theory]
    [InlineData("corpo")]
    [InlineData("diafragma")]
    [InlineData("igualdade")]
    public void Combinacao_prevista_da_a_reacao_do_mestre_da_analise_direta(string kind)
    {
        var (model, lc) = Frame(kind);
        var wind = new LoadCase("V").Add(new NodalLoad(model.GetNode(2), Fx: 6, My: 2)).Add(new NodalLoad(model.GetNode(5), Fy: 4));
        model.AddLoadCase(wind);
        var factors = new LinearStaticAnalysis.FactorCache();
        var solved = new[] { LinearStaticAnalysis.Run(model, lc, factors), LinearStaticAnalysis.Run(model, wind, factors) };
        double[] f = [1.4, 0.84];
        var combination = LoadCase.FromCombination(new LoadCombination("ELU", [(lc, f[0]), (wind, f[1])]));
        var direct = PDeltaAnalysis.Run(model, combination, tolerance: 1e-10);
        var predicted = PDeltaAnalysis.Run(model, combination, CancellationToken.None, null, 1e-10, 50, factors, [.. solved.Zip(f)]);
        foreach (var id in model.Supports.Select(s => s.Node.Id).Distinct())
        {
            var (a, b) = (direct.Reaction(id), predicted.Reaction(id));
            foreach (var (x, y) in new[] { (a.Fx, b.Fx), (a.Fy, b.Fy), (a.Fz, b.Fz), (a.Mx, b.Mx), (a.My, b.My), (a.Mz, b.Mz) })
            {
                Near(x, y, relative: 1e-6, absolute: 1e-5);
            }
        }
    }
}