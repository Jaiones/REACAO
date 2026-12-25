using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Casos de vento pelo assistente (roteiro 5.1e). Galpão de 40 × 20 m, beiral a 6 m e cumeeira a 8 m, o mesmo dos testes
/// do gerador (5.1c): V0 = 30 m/s, S1 = 1, categoria III, grupo 3 do S3 dão q = 0,446745 kN/m² (ABNT NBR 6123:2023,
/// 4.2, conta à mão no WindCaseGeneratorTests). A vento a 90° com Cpi = −0,3, a parede de barlavento (Ce = +0,7) recebe
/// (0,7 + 0,3)·q = q.
/// </summary>
public sealed class WindProposalTests
{
    private const double Q = 0.446745;

    private static StructuralModel Shed()
    {
        var model = new StructuralModel();
        Vector3 P(double x, double y, double z) => new(x, y, z);
        model.SetLoadPanel(new LoadPanel(1, [P(0, 0, 0), P(40, 0, 0), P(40, 0, 6), P(0, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(2, [P(0, 20, 0), P(0, 20, 6), P(40, 20, 6), P(40, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(3, [P(0, 0, 0), P(0, 0, 6), P(0, 10, 8), P(0, 20, 6), P(0, 20, 0)]));
        model.SetLoadPanel(new LoadPanel(4, [P(40, 0, 0), P(40, 20, 0), P(40, 20, 6), P(40, 10, 8), P(40, 0, 6)]));
        model.SetLoadPanel(new LoadPanel(5, [P(0, 0, 6), P(40, 0, 6), P(40, 10, 8), P(0, 10, 8)]));
        model.SetLoadPanel(new LoadPanel(6, [P(0, 10, 8), P(40, 10, 8), P(40, 20, 6), P(0, 20, 6)]));
        model.AddLoadCase(new LoadCase("G"));
        return model;
    }

    private static WindOp Op(double v0 = 30) => new(v0, [0.2, -0.3], Categoria: "III", GrupoS3: 3);

    [Fact]
    public void Casos_sao_os_do_gerador_e_os_dados_ficam_no_modelo()
    {
        var d = Proposal.Create(ModelBridge.FromModel(Shed()), "teste", "", [Op()]).Preview;

        var direct = WindCaseGenerator.Generate(Shed(), Nbr6123.Edition2023, 30, 1, TerrainCategory.III, null, 3, [0.2, -0.3],
            friction: WindCaseGenerator.DefaultFriction);
        var wind = d.LoadCases.Where(c => c.WindOrigin is not null).ToList();
        Assert.Equal(8, wind.Count);
        Assert.Equal(direct.Cases.Select(c => c.Case.Name), wind.Select(c => c.Name));
        foreach (var (generated, entry) in direct.Cases.Zip(wind))
            Assert.Equal(generated.Case.PanelLoads, entry.Loads.Cast<PanelLoad>());
        Assert.All(wind, c => Assert.Equal(LoadNature.Wind, c.Nature));
        Assert.Equal("III", d.Wind!.Category);

        var windward = wind.Single(c => c.WindOrigin == new WindCaseOrigin(90, -0.3)).Loads.Cast<PanelLoad>().Single(l => l.Panel == 1);
        // Parede de barlavento (0,7 + 0,3 = 1) com o q médio da parede de 0 a 6 m, já que q varia com a cota (ADR 0120).
        Assert.Equal(0.40611, Math.Abs(windward.Value), 4);
    }

    [Fact]
    public void Atrito_e_excentricidade_ficam_nos_dados_do_vento()
    {
        // Formato 33 (ADR 0257): a proposta só grava; quem usa é o gerador.
        var p = Proposal.Create(ModelBridge.FromModel(Shed()), "teste", "", [Op() with { Atrito = 0.02, Excentricidade = true }]);
        Assert.Equal((0.02, true), (p.Preview.Wind!.Friction, p.Preview.Wind.Eccentric));
        Assert.Contains("atrito 0.02, com excentricidade", p.Changes.Single()[0].Depois);
        Assert.Throws<ProposalException>(() => Proposal.Create(ModelBridge.FromModel(Shed()), "t", "", [Op() with { Atrito = 1.5 }]));
    }

    [Fact]
    public void Gerar_de_novo_substitui_no_lugar_e_nao_mexe_no_caso_do_usuario()
    {
        var s = new DocumentSession();
        s.OpenJson(Reacao.Core.IO.ModelFile.ToJson(Shed()));
        Assert.True(Proposal.Create(s.Document, "script", "vento", [Op()]).Apply(s.History, [0]));
        var keys = s.Document.LoadCases.Select(c => (c.Key, c.Name)).ToList();
        var first = s.Document.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2)).Loads.Cast<PanelLoad>().First().Value;

        Assert.True(Proposal.Create(s.Document, "script", "vento", [Op(v0: 45)]).Apply(s.History, [0]));

        Assert.Equal(keys, s.Document.LoadCases.Select(c => (c.Key, c.Name)).ToList());
        var second = s.Document.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2)).Loads.Cast<PanelLoad>().First().Value;
        // q cresce com V0²: (45/30)² = 2,25.
        Assert.Equal(2.25 * first, second, 9);
        Assert.Empty(s.Document.LoadCases.Single(c => c.Name == "G").Loads);
        Assert.True(s.History.Undo());
        Assert.Equal(first, s.Document.LoadCases.Single(c => c.WindOrigin == new WindCaseOrigin(0, 0.2)).Loads.Cast<PanelLoad>().First().Value, 12);
    }

    [Fact]
    public void Dados_errados_ou_modelo_sem_panos_sao_recusados()
    {
        var shed = ModelBridge.FromModel(Shed());
        Assert.Throws<ProposalException>(() => Proposal.Create(shed, "t", "", [new WindOp(30, [0.2], Categoria: "VI")]));
        Assert.Throws<ProposalException>(() => Proposal.Create(shed, "t", "", [new WindOp(30, [])]));
        Assert.Throws<ProposalException>(() => Proposal.Create(shed, "t", "", [new WindOp(30, [0.2], Direcoes: [45])]));
        // sem panos (torre, árvore) a proposta grava só os dados, para o vento nas barras; V0 fora do mapa continua recusado
        Assert.Contains(Proposal.Create(ModelDocument.Empty(), "t", "", [new WindOp(30, [0.2])]).Changes[0], c => c.Alvo == "observação");
        Assert.Throws<ProposalException>(() => Proposal.Create(ModelDocument.Empty(), "t", "", [new WindOp(300, [])]));
    }
}
