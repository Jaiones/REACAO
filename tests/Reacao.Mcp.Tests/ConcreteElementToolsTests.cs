using ModelContextProtocol;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Corbels;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Core.Model;
using Reacao.Codes.Concrete.Stairs;
using Reacao.Codes.Concrete.Walls;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Elementos de concreto à parte pelo assistente (reacao_elemento_concreto): os números são os das contas do Codes,
/// sem conta própria, e a situação nunca é só "atende" quando a conta deixa parte da norma de fora. Os dados são os dos
/// testes do Codes: muro em conta fechada de Rankine (RetainingWallTests), consolo pelo equilíbrio do modelo de bielas
/// da NBR 6118:2023, 22.5 (CorbelTests), escada de Carvalho e Pinheiro, vol. 2, Pini, 2009 (StairAndTankTests) e
/// furos de 13.2.5.1 (BeamHoleTests).
/// </summary>
public sealed class ConcreteElementToolsTests
{
    [Fact]
    public void Muro_repete_o_calculo_e_diz_o_que_nao_verificou()
    {
        var r = ConcreteTools.Element("muro", new()
        {
            ["altura"] = 3, ["fuste"] = 0.25, ["ponta"] = 0.6, ["talao"] = 1.4, ["base"] = 0.4, ["peso_solo"] = 18,
            ["atrito_solo"] = 30, ["atrito_base"] = 0.5, ["solo_admissivel"] = 200, ["sobrecarga"] = 10, ["fck"] = 25,
        });
        var direct = RetainingWall.Check(new RetainingWallGeometry(3, 0.25, 0.6, 1.4, 0.4), new RetainingSoil(18, 30, 0.5, 200, 10),
            new ConcreteDesignParameters(25));

        Assert.Equal(Math.Round(direct.Overturning, 3), r.Verificacoes[0].Valor);
        Assert.Equal(Math.Round(direct.Sliding, 3), r.Verificacoes[1].Valor);
        Assert.Equal(Math.Round(direct.StemSteel * 1e4, 2), r.Valores.Single(v => v.Nome.StartsWith("As do fuste")).Valor);
        Assert.Equal(direct.StabilityOk && direct.MaxPressure <= 200 && direct.ShearOk ? "atende com pendência" : "não atende", r.Situacao);
        Assert.Contains(r.NaoVerificado, n => n.Contains("empuxo passivo"));
        Assert.Equal(direct.StemBars!.Spacing, r.Valores.Single(v => v.Nome == "Espaçamento das barras do fuste").Valor, 3);
        Assert.True(r.Verificacoes.Single(v => v.Verificacao.StartsWith("Barras com fissura")).Atende);
        Assert.Equal(direct.ShearOk, r.Verificacoes.Single(v => v.Verificacao.StartsWith("Cortante")).Atende);
    }

    [Fact]
    public void Consolo_e_dente_gerber_repetem_o_modelo_de_bielas()
    {
        var data = new Dictionary<string, double> { ["fd"] = 300, ["hd"] = 60, ["a"] = 0.25, ["b"] = 0.30, ["h"] = 0.50, ["d"] = 0.45, ["apoio"] = 0.15, ["fck"] = 30 };
        var r = ConcreteTools.Element("consolo", data);
        var direct = Corbel.Design(300, 60, 0.25, 0.30, 0.50, 0.45, 0.15, new ConcreteDesignParameters(30));
        Assert.Equal(Math.Round(direct.Tie, 3), r.Valores.Single(v => v.Nome == "Força no tirante").Valor);
        Assert.Equal("atende com pendência", r.Situacao);
        Assert.Contains(r.NaoVerificado, n => n.Contains("ancoragem do tirante"));
        Assert.DoesNotContain(r.NaoVerificado, n => n.Contains("Hd = 0"));
        var noHorizontal = ConcreteTools.Element("consolo", new Dictionary<string, double>(data) { ["hd"] = 0 });
        Assert.Contains(noHorizontal.NaoVerificado, n => n.Contains("Hd = 0") && n.Contains("NBR 9062"));
        var dry = ConcreteTools.Element("consolo", new Dictionary<string, double>(data) { ["hd"] = 0, ["tipo_apoio"] = 1 }); // a seco, 0,8·Fd
        Assert.Equal(Math.Round(0.8 * 360, 3), dry.Valores.Single(v => v.Nome.StartsWith("Hd usada", StringComparison.Ordinal)).Valor);
        Assert.DoesNotContain(dry.NaoVerificado, n => n.Contains("Hd = 0"));

        // O dente pede a distância da face ao eixo da suspensão (22.5.2.2 a); γn = 1,2 (22.2) entra nas duas peças.
        Assert.Contains("suspensao", Assert.Throws<McpException>(() => ConcreteTools.Element("dente_gerber", data)).Message);
        var gerber = ConcreteTools.Element("dente_gerber", new(data) { ["suspensao"] = 0.05 });
        Assert.DoesNotContain(gerber.NaoVerificado, n => n.Contains("γn"));
        Assert.Contains(ConcreteTools.Element("consolo", new(data) { ["gama_n"] = 1 }).NaoVerificado, n => n.Contains("γn"));
        Assert.Equal(Math.Round(1.2 * 300 / (500_000 / 1.15) * 1e4, 2), gerber.Valores.Single(v => v.Nome.StartsWith("Suspensão")).Valor);
    }

