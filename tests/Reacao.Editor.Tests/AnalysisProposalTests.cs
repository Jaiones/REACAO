using Reacao.Codes.Seismic;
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

    /// <summary>
    /// Espectro da NBR 15421 pelos dados do usuário. a_g = 0,10·g e classe B (C_a = C_v = 1): no patamar, entre 0,08 s e
    /// 0,4 s, S_a = 2,5·a_g (ABNT NBR 15421:2006, 6.3 e Tabela 3). Categoria II dá I = 1,25 (Tabela 4) e pórtico de aço
    /// usual dá R = 3,5 e C_d = 3 (Tabela 6); o caso gravado leva a escala I/R e os parâmetros.
    /// </summary>
    [Fact]
    public void Caso_sismico_pela_NBR_15421_grava_escala_I_sobre_R_e_os_parametros()
    {
        var s = Session();
        var op = new SeismicCaseOp("Sismo", AgG: 0.10, ClasseTerreno: "b", Categoria: 2, Sistema: "portico-aco-usual", FatorY: 0.3);
        var change = Assert.Single(Proposal.Create(s.Document, "t", "", [op]).Changes.Single());
        Assert.Contains("zona 2", change.Depois);
        Assert.True(Proposal.Create(s.Document, "t", "", [op]).Apply(s.History, [0]));

        var spectrum = Assert.IsType<TabulatedSpectrum>(s.Document.SeismicCases.Single().Spectrum);
        Assert.Equal(1.25 / 3.5, spectrum.Scale, 12);
        Assert.Equal(2.5 * 0.10 * 9.80665 * 1.25 / 3.5, spectrum.Acceleration(0.2), 9);
        Assert.Equal("3", spectrum.Source![Nbr15421Spectrum.Keys.DisplacementAmplification]);
        Assert.Equal("B", spectrum.Source[Nbr15421Spectrum.Keys.SiteClass]);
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
            new SeismicCaseOp("E", AgG: 0.1, ClasseTerreno: "B"),
            new SeismicCaseOp("E", AgG: 0.1, ClasseTerreno: "F", Sistema: "portico-aco-usual"),
            new SeismicCaseOp("E", AgG: 0.2, ClasseTerreno: "B", Sistema: "portico-aco-usual"),
            new SeismicCaseOp("E", AgG: 0.1, ClasseTerreno: "B", Sistema: "portico-aco-usual", Categoria: 4),
            new SeismicCaseOp("E", AgG: 0.1, ClasseTerreno: "B", Sistema: "portico-aco-usual", Periodos: [0, 1], Aceleracoes: [1, 1]),
        })
            Assert.Throws<ProposalException>(() => Proposal.Create(d, "t", "", [op]));
    }
}
