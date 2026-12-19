using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Imperfeição geométrica e caso sísmico pelo assistente (formato 16, ADR 0240). A proposta só grava o que o usuário
/// informou: a direção e a razão do desaprumo, e o espectro por pontos ou o de outro caso; o espectro tabelado devolve
/// os próprios pontos (interpolação linear entre eles).
/// </summary>
public sealed class AnalysisProposalTests
{
    private static DocumentSession Session()
    {
        var m = new StructuralModel();
        m.AddNode(1, 0, 0, 0);
        var s = new DocumentSession();
        s.OpenJson(ModelFile.ToJson(m));
        return s;
    }

    [Fact]
    public void Imperfeicao_entra_no_documento_e_nenhuma_tira()
    {
        var s = Session();
        Assert.True(Proposal.Create(s.Document, "t", "", [new ImperfectionOp("-Y", 500)]).Apply(s.History, [0]));
        Assert.Equal(new SwayImperfection(0, -1, 500), s.Document.Analysis.Imperfection);

        Assert.True(Proposal.Create(s.Document, "t", "", [new ImperfectionOp("nenhuma")]).Apply(s.History, [0]));
        Assert.Null(s.Document.Analysis.Imperfection);
    }

    [Fact]
    public void Caso_sismico_por_pontos_e_por_outro_caso()
    {
        var s = Session();
        Assert.True(Proposal.Create(s.Document, "t", "", [new SeismicCaseOp("E1", Periodos: [0, 0.5, 2], Aceleracoes: [1, 2.5, 0.8],
            FatorY: 0.3, Direcoes: "percent30")]).Apply(s.History, [0]));
        Assert.True(Proposal.Create(s.Document, "t", "", [new SeismicCaseOp("E2", EspectroDe: "E1", FatorX: 0)]).Apply(s.History, [0]));

        var (e1, e2) = (s.Document.SeismicCases[0], s.Document.SeismicCases[1]);
        Assert.Equal(("E1", 1.0, 0.3, DirectionCombination.Percent30), (e1.Name, e1.FactorX, e1.FactorY, e1.Directions));
        Assert.Equal(2.5, e1.Spectrum.Acceleration(0.5), 12);
        Assert.Equal(1.75, e1.Spectrum.Acceleration(0.25), 12);
        Assert.Same(e1.Spectrum, e2.Spectrum);

        // O caso sísmico passa pelo arquivo (formato 16).
        var saved = ModelFile.FromJson(ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        Assert.Equal(["E1", "E2"], saved.SeismicCases.Select(c => c.Name));
    }

    [Fact]
    public void Recusa_sem_espectro_nome_repetido_e_valores_fora_da_faixa()
    {
        var d = Session().Document;
        foreach (var op in new ProposalOperation[]
        {
            new ImperfectionOp("Z"),
            new ImperfectionOp("+X", 0),
            new SeismicCaseOp("E"),
            new SeismicCaseOp("E", EspectroDe: "nao existe"),
            new SeismicCaseOp("E", Periodos: [0, 1], Aceleracoes: [1]),
            new SeismicCaseOp("E", Periodos: [0, 1], Aceleracoes: [1, 1], FatorX: 0, FatorY: 0),
            new SeismicCaseOp("E", Periodos: [0, 1], Aceleracoes: [1, 1], Amortecimento: 1),
            new SeismicCaseOp("E", Periodos: [0, 1], Aceleracoes: [1, 1], Direcoes: "cqc"),
        })
            Assert.Throws<ProposalException>(() => Proposal.Create(d, "t", "", [op]));
    }
}
