using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Roteiros completos pelo assistente, como o usuário pede numa frase: "crie um galpão de 20 × 40 m em Belém e dimensione"
/// e "crie um prédio de concreto de 5 andares". Só operações de reacao_propor aprovadas como na tela e as ferramentas de
/// leitura; nenhum número de engenharia sai do assistente: V0 vem das isopletas, os perfis do verificador e o resto do
/// solver e da norma.
/// </summary>
public sealed class AssistantRoutesTests
{
    // Belém (PA), centro: coordenadas geográficas que o cliente de IA traz do nome da cidade; o V0 sai do mapa.
    private const double Lat = -1.4558, Lon = -48.4902;

    // No JSON sempre com ponto: interpolar o double sai "-1,4558" num Windows em português.
    private const string LatJson = "-1.4558", LonJson = "-48.4902";

    [Fact]
    public void Galpao_20_x_40_em_Belem_dimensionado_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":20,"modulos":[5,5,5,5,5,5,5,5],"alturaPilar":6,"alturaCumeeira":8,"tercas":3,
              "secaoPilar":"W 360 x 32,9","secaoViga":"W 360 x 32,9","secaoTerca":"W 150 x 13,0","secaoContraventamento":"L 50,80 x 4,76",
              "material":"MR250","apoio":"rotula"}]
            """);
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[20,0,0],[20,0,6],[10,0,8],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,40,0],[20,40,0],[20,40,6],[10,40,8],[0,40,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,40,0],[0,40,6],[0,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[20,0,0],[20,40,0],[20,40,6],[20,0,6]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,6],[0,40,6],[10,40,8],[10,0,8]],"vao":[1,0,0.2]},
             {"tipo":"acrescentar_pano","contorno":[[10,0,8],[10,40,8],[20,40,6],[20,0,6]],"vao":[1,0,-0.2]},
             {"tipo":"gerar_vento","v0":0,"latitude":{{LatJson}},"longitude":{{LonJson}},"cpi":[0.2],"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"}]
            """);
        Assert.Equal(Reacao.Codes.Nbr.Nbr6123.Edition2023.BasicSpeedAt(Lon, Lat), s.Document.Wind!.V0);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        void T(string what) => TestContext.Current.TestOutputHelper?.WriteLine($"T {what}: {sw.Elapsed.TotalSeconds:0.0} s");
        T("montagem");
        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        var mass = sizing.Changes[0].Single(c => c.Alvo == "massa de aço dos grupos");
        TestContext.Current.TestOutputHelper?.WriteLine($"massa: {mass.Antes} → {mass.Depois}; " + string.Join("; ", sizing.Changes[0].Take(6).Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        T("dimensionar");
        var before = s.History.Current;
        Assert.True(sizing.Apply(s.History, [0]));
        T("aplicar");
        Assert.True(s.History.CanUndo);

        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            T("verificacoes");
            var review = DesignTools.Review(path);
            T("revisao");
            Assert.Empty(review.CargasSemDestino);
            Assert.Empty(review.PanosSemVento);
            var memorial = ExportTools.Export("memorial", folder, "galpao-belem", path: path);
            Assert.Contains("<html", File.ReadAllText(memorial.Gravados.Single()), StringComparison.OrdinalIgnoreCase);
            var pdf = ExportTools.Export("pdf", folder, "galpao-belem", path: path);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf.Gravados.Single()), 0, 4));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }

        // Desfazer em um passo volta aos perfis de antes da troca.
        s.History.Undo();
        Assert.Same(before, s.History.Current);
    }

    [Fact]
    public void Predio_de_concreto_de_5_andares_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[5,5,5],"vaosY":[5,5],"alturas":[3,3,3,3,3],
              "secaoPilar":"Ret 30x60","secaoViga":"Ret 20x50","material":"C30","apoio":"engaste"}]
            """);
        var slabs = string.Join(",", Enumerable.Range(1, 5).Select(i => $$"""
            {"tipo":"acrescentar_placa","contorno":[[0,0,{{3 * i}}],[15,0,{{3 * i}}],[15,10,{{3 * i}}],[0,10,{{3 * i}}]],"espessura":0.12,"material":"C30","malha":1}
            """));
        Approve(s, $"[{slabs}]");
        var plates = string.Join(",", s.Document.Plates.Keys);
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_laje","caso":"G","lajes":[{{plates}}],"valor":-1.5},
             {"tipo":"carga_laje","caso":"Q","lajes":[{{plates}}],"valor":-2},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[15,0,0],[15,0,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,10,0],[15,10,0],[15,10,15],[0,10,15]]},
             {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,10,0],[0,10,15],[0,0,15]]},
             {"tipo":"acrescentar_pano","contorno":[[15,0,0],[15,10,0],[15,10,15],[15,0,15]]},
             {"tipo":"gerar_vento","v0":0,"latitude":{{LatJson}},"longitude":{{LonJson}},"cpi":[0],"categoria":"IV","grupoS3":2},
             {"tipo":"gerar_combinacoes"}]
            """);

        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.All(checks.Barras, b => Assert.Equal("NBR 6118", b.Norma));
            TestContext.Current.TestOutputHelper?.WriteLine($"resumo: {checks.Resumo}");
            var stability = StabilityTools.Stability(path);
            TestContext.Current.TestOutputHelper?.WriteLine(System.Text.Json.JsonSerializer.Serialize(stability).Length + " B de estabilidade");
            var concrete = ConcreteTools.Concrete(path);
            Assert.Equal(5, concrete.Lajes.Count);
            var review = DesignTools.Review(path);
            Assert.Empty(review.CargasSemDestino);
            Assert.Contains(review.VerificacoesOmitidas.Fora, f => f.Contains("sem fundação")); // a revisão lembra das fundações
            var memorial = ExportTools.Export("memorial", folder, "predio-5", path: path, nivel: "resumo");
            Assert.Contains("NBR 6118", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);

            // Fundações: uma sapata por pilar, com as medidas que o usuário deu; a verificação é a da janela de Fundações,
            // pelas reações do cálculo.
            var bases = s.Document.Supports.Keys.Order().ToList();
            Approve(s, "[" + string.Join(",", bases.Select(n => $$"""
                {"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{{n}},"ap":0.3,"bp":0.6}],"a":2.4,"b":2.4,"altura":0.6,"fck":30,"solo":300}
                """)) + "]");
            File.WriteAllText(path, Reacao.Core.IO.ModelFile.ToJson(Reacao.Editor.Document.ModelBridge.ToModel(s.Document)));
            var foundations = FoundationTools.Foundations(path);
            Assert.Equal(bases.Count, foundations.Fundacoes.Count);
            foreach (var f in foundations.Fundacoes)
                TestContext.Current.TestOutputHelper?.WriteLine($"sapata {f.Fundacao}: " + string.Join("; ", f.Verificacoes!.Select(v => $"{v.Verificacao} {v.Aproveitamento:0.00} {(v.Atende ? "ok" : "NÃO")}")));
            Assert.All(foundations.Fundacoes, f => Assert.All(f.Verificacoes!, v => Assert.True(v.Atende, $"sapata {f.Fundacao}: {v.Verificacao} {v.Aproveitamento}")));
            // À mão, pilar interno (área de influência 5 × 5 m, 5 pisos): laje 0,12·25 + 1,5 + 2 = 6,5 kN/m² → 812 kN; vigas
            // 0,2·0,5·25·10 m·5 = 125 kN; pilar 0,3·0,6·25·15 = 68 kN; sapata 2,4²·0,6·25 = 86 kN. Em G + Q, (812 + 125 + 68 + 86)
            // / 5,76 m² = 189 kPa, 0,63 dos 300 kPa; o vento das combinações acrescenta um pouco.
            var soil = foundations.Fundacoes.Max(f => f.Verificacoes!.Single(v => v.Verificacao.StartsWith("Tensão no solo")).Aproveitamento!.Value);
            Assert.InRange(soil, 0.63, 0.63 * 1.15);
            Assert.DoesNotContain(DesignTools.Review(path).VerificacoesOmitidas.Fora, x => x.Contains("sem fundação"));
            var pdf = ExportTools.Export("pdf", folder, "predio-5", path: path);
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf.Gravados.Single()), 0, 4));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie um galpão de 15 × 18 m com ponte rolante de 100 kN e dimensione": a ponte vem pelo gerar_galpao com os dados do
    /// fabricante que o usuário deu (cargas por roda); impacto, força transversal e longitudinal saem da NBR 6120:2019, os
    /// casos por posição da ponte do gerador e os perfis da troca pelo mais leve. Conferido à mão: o momento da viga de
    /// rolamento biapoiada com duas rodas P a uma distância a no vão L é o da posição mais desfavorável, P·(2L − a)²/(8L)
    /// para a ≤ 0,586·L (Pfeil & Pfeil, Estruturas de Aço, 8. ed., cap. de vigas de rolamento: trem de duas cargas).
    /// </summary>
    [Fact]
    public void Galpao_com_ponte_rolante_dimensionado_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":15,"modulos":[6,6,6],"alturaPilar":7,"alturaCumeeira":8.5,"tercas":3,
              "secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88",
              "material":"MR250","apoio":"engaste",
              "ponte":{"altura":5,"secaoViga":"W 410 x 46,1","distanciaRodas":2.5,"cargaMaxRoda":60,"cargaMinRoda":20,"cargaIcada":100,"pesoTrole":15,"passo":3}}]
            """);
        var runway = s.Document.Members.Values.Where(m => m.Section.Name == "W 410 x 46,1").ToList();
        Assert.Equal(2 * 3, runway.Count); // dois caminhos, biapoiados em cada módulo
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"gerar_combinacoes"}]
            """);
        TestContext.Current.TestOutputHelper?.WriteLine($"casos {s.Document.LoadCases.Count}, combinações {s.Document.Combinations.Count}");

        // À mão, antes da troca: P = 60 kN com o impacto da ponte de controle pendente, rodas a 2,5 m, vão de 6 m.
        var impact = Reacao.Codes.Nbr.Nbr6120.Edition2019.Rules.Annexes.CraneVerticalImpact(Reacao.Codes.Nbr.CraneOperation.PendantOrRemote);
        var (p, a, l) = (60 * (1 + impact), 2.5, 6.0);
        var hand = p * Math.Pow(2 * l - a, 2) / (8 * l);
        var d0 = s.Document;
        var set = Reacao.Editor.Results.AnalysisRunner.Run(d0, 0, TestContext.Current.CancellationToken);
        var forces = new Reacao.Editor.Results.ResultDesignForces(set);
        var beam = runway.First(m => m.Start.Y > 5 && m.End.Y < 13); // módulo interno: as rodas não saem do vão
        var crane = d0.LoadCases.Where(c => c.Name.Contains("Ponte", StringComparison.OrdinalIgnoreCase)).Select(c => c.Key).ToHashSet();
        // Pelos casos da ponte sozinhos (sem peso próprio), um por posição.
        var states = set.States.Where(x => x.Kind == Reacao.Editor.Results.ResultKind.Case && crane.Contains(d0.LoadCases.First(c => c.Name == x.Name).Key) && x.State is not null).ToList();
        var solver = states.Max(st => Enumerable.Range(0, 41).Max(i =>
        {
            var (piece, at) = st.Locate(beam.Id, beam.Length * i / 40);
            var f = st.State!.InternalForcesAt(piece, at);
            return Math.Max(Math.Abs(f.My), Math.Abs(f.Mz));
        }));
        TestContext.Current.TestOutputHelper?.WriteLine($"viga de rolamento: solver {solver:0.0} kN·m, à mão {hand:0.0} kN·m ({states.Count} casos da ponte)");
        Assert.InRange(solver, 0.90 * hand, 1.0 * hand + 1e-6); // com passo de 3 m (para o CI) as rodas não caem na posição exata

        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", sizing.Changes[0].Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        Assert.True(sizing.Apply(s.History, [0]));
        // Com a flecha horizontal da viga de rolamento escalada por I_z (Catálogo, #997), a troca converge: sem "os grupos
        // ainda mudavam", e o aproveitamento da troca é o mesmo da verificação.
        Assert.DoesNotContain(sizing.Changes[0], c => c.Alvo == "observação");
        // W 530 x 72,0 até o #1796, que passou a dar só à mesa superior o momento da força transversal da ponte.
        Assert.Contains(sizing.Changes[0], c => c.Alvo.Contains("vigas de rolamento", StringComparison.Ordinal) && c.Depois.StartsWith("W 530 x 82,0", StringComparison.Ordinal));
        // W 360 x 58,0 até o deslocamento no nível da viga de rolamento (5 m / 500 = 10 mm, Tabela B.1) entrar na conta: ele dá 1,065.
        Assert.Contains(sizing.Changes[0], c => c.Alvo.StartsWith("grupo Column", StringComparison.Ordinal) && c.Depois.StartsWith("W 410 x 60,0", StringComparison.Ordinal));
        var runwayIds = s.Document.Members.Values.Where(m => m.Section.Name == "W 530 x 82,0").Select(m => m.Id).ToHashSet();
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            var runwayMax = checks.Barras.Where(b => runwayIds.Contains(b.No)).Max(b => b.Aproveitamento!.Value);
            Assert.InRange(runwayMax, 0.90, 1.0); // a troca deu 0,99
            // Centenas de combinações da ponte: a estabilidade lista só as 40 mais críticas, a que governa primeiro.
            var stability = StabilityTools.Stability(path);
            Assert.True(stability.Total > 40, $"{stability.Total} linhas");
            Assert.Equal(40, stability.Linhas.Count);
            Assert.NotNull(stability.Linhas[0].Trilha);
            var memorial = ExportTools.Export("memorial", folder, "galpao-ponte", path: path, nivel: "resumo");
            Assert.Contains("NBR 8800", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie um galpão de 3 naves de 15 m × 24 m e dimensione": as naves pelo gerar_galpao (pilar do meio dividido nas
    /// longarinas do oitão, Catálogo #974). Conferências: equilíbrio (soma das reações em Q = 0,5 kN/m × comprimento das
    /// terças) e simetria (os dois pilares internos de um pórtico levam a mesma força normal em Q); depois a troca, as
    /// verificações sem reprovação e o memorial.
    /// </summary>
    [Fact]
    public void Galpao_de_tres_naves_dimensionado_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":15,"naves":3,"modulos":[6,6,6],"alturaPilar":7,"alturaCumeeira":8.5,"tercas":3,
              "secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88",
              "material":"MR250","apoio":"engaste"}]
            """);
        var purlinMembers = s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").ToList();
        var purlins = string.Join(",", purlinMembers.Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"gerar_combinacoes"}]
            """);
        var xs = s.Document.Nodes.Values.Select(n => Math.Round(n.X, 3)).Distinct().ToList();
        Assert.Equal(45, xs.Max(), 1e-3); // 3 × 15 m
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var q = ReadTools.Results(path, "Q");
            Assert.Equal(0.5 * purlinMembers.Sum(m => m.Length), q.SomaReacoes![2], 1e-6);
            // Pilares internos (x = 15 e 30 m) do pórtico do meio (y = 6 m): mesma força normal pela simetria.
            var d = s.Document;
            var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
            var state = set.States.Single(x => x.Name == "Q");
            double Axial(double x)
            {
                var col = d.Members.Values.First(m => Math.Abs(m.Start.X - x) < 1e-3 && Math.Abs(m.End.X - x) < 1e-3
                    && Math.Abs(m.Start.Y - 6) < 1e-3 && Math.Abs(m.End.Y - 6) < 1e-3 && Math.Min(m.Start.Z, m.End.Z) < 1e-3);
                var (piece, at) = state.Locate(col.Id, 0);
                return state.State!.InternalForcesAt(piece, at).N;
            }

            var (left, right) = (Axial(15), Axial(30));
            TestContext.Current.TestOutputHelper?.WriteLine($"pilares internos em Q: {left:0.00} e {right:0.00} kN");
            Assert.True(left < 0, "pilar interno comprimido");
            Assert.Equal(left, right, 1e-3 * Math.Abs(left));
        }
        finally
        {
            File.Delete(path);
        }

        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", sizing.Changes[0].Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        Assert.DoesNotContain(sizing.Changes[0], c => c.Alvo == "observação");
        Assert.True(sizing.Apply(s.History, [0]));
        path = Save(s);
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            Assert.Empty(DesignTools.Review(path).NosSoltos);
            var memorial = ExportTools.Export("memorial", folder, "galpao-3-naves", path: path, nivel: "resumo");
            Assert.Contains("NBR 8800", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie um galpão de 15 × 24 m com mezanino de 5 m a 3,5 m de altura para depósito e dimensione": mezanino pelo
    /// gerar_galpao, piso por um pano numa direção (apoiado nas secundárias) com a carga pelo carga_pano. Conferido à mão:
    /// as reações do caso do piso somam q·5·24 e a secundária interna (biapoiada no módulo de 6 m, faixa de 2,5 m) leva
    /// q·2,5·6²/8 (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3, viga biapoiada com carga uniforme).
    /// </summary>
    [Fact]
    public void Galpao_com_mezanino_dimensionado_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_galpao","vao":15,"modulos":[6,6,6,6],"alturaPilar":7,"alturaCumeeira":8.5,"tercas":3,
              "secaoPilar":"W 360 x 44,6","secaoViga":"W 310 x 32,7","secaoTerca":"W 150 x 13,0","secaoContraventamento":"Redondo 15,88",
              "material":"MR250","apoio":"engaste","mezanino":{"largura":5,"altura":3.5,"secaoViga":"W 310 x 32,7","secaoPilar":"W 200 x 26,6"}}]
            """);
        var purlins = string.Join(",", s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_caso","nome":"Qm","natureza":"variavel"},
             {"tipo":"acrescentar_carga_barra","caso":"G","barras":[{{purlins}}],"valor":-0.3},
             {"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{purlins}}],"valor":-0.5},
             {"tipo":"acrescentar_pano","contorno":[[0,0,3.5],[5,0,3.5],[5,24,3.5],[0,24,3.5]],"vao":[1,0,0]},
             {"tipo":"carga_pano","caso":"G","valor":-2.5},
             {"tipo":"carga_pano","caso":"Qm","valor":-5},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            Assert.Equal(5 * 5 * 24, ReadTools.Results(path, "Qm").SomaReacoes![2], 1e-6);
            var d = s.Document;
            var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
            var state = set.States.Single(x => x.Name == "Qm");
            var beam = d.Members.Values.Single(m => m.Criterion?.Name == "Mezanino · vigas secundárias" && Math.Abs(m.Start.X - 2.5) < 1e-3 && m.Start.Y > 5 && m.End.Y < 13);
            var moment = Enumerable.Range(0, 41).Max(i =>
            {
                var (piece, at) = state.Locate(beam.Id, beam.Length * i / 40);
                var f = state.State!.InternalForcesAt(piece, at);
                return Math.Max(Math.Abs(f.My), Math.Abs(f.Mz));
            });
            var hand = 5 * 2.5 * 6 * 6 / 8.0;
            TestContext.Current.TestOutputHelper?.WriteLine($"secundária do mezanino {beam.Id}: solver {moment:0.00} kN·m, à mão {hand:0.00} kN·m");
            Assert.Equal(hand, moment, 0.03 * hand);
        }
        finally
        {
            File.Delete(path);
        }

        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", sizing.Changes[0].Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        Assert.True(sizing.Apply(s.History, [0]));
        // À mão, ELU 1,4·(2,5·2,5 + 0,5) + 1,5·5·2,5 = 28,2 kN/m e M = 127 kN·m: o W 310 x 32,7 (Mpl,Rd = 110 kN·m no MR250)
        // não passa, e a troca sobe a secundária, sem laje travando a mesa (L_b = 6 m), para o W 360 x 51,0.
        Assert.Equal("W 360 x 51,0", s.Document.Members.Values.First(m => m.Criterion?.Name == "Mezanino · vigas secundárias").Section.Name);
        path = Save(s);
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            Assert.Empty(DesignTools.Review(path).CargasSemDestino);
            var memorial = ExportTools.Export("memorial", folder, "galpao-mezanino", path: path, nivel: "resumo");
            Assert.Contains("NBR 8800", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie uma treliça de cobertura em tubos de 12 m, dimensione e ligue": treliça Pratt plana de banzos paralelos em tubos
    /// formados a frio (NBR 14762), cargas nos nós do banzo superior, troca pelo mais leve, ligações soldadas de tubos e
    /// memorial. Conferido à mão pelo método das seções (Hibbeler, Análise das Estruturas, 8. ed., cap. 3): com P em cada
    /// nó interno, R = 2,5·P; no painel de 4 a 6 m a diagonal da Pratt sai do banzo superior em x = 4 m, e o momento em
    /// torno desse nó dá o banzo inferior: (2,5·P·4 − P·2)/h = 8·P/h.
    /// </summary>
    [Fact]
    public void Trelica_de_tubos_dimensionada_e_ligada_ate_o_memorial()
    {
        var s = new DocumentSession();
        s.New(Reacao.Core.Model.ModelSpace.PlaneXZ);
        Approve(s, """
            [{"tipo":"gerar_trelica","modelo":"pratt","vao":12,"paineis":6,"alturaApoio":1.2,"alturaMeio":1.2,
              "secaoBanzo":"Tubo 100 x 100 x 3,00","secaoDiagonal":"Tubo 50 x 50 x 2,00","material":"ZAR 250"}]
            """);
        var top = s.Document.Nodes.Values.Where(n => n.Z > 0 && n.X > 1e-6 && n.X < 12 - 1e-6).Select(n => n.Id).ToList();
        Assert.Equal(5, top.Count);
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_carga_nodal","caso":"G","nos":[{{string.Join(",", top)}}],"fx":0,"fy":0,"fz":-3},
             {"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{string.Join(",", top)}}],"fx":0,"fy":0,"fz":-2},
             {"tipo":"gerar_combinacoes"}]
            """);
        var d = s.Document;
        var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
        var q = set.States.Single(x => x.Name == "Q");
        var chord = d.Members.Values.Single(m => m.Start.Z < 1e-6 && m.End.Z < 1e-6 && Math.Abs((m.Start.X + m.End.X) / 2 - 5) < 1e-3);
        var (piece, at) = q.Locate(chord.Id, chord.Length / 2);
        var n = q.State!.InternalForcesAt(piece, at).N;
        TestContext.Current.TestOutputHelper?.WriteLine($"banzo inferior do meio {chord.Id}: solver {n:0.00} kN, à mão {8 * 2 / 1.2:0.00} kN");
        Assert.Equal(8 * 2 / 1.2, n, 1e-3); // tração

        {
            var before = s.History.Current;
            Approve(s, """[{"tipo":"gerar_ligacoes","soldada":true,"rigida":false}]""");
            var p0 = Save(s);
            try
            {
                var c0 = ConnectionTools.Connections(p0).Ligacoes;
                TestContext.Current.TestOutputHelper?.WriteLine("antes da troca: maior aproveitamento das ligações " + c0.Max(c => c.Aproveitamento ?? 0).ToString("0.00"));
                // À mão, nó T do montante de apoio (50 × 50 × 2 a 90° no banzo 100 × 100 × 3, β = η = 0,5, k_n = 1, ZAR 250):
                // N_1,Rd = f_y0·t₀²/(1 − β)·(2η + 4·√(1 − β))/γ_a1 = 250·3²/0,5·(1 + 2,828)/1,1 = 15,66 kN (EN 1993-1-8:2005,
                // 7.5.2.1, Tabela 7.11), menor que a reação e que a força mínima.
                var hand = 250 * 9 / 0.5 * (2 * 0.5 + 4 * Math.Sqrt(0.5)) / 1.1 / 1000;
                Assert.Contains($"{hand:0.0000}".Replace(',', '.')[..5], ConnectionTools.Connections(p0, ligacao: 1).Ligacoes.Single().Trilha!);
                // Força mínima da ligação do formado a frio (NBR 14762:2010, 10.1-a): metade da resistência da barra. No montante,
                // de A = 2·(5 + 5)·0,2 = 4 cm² menos os cantos, passa de 40 kN, 2,6 vezes o N_1,Rd do nó T: com β = 0,5 e banzo de
                // 3 mm nenhum nó desta treliça atende, mesmo com esforço de cálculo pequeno.
                Assert.All(c0, c => Assert.False(c.Atende));
                Assert.InRange(c0.Min(c => c.Aproveitamento!.Value), 1.5, 3);
            }
            finally
            {
                File.Delete(p0);
            }

            s.History.Undo();
            Assert.Same(before, s.History.Current);
        }

        var sizing = Reacao.Editor.Assistant.Proposal.Create(d, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("; ", sizing.Changes[0].Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        // A troca olha os nós soldados (Catálogo, #1026): nenhum nó que atendia deixa de atender.
        Assert.DoesNotContain(sizing.Changes[0], c => c.Alvo == "ligações que deixam de atender");
        Assert.True(sizing.Apply(s.History, [0]));
        Approve(s, """[{"tipo":"gerar_ligacoes","soldada":true,"rigida":false}]""");
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            var connections = ConnectionTools.Connections(path);
            foreach (var c in connections.Ligacoes)
                TestContext.Current.TestOutputHelper?.WriteLine($"ligação {c.Ligacao} {c.Tipo} nó {c.No}: {c.Aproveitamento:0.00} {c.Atende} {c.Problema}");
            // Toda ligação de tubo é verificada. Ainda não atendem: a troca pelo mais leve afina a parede do banzo sem olhar a
            // ligação (aproveitamento até 3,1; passado à frente Catálogo); quando ela olhar, exigir Atende aqui.
            Assert.All(connections.Ligacoes, c => Assert.NotNull(c.Aproveitamento));
            var memorial = ExportTools.Export("memorial", folder, "trelica-tubos", path: path, nivel: "resumo");
            Assert.Contains(checks.Barras[0].Norma!, File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie um pavimento de concreto de 8 × 8 m com laje protendida de 20 cm": pórtico, laje, três cabos engraxados com
    /// traçado parabólico (excentricidade de 6 cm no meio) pelo cabo_laje com os dados do projeto do usuário, combinações e
    /// verificações. Conferido à mão: as cargas equivalentes de um cabo são autoequilibradas (a carga distribuída 8·P·e/L²
    /// para cima e as componentes verticais das ancoragens para baixo; Leonhardt, Construções de Concreto, vol. 5, cap. 4),
    /// então as reações do caso da protensão somam zero.
    /// </summary>
    [Fact]
    public void Pavimento_com_laje_protendida_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[8],"vaosY":[8],"alturas":[3.5],"secaoPilar":"Ret 40x40","secaoViga":"Ret 25x60","material":"C35","apoio":"engaste"},
             {"tipo":"acrescentar_placa","contorno":[[0,0,3.5],[8,0,3.5],[8,8,3.5],[0,8,3.5]],"espessura":0.2,"material":"C35","malha":0.5}]
            """);
        var slab = s.Document.Plates.Keys.Single();
        var tendons = string.Join(",", new[] { 2, 4, 6 }.Select(y => $$"""
            {"tipo":"cabo_laje","laje":{{slab}},"nome":"C{{y}}","tracado":[[0,{{y}},3.5],[4,{{y}},3.5],[8,{{y}},3.5]],"excentricidades":[0,-0.06,0],
             "forca":150,"caso":"P","area":0.00014,"perdasProgressivas":0.15,"grau":"parcial","fptk":1900}
            """));
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"acrescentar_caso","nome":"P","natureza":"permanente"},
             {"tipo":"carga_laje","caso":"G","lajes":[{{slab}}],"valor":-1.5},
             {"tipo":"carga_laje","caso":"Q","lajes":[{{slab}}],"valor":-3},
             {{tendons}},
             {"tipo":"gerar_combinacoes"}]
            """);
        var kp = s.Document.LoadCases.Single(c => c.Name == "P").Key;
        double Gp(Reacao.Editor.Document.CombinationEntry c) => c.Terms.Where(t => t.CaseKey == kp).Sum(t => t.Factor);
        foreach (var c in s.Document.Combinations)
            TestContext.Current.TestOutputHelper?.WriteLine($"{c.Name} ({c.Kind}): P × {Gp(c)}");
        // γp da NBR 6118:2023, 11.7.1, Tabela 11.1: 1,2 desfavorável e 0,9 favorável nas últimas; 1,0 em serviço (#973).
        Assert.All(s.Document.Combinations, c => Assert.Contains(Gp(c), c.Kind == Reacao.Core.Model.CombinationKind.UltimateNormal ? new[] { 1.2, 0.9 } : [1.0]));
        Assert.Contains(s.Document.Combinations, c => Gp(c) == 1.2);
        Assert.Contains(s.Document.Combinations, c => Gp(c) == 0.9);
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            var p = ReadTools.Results(path, "P");
            TestContext.Current.TestOutputHelper?.WriteLine($"soma das reações em P: {string.Join("; ", p.SomaReacoes!)}");
            Assert.Equal(0, p.SomaReacoes![2], 1e-6);
            var concrete = ConcreteTools.Concrete(path);
            foreach (var v in concrete.Protendidas)
                TestContext.Current.TestOutputHelper?.WriteLine($"{v.Verificacao} {v.Combinacao} {v.Direcao}: {v.Aproveitamento} {v.Atende} {v.Detalhe}");
            Assert.NotEmpty(concrete.Protendidas);
            Assert.All(concrete.Protendidas, v => Assert.True(v.Atende, v.Verificacao));
            var memorial = ExportTools.Export("memorial", folder, "laje-protendida", path: path);
            var html = File.ReadAllText(memorial.Gravados.Single());
            Assert.Contains("protendida", html, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// "Crie um prédio de aço de 2 andares com laje mista em Belém e dimensione": gerador do prédio com steel deck, carga nos
    /// pisos pelos panos, fachadas com vento das isopletas, combinações, troca pelo mais leve, verificações, revisão e
    /// memorial. Conferido à mão: as reações do caso G fecham com a carga dos pisos mais o peso próprio, e a secundária
    /// (biapoiada, área de influência a = 8/3 m) leva M = w·L²/8 (Martha, Análise de Estruturas, 2. ed., 2017, cap. 3,
    /// viga biapoiada com carga uniforme). Esta é a carga que saía baixa antes da correção da laje em uma direção (ADR 00199).
    /// </summary>
    [Fact]
    public void Predio_de_aco_com_laje_mista_ate_o_memorial()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_predio_aco","vaosX":[8,8],"vaosY":[9],"alturas":[3.5,3.5],"secaoPilar":"HP 310 x 110,0",
              "secaoViga":"W 460 x 60,0","secaoSecundaria":"W 360 x 51,0","secaoContraventamento":"W 200 x 26,6","material":"A572-50",
              "laje":{"alturaForma":0.075,"espessuraCapa":0.075,"fck":25}}]
            """);
        // Desde o #1100, os panos de fachada para o vento: por pavimento, 2 vãos em X e 1 em Y em cada face, 2 × (2 + 1) × 2 = 12.
        // Nos pisos, com laje, a laje de steel deck em cada vão (2 vãos × 2 pisos), com o peso dela no peso próprio.
        Assert.Equal(12, s.Document.LoadPanels.Count);
        Assert.Equal(4, s.Document.Plates.Count);
        Assert.Contains(s.Document.DesignCriteria, c => c.Name == "Prédio · vigas secundárias" && c.Options!["composite.slab.kind"] == "2");
        Approve(s, $$"""
            [{"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"},
             {"tipo":"carga_laje","caso":"G","lajes":[1,2,3,4],"valor":-1},
             {"tipo":"carga_laje","caso":"Q","lajes":[1,2,3,4],"valor":-3},
             {"tipo":"gerar_vento","v0":0,"latitude":{{LatJson}},"longitude":{{LonJson}},"cpi":[0],"categoria":"IV","grupoS3":2,"direcoes":[0,90]},
             {"tipo":"gerar_combinacoes"}]
            """);
        // Os panos de fachada ficam sem a carga dos pisos: revestimento de 1 kN/m² nas lajes, que já pesam no peso próprio.
        var g = s.Document.LoadCases.Single(c => c.Name == "G");
        Assert.Equal(4, g.Loads.OfType<Reacao.Core.Model.PlatePressure>().Count());
        Assert.Empty(g.Loads.OfType<Reacao.Core.Model.PanelLoad>());
        var deck = s.Document.Plates.Values.First();
        var slab = deck.System!.SelfWeight!.Value + deck.System.Topping!.Value * deck.Material.UnitWeight + 1.0; // laje e revestimento, kN/m²

        var sizing = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "dimensione",
            ProposalTools.Read("""[{"tipo":"dimensionar_aco"}]"""));
        var mass = sizing.Changes[0].Single(c => c.Alvo == "massa de aço dos grupos");
        TestContext.Current.TestOutputHelper?.WriteLine($"massa: {mass.Antes} → {mass.Depois}; " + string.Join("; ", sizing.Changes[0].Select(c => $"{c.Alvo}: {c.Antes} → {c.Depois}")));
        Assert.True(sizing.Apply(s.History, [0]));

        var d = s.Document;
        // Números fixados (22/12/2026, depois da correção da laje em uma direção e da fase de construção da viga não
        // escorada, L.5.1.2: o perfil sozinho leva a laje fresca, por isso as vigas sobem): o verificador escolhe estes perfis.
        // A secundária subiu de W 360 x 32,9 para 39,0 em 26/12/2026 (#1405), com a inércia mista contada uma vez só. À mão, no
        // 32,9: w = 17,7 kN/m, L = 9 m, I_a = 8358 cm⁴ dão δ_a = 90 mm; com a inércia mista de longa duração (3α_E, 27.800 a
        // 30.000 cm⁴ conforme a interação), δ = 25 a 27 mm contra L/350 = 25,7 mm; o verificador acha 27,1 mm (1,055).
        // Com a deformação por cortante dos perfis de catálogo (26/12/2026), a secundária passa ao W 410 x 38,8: mais alta, ela
        // perde menos flecha para a cortante da alma e pesa quase o mesmo.
        string Profile(string group) => d.Members.Values.First(m => m.Criterion?.Name == group).Section.Name;
        Assert.Equal(("HP 200 x 53,0", "W 530 x 72,0", "W 410 x 38,8"), (Profile("Prédio · pilares"), Profile("Prédio · vigas principais"), Profile("Prédio · vigas secundárias")));
        var path = Save(s);
        var folder = Directory.CreateTempSubdirectory("e2e-").FullName;
        try
        {
            // Equilíbrio do caso G: laje e revestimento em 16 × 9 m, 2 pisos, mais o peso próprio das barras.
            var selfWeight = d.Members.Values.Sum(m => m.Material.UnitWeight * m.Section.Area * m.Length);
            var r = ReadTools.Results(path, "G");
            Assert.Equal(slab * 16 * 9 * 2 + selfWeight, r.SomaReacoes![2], 1e-3 * r.SomaReacoes[2]);

            // Secundária do 1º piso em x = 8/3: M = w·L²/8 na combinação última só com G e Q de maior carga.
            var set = Reacao.Editor.Results.AnalysisRunner.Run(d, 0, TestContext.Current.CancellationToken);
            var forces = new Reacao.Editor.Results.ResultDesignForces(set);
            var (kg, kq) = (g.Key, d.LoadCases.Single(c => c.Name == "Q").Key);
            var secondary = d.Members.Values.Single(m => m.Criterion?.Name == "Prédio · vigas secundárias" && Math.Abs(m.Start.X - 8.0 / 3) < 1e-3 && Math.Abs(m.Start.Z - 3.5) < 1e-3);
            var a = 8.0 / 3;
            double W(Reacao.Editor.Document.CombinationEntry c) =>
                c.Terms.Sum(t => t.CaseKey == kg ? t.Factor * (slab * a + secondary.Material.UnitWeight * secondary.Section.Area) : t.CaseKey == kq ? t.Factor * 3 * a : 0);
            var combo = d.Combinations.Where(c => c.Kind == Reacao.Core.Model.CombinationKind.UltimateNormal && c.Terms.All(t => t.CaseKey == kg || t.CaseKey == kq))
                .MaxBy(W)!;
            var hand = W(combo) * 9 * 9 / 8;
            var solver = forces.Stations(secondary.Id, combo.Name).Max(f => Math.Max(Math.Abs(f.My), Math.Abs(f.Mz)));
            TestContext.Current.TestOutputHelper?.WriteLine($"secundária {secondary.Id} ({secondary.Section.Name}), {combo.Name}: solver {solver:0.0} kN·m, à mão {hand:0.0} kN·m");
            Assert.Equal(hand, solver, 0.03 * hand);

            var checks = DesignTools.Checks(path, limite: 1000);
            Assert.Null(checks.Aviso);
            Assert.Equal(0, checks.Resumo!.NaoAtendem);
            // As vigas mistas atendem com pendência (cisalhamento longitudinal da laje e fase de construção ficam com o projetista).
            Assert.Contains(checks.Barras, b => b.Notas.Any(n => n.Contains("mista", StringComparison.OrdinalIgnoreCase)));
            var review = DesignTools.Review(path);
            Assert.Empty(review.CargasSemDestino);
            Assert.Empty(review.PanosSemVento);
            var memorial = ExportTools.Export("memorial", folder, "predio-aco", path: path, nivel: "resumo");
            Assert.Contains("NBR 8800", File.ReadAllText(memorial.Gravados.Single()), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }

    /// <summary>
    /// Vento nas barras pelo assistente (vento_barras): os pilares de um pórtico, como barras isoladas, recebem um caso por
    /// direção no grupo "Vento nas barras", com as mesmas cargas da chamada da tela (MemberWindLoads.IsolatedBars com a
    /// pressão do vento do projeto); sem vento definido, a proposta é recusada com o motivo.
    /// </summary>
    [Fact]
    public void Vento_nas_barras_pela_proposta_igual_ao_da_tela()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 200 x 26,6","secaoViga":"W 200 x 26,6","material":"MR250","apoio":"engaste"}]
            """);
        var columns = s.Document.Members.Values.Where(m => m.Start.Z != m.End.Z).Select(m => m.Id).ToList();
        var op = new Reacao.Editor.Assistant.MemberWindOp(columns, "isoladas");
        var refused = Assert.Throws<Reacao.Editor.Assistant.ProposalException>(() => Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "", [op]));
        Assert.Contains("gerar_vento", refused.Message);

        var wind = new Reacao.Core.Model.WindSettings { V0 = 30, Category = "III", S3Group = 3 };
        s.History.Execute(Reacao.Editor.Editing.WindEdits.Set(wind));
        var p = Reacao.Editor.Assistant.Proposal.Create(s.Document, "e2e", "vento nos pilares", [op]);
        Assert.Contains(p.Changes[0], c => c.Alvo == "caso Vento nas barras 0°" && c.Depois.Contains("área de sombra"));
        Assert.True(p.Apply(s.History, [0]));

        var code = Reacao.Codes.Nbr.Nbr6123.Edition2023;
        var model = Reacao.Editor.Document.ModelBridge.ToModel(s.Document);
        var members = model.Members.Where(m => columns.Contains(m.Id)).ToList();
        var pts = members.SelectMany(m => new[] { m.StartPoint, m.EndPoint }).ToList();
        var largest = new[] { pts.Max(x => x.X) - pts.Min(x => x.X), pts.Max(x => x.Y) - pts.Min(x => x.Y), pts.Max(x => x.Z) - pts.Min(x => x.Z) }.Max();
        var q = Reacao.Codes.Wind.MemberWindLoads.Pressure(code, 30, 1, Reacao.Codes.Nbr.TerrainCategory.III, code.ClassFor(largest), 3);
        foreach (var a in new[] { 0.0, 90.0 })
        {
            var screen = Reacao.Codes.Wind.MemberWindLoads.IsolatedBars("x", members, code, q, a).Case;
            var made = model.LoadCases.Single(c => c.Name == $"Vento nas barras {a:0}°");
            Assert.NotEmpty(made.UniformLoads.Cast<object>().Concat(made.DistributedLoads));
            Assert.Equal(screen.UniformLoads.Sum(l => l.Value) + screen.DistributedLoads.Sum(l => l.StartValue + l.EndValue),
                made.UniformLoads.Sum(l => l.Value) + made.DistributedLoads.Sum(l => l.StartValue + l.EndValue), 9);
        }

        Assert.Contains(s.Document.LoadGroups, g => g.Name == Reacao.Editor.Editing.WindEdits.MemberGroupName);
    }
}
