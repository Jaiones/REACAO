using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Assistant;
using Reacao.Editor.Session;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Formato 8 (ADR 0092, decisão 2; issue #90): o registro do assistente no arquivo, só com as propostas aplicadas e
/// as linhas aprovadas. A entrada entra no mesmo passo do desfazer que aplica a proposta.
/// </summary>
public sealed class AssistantLogFileTests
{
    private static string Example([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao"));

    private static (DocumentSession Session, Proposal Proposal) Proposed()
    {
        var s = new DocumentSession();
        s.Open(Example());
        var p = Proposal.Create(s.Document, "Claude", "trocar a seção e pôr uma carga", [
            new SetSectionOp([s.Document.Members.Keys.First()], "W 150 x 13,0"),
            new AddNodalLoadOp("G — permanente", [s.Document.Nodes.Keys.First()], 0, 0, -5),
        ]);
        return (s, p);
    }

    private static T WithFile<T>(Func<string, T> body)
    {
        var path = Path.Combine(Path.GetTempPath(), $"reacao-assistente-{Guid.NewGuid():N}.reacao");
        try
        {
            return body(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Formato_8_vai_e_volta_com_os_nomes_da_ADR()
    {
        var model = ModelFile.FromJson(File.ReadAllText(Example()));
        var date = new DateTime(2026, 12, 5, 13, 20, 0, DateTimeKind.Utc);
        model.AddAssistantEntry(new AssistantEntry(date, "Claude", "abc123", "pôr carga", [new("nó 1", "—", "F = (0; 0; -5) kN")]));
        Assert.Throws<ArgumentException>(() => model.AddAssistantEntry(new AssistantEntry(DateTime.Now, "Claude", "x", "", [new("a", "b", "c")])));

        var json = ModelFile.ToJson(model);
        Assert.Contains($"\"format\": {ModelFile.FormatVersion}", json);
        foreach (var key in new[] { "assistente", "data", "cliente", "proposta", "justificativa", "alteracoes", "alvo", "antes", "depois" })
            Assert.Contains($"\"{key}\"", json);
        Assert.Contains("2026-12-05T13:20:00Z", json);

        var copy = ModelFile.FromJson(json, out var none);
        Assert.Null(none);
        Assert.Equal(json, ModelFile.ToJson(copy));
        var entry = Assert.Single(copy.AssistantLog);
        Assert.Equal(DateTimeKind.Utc, entry.Date.Kind);
        Assert.Equal(date, entry.Date);
        Assert.Equal("nó 1", entry.Changes[0].Target);
    }

    [Fact]
    public void Formato_7_migra_com_registro_vazio_e_sem_a_chave()
    {
        var root = JsonNode.Parse(File.ReadAllText(Example()))!.AsObject();
        root["format"] = 7;
        var model = ModelFile.FromJson(root.ToJsonString(), out var migration);
        Assert.Equal((7, ModelFile.FormatVersion), (migration!.FromVersion, migration.ToVersion));
        Assert.Empty(model.AssistantLog);
        Assert.DoesNotContain("\"assistente\"", ModelFile.ToJson(model));
    }

    [Fact]
    public void Proposta_aplicada_em_parte_grava_so_as_linhas_aprovadas()
    {
        var (s, p) = Proposed();
        var before = DateTime.UtcNow;
        Assert.True(p.Apply(s.History, [1]));
        Assert.Equal(ProposalStatus.AplicadaEmParte, p.Status);

        var saved = WithFile(path =>
        {
            s.Save(path);
            return ModelFile.Load(path);
        });
        var entry = Assert.Single(saved.AssistantLog);
        Assert.Equal(("Claude", p.Id, "trocar a seção e pôr uma carga"), (entry.Client, entry.Proposal, entry.Justification));
        Assert.Equal(p.Changes[1].Select(c => (c.Alvo, c.Antes, c.Depois)), entry.Changes.Select(c => (c.Target, c.Before, c.After)));
        Assert.DoesNotContain(entry.Changes, c => c.Target.Contains("seção", StringComparison.Ordinal));
        Assert.InRange(entry.Date, before.AddSeconds(-1), DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public void Desfazer_antes_de_salvar_nao_grava_nada()
    {
        var (s, p) = Proposed();
        var original = File.ReadAllText(Example());
        Assert.True(p.Apply(s.History, [0, 1]));
        Assert.Single(s.Document.AssistantLog);
        Assert.True(s.History.Undo());
        Assert.Empty(s.Document.AssistantLog);

        var json = WithFile(path =>
        {
            s.Save(path);
            return File.ReadAllText(path);
        });
        Assert.DoesNotContain("\"assistente\"", json);
        Assert.Equal(original, json);

        // Refazer traz a entrada de volta, com a mesma data.
        Assert.True(s.History.Redo());
        Assert.Single(s.Document.AssistantLog);
    }
}
