using Reacao.Codes.Design;
using Reacao.Codes.Trail;

namespace Reacao.Codes.Tests.Design;

/// <summary>Contrato da fachada de dimensionamento (roteiro 4.1a): barra governada pelo maior aproveitamento.</summary>
public class MemberCheckContractTests
{
    private static MemberCheck Check(string id, double utilization) =>
        new(id, id, new NormReference("ABNT NBR 8800", "2024", "5.3"), "ELU1", 0.0, utilization,
            new CalcStep { Id = id, Title = id });

    [Fact]
    public void Situacao_pelo_maior_aproveitamento()
    {
        var ok = new MemberCheckResult(1, SteelDesignCode.Nbr8800, [Check("a", 0.4), Check("b", 0.9)], []);
        Assert.Equal("b", ok.Governing!.Id);
        Assert.Equal(0.9, ok.Utilization);
        Assert.Equal(CheckStatus.Ok, ok.Status);

        var fails = ok with { Checks = [Check("a", 1.05)] };
        Assert.Equal(CheckStatus.Fails, fails.Status);
        Assert.False(fails.Governing!.Ok);
    }

    [Fact]
    public void Sem_verificacao_ou_com_erro_fica_nao_verificada()
    {
        var empty = new MemberCheckResult(1, null, [], []);
        Assert.Null(empty.Governing);
        Assert.Equal(CheckStatus.NotChecked, empty.Status);

        var refused = new MemberCheckResult(1, SteelDesignCode.Nbr14762, [Check("a", 0.5)],
            [new CriteriaIssue(CriteriaIssueKind.Error, "SECAO_NAO_COBERTA", "Seção fora da norma.")]);
        Assert.Equal(CheckStatus.NotChecked, refused.Status);
    }
}
