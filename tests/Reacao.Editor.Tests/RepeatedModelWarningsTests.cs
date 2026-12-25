using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Solver;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Cada resultado traz de novo os avisos da conferência do modelo; no galpão com ponte rolante (1.315 estados) isso dava
/// mais de dez mil mensagens iguais no painel. O aviso do modelo aparece uma vez, sem o nome do estado.
/// </summary>
public sealed class RepeatedModelWarningsTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)] // com tirante cada combinação é resolvida sozinha e traz os avisos dela
    public void Aviso_do_modelo_aparece_uma_vez(bool secondOrder, bool tie)
    {
        var set = AnalysisRunner.Run(ModelBridge.FromModel(Portal(tie)), 0, TestContext.Current.CancellationToken, secondOrder: secondOrder);

        Assert.DoesNotContain(set.Messages, m => m.Severity == MessageSeverity.Error);
        Assert.Equal(4, set.States.Count(s => s.State is not null));
        // A P-Delta divide a viga em dois trechos: o aviso do modelo dividido fala do trecho, com outro texto.
        var warnings = set.Messages.Where(m => m.Code == "NO_SOBRE_BARRA").ToList();
        Assert.Single(warnings, m => m.Severity == MessageSeverity.Warning);
        Assert.Equal(warnings.Count, warnings.Select(m => m.Text).Distinct().Count());
        Assert.All(warnings, m => Assert.DoesNotContain("ELU", m.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void Conferencia_do_modelo_e_feita_uma_vez_por_modelo()
    {
        var factors = new LinearStaticAnalysis.FactorCache();
        var (first, other) = (Portal(false), Portal(true));
        var issues = factors.Validate(first);
        Assert.Same(issues, factors.Validate(first));
        Assert.NotSame(issues, factors.Validate(other));
    }

    // Pórtico com um pilarete que morre a 1/4 da viga, sem ela estar dividida ali: NO_SOBRE_BARRA.
    private static StructuralModel Portal(bool tie)
    {
        var steel = new Material("Aço", 200e6, 0.3, 77);
        var section = new Section("W", 5e-3, 4e-5, 4e-6, 1e-7);
        var model = new StructuralModel();
        var a = model.AddNode(1, 0, 0, 0);
        var b = model.AddNode(2, 0, 0, 3);
        var c = model.AddNode(3, 6, 0, 3);
        var d = model.AddNode(4, 6, 0, 0);
        var loose = model.AddNode(5, 1.5, 0, 3);
        var foot = model.AddNode(6, 1.5, 0, 0);
        model.AddMember(new Member(1, a, b, section, steel));
        var beam = model.AddMember(new Member(2, b, c, section, steel));
        model.AddMember(new Member(3, c, d, section, steel));
        model.AddMember(new Member(4, foot, loose, section, steel));
        if (tie)
        {
            model.AddMember(new Member(5, a, c, section, steel, MemberBehavior.Truss) { AxialLimit = AxialLimit.TensionOnly });
        }

        foreach (var node in new[] { a, d, foot })
        {
            model.AddSupport(Support.Fixed(node));
        }

        var dead = new LoadCase("PP").Add(new MemberUniformLoad(beam, LoadDirection.GlobalZ, -10));
        var wind = new LoadCase("V").Add(new NodalLoad(b, Fx: 10));
        model.AddLoadCase(dead);
        model.AddLoadCase(wind);
        model.AddCombination("ELU 1", (dead, 1.25), (wind, 1.4));
        model.AddCombination("ELU 2", (dead, 1.0), (wind, 1.4));
        return model;
    }
}
