using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Reacao.Core.Model;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Um projeto inteiro por conversa, do IFC da arquitetura ao memorial em PDF, em concreto e em aço (pedido do coordenador,
/// 26/12). Cada passo é o que o assistente faria com as ferramentas do servidor; onde a conversa não alcança, o passo vira
/// uma "saída" (o usuário vai para a tela), e a lista de saídas é conferida aqui e escrita em docs/assistente-baterias.md.
/// A IA não produz número de engenharia: seções, cargas e dimensões de fundação vêm do usuário ou do programa.
/// </summary>
public sealed class IfcToPdfConversationTests
{
    /// <summary>
    /// Casa de dois pavimentos de 8 × 10 m, paredes de 20 cm nos eixos x = 0, 4, 8 e y = 0, 5, 10 (quatro cômodos de 4 × 5 m
    /// por pavimento), pé-direito 3 m. IFC4 escrito à mão com as mesmas entidades da amostra dos testes de Interop.
    /// </summary>
    private static string F(double v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Summary(ChecksReport c) => c.Resumo is { } r
        ? $"{r.Barras} barras, {r.Atendem} atendem, {r.ComPendencia} com pendência, {r.NaoAtendem} não atendem, {r.NaoVerificadas} não verificadas"
        : c.Aviso ?? "";

    internal static string House()
    {
        var b = new System.Text.StringBuilder("""
            ISO-10303-21;
            HEADER;
            FILE_DESCRIPTION(('ViewDefinition [ReferenceView]'),'2;1');
            FILE_NAME('casa-8x10.ifc','2026-12-26T00:00:00',('Reacao'),('Reacao'),'escrito para os testes','Reacao','');
            FILE_SCHEMA(('IFC4'));
            ENDSEC;
            DATA;
            #1=IFCPROJECT('2Rq0Yb3Ln6IOJqG5sRAVsg',$,'Casa 8x10',$,$,$,$,(#4),#2);
            #2=IFCUNITASSIGNMENT((#3));
            #3=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);
            #4=IFCGEOMETRICREPRESENTATIONCONTEXT($,'Model',3,1.E-05,#6,$);
            #5=IFCCARTESIANPOINT((0.,0.,0.));
            #6=IFCAXIS2PLACEMENT3D(#5,$,$);
            #7=IFCDIRECTION((0.,0.,1.));
            #10=IFCSITE('0bQnM9n1T0fBkQf4mF9dQH',$,'Terreno',$,$,#11,$,$,.ELEMENT.,$,$,$,$,$);
            #11=IFCLOCALPLACEMENT($,#6);
            #12=IFCBUILDING('1GJm3uzbL7a8tUQb3wD8Lq',$,'Casa',$,$,#13,$,$,.ELEMENT.,$,$,$);
            #13=IFCLOCALPLACEMENT(#11,#6);
            #14=IFCBUILDINGSTOREY('3Vj1wF3qL0Ah4jkHpQp1cm',$,'T\X2\00E9\X0\rreo',$,$,#15,$,$,.ELEMENT.,0.);
            #15=IFCLOCALPLACEMENT(#13,#6);
            #16=IFCBUILDINGSTOREY('0kPBmMRL57WR4cJvEjbXrb',$,'Pavimento 1',$,$,#17,$,$,.ELEMENT.,3000.);
            #17=IFCLOCALPLACEMENT(#13,#19);
            #18=IFCCARTESIANPOINT((0.,0.,3000.));
            #19=IFCAXIS2PLACEMENT3D(#18,$,$);
            #20=IFCRELAGGREGATES('2h6V7gcqzBOh3lD7TkBqPm',$,$,$,#1,(#10));
            #21=IFCRELAGGREGATES('1yZ8pDGGb9tg4rcQd8vqUz',$,$,$,#10,(#12));
            #22=IFCRELAGGREGATES('3m4yYbiTn0rABkoWqTIAZ9',$,$,$,#12,(#14,#16));

            """);
        var id = 100;
        const string chars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";
        string Guid() => new string(Enumerable.Range(0, 22).Select(i => chars[(id * 31 + i * 7) % 64]).ToArray());
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var (storey, placement) in new[] { (14, 15), (16, 17) })
        {
            var walls = new List<int>();
            // (centro x, centro y, comprimento em x, comprimento em y), em mm
            var defs = new[] { 0.0, 5000, 10000 }.Select(y => (4000.0, y, 8200.0, 200.0))
                .Concat(new[] { 0.0, 4000, 8000 }.Select(x => (x, 5000.0, 200.0, 10200.0)));
            foreach (var (cx, cy, dx, dy) in defs)
            {
                var w = id;
                b.AppendLine(inv, $"#{w}=IFCWALL('{Guid()}',$,'Parede {w}',$,$,#{w + 1},#{w + 2},$,.SOLIDWALL.);");
                b.AppendLine(inv, $"#{w + 1}=IFCLOCALPLACEMENT(#{placement},#6);");
                b.AppendLine(inv, $"#{w + 2}=IFCPRODUCTDEFINITIONSHAPE($,$,(#{w + 3}));");
                b.AppendLine(inv, $"#{w + 3}=IFCSHAPEREPRESENTATION(#4,'Body','SweptSolid',(#{w + 4}));");
                b.AppendLine(inv, $"#{w + 4}=IFCEXTRUDEDAREASOLID(#{w + 5},#6,#7,3000.);");
                b.AppendLine(inv, $"#{w + 5}=IFCRECTANGLEPROFILEDEF(.AREA.,$,#{w + 6},{dx:0.}.,{dy:0.}.);");
                b.AppendLine(inv, $"#{w + 6}=IFCAXIS2PLACEMENT2D(#{w + 7},$);");
                b.AppendLine(inv, $"#{w + 7}=IFCCARTESIANPOINT(({cx:0.}.,{cy:0.}.));");
                walls.Add(w);
                id += 10;
            }
            b.AppendLine(inv, $"#{id}=IFCRELCONTAINEDINSPATIALSTRUCTURE('{Guid()}',$,$,$,({string.Join(",", walls.Select(x => "#" + x))}),#{storey});");
            id += 10;
        }
        return b.Append("ENDSEC;\nEND-ISO-10303-21;\n").ToString();
    }

    [Theory]
    [InlineData("concreto")]
    [InlineData("aco")]
    public void Arquitetura_ate_o_memorial_em_pdf_pela_conversa(string material)
    {
        var dir = Directory.CreateTempSubdirectory("ifc-pdf-").FullName;
        var log = new List<string>();
        var exits = new List<string>();
        try
        {
            var ifc = Path.Combine(dir, "arquitetura.ifc");
            File.WriteAllText(ifc, House());
            var s = new DocumentSession();
            // "A arquitetura está em ...\arquitetura.ifc": a máscara pelo caminho que o usuário deu
            Approve(s, $$"""[{"tipo":"mascara","arquivo":{{System.Text.Json.JsonSerializer.Serialize(ifc)}}}]""");
            Assert.Single(s.Document.Underlays);

            var (ops, layout, choice, items, sizing, preSized) = UnderlayTools.IfcStructure(s.Document, null, material, null, null, null, "engaste");
            log.Add($"proposta: {layout.Columns.Count} pilares, {layout.Beams.Count} vigas, {layout.Slabs.Count} lajes, pré-dimensionada {preSized}, {choice.Column}/{choice.Beam}");
            Assert.True(Proposal.Create(s.Document, "conversa", "estrutura pela arquitetura", ops).Apply(s.History, [.. Enumerable.Range(0, ops.Count)]));

            var plates = string.Join(",", s.Document.Plates.Keys);
            var beams = string.Join(",", s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id));
            // cargas que o usuário ditou (alvenaria 5 kN/m nas vigas, revestimento 1 e uso 1,5 kN/m² nas lajes)
            Approve(s, $$"""
                [{"tipo":"acrescentar_caso","nome":"Gp","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Qu","natureza":"sobrecarga"},
                 {"tipo":"acrescentar_carga_barra","caso":"Gp","barras":[{{beams}}],"valor":-5}
                 {{(plates.Length > 0 ? $$""",{"tipo":"carga_laje","caso":"Gp","lajes":[{{plates}}],"valor":-1},{"tipo":"carga_laje","caso":"Qu","lajes":[{{plates}}],"valor":-1.5}""" : "")}},
                 {"tipo":"gerar_combinacoes"}]
                """);

            // Cada leitura é a do arquivo como está agora (o servidor lê o modelo gravado).
            T Read<T>(Func<string, T> read)
            {
                var path = Save(s);
                try { return read(path); }
                finally { File.Delete(path); }
            }

            // Vento: os panos das fachadas e da cobertura e a geração pela NBR 6123 com V0, Cpi e categoria do usuário
            // (Belém: V0 30 m/s, categoria IV, fachadas fechadas: Cpi −0,3 e 0).
            Approve(s, """
                [{"tipo":"acrescentar_pano","contorno":[[0,0,0],[8,0,0],[8,0,6],[0,0,6]]},{"tipo":"acrescentar_pano","contorno":[[0,10,0],[8,10,0],[8,10,6],[0,10,6]]},
                 {"tipo":"acrescentar_pano","contorno":[[0,0,0],[0,10,0],[0,10,6],[0,0,6]]},{"tipo":"acrescentar_pano","contorno":[[8,0,0],[8,10,0],[8,10,6],[8,0,6]]},
                 {"tipo":"acrescentar_pano","contorno":[[0,0,6],[8,0,6],[8,10,6],[0,10,6]]}]
                """);
            Approve(s, """[{"tipo":"gerar_vento","v0":30,"cpi":[-0.3,0],"categoria":"IV","direcoes":[0,90]},{"tipo":"gerar_combinacoes"}]""");

            var checks = Read(p => DesignTools.Checks(p, limite: 1000));
            log.Add($"verificações: {Summary(checks)}; fora: {string.Join(" | ", checks.Fora ?? [])}");
            var failing = checks.Barras.Where(b => b.Situacao == "não atende").Select(b => b.No).ToList();
            if (material == "aco")
            {
                // "Por que não passa e como faço passar?": o programa refaz o cálculo com perfis da família; o usuário escolhe
                // a primeira opção que atende, e a operação pronta vai para a proposta.
                foreach (var id in failing)
                {
                    var how = Read(p => DesignTools.HowToPass(id, path: p));
                    var pick = how.Opcoes.FirstOrDefault(o => o.Situacao != "não atende");
                    log.Add($"como passar {id}: {(pick is null ? how.Aviso : pick.Perfil)}");
                    if (pick is not null)
                        Approve(s, "[" + pick.Proposta + "]");
                }
                // "As lajes travam as vigas": as vigas com pendência de travamento ganham travamentos a cada terço, ditados pelo usuário
                // "Flecha das vigas L/350": o limite é do usuário (a nota da barra só cita a Tabela B.1).
                var beams2 = s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id);
                Approve(s, $$"""[{"tipo":"criterio_aco","barras":[{{string.Join(",", beams2)}}],"flecha":350}]""");
                // "A laje é ligada às vigas a cada 50 cm": trava só a mesa de cima (NBR 8800 5.4.2); a de baixo fica como estava.
                Approve(s, $$"""[{"tipo":"criterio_aco","barras":[{{string.Join(",", beams2)}}],"lb":0.5,"mesa":"superior"}]""");
                // "Considere o P-Delta": o critério do cálculo; a imperfeição a diferença pergunta.
                var second = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"segunda_ordem"}]"""));
                log.Add($"segunda_ordem: {string.Join(" | ", second.Changes.Single().Select(c => c.Depois))}");
                Assert.True(second.Apply(s.History, [0]));
                var pending = Read(p => DesignTools.Checks(p, limite: 1000)).Barras.Where(b => b.Situacao == "atende com pendência").ToList();
                log.Add($"pendências: {string.Join(" | ", pending.SelectMany(b => b.Notas).Select(n => n[..Math.Min(70, n.Length)]).Distinct())}");
            }
            else
            {
                // Concreto não tem "como passar": o usuário dita a seção maior (saída se não souber: Resultados > Detalhar concreto).
                if (failing.Count > 0)
                    Approve(s, $$"""[{"tipo":"trocar_secao","barras":[{{string.Join(",", failing)}}],"secao":"Ret 20x50"}]""");
                log.Add($"trocar_secao Ret 20x50 em {string.Join(",", failing)}");
                if (failing.Count > 0)
                    exits.Add("seção maior das vigas de concreto que reprovam, se o usuário não a der (Modelo > Tipo de barra)");
            }
            checks = Read(p => DesignTools.Checks(p, limite: 1000));
            log.Add($"verificações depois: {Summary(checks)}");
            if (material == "concreto")
                Assert.Equal(0, checks.Resumo!.NaoAtendem);

            if (material == "concreto")
            {
                var c = Read(p => ConcreteTools.Concrete(p));
                log.Add($"concreto: {c.Lajes.Count} lajes, erros {string.Join(" | ", c.Lajes.Select(l => l.Erro).OfType<string>().Distinct())}, punção {c.Puncao.Count}");
                Assert.Equal(8, c.Lajes.Count);
                Assert.All(c.Lajes, l => Assert.Null(l.Erro));
            }
            else
            {
                var gen = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"gerar_ligacoes"}]"""));
                // O cartão já avisa as articuladas em ponta contínua, antes de aprovar (achado: 23 reprovavam caladas).
                Assert.Contains(gen.Changes.Single(), c => c.Depois.Contains("articulada(s) em ponta contínua", StringComparison.Ordinal));
                Assert.True(gen.Apply(s.History, [0]));
                var l = Read(p => ConnectionTools.Connections(path: p));
                // Cada reprovada diz o motivo e as duas saídas, para o assistente explicar e propor.
                Assert.All(l.Ligacoes.Where(x => x.Situacao == "não atende" && x.Tipo != nameof(ColumnBaseConnection)), x => Assert.NotNull(x.Motivo));
                log.Add($"motivo: {l.Ligacoes.Select(x => x.Motivo).OfType<string>().FirstOrDefault()}");
                log.Add($"ligações: {l.Ligacoes.Count}, {string.Join(", ", l.Ligacoes.GroupBy(x => x.Situacao).Select(g => $"{g.Count()} {g.Key}"))}; problemas: {string.Join(" | ", l.Ligacoes.Select(x => x.Problema).OfType<string>().Distinct().Take(4))}");
                // Viga sob a laje é dividida pela malha no cálculo: a ligação da ponta de lá lia só o primeiro trecho e saía "não
                // verificada" ("a barra apoiada não chega ao nó"); agora as ligações olham as barras inteiras.
                Assert.DoesNotContain(l.Ligacoes, x => x.Problema?.Contains("não chega ao nó", StringComparison.Ordinal) == true);
                Assert.DoesNotContain(l.Ligacoes, x => x.Problema?.Contains("sem combinação última", StringComparison.Ordinal) == true);
                // "Refaça as que não passam": o quadro Ligações do projeto escolhe pelo cálculo
                try
                {
                    var redo = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"refazer"}]"""));
                    // Desde o #1371 da frente Ligações, o refazer diz por que fica sem ligação: não há modelo rígido pronto na alma do pilar.
                    Assert.Contains(redo.Changes.Single(), c => c.Depois.Contains("não há modelo pronto rígido", StringComparison.Ordinal));
                    log.Add($"refazer: {redo.Changes.Single().Count(c => c.Depois.StartsWith("fica sem ligação", StringComparison.Ordinal))} encontros sem tipo (ponta contínua no cálculo, ligação articulada)");
                }
                catch (ProposalException e)
                {
                    Assert.Fail(e.Message);
                }
                // O refazer diz por que não troca: a ponta da viga é contínua no cálculo e o tipo é articulado (viga na alma do
                // pilar não tem ligação rígida clássica). A decisão é do usuário: "as vigas são articuladas nos pilares".
                var hinged = s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id).ToList();
                Approve(s, $$"""[{"tipo":"alterar_barras","barras":[{{string.Join(",", hinged)}}],"rotulas":"ambas"}]""");
                var redo2 = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"refazer"}]"""));
                log.Add($"refazer com as vigas articuladas: {redo2.Changes.Single().Count} trocas, {redo2.Changes.Single().Count(c => c.Depois.StartsWith("fica sem ligação", StringComparison.Ordinal))} sem ligação");
                Assert.True(redo2.Apply(s.History, [0]));
                var after = Read(p => DesignTools.Checks(p, limite: 1000));
                log.Add($"verificações com as vigas articuladas: {Summary(after)}");
                foreach (var id in after.Barras.Where(b => b.Situacao == "não atende").Select(b => b.No))
                {
                    var how = Read(p => DesignTools.HowToPass(id, path: p));
                    var pick = how.Opcoes.FirstOrDefault(o => o.Situacao != "não atende");
                    log.Add($"como passar {id}: {(pick is null ? how.Aviso : pick.Perfil)}");
                    if (pick is not null)
                        Approve(s, "[" + pick.Proposta + "]");
                }
                var final = Read(p => DesignTools.Checks(p, limite: 1000));
                log.Add($"verificações finais: {Summary(final)}");
                Assert.Equal(0, final.Resumo!.NaoAtendem);
                l = Read(p => ConnectionTools.Connections(path: p));
                log.Add($"ligações depois: {string.Join(", ", l.Ligacoes.GroupBy(x => x.Situacao).Select(g => $"{g.Count()} {g.Key}"))}");
                Assert.DoesNotContain(l.Ligacoes, x => x.Situacao == "não verificada");
                foreach (var x in l.Ligacoes.Where(x => x.Situacao == "não atende"))
                    log.Add($"reprovada {x.Ligacao} {x.Tipo} nó {x.No}: {x.Aproveitamento} {x.Combinacao} {x.Problema} chapa {x.Chapa} {string.Join(";", x.Parafusos.Select(b => b.ToString()))}");
                // As bases que reprovam dizem por quê (momento no eixo fraco do pilar estreito) e as saídas. O usuário escolhe
                // "troque os pilares por HP 250 x 62": a troca e o refazer das ligações vão para a proposta.
                if (l.Ligacoes.Where(x => x.Situacao == "não atende").ToList() is { Count: > 0 } bases)
                {
                    Assert.All(bases, x => Assert.Contains("eixo fraco", x.Motivo ?? "", StringComparison.Ordinal));
                    log.Add($"motivo da base: {bases[0].Motivo}");
                    var columns = s.Document.Members.Values.Where(m => m.Start.Z != m.End.Z).Select(m => m.Id);
                    Approve(s, $$"""[{"tipo":"trocar_secao","barras":[{{string.Join(",", columns)}}],"secao":"HP 250 x 62"}]""");
                    var redo3 = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"ligacoes_projeto","modo":"refazer"}]"""));
                    log.Add($"refazer com os pilares H: {string.Join(" | ", redo3.Changes.Single().Select(c => $"{c.Alvo}: {c.Depois}").Take(4))}");
                    Assert.True(redo3.Apply(s.History, [0]));
                    final = Read(p => DesignTools.Checks(p, limite: 1000));
                    log.Add($"verificações com os pilares H: {Summary(final)}");
                    Assert.Equal(0, final.Resumo!.NaoAtendem);
                    l = Read(p => ConnectionTools.Connections(path: p));
                    log.Add($"ligações com os pilares H: {string.Join(", ", l.Ligacoes.GroupBy(x => x.Situacao).Select(g => $"{g.Count()} {g.Key}"))}");
                    foreach (var x in l.Ligacoes.Where(x => x.Situacao == "não atende"))
                        log.Add($"reprovada {x.Ligacao} {x.Tipo} nó {x.No}: {x.Aproveitamento} {x.Motivo}");
                }
                Assert.DoesNotContain(l.Ligacoes, x => x.Situacao == "não atende");
                var pending = Read(p => DesignTools.Checks(p, limite: 1000)).Barras.Where(b => b.Situacao == "atende com pendência").ToList();
                log.Add($"pendências finais: {string.Join(" | ", pending.SelectMany(b => b.Notas ?? []).Select(n => n[..Math.Min(70, n.Length)]).Distinct())}");
            }

            // "Solo de 200 kPa, fck 25, sapatas a 1 m de profundidade com 0,5 m de terra por cima": o programa dimensiona.
            var supports = s.Document.Supports.Keys.ToList();
            var footings = Proposal.Create(s.Document, "conversa", "", ProposalTools.Read("""[{"tipo":"dimensionar_sapatas","solo":200,"fck":25,"aterro":0.5}]"""));
            log.Add($"dimensionar_sapatas: {string.Join(" | ", footings.Changes.Single().Select(c => $"{c.Alvo}: {c.Depois}").Take(3))}");
            Assert.True(footings.Apply(s.History, [0]));
            var f = Read(p => FoundationTools.Foundations(p));
            var js = System.Text.Json.JsonSerializer.Serialize(f.Fundacoes.FirstOrDefault(x => x.Situacao != "atende") ?? f.Fundacoes[0], ProposalTools.JsonOptions);
            log.Add($"fundações: {string.Join(", ", f.Fundacoes.GroupBy(x => x.Situacao).Select(g => $"{g.Count()} {g.Key}"))}; {js[..Math.Min(600, js.Length)]}");
            Assert.Equal(supports.Count, f.Fundacoes.Count);
            Assert.DoesNotContain(f.Fundacoes, x => x.Situacao == "não atende");
            log.Add($"notas das fundações: {string.Join(" | ", f.Fundacoes.SelectMany(x => x.Notas ?? []).Distinct())}");

            var review = Read(p => DesignTools.Review(p));
            log.Add($"revisão: limpo {review.Limpo}; achados: {string.Join(" | ", review.Achados.Select(a => a.Achado))}; fora: {string.Join(" | ", review.VerificacoesOmitidas.Fora)}");
            var pdf = Read(p => ExportTools.Export("pdf", dir, "memorial", path: p, nivel: "resumo"));
            var file = pdf.Gravados.Single();
            Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file), 0, 4));
            log.Add($"pdf: {new FileInfo(file).Length} bytes");
            log.AddRange(exits.Select(e => "saída: " + e));
            // Onde o usuário sai da conversa (docs/assistente-baterias.md, "Projeto de ponta a ponta"): a lista não pode crescer sem a documentação.
            Assert.Equal(material == "concreto" ? 1 : 0, exits.Count);
        }
        finally
        {
            Directory.Delete(dir, true);
            TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", log));
        }
    }
}
