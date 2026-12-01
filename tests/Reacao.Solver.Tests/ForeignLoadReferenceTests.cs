using Reacao.Core.Model;
using Reacao.Core.Validation;
using Xunit;
using static Reacao.Solver.Tests.TestModels;

namespace Reacao.Solver.Tests;

/// <summary>
/// Cargas que citam nó, barra, casca ou sólido de outro modelo (issue #4). A comparação é pelo objeto, não pelo
/// número: uma barra de outro modelo com o mesmo número levava a carga para a barra errada sem interromper o cálculo.
/// </summary>
public class ForeignLoadReferenceTests
{
    private static readonly Material Steel = new("aço", 200e6, ShearModulus: 77e6);
    private static readonly Section Beam = Section.Plane("viga", 0.01, 1e-4);

    /// <summary>Viga horizontal de 4 m, barra 1, engastada nas duas pontas (a reprodução do issue #4).</summary>
    private static (StructuralModel Model, Member Member) FixedBeam()
    {
        var model = StructuralModel.Plane();
        var a = model.AddPlaneNode(1, 0, 0);
        var b = model.AddPlaneNode(2, 4, 0);
        var member = model.AddMember(new Member(1, a, b, Beam, Steel));
        model.AddSupport(Support.Fixed(a));
        model.AddSupport(Support.Fixed(b));
        return (model, member);
    }

    /// <summary>Barra vertical de 4 m, também número 1, num modelo à parte.</summary>
    private static Member ForeignVerticalMember()
    {
        var other = StructuralModel.Plane();
        var a = other.AddPlaneNode(1, 0, 0);
        var b = other.AddPlaneNode(2, 0, 4);
        return other.AddMember(new Member(1, a, b, Beam, Steel));
    }

    [Fact]
    public void Carga_em_barra_de_outro_modelo_e_recusada_pela_analise()
    {
        var (model, _) = FixedBeam();
        var loadCase = new LoadCase("P").Add(new MemberPointLoad(ForeignVerticalMember(), LoadDirection.LocalZ, -10, 2));

        var error = Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, loadCase));

        var issue = Assert.Single(error.Issues);
        Assert.Equal("CARGA_FORA_DO_MODELO", issue.Code);
        Assert.Contains("barra 1", issue.Message);
    }

    [Fact]
    public void Caso_com_referencia_estranha_nao_entra_no_modelo()
    {
        var (model, _) = FixedBeam();
        var loadCase = new LoadCase("P").Add(new MemberPointLoad(ForeignVerticalMember(), LoadDirection.LocalZ, -10, 2));

        Assert.Throws<ArgumentException>(() => model.AddLoadCase(loadCase));
        Assert.Empty(model.LoadCases);
    }

    [Fact]
    public void Carga_acrescentada_depois_de_o_caso_entrar_no_modelo_aparece_na_verificacao()
    {
        var (model, _) = FixedBeam();
        var loadCase = model.AddLoadCase(new LoadCase("P"));
        loadCase.Add(new NodalLoad(new Node(2, 4, 0, 0), Fz: -10));

        var issue = Assert.Single(model.Validate(), i => i.Code == "CARGA_FORA_DO_MODELO");
        Assert.Equal(IssueSeverity.Error, issue.Severity);
        Assert.Contains("nó 2", issue.Message);
        Assert.Throws<InvalidModelException>(() => LinearStaticAnalysis.Run(model, loadCase));
    }

    [Fact]
    public void Mesma_carga_na_barra_do_proprio_modelo_da_o_resultado_de_viga_biengastada()
    {
        // Viga biengastada com carga P no meio do vão: reações P/2 e momentos de engastamento P·L/8 (solução fechada;
        // obtida pelo método das forças, com a compatibilidade de giro e flecha nos engastes).
        const double p = 10, l = 4;
        var (model, member) = FixedBeam();
        var loadCase = model.AddLoadCase(new LoadCase("P").Add(new MemberPointLoad(member, LoadDirection.LocalZ, -p, l / 2)));

        var r = LinearStaticAnalysis.Run(model, loadCase);

        Near(p / 2, r.Reaction(1).Fz);
        Near(p / 2, r.Reaction(2).Fz);
        Near(p * l / 8, Math.Abs(r.Reaction(1).My));
        Assert.True(r.Equilibrium.IsSatisfied());
    }
}
