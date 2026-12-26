using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// Apostila do cálculo em três níveis (ADR 0019, roteiro 10.2a). O documento só escolhe o que mostrar das trilhas já
/// gravadas: os números conferidos aqui são os da trilha da tração (Nbr8800Tension), sem conta nova.
/// </summary>
public sealed class ApostilaTests
{
    private static (StructuralModel Model, MemberCheckResult Beam, MemberCheckResult Refused) Fixture()
    {
        var steel = new Material("aço", 200e6, 77.0);
        var section = Section.Plane("perfil", 0.01, 2e-4);
        var model = StructuralModel.Plane();
        var n1 = model.AddNode(1, 0, 0, 0);
        var n2 = model.AddNode(2, 6, 0, 0);
        model.AddMember(new Member(1, n1, n2, section, steel));
        model.AddSupport(Support.Fixed(n1));
        var dead = model.AddLoadCase(new LoadCase("PP", includeSelfWeight: true) { Nature = LoadNature.Permanent });
        var live = model.AddLoadCase(new LoadCase("SC") { Nature = LoadNature.Variable });
        live.Add(new NodalLoad(n2, Fx: 100.0));
        model.Criteria = new ProjectCriteria { Code = Nbr8681.Edition2025.Id, Level = CriteriaLevel.Basic };
        model.Criteria.Options[Nbr8681.OptionKeys.Structure] = "metalica";
        model.Criteria.Options[Nbr8681.OptionKeys.Use] = "uso-sem-predominancia";
        Nbr8681.Edition2025.Generate(model, model.Criteria).ApplyTo(model);

        // Tração: 100 cm² de A572 Gr. 50 → N_t,Rd = 0,01 × 345000 / 1,10 = 3136,4 kN (trilha da Nbr8800Tension).
        var tension = Nbr8800Tension.Resistance(0.01, 0.01, 1.0, new SteelGrade(345e3, 450e3), 1500.0);
        var didactic = new CalcStep
        {
            Id = "teste.didatico",
            Title = "Passo com livro",
            Books = new[] { new BookReference("pfeil-2009", "cap. 3") },
            Comment = "Comentário só da apostila.",
        };
        var other = new CalcStep { Id = "teste.outra", Title = "Outra verificação" };
        other.Add(didactic);
        var beam = new MemberCheckResult(1, SteelDesignCode.Nbr8800, new[]
        {
            new MemberCheck("nbr8800.tracao", "Tração", Nbr8800.Ref("5.2.2"), "ELU 1", 0.0, 1500.0 / tension.Resistance, tension.Trail),
            new MemberCheck("teste.outra", "Outra", Nbr8800.Ref("5.4.2"), "ELU 2", 3.0, 0.20, other),
        }, Array.Empty<CriteriaIssue>());
        var refused = new MemberCheckResult(2, null, Array.Empty<MemberCheck>(),
            new[] { new CriteriaIssue(CriteriaIssueKind.Error, "PERFIL", "A seção não veio de um perfil de catálogo.") });
        return (model, beam, refused);
    }

    [Fact]
    public void SummaryShowsOnlyDataAndTheUtilizationTable()
    {
        var (model, beam, refused) = Fixture();
        var doc = ApostilaDocument.Build(model, new[] { beam, refused }, ApostilaLevel.Summary);

        Assert.Empty(doc.Detailed(doc.Elements[0]));
        Assert.Empty(doc.Bibliography);
        var html = doc.ToHtml();
        Assert.Contains("Quadro de aproveitamentos", html);
        Assert.Contains("Tração — item 5.2.2", html);
        Assert.Contains("0,48", html); // 1500 / 3136,4
        Assert.Contains("não verificado", html);
        Assert.Contains("Ações e combinações", html); // o resumido também traz casos e combinações (as que governam)
        // por extenso, só a conta do elemento que governa o grupo (coordenador, 26/12: memorial de entrega)
        Assert.Equal(1, html.Split("<h3>").Length - 1);
        Assert.Contains("Verificação do elemento que governa cada grupo", html);
    }

