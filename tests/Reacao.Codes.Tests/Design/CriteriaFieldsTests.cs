using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Campos de critério por tipo de barra (roteiro 4.2b). Os padrões de flecha seguem a NBR 8800:2024, Anexo B,
/// Tabela B.1: viga de piso L/350 e terça de cobertura L/180.
/// </summary>
public class CriteriaFieldsTests
{
    [Fact]
    public void Padroes_de_flecha_por_tipo()
    {
        static object? Total(MemberRole r) =>
            CriteriaFields.For(SteelDesignCode.Nbr8800, r).Single(f => f.Key == CriteriaKeys.DeflectionTotal).Default;
        Assert.Equal(350.0, Total(MemberRole.Beam));
        Assert.Equal(250.0, Total(MemberRole.Purlin));
        Assert.Null(Total(MemberRole.Generic));
        Assert.DoesNotContain(CriteriaFields.For(SteelDesignCode.Nbr8800, MemberRole.Column), f => f.Key == CriteriaKeys.DeflectionTotal);
    }

    [Fact]
    public void Tirante_so_tem_pretensao_area_liquida_e_verificar()
    {
        var keys = CriteriaFields.For(SteelDesignCode.Nbr14762, MemberRole.Tie).Select(f => f.Key);
        Assert.Equal([CriteriaKeys.Pretensioned, TensionKeys.NetRatio, TensionKeys.Ct, CriteriaKeys.CheckOnly], keys);
    }

    [Fact]
    public void Todo_campo_tem_rotulo_e_ajuda_nos_dois_idiomas_e_chave_unica()
    {
        foreach (var code in Enum.GetValues<SteelDesignCode>())
        foreach (var role in Enum.GetValues<MemberRole>())
        {
            var fields = CriteriaFields.For(code, role);
            Assert.Equal(fields.Count, fields.Select(f => f.Key).Distinct().Count());
            Assert.All(fields, f =>
            {
                Assert.Equal(f.Kind == CriteriaFieldKind.Choice, f.Choices.Count > 0);
                Assert.False(string.IsNullOrWhiteSpace(f.Label.Pt + f.Label.En + f.Help.Pt + f.Help.En));
                Assert.NotEmpty(f.Help.En);
                Assert.True(f.Default is null || (f.Kind == CriteriaFieldKind.Boolean ? f.Default is bool : f.Kind == CriteriaFieldKind.Choice ? f.Choices.Contains(f.Default) : f.Default is double d && d > f.ExclusiveMinimum));
            });
        }
    }
}
