using Reacao.Core.Model;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Momentos de 1ª ordem na grade do P-δ do vão: entre duas mudanças do carregamento sai de um polinômio de 3º grau por quatro
/// seções. Têm de ser os da seção calculada sozinha (<see cref="AnalysisResult.InternalForcesAt"/>).
/// </summary>
public class FirstOrderMomentGridTests
{
    [Fact]
    public void Grade_da_os_momentos_da_secao_calculada_sozinha()
    {
        var model = new StructuralModel();
        var (a, b) = (model.AddNode(1, 0, 0, 0), model.AddNode(2, 6, 0, 0));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        var m = model.AddMember(Frame3(1, a, b));
        var load = model.AddLoadCase(new LoadCase("Q"));
        load.Add(new MemberDistributedLoad(m, LoadDirection.GlobalZ, -4, -17));
        load.Add(new MemberDistributedLoad(m, LoadDirection.GlobalY, 3, 1));
        load.Add(new MemberPointLoad(m, LoadDirection.GlobalZ, -25, 1.5)); // sobre um ponto da grade
        load.Add(new MemberPointLoad(m, LoadDirection.GlobalY, 9, 1.51)); // trecho com menos de quatro pontos
        load.Add(new MemberPointMoment(m, LoadDirection.GlobalY, 12, 4.01));
        var result = LinearStaticAnalysis.Run(model, load);

        var (my, mz) = (new double[257], new double[257]);
        result.FirstOrderMoments(1, m.Length, my, mz);

        for (var k = 0; k <= 256; k++)
        {
            var f = result.InternalForcesAt(1, m.Length * k / 256);
            Assert.Equal(f.My, my[k], 1e-9);
            Assert.Equal(-f.Mz, mz[k], 1e-9);
        }
    }
}
