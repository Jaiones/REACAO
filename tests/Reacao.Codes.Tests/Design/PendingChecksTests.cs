using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Tests.Design;

/// <summary>
/// "Atende com pendência": a barra atende no que foi verificado, mas uma nota diz que parte da verificação não foi feita.
/// O memorial abre com as pendências e marca a linha; sem nota de pendência, "atende" continua igual.
/// </summary>
public sealed class PendingChecksTests
{
    private static MemberCheckResult Result(int id, double utilization, params CriteriaIssue[] notes) =>
        new(id, SteelDesignCode.Nbr8800, [new MemberCheck("nbr8800.tracao", "Tração", Nbr8800.Ref("5.2.2"), "ELU", 0, utilization, new CalcStep { Id = "t", Title = "t" })], notes);

    private static readonly CriteriaIssue NoHoles = new(CriteriaIssueKind.Note, "TRACAO_SEM_FUROS", "Tração com área líquida igual à bruta.");

    [Fact]
    public void Nota_de_pendencia_so_vale_quando_atende()
    {
        Assert.Single(Result(1, 0.5, NoHoles).Pending());
        Assert.Empty(Result(1, 0.5, new CriteriaIssue(CriteriaIssueKind.Note, "PADRAO_GAMMA", "γ padrão.")).Pending());
        Assert.Empty(Result(1, 1.2, NoHoles).Pending()); // não atende vale mais que pendência
        Assert.Equal(CheckStatus.Ok, Result(1, 0.5, NoHoles).Status); // o estado da norma não muda
    }

    [Fact]
    public void Memorial_abre_com_as_pendencias_e_marca_a_linha()
    {
        var model = new StructuralModel();
        var refused = new MemberCheckResult(3, null, [], [new CriteriaIssue(CriteriaIssueKind.Error, "PERFIL", "Seção fora do catálogo.")]);
        var doc = ApostilaDocument.Build(model, [Result(1, 0.5, NoHoles), Result(2, 0.4), refused], ApostilaLevel.Summary)
            with { Outside = ["Lajes: não verificadas."] };

        var summary = doc.PendingSummary();
        Assert.Equal(3, summary.Count);
        Assert.Contains("1 não verificado (Barra 3)", summary[0], StringComparison.Ordinal);
        Assert.Contains("1 atende com pendência (Barra 1)", summary[1], StringComparison.Ordinal);
        Assert.Equal("Lajes: não verificadas.", summary[2]);

        var html = doc.ToHtml();
        Assert.True(html.IndexOf("Pendências do projeto", StringComparison.Ordinal) < html.IndexOf("Dados e critérios", StringComparison.Ordinal));
        Assert.Contains("<tr class=\"pendente\"><td>Barra 1</td>", html, StringComparison.Ordinal);
        Assert.Contains("atende com pendência", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<tr class=\"pendente\"><td>Barra 2</td>", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// Viga de aço na borda de uma laje de lado torto (triângulos sem refino junto aos pilares): com malha de 1 m a viga
    /// fica com a pendência MALHA_LAJE_GROSSA, como a de concreto (ConcreteMemberDesignerTests); com 0,25 m, não.
    /// </summary>
    [Fact]
    public void Viga_de_aco_sob_laje_de_malha_grossa_fica_com_pendencia()
    {
        var concrete = new Material("C30", 27e6, 25, 27e6 / 2.4) { Kind = MaterialKind.CastInPlaceConcrete };
        var steel = new Material("A572", 200e6, 77, 77e6) { Kind = MaterialKind.Steel };
        foreach (var (mesh, expected) in new[] { (1.0, true), (0.25, false) })
        {
            var model = new StructuralModel();
            var a = model.AddNode(1, 0, 0, 0);
            var b = model.AddNode(2, 6, 0, 0);
            var beam = model.AddMember(new Member(1, a, b, new Section("W 310 x 32,7", 4.2e-3, 6.6e-5, 7.3e-6, 1e-7), steel));
            model.SetPlate(new Plate(1, [new(0, 0, 0), new(6, 0, 0), new(7, 4, 0), new(0, 4, 0)], 0.12, concrete, mesh));
            var result = PendingChecks.WithCoarseSlab(model, beam, Result(1, 0.5));
            Assert.Equal(expected, result.Pending().Any(n => n.Id == "MALHA_LAJE_GROSSA"));
        }
    }
}
