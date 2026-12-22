using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O fluxo inteiro do assistente (propostas no JSON do cliente MCP, aprovadas, e as ferramentas de leitura sobre o arquivo)
/// conferido contra contas à mão: se qualquer elo do caminho regredir, o número sai errado aqui.
/// </summary>
public sealed class EndToEndHandTests
{
    private static ResultsReport State(string path, string state) => ReadTools.Results(path, state);

    private static double SumFz(ResultsReport r)
    {
        Assert.Equal(r.Nos!.Sum(n => n.Fz ?? 0), r.SomaReacoes![2], 9);
        return r.SomaReacoes[2];
    }

    [Fact]
    public void Balanco_com_carga_uniforme_da_reacao_e_flecha_da_formula()
    {
        // Viga em balanço de L = 4 m, q = 10 kN/m: R = qL e flecha na ponta qL⁴/(8EI)
        // (Beer, Johnston et al., Mecânica dos Materiais, 7ª ed., Apêndice D, viga em balanço com carga uniforme).
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":4,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"MR250"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[1],"valor":-10}]
            """);
        var m = s.Document.Members[1];
        var ei = m.Material.ElasticModulus * Math.Max(m.Section.InertiaY, m.Section.InertiaZ);
        var path = Save(s);
        try
        {
            var r = State(path, "G");
            Assert.Equal(40, SumFz(r), 6);
            var tip = r.Nos!.Single(n => n.Fz is null);
            Assert.Equal(-10 * Math.Pow(4, 4) / (8 * ei), tip.Uz, 1e-4 * Math.Abs(tip.Uz));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Tirante_tem_o_aproveitamento_do_escoamento_da_secao_bruta()
    {
        // Barra tracionada sem furos: N_t,Rd = A_g f_y / γ_a1 (NBR 8800:2008, 5.2.2 a, γ_a1 = 1,10); a ruptura da seção
        // líquida (A_e f_u / 1,35, com A_e = A_g) não governa no MR250 (f_u / 1,35 = 296 MPa > f_y / 1,10 = 227 MPa).
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"acrescentar_barra","xi":0,"yi":0,"zi":0,"xf":0,"yf":0,"zf":1,"secao":"W 310 x 32,7","material":"MR250","funcao":"pilar"},
             {"tipo":"definir_apoio","pontos":[[0,0,0]],"apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente"},
             {"tipo":"acrescentar_carga_nodal","caso":"G","nos":[2],"fx":0,"fy":0,"fz":200},
             {"tipo":"gerar_combinacoes"}]
            """);
        var area = s.Document.Members[1].Section.Area;
        var path = Save(s);
        try
        {
            var elu = ReadTools.ListCombinations(path).Where(c => c.Nome.StartsWith("ELU", StringComparison.Ordinal))
                .Max(c => c.Termos.Single().Fator);
            var row = DesignTools.Checks(path).Barras.Single();
            Assert.Equal(elu * 200 / (area * 250e3 / 1.10), row.Aproveitamento!.Value, 3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Galpao_reage_o_peso_e_as_cargas_das_tercas()
    {
        // Equilíbrio vertical: a soma das reações é o peso próprio (γ·A·L de cada barra) mais a carga das terças.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":20,"modulos":[6,6,6],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,
              "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"U 152 x 12,2","secaoContraventamento":"L 50,80 x 4,76",
              "material":"MR250","apoio":"rotula"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true}]
            """);
        var purlins = s.Document.Members.Values.Where(m => m.Section.Name.StartsWith("U ", StringComparison.Ordinal)).ToList();
        Approve(s, $$"""[{"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", purlins.Select(p => p.Id))}}],"valor":-0.3}]""");
        static double Length(Reacao.Core.Model.Member m) =>
            Math.Sqrt(Math.Pow(m.End.X - m.Start.X, 2) + Math.Pow(m.End.Y - m.Start.Y, 2) + Math.Pow(m.End.Z - m.Start.Z, 2));
        var weight = s.Document.Members.Values.Sum(m => m.Material.UnitWeight * m.Section.Area * Length(m));
        var expected = weight + 0.3 * purlins.Sum(Length);
        var path = Save(s);
        try
        {
            Assert.Equal(expected, SumFz(State(path, "G")), 1e-6 * expected);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Predio_de_concreto_reage_a_carga_das_lajes_descontada_a_abertura()
    {
        // Q = 2 kN/m² em duas lajes de 10 × 8 m, uma com abertura de 2 × 2 m: ΣR = 2·(80 + 76) = 312 kN.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[5,5],"vaosY":[4,4],"alturas":[3,3],
              "secaoPilar":"Ret 20x40","secaoViga":"Ret 15x40","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_placa","contorno":[[0,0,3],[10,0,3],[10,8,3],[0,8,3]],"espessura":0.12,"material":"C30","malha":1},
             {"tipo":"acrescentar_placa","contorno":[[0,0,6],[10,0,6],[10,8,6],[0,8,6]],"espessura":0.12,"material":"C30","malha":1},
             {"tipo":"abertura","contorno":[[6,5,3],[8,5,3],[8,7,3],[6,7,3]]},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        Approve(s, $$"""[{"tipo":"carga_laje","caso":"Q","lajes":[{{string.Join(",", s.Document.Plates.Keys)}}],"valor":-2}]""");
        var path = Save(s);
        try
        {
            Assert.Equal(312, SumFz(State(path, "Q")), 1e-3);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
