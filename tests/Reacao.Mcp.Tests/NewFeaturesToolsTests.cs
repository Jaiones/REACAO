using Reacao.Editor.Session;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// O assistente com o que entrou na tela em 25/12: redução de sobrecarga da NBR 6120 (consulta e usos dos pisos) e as
/// planilhas de quantitativo.
/// </summary>
public sealed class NewFeaturesToolsTests
{
    // Pórtico espacial de concreto, um vão de 5 × 5 m e 6 pisos de 3 m; Q = 10 kN no topo de cada pilar em cada piso.
    private static string Building(Action<DocumentSession>? more = null)
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico_espacial","vaosX":[5],"vaosY":[5],"alturas":[3,3,3,3,3,3],"secaoPilar":"Ret 30x30","secaoViga":"Ret 20x50","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var nodes = string.Join(",", s.Document.Nodes.Values.Where(n => n.Z > 0.1).Select(n => n.Id));
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_nodal","caso":"Q","nos":[{{nodes}}],"fz":-10},
             {"tipo":"gerar_combinacoes"}]
            """);
        more?.Invoke(s);
        return Save(s);
    }

    [Fact]
    public void Reducao_da_NBR_6120_no_pilar_de_seis_pisos()
    {
        var path = Building();
        try
        {
            var r = StabilityTools.LoadReduction(path: path);
            Assert.Null(r.Aviso);
            Assert.Equal("Q", r.Caso);
            Assert.False(r.Gravado);
            Assert.Equal(6, r.Pisos.Count);
            Assert.False(r.Pisos[0].Reduzivel); // o mais alto fica como cobertura
            // À mão, NBR 6120:2019, 6.12 e Tabela 19: o piso da cobertura não reduz (α = 1) e os cinco redutíveis abaixo
            // têm α = 1; 1; 1; 0,8; 0,6. No trecho de baixo do pilar, N = 6 × 10 = 60 kN e a reduzida é
            // 10 × (1 + 1 + 1 + 1 + 0,8 + 0,6) = 54 kN.
            var bottom = r.Pilares.Where(p => Math.Abs(p.Cota - 3) < 1e-6).ToList();
            Assert.Equal(4, bottom.Count);
            Assert.All(bottom, p => Assert.Equal(60, Math.Abs(p.N), 1));
            Assert.All(bottom, p => Assert.Equal(54, Math.Abs(p.NReduzida), 1));
            Assert.Equal(24, r.Total);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Uso_dos_pisos_pela_proposta_muda_a_reducao()
    {
        // Garagem a 6 m não reduz (Tabela 10): o trecho de baixo perde o α = 0,6 desse piso e fica com
        // 10 × (1 + 1 + 1 + 1 + 0,8 + 1) = 58 kN.
        var path = Building(s => Approve(s, """
            [{"tipo":"pisos_reducao","pisos":[{"cota":6,"uso":"garagem","reduzivel":false}]}]
            """));
        try
        {
            var r = StabilityTools.LoadReduction("Q", path);
            Assert.True(r.Gravado);
            Assert.Contains(r.Pisos, p => p.Cota == 6 && p.Uso == "garagem" && !p.Reduzivel);
            Assert.All(r.Pilares.Where(p => Math.Abs(p.Cota - 3) < 1e-6), p => Assert.Equal(58, Math.Abs(p.NReduzida), 1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Planilhas_de_quantitativo_do_aco_e_do_concreto()
    {
        var path = Building();
        var folder = Directory.CreateTempSubdirectory("quantitativo-").FullName;
        try
        {
            var report = ExportTools.Export("quantitativo", folder, "predio", path: path);
            Assert.Equal(2, report.Gravados.Count);
            Assert.Contains("# Barras por seção e material", File.ReadAllText(report.Gravados[0]), StringComparison.Ordinal);
            Assert.EndsWith("-quantitativo-concreto.csv", report.Gravados[1], StringComparison.Ordinal);
            Assert.NotEmpty(File.ReadAllText(report.Gravados[1]));
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder, true);
        }
    }
}

/// <summary>"Por que esta barra não passa e como faço passar?" pelo assistente.</summary>
public sealed class HowToPassTests
{
    [Fact]
    public void Barra_que_ja_atende_responde_sem_refazer_o_calculo()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 310 x 32,7","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.HowToPass(s.Document.Members.Keys.First(), path: path);
            Assert.Equal("atende", r.Agora!.Situacao);
            Assert.Empty(r.Opcoes);
            Assert.Contains("já atende", r.Aviso);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Pilar_de_concreto_que_nao_passa_cresce_um_lado_por_vez()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"Ret 20x20","secaoViga":"Ret 20x60","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Section.Name == "Ret 20x60").Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{beam}}],"valor":-40},
             {"tipo":"gerar_combinacoes"}]
            """);
        var column = s.Document.Members.Values.First(m => m.Section.Name == "Ret 20x20").Id;
        var path = Save(s);
        try
        {
            var r = DesignTools.HowToPass(column, path: path);
            TestContext.Current.TestOutputHelper?.WriteLine(r.Agora?.Situacao + " " + r.Aviso + " " + string.Join("; ", r.Opcoes.Select(o => $"{o.Perfil} {o.Aproveitamento}")));
            Assert.Equal("não atende", r.Agora!.Situacao);
            Assert.Contains("pilar", r.Aviso);
            Assert.NotEmpty(r.Opcoes);
            Assert.All(r.Opcoes, o => Assert.NotEqual("não atende", o.Situacao));
            Assert.Contains(r.Opcoes, o => !o.Perfil.StartsWith("Ret 20x")); // a largura também cresce no pilar
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Pilar_de_secao_so_por_propriedades_vindo_do_Eberick_e_lido_pelas_medidas()
    {
        // Seção do Superleste (01/01/2027): "P X 25x50" sem perfil, só área e retângulo envolvente; antes, "só Ret b x h".
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"Ret 20x20","secaoViga":"Ret 20x60","material":"C30","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Section.Name == "Ret 20x60").Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{beam}}],"valor":-40},
             {"tipo":"gerar_combinacoes"}]
            """);
        var column = s.Document.Members.Values.First(m => m.Section.Name == "Ret 20x20");
        Assert.NotNull(column.Section.Bounds);
        s.History.Execute(Reacao.Editor.Editing.PropertyEdits.SetMembers([column.Id],
            new Reacao.Editor.Editing.MemberChanges { Section = column.Section with { Name = "P 20x20", Profile = null } }));
        var path = Save(s);
        try
        {
            var r = DesignTools.HowToPass(column.Id, path: path);
            Assert.Equal("não atende", r.Agora!.Situacao);
            Assert.NotEmpty(r.Opcoes);
            Assert.All(r.Opcoes, o => Assert.StartsWith("Ret ", o.Perfil));
            Assert.Contains("lida como Ret 20x20", r.Aviso);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Viga_que_nao_passa_traz_o_porque_e_perfis_que_passam_com_o_calculo_refeito()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 150 x 13,0","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beam = s.Document.Members.Values.Single(m => m.Section.Name == "W 150 x 13,0").Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{beam}}],"valor":-30},
             {"tipo":"gerar_combinacoes"}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.HowToPass(beam, path: path);
            TestContext.Current.TestOutputHelper?.WriteLine(r.Aviso + " " + string.Join("; ", r.Opcoes.Select(o => $"{o.Perfil} {o.Aproveitamento} +{o.MassaAMais} kg")));
            Assert.Equal("não atende", r.Agora!.Situacao);
            Assert.NotNull(r.Agora.Governa);
            Assert.NotEmpty(r.Opcoes);
            // W 460 x 52,0 passava com os esforços de agora e não passa com o cálculo refeito (viga mais rígida no pórtico
            // engastado puxa mais momento): fica fora das opções, e o aviso diz por quê.
            Assert.Contains("cálculo refeito", r.Aviso);
            Assert.DoesNotContain(r.Opcoes, o => o.Perfil == "W 460 x 52,0");
            Assert.All(r.Opcoes, o =>
            {
                Assert.Equal("atende", o.Situacao); // pelo cálculo refeito com o perfil novo
                Assert.True(o.Aproveitamento <= 1);
                Assert.Equal(Math.Round((o.MassaPorMetro - r.MassaAtualPorMetro!.Value) * 6, 1), o.MassaAMais, 0); // viga de 6 m
                var op = Assert.Single(ProposalTools.Read("[" + o.Proposta + "]"));
                Assert.IsType<Reacao.Editor.Assistant.SetSectionOp>(op);
            });
            Assert.True(r.Opcoes.Zip(r.Opcoes.Skip(1)).All(p => p.First.MassaPorMetro <= p.Second.MassaPorMetro)); // mais leve primeiro
        }
        finally
        {
            File.Delete(path);
        }
    }
}

/// <summary>"Revise o projeto e diga o que corrigir": reprovações por causa e a troca de cada grupo numa proposta só.</summary>
public sealed class FixesTests
{
    [Fact]
    public void Reprovacoes_vem_por_causa_com_a_troca_do_grupo_inteiro()
    {
        var s = new DocumentSession();
        Approve(s, """
            [{"tipo":"gerar_portico","vaos":[6,6],"alturas":[3],"secaoPilar":"W 310 x 32,7","secaoViga":"W 150 x 13,0","material":"MR250","apoio":"engaste"},
             {"tipo":"acrescentar_caso","nome":"G","natureza":"permanente","pesoProprio":true},
             {"tipo":"acrescentar_caso","nome":"Q","natureza":"variavel"}]
            """);
        var beams = s.Document.Members.Values.Where(m => m.Section.Name == "W 150 x 13,0").Select(m => m.Id).Order().ToList();
        var foot = s.Document.Members.Values.Where(m => m.Section.Name == "W 310 x 32,7").Select(m => m.Start.Z < m.End.Z ? m.Start : m.End).MinBy(n => n.X)!.Id;
        Approve(s, $$"""
            [{"tipo":"acrescentar_carga_barra","caso":"Q","barras":[{{string.Join(",", beams)}}],"valor":-30},
             {"tipo":"gerar_combinacoes"},
             {"tipo":"fundacao","elemento":"sapata","pilares":[{"no":{{foot}},"ap":0.3,"bp":0.2}],"a":0.5,"b":0.5,"altura":0.3,"fck":25,"solo":50}]
            """);
        var path = Save(s);
        try
        {
            var r = DesignTools.Fixes(path: path);
            TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", r.Grupos));
            var group = Assert.Single(r.Grupos, g => g.Secao == "W 150 x 13,0");
            Assert.Equal(beams, group.Barras.Order());
            Assert.NotNull(group.TrocarPara);
            Assert.Contains($"\"barras\":[{string.Join(",", group.Barras)}]", r.Proposta);
            Assert.Contains("reacao_analisar_proposta", r.Aviso);
            // A proposta entra pelo mesmo caminho do cartão, uma operação por grupo.
            Assert.Equal(r.Grupos.Count(g => g.Proposta is not null), ProposalTools.Read(r.Proposta!).Length);
            // A sapata pequena demais vem como fundação, com a busca da janela de Fundações para os nós dela.
            var footing = Assert.Single(r.Grupos, g => g.Elemento == "fundação");
            Assert.Equal("sapata isolada", footing.Secao);
            Assert.Contains($"\"tipo\":\"dimensionar_sapatas\",\"solo\":50,\"fck\":25,\"nos\":[{foot}]", footing.Proposta);
            Assert.Equal(0, r.GruposFora);
            Assert.All(group.Posicoes, p => Assert.Matches(@"^\d+: \(.+\) → \(.+\)$", p));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
