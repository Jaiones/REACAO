using System.Diagnostics;
using System.Text.Json;
using Reacao.Core.IO;
using Reacao.Editor.Assistant;
using Reacao.Editor.Document;
using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Assistente de ponta a ponta: do modelo vazio até as verificações, só com as operações de reacao_propor (no JSON que
/// o cliente MCP manda) aprovadas como na tela, e as ferramentas de leitura sobre o arquivo salvo.
/// </summary>
public sealed class EndToEndTests
{
    internal static void Approve(DocumentSession s, string json)
    {
        var ops = ProposalTools.Read(json);
        var p = Proposal.Create(s.Document, "e2e", "", ops);
        // O cartão mostra o que muda antes da aprovação: operação sem linha de diferença seria aprovada às cegas.
        Assert.All(p.Changes, c => Assert.NotEmpty(c));
        Assert.True(p.Apply(s.History, [.. Enumerable.Range(0, ops.Length)]), json);
    }

    internal static string Save(DocumentSession s)
    {
        var path = Path.Combine(Path.GetTempPath(), $"e2e-{Guid.NewGuid():N}.reacao");
        File.WriteAllText(path, ModelFile.ToJson(ModelBridge.ToModel(s.Document)));
        return path;
    }

    private static T Timed<T>(string what, Func<T> run)
    {
        var w = Stopwatch.StartNew();
        var r = run();
        var size = JsonSerializer.Serialize(r).Length;
        TestContext.Current.TestOutputHelper?.WriteLine($"{what}: {w.ElapsedMilliseconds} ms, {size / 1024.0:0.0} kB");
        return r;
    }

    [Fact]
    public void Galpao_do_zero_ate_as_verificacoes()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":20,"modulos":[6,6,6],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,
              "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"U 152 x 12,2","secaoContraventamento":"L 50,80 x 4,76",
              "material":"MR250","apoio":"rotula"}]
            """);
        var purlins = s.Document.Members.Values.Where(m => m.Section.Name.StartsWith("U ", StringComparison.Ordinal)).Select(m => m.Id).ToList();
        Assert.NotEmpty(purlins);
        // Vento com um Cpi e duas direções: com dois Cpi e quatro direções o teste passava de 5 min no CI.
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", purlins)}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", purlins)}}],"valor":-0.5},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[20,0,0],[20,0,6],[10,0,8],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,18,0],[20,18,0],[20,18,6],[10,18,8],[0,18,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,18,0],[0,18,6],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[20,0,0],[20,18,0],[20,18,6],[20,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,6],[0,18,6],[10,18,8],[10,0,8]],"vao":[1,0,0.2]},
             {"tipo":"acrescentar_pano","contorno":[[10,0,8],[10,18,8],[20,18,6],[20,0,6]],"vao":[1,0,-0.2]},
             {"tipo":"gerar_vento","v0":30,"cpi":[0.2],"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"},
             {"tipo":"gerar_ligacoes"}]
            """);
        Assert.Contains(s.Document.LoadCases, c => c.WindOrigin is not null);
        Assert.Contains(s.Document.LoadGroups, g => g.Name == "Vento" && g.Relation == Reacao.Core.Model.LoadGroupRelation.Alternative);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var combos = Timed("combinações", () => ReadTools.ListCombinations(path));
            Assert.Contains(combos, c => c.Nome.StartsWith("ELU", StringComparison.Ordinal));
            var checks = Timed("verificações", () => DesignTools.Checks(path));
            Assert.Null(checks.Aviso);
            Assert.Equal(s.Document.Members.Count, checks.Resumo!.Barras);
            checks = DesignTools.Checks(path, limite: 1000);
            foreach (var g in checks.Barras.Where(b => b.Aproveitamento is null).GroupBy(b => (b.Secao, string.Join(" | ", b.Notas))))
                TestContext.Current.TestOutputHelper?.WriteLine($"sem verificação: {g.Count()}× {g.Key.Secao}: [{g.Key.Item2}] ({g.First().Situacao}, {g.First().Norma}, gov {g.First().Governa?.Titulo})");
            TestContext.Current.TestOutputHelper?.WriteLine("maior: " + string.Join("; ", checks.Barras.Take(3).Select(b => $"{b.No} {b.Secao} {b.Aproveitamento:0.00} {b.Governa?.Titulo}")));
            // Contraventamento só de tração fica desligado com a carga de gravidade: sem esforço, sem verificação, e a nota diz por quê.
            Assert.All(checks.Barras, b => Assert.True(b.Aproveitamento is not null || b.Notas.Count > 0, $"barra {b.No} sem nota"));
            Timed("estabilidade", () => StabilityTools.Stability(path));
            Assert.NotNull(Timed("quantitativos", () => QuantityTools.Quantities(path)).Ligacoes);
            var connections = Timed("ligações", () => ConnectionTools.Connections(path));
            // Mensagens repetidas por caso e por ligação vêm agrupadas (eram 172, 55 kB; 20 com as notas da 2ª ordem).
            Assert.True(connections.Mensagens.Count < 25, $"{connections.Mensagens.Count} mensagens:\n" + string.Join("\n", connections.Mensagens.Select(m => $"{m.Severidade} {m.Codigo}: {m.Texto}")));
            Assert.NotEmpty(connections.Ligacoes);
            var memorial = Timed("memorial", () => ExportTools.Export("memorial", folder, "galpao", path: path));
            Assert.Contains("<html", File.ReadAllText(memorial.Gravados.Single()), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Predio_de_concreto_com_lajes_abertura_fundacao_e_armadura()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[5,5],"vaosY":[4,4],"alturas":[3,3],
              "secaoPilar":"Ret 20x40","secaoViga":"Ret 15x40","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_placa","contorno":[[0,0,3],[10,0,3],[10,8,3],[0,8,3]],"espessura":0.12,"material":"C30","malha":1},
             {"tipo":"acrescentar_placa","contorno":[[0,0,6],[10,0,6],[10,8,6],[0,8,6]],"espessura":0.12,"material":"C30","malha":1},
             {"tipo":"abertura","contorno":[[6,5,3],[8,5,3],[8,7,3],[6,7,3]]}]
            """);
        var slabs = s.Document.Plates.Keys.ToList();
        Assert.Single(s.Document.Plates.Values, p => p.Openings is { Count: 1 });
        var corner = s.Document.Nodes.Values.Single(n => n.X == 0 && n.Y == 0 && n.Z == 0).Id;
        var beam = s.Document.Members.Values.First(m => m.Start.Z == 3 && m.End.Z == 3).Id;
        Approve(s, $$$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_laje","caso":"G","lajes":[{{{string.Join(",", slabs)}}}],"valor":-1.5},
             {"tipo":"carga_laje","caso":"Q","lajes":[{{{string.Join(",", slabs)}}}],"valor":-2},
             {"tipo":"gerar_combinacoes"},
             {"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{{{corner}}},"ap":0.2,"bp":0.4}],"a":1.6,"b":1.8,"altura":0.5,"fck":25,"solo":200},
             {"tipo":"armadura","barra":{{{beam}}},"inferior":{"quantidade":3,"diametro":0.0125},"superior":{"quantidade":2,"diametro":0.01},
              "estribos":{"diametro":0.005,"espacamento":0.15}},
             {"tipo":"armadura_laje","laje":{{{slabs[0]}}},"inferiorX":{"diametro":0.008,"espacamento":0.15}}]
            """);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = Timed("verificações", () => DesignTools.Checks(path, limite: 1000));
            Assert.Null(checks.Aviso);
            Assert.All(checks.Barras, b => Assert.Equal("NBR 6118", b.Norma));
            var foundations = Timed("fundações", () => FoundationTools.Foundations(path));
            Assert.Single(foundations.Fundacoes);
            Assert.Single(foundations.Armaduras);
            var concrete = Timed("concreto", () => ConcreteTools.Concrete(path));
            Assert.Equal(2, concrete.Lajes.Count);
            var first = concrete.Lajes.Single(l => l.Laje == slabs[0]);
            Assert.Contains("inferior x: ϕ 8 c/ 150 mm (gravada)", first.Adotadas);
            Assert.Contains(first.Adotadas, x => x.StartsWith("inferior y", StringComparison.Ordinal) && x.EndsWith("(automática)", StringComparison.Ordinal));
            Timed("quantitativos", () => QuantityTools.Quantities(path));
            var memorial = Timed("memorial", () => ExportTools.Export("memorial", folder, "predio", path: path, nivel: "resumo"));
            Assert.Contains("NBR 6118", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData(2, 2, 3)]
    [InlineData(6, 6, 10)] // modelo grande: tempo e tamanho das respostas
    public void Predio_do_zero_ate_as_verificacoes(int baysX, int baysY, int floors)
    {
        var s = new DocumentSession();
        string List(int n, double v) => string.Join(",", Enumerable.Repeat(v, n));
        Approve(s, $$"""
            [{"tipo":"gerar_portico_espacial","vaosX":[{{List(baysX, 5)}}],"vaosY":[{{List(baysY, 4)}}],"alturas":[{{List(floors, 3)}}],
              "secaoPilar":"W 310 x 97,0","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"}]
            """);
        var beams = s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id).ToList();
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", beams)}}],"valor":-12},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", beams)}}],"valor":-6},
             {"tipo":"definir_imperfeicao","direcao":"+X","razao":333},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        try
        {
            TestContext.Current.TestOutputHelper?.WriteLine($"{s.Document.Members.Count} barras, {s.Document.Combinations.Count} combinações");
            var checks = Timed("verificações", () => DesignTools.Checks(path));
            Assert.Null(checks.Aviso);
            Assert.Equal(s.Document.Members.Count, checks.Resumo!.Barras);
            Assert.Equal(Math.Min(40, s.Document.Members.Count), checks.Barras.Count);
            Assert.True(JsonSerializer.Serialize(checks).Length < 64 * 1024);
            Assert.All(DesignTools.Checks(path, limite: 10000).Barras, b => Assert.True(b.Aproveitamento is not null || b.Notas.Count > 0, $"barra {b.No} sem nota"));
            TestContext.Current.TestOutputHelper?.WriteLine("maior: " + string.Join("; ", checks.Barras.Take(2).Select(b => $"{b.No} {b.Secao} {b.Aproveitamento:0.00} {b.Governa?.Titulo}")));
            Timed("uma barra", () => DesignTools.Checks(path, checks.Barras[0].No));
            Timed("resultados", () => ReadTools.Results(path));
            Timed("resultados de G", () => ReadTools.Results(path, "G"));
            Timed("envoltória", () => ReadTools.Results(path, "Envoltória"));
            Timed("estabilidade", () => StabilityTools.Stability(path));
            Timed("quantitativos", () => QuantityTools.Quantities(path));
            Timed("modelo", () => ReadTools.ReadModel(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ChecksReport Frame(string extra)
    {
        var s = new DocumentSession();
        Approve(s, $$"""
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 97,0","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true}{{extra}}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.Checks(path);
            TestContext.Current.TestOutputHelper?.WriteLine($"{extra}: {r.Aviso} | {string.Join(" | ", r.Mensagens.Select(m => m.Texto))}");
            return r;
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Erros_comuns_dao_aviso_claro()
    {
        // Combinação faltando: diz o que fazer.
        Assert.Contains("gerar_combinacoes", Frame("").Aviso, StringComparison.Ordinal);
        // Barra solta e apoio esquecido: as combinações existem mas não calculam, e a mensagem diz onde.
        var loose = Frame(""",{"tipo":"gerar_combinacoes"},{"tipo":"acrescentar_barra","xi":20,"yi":0,"zi":0,"xf":23,"yf":0,"zf":0,"secao":"W 310 x 32,7","material":"MR250"}""");
        Assert.Contains("não calcularam", loose.Aviso, StringComparison.Ordinal);
        Assert.Contains(loose.Mensagens, m => m.Texto.Contains("Mecanismo", StringComparison.Ordinal));
        var free = Frame(""",{"tipo":"gerar_combinacoes"},{"tipo":"definir_apoio","pontos":[[0,0,0],[6,0,0]],"apoio":"livre"}""");
        Assert.Contains(free.Mensagens, m => m.Texto.Contains("apoio", StringComparison.OrdinalIgnoreCase));

        // Unidade trocada (N/m no lugar de kN/m): a diferença na tela pede para conferir.
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 97,0","secaoViga":"W 310 x 32,7","material":"MR250"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente"}]
            """);
        var op = ProposalTools.Read("""[{"tipo":"acrescentar_carga_barra","caso":"G","barras":[3],"valor":-12000}]""");
        Assert.Contains("confira", Proposal.Create(s.Document, "e2e", "", op).Changes.Single().Single().Depois, StringComparison.Ordinal);
        // Caso ou barra inexistente: recusada já na proposta, dizendo o que falta.
        var missing = ProposalTools.Read("""[{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[3],"valor":-1}]""");
        Assert.Contains("acrescentar_caso", Assert.Throws<ProposalException>(() => Proposal.Create(s.Document, "e2e", "", missing)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cobertura_de_madeira_do_zero_ao_memorial()
    {
        // Tesoura plana, como o usuário abre na tela (Novo, modelo plano): no modelo espacial ela fica sem travamento fora do plano.
        var s = new DocumentSession();
        s.New(Reacao.Core.Model.ModelSpace.PlaneXZ);
        Approve(s, """
            [{"tipo":"gerar_trelica","modelo":"howe","vao":10,"paineis":6,"alturaApoio":1.5,"alturaMeio":1.5,
              "secaoBanzo":"Ret 6x16","secaoDiagonal":"Ret 8x12","material":"D30 G=750 MPa"}]
            """);
        var top = s.Document.Nodes.Values.Where(n => n.Z > 0 && n.X > 0 && n.X < 10).Select(n => n.Id).ToList();
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"G","nos":[{{string.Join(",", top)}}],"fx":0,"fy":0,"fz":-2},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{string.Join(",", top)}}],"fx":0,"fy":0,"fz":-1.5},
             {"tipo":"criterio_madeira","barras":[{{string.Join(",", s.Document.Members.Keys)}}],"carregamento":2,"umidade":1},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            // Estática: cinco cargas de 1,5 kN no banzo superior de uma treliça simétrica, metade em cada apoio.
            var q = ReadTools.Results(path, "Q");
            Assert.Equal(7.5, q.SomaReacoes![2], 6);
            Assert.All(q.Nos!.Where(n => n.Fz is not null), n => Assert.Equal(3.75, n.Fz!.Value, 6));

            var checks = Timed("verificações", () => DesignTools.Checks(path, limite: 1000));
            // Todas atendem; as que têm pendência (a tela mostra o mesmo, PendingChecks) não contam como "atende" puro.
            Assert.Equal(25, checks.Resumo!.Atendem + checks.Resumo.ComPendencia);
            Assert.Equal((0, 0, 0), (checks.Resumo.NaoAtendem, checks.Resumo.NaoVerificadas, checks.Resumo.Omitidas));
            Assert.All(checks.Barras.Where(b => b.Situacao == "atende com pendência"), b => Assert.NotEmpty(b.Notas));
            Assert.All(checks.Barras, b => Assert.Equal("NBR 7190", b.Norma));
            // Diagonal comprimida: governa a esbeltez λ = L/i no eixo fraco, fora do plano da tesoura, contra λ = 140
            // (ABNT NBR 7190-1:2022, 6.5.3): L = √((10/6)² + 1,5²) = 2,242 m, i = 0,08/√12 → λ = 97,1 e 97,1/140 = 0,694.
            var diagonal = Math.Sqrt(Math.Pow(10.0 / 6, 2) + 1.5 * 1.5) / (0.08 / Math.Sqrt(12));
            var governs = checks.Barras.Where(b => b.Secao == "Ret 8x12" && b.Governa?.Titulo == "Esbeltez").ToList();
            // Os montantes das pontas (comprimidos, L = 1,5 m) também: λ = 1,5/i = 65,0 e 65,0/140 = 0,464.
            var post = 1.5 / (0.08 / Math.Sqrt(12));
            Assert.Equal(8, governs.Count);
            Assert.Equal(6, governs.Count(b => Math.Abs(b.Aproveitamento!.Value - diagonal / 140) < 1e-3));
            Assert.Equal(2, governs.Count(b => Math.Abs(b.Aproveitamento!.Value - post / 140) < 1e-3));

            var memorial = Timed("memorial", () => ExportTools.Export("memorial", folder, "madeira", path: path));
            Assert.Contains("NBR 7190", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Mezanino_em_formados_a_frio_do_zero_ao_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[4,4],"vaosY":[3],"alturas":[3],
              "secaoPilar":"Ue 200 x 75 x 25 x 3,00","secaoViga":"Ue 200 x 75 x 25 x 2,65","material":"ZAR 250","apoio":"engaste"}]
            """);
        var beams = s.Document.Members.Values.Where(m => m.Start.Z == 3 && m.End.Z == 3).Select(m => m.Id).ToList();
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{string.Join(",", beams)}}],"valor":-1},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", beams)}}],"valor":-2},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            // Equilíbrio: 2 kN/m em 25 m de vigas (duas linhas de 8 m em X e três de 3 m em Y) = 50 kN.
            Assert.Equal(50, ReadTools.Results(path, "Q").SomaReacoes![2], 6);
            var checks = Timed("verificações", () => DesignTools.Checks(path, limite: 1000));
            // As 7 vigas em Ue com carga no vão e sem travamento contra o giro ficam com a pendência da carga fora do centro
            // de torção (PR 1898); os 6 pilares, sem carga no vão, atendem.
            Assert.Equal(new ChecksSummary(13, 6, 0, 0, 0, 7), checks.Resumo);
            Assert.All(checks.Barras.Where(b => b.Situacao == "atende com pendência"), b => Assert.Contains(b.Notas, n => n.Contains("centro de torção")));
            Assert.All(checks.Barras, b => Assert.Equal("NBR 14762", b.Norma));
            Timed("estabilidade", () => StabilityTools.Stability(path));
            var memorial = Timed("memorial", () => ExportTools.Export("memorial", folder, "mezanino", path: path));
            Assert.Contains("NBR 14762", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }
}
