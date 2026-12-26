using ModelContextProtocol;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Reacao.Editor.Editing;
using Reacao.Mcp.Tools;
using Xunit;
using static Reacao.Mcp.Tests.EndToEndTests;

namespace Reacao.Mcp.Tests;

/// <summary>
/// Do IFC de arquitetura à estrutura por conversa (pedido do coordenador, 26/12): a planta vira proposta de pilares, vigas e
/// lajes pela mesma rotina do botão da tela (PR #1222), o usuário aprova, e a conversa segue com cargas, combinações,
/// verificação e memorial. Amostra de dois pavimentos dos testes de Interop (paredes de 20 cm, sala 4 m com porta).
/// Geometria pura: os pontos saem do IFC, e nada é dimensionado pela proposta.
/// </summary>
public sealed class IfcConversationTests
{
    [Fact]
    public void Arquitetura_vira_estrutura_aprovada_verificada_e_no_memorial()
    {
        var dir = Directory.CreateTempSubdirectory("conversa-ifc-").FullName;
        try
        {
            var ifc = Path.Combine(dir, "arquitetura.ifc");
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Amostras", "arquitetura-2-pavimentos.ifc"), ifc);
            var s = new DocumentSession();
            Assert.True(s.History.Execute(UnderlayEdits.Add(new ModelUnderlay(ifc, 1, [0, 0], [0, 0, 0]))));

            // "Lance a estrutura pela arquitetura": sem material, o servidor manda perguntar
            var ask = Assert.Throws<McpException>(() => UnderlayTools.IfcStructure(s.Document, null, null, null, null, null, "engaste"));
            Assert.Contains("pergunte ao usuário", ask.Message, StringComparison.Ordinal);
            var floor = Assert.Throws<McpException>(() => UnderlayTools.IfcStructure(s.Document, null, "concreto", ["Cobertura"], null, null, "engaste"));
            Assert.Contains("Térreo", floor.Message, StringComparison.Ordinal);

            // "Concreto": a proposta fica pendente até a aprovação
            var (ops, layout, choice, items, _, preSized) = UnderlayTools.IfcStructure(s.Document, null, "concreto", null, null, null, "engaste");
            var before = s.History.Current;
            var p = Proposal.Create(s.Document, "conversa", "estrutura de concreto pela arquitetura", ops);
            Assert.Same(before, s.History.Current);
            Assert.All(p.Changes, c => Assert.NotEmpty(c));
            Assert.Equal(layout.Columns.Count, ops.Count(o => o is AddMemberOp { Funcao: "pilar" }));
            Assert.Equal("Ret 20x40", choice.Column);
            // Como o botão da tela: concreto sem seção dada sai pré-dimensionado, cada item com pavimento e tipo.
            Assert.True(preSized);
            Assert.Equal(ops.Count, items.Count);
            Assert.Contains(items, i => i.Kind == "pilar" && i.Storey == "Térreo");
            Assert.True(p.Apply(s.History, [.. Enumerable.Range(0, ops.Count)]));
            Assert.NotEmpty(s.Document.Supports);

            var plates = string.Join(",", s.Document.Plates.Keys);
            var beams = string.Join(",", s.Document.Members.Values.Where(m => m.Start.Z == m.End.Z).Select(m => m.Id));
            Approve(s, $$"""
                [{"tipo":"acrescentar_caso","nome":"Gp","natureza":"permanente","pesoProprio":true},{"tipo":"acrescentar_caso","nome":"Qu","natureza":"sobrecarga"},
                 {"tipo":"acrescentar_carga_barra","caso":"Gp","barras":[{{beams}}],"valor":-5}
                 {{(plates.Length > 0 ? $$""",{"tipo":"carga_laje","caso":"Gp","lajes":[{{plates}}],"valor":-1},{"tipo":"carga_laje","caso":"Qu","lajes":[{{plates}}],"valor":-1.5}""" : "")}},
                 {"tipo":"gerar_combinacoes"}]
                """);

            var path = Save(s);
            try
            {
                var checks = DesignTools.Checks(path, limite: 1000);
                Assert.Null(checks.Aviso);
                Assert.NotEmpty(checks.Barras);
                var memorial = ExportTools.Export("memorial", dir, "arquitetura", path: path, nivel: "resumo");
                Assert.True(new FileInfo(memorial.Gravados.Single()).Length > 1000);
                TestContext.Current.TestOutputHelper?.WriteLine($"{layout.Columns.Count} pilares, {layout.Beams.Count} vigas, {layout.Slabs.Count} lajes; avisos: {string.Join(" | ", layout.Warnings)}");
            }
            finally
            {
                File.Delete(path);
            }
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