    [Fact]
    public void TechnicalDetailsOnlyTheGoverningCheckWithoutComments()
    {
        var (model, beam, refused) = Fixture();
        var doc = ApostilaDocument.Build(model, new[] { beam, refused }, ApostilaLevel.Technical);

        var detailed = Assert.Single(doc.Detailed(doc.Elements[0]));
        Assert.Equal("nbr8800.tracao", detailed.Id);
        Assert.Contains(doc.Norms, r => r.Item == "5.2.2");
        Assert.Contains(doc.Norms, r => r.Code.Contains("8681", StringComparison.Ordinal)); // origem dos γ e ψ
        var html = doc.ToHtml();
        Assert.Contains("Ações e combinações", html);
        Assert.Contains("<td>permanente</td>", html);
        Assert.Contains("3.136,4", html);
        Assert.Contains("A seção não veio de um perfil de catálogo.", html);
        Assert.DoesNotContain("Passo com livro", html);
    }

    [Fact]
    public void TutorialDetailsEveryCheckWithCommentsAndBibliography()
    {
        var (model, beam, _) = Fixture();
        var doc = ApostilaDocument.Build(model, new[] { beam }, ApostilaLevel.Tutorial);

        Assert.Equal(2, doc.Detailed(doc.Elements[0]).Count);
        Assert.Equal("pfeil-2009", Assert.Single(doc.Bibliography).Id);
        var html = doc.ToHtml();
        Assert.Contains("Comentário só da apostila.", html);
        Assert.Contains("PFEIL, W.; PFEIL, M.", html);
        Assert.Contains("cap. 3", html);
    }

    /// <summary>A barra de exemplo da análise só entra na apostila, com os passos, as matrizes e a bibliografia do método.</summary>
    [Fact]
    public void AnalysisWalkthroughOnlyInTheTutorial()
    {
        var (model, beam, _) = Fixture();
        double[] v = [0, 0, 0, 0, 0, 0, 0, 0, -0.0013333, 0, 0.001, 0];
        double[] f = [0, 0, 10, 0, -20, 0, 0, 0, -10, 0, 0, 0];
        var walk = new MemberWalkthrough(1, "P", 2, [200e3, 2e3, 2e3, 1e3], new double[12, 12], new double[12, 12], v, v, f, new double[12], f, false,
            [0, 0, -10, 0, 0, 0], [0, 0, 10, 0, 0, 0]);

        var technical = ApostilaDocument.Build(model, [beam], ApostilaLevel.Technical) with { Analysis = walk };
        Assert.DoesNotContain("Análise explicada", technical.ToHtml());

        var tutorial = technical with { Level = ApostilaLevel.Tutorial };
        var html = tutorial.ToHtml();
        Assert.Contains("Análise explicada", html);
        Assert.Contains("f = k_c·u + f_0", html);
        Assert.Contains("Matriz k (kN, m)", html);
        Assert.Contains(tutorial.Bibliography, b => b.Id == "logan-2007");
        Assert.True(html.IndexOf("Análise explicada", StringComparison.Ordinal) < html.IndexOf("Quadro de aproveitamentos", StringComparison.Ordinal));
    }

    [Fact]
    public void ElementWithoutSteelCodeTakesTheNormFromItsChecks()
    {
        var step = new CalcStep { Id = "nbr7190.tracao", Title = "Tração" };
        var check = new MemberCheck("nbr7190.tracao", "Tração", new NormReference("ABNT NBR 7190-1", "2022", "6.3.2"), "ELU 1", 0.0, 0.5, step);

        Assert.Equal("ABNT NBR 7190-1", ApostilaElement.From(new MemberCheckResult(7, null, [check], [])).Code);
        Assert.Null(ApostilaElement.From(new MemberCheckResult(8, null, [], [])).Code);
    }
}
