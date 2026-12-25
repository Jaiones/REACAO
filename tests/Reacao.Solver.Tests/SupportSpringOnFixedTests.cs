using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Mola num grau de liberdade que também está fixo não entra no cálculo (o grau fixo é rigidez infinita, como em
/// <see cref="Support"/>). A conferência do modelo avisa, para ninguém achar que o apoio é elástico.
/// </summary>
public sealed class SupportSpringOnFixedTests
{
    [Fact]
    public void Mola_em_grau_fixo_gera_aviso_e_nao_muda_o_resultado()
    {
        StructuralModel Cantilever(bool fixedZ)
        {
            var m = new StructuralModel();
            var a = m.AddNode(1, 0, 0, 0);
            var b = m.AddNode(2, 3, 0, 0);
            m.AddMember(new Member(1, a, b, new Section("perfil", 0.006, 8e-5, 2e-5, 2e-7), new Material("aço", 200e6, 78.5, 77e6)));
            m.AddSupport(new Support(a, [true, true, fixedZ, true, true, true], [0, 0, 5000, 0, 0, 0]));
            m.AddLoadCase(new LoadCase("P").Add(new NodalLoad(b, Fz: -10)));
            return m;
        }

        var both = Cantilever(fixedZ: true);
        var warning = Assert.Single(ModelValidator.Validate(both), i => i.Code == "MOLA_EM_GRAU_FIXO");
        Assert.Equal(IssueSeverity.Warning, warning.Severity);
        Assert.Contains("Uz", warning.Message);
        Assert.True(ModelValidator.Checks.Single(c => c.Code == "MOLAS_DOS_APOIOS").Failed([warning]));

        // Com o grau fixo, a ponta desce o mesmo que num engaste: P·L³/(3·E·I) (viga em balanço, solução fechada).
        var tip = LinearStaticAnalysis.Run(both, both.LoadCases[0]).Displacement(2).Uz;
        Assert.Equal(-10 * 27 / (3 * 200e6 * 8e-5), tip, 1e-9);

        // Solta, a mola trabalha: a ponta desce mais P/k e o aviso some.
        var free = Cantilever(fixedZ: false);
        Assert.DoesNotContain(ModelValidator.Validate(free), i => i.Code == "MOLA_EM_GRAU_FIXO");
        Assert.Equal(tip - 10.0 / 5000, LinearStaticAnalysis.Run(free, free.LoadCases[0]).Displacement(2).Uz, 1e-9);
    }
}
