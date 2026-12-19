using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Concrete;

/// <summary>
/// Campos de concreto nos critérios por tipo de barra (C1, parte 2). Padrões conferidos com a NBR 6118:2023: CAA II
/// para ambiente urbano (Tabela 6.1) e flecha total L/250 de aceitabilidade sensorial (Tabela 13.3).
/// </summary>
public class ConcreteCriteriaFieldsTests
{
    private static CriteriaField Field(MemberRole role, string key) =>
        Assert.Single(ConcreteCriteriaFields.For(role), f => f.Key == key);

    [Fact]
    public void BeamDefaults()
    {
        Assert.Equal(250.0, Field(MemberRole.Beam, CriteriaKeys.DeflectionTotal).Default);
        Assert.Null(Field(MemberRole.Beam, CriteriaKeys.DeflectionActive).Default);
        Assert.DoesNotContain(ConcreteCriteriaFields.For(MemberRole.Beam), f => f.Key == CriteriaKeys.BucklingY);
    }

    [Fact]
    public void ColumnHasEffectiveLengthsAndNoDeflection()
    {
        Assert.Equal(1.0, Field(MemberRole.Column, CriteriaKeys.BucklingZ).Default);
        Assert.DoesNotContain(ConcreteCriteriaFields.For(MemberRole.Column), f => f.Key == CriteriaKeys.DeflectionTotal);
    }

    [Theory]
    [InlineData(MemberRole.Generic)]
    [InlineData(MemberRole.Column)]
    [InlineData(MemberRole.Beam)]
    [InlineData(MemberRole.Tie)]
    public void EveryRoleHasDurabilityFieldsAndUniqueKeys(MemberRole role)
    {
        var fields = ConcreteCriteriaFields.For(role);
        Assert.Equal(fields.Count, fields.Select(f => f.Key).Distinct().Count());
        Assert.Equal(2.0, Field(role, ConcreteCriteriaKeys.Exposure).Default);
        Assert.Null(Field(role, ConcreteCriteriaKeys.Cover).Default);
        Assert.Equal(false, Field(role, ConcreteCriteriaKeys.RigorousControl).Default);
        Assert.All(fields, f => Assert.False(string.IsNullOrWhiteSpace(f.Help.En)));
    }

    [Fact]
    public void ExposureDefaultMapsToUrbanClass() =>
        Assert.Equal(ExposureClass.II, (ExposureClass)((double)Field(MemberRole.Beam, ConcreteCriteriaKeys.Exposure).Default! - 1));
}