    [Fact]
    public void Calice_repete_o_colarinho_da_9062()
    {
        var data = new Dictionary<string, double>
        {
            ["nd"] = 600, ["md"] = 90, ["vd"] = 30, ["h"] = 0.40, ["b"] = 0.40, ["embutimento"] = 0.80, ["espessura"] = 0.20, ["folga"] = 0.05, ["interface"] = 2, ["fck"] = 30,
        };
        var r = ConcreteTools.Element("calice", data);
        var direct = SocketFoundation.Design(600, 90, 30, 0.40, 0.40, 0.80, 0.20, 0.05, SocketInterface.Rough, new ConcreteDesignParameters(30));
        Assert.Equal(Math.Round(direct.Front, 3), r.Valores.Single(v => v.Nome.Contains("Hsfd")).Valor);
        Assert.Equal("atende com pendência", r.Situacao);
        Assert.Contains(r.NaoVerificado, n => n.Contains("punção"));
        // Com a sapata, sai a punção; com fundo de 25 cm e 2000 kN ela reprova.
        var footing = new Dictionary<string, double>(data) { ["sapata_a"] = 2, ["sapata_b"] = 2, ["fundo"] = 0.40 };
        Assert.True(ConcreteTools.Element("calice", footing).Verificacoes.Single(c => c.Verificacao.Contains("Punção")).Atende);
        Assert.False(ConcreteTools.Element("calice", new(footing) { ["nd"] = 2000, ["fundo"] = 0.25 }).Verificacoes.Single(c => c.Verificacao.Contains("Punção")).Atende);
        Assert.Contains(r.Valores, v => v.Nome == "Barras verticais em cada canto" && v.Valor >= 3);
        Assert.Equal("não atende", ConcreteTools.Element("calice", new(data) { ["embutimento"] = 0.50 }).Situacao); // pede 62 cm
        Assert.Contains("interface", Assert.Throws<McpException>(() => ConcreteTools.Element("calice", new(data) { ["interface"] = 0 })).Message);
    }

    [Fact]
    public void Escada_repete_o_lance_biapoiado()
    {
        var r = ConcreteTools.Element("escada", new()
        {
            ["vao"] = 3.6, ["espelho"] = 0.175, ["piso"] = 0.28, ["h"] = 0.12, ["revestimento"] = 1, ["uso"] = 3, ["fck"] = 25,
        });
        var direct = Stair.Design(3.6, 0.175, 0.28, 0.12, 1, 3, new ConcreteDesignParameters(25));
        Assert.Equal(Math.Round(direct.Md, 3), r.Valores.Single(v => v.Nome == "Md").Valor);
        Assert.Equal("atende com pendência", r.Situacao);
        Assert.Contains(r.NaoVerificado, n => n.Contains("flecha"));
    }

    [Fact]
    public void Furo_perto_da_face_nao_atende_e_furo_dispensado_ainda_pede_o_detalhamento()
    {
        Dictionary<string, double> Hole(double size, double face, double support) => new()
        {
            ["tamanho"] = size, ["ate_face"] = face, ["ate_apoio"] = support, ["zona_tracionada"] = 1, ["h"] = 0.60, ["cobrimento"] = 0.03,
        };
        Assert.Equal("não atende", ConcreteTools.Element("furo_viga", Hole(0.15, 0.04, 1.0)).Situacao);
        var exempt = ConcreteTools.Element("furo_viga", Hole(0.10, 0.08, 1.5));
        Assert.Equal("atende com pendência", exempt.Situacao);
        Assert.DoesNotContain(exempt.NaoVerificado, n => n.Contains("seção remanescente"));
    }

    [Fact]
    public void Dado_que_falta_e_pedido_em_vez_de_inventado()
    {
        var e = Assert.Throws<McpException>(() => ConcreteTools.Element("consolo", new() { ["fd"] = 300 }));
        Assert.Contains("hd", e.Message);
    }
}
