using System.Text.Json;
using Reacao.Editor.Assistant;
using Reacao.Mcp.Tools;
using Xunit;

namespace Reacao.Mcp.Tests;

/// <summary>
/// "Falhar bem" (pedido do coordenador, 26/12), medido nos pedidos das cinco baterias: cada recusa diz o que não deu
/// (a operação ou o campo), não muda nada pela metade (o modelo fica como estava) e aponta a tela do Reação onde o
/// usuário faz aquilo à mão. Os números estão em docs/assistente-baterias.md.
/// </summary>
public sealed class FailureQualityTests
{
    [Fact]
    public void Recusas_das_baterias_dizem_o_que_nao_deu_nao_mudam_nada_e_apontam_a_tela()
    {
        var cases = EngineerRequestsTests.Cases().Concat(EngineerRequestsNewTests.Cases()).Concat(EngineerRequestsThirdTests.Cases())
            .Concat(EngineerRequestsFourthTests.Cases()).Concat(EngineerRequestsFifthTests.Cases()).Concat(EngineerRequestsSixthTests.Cases()).Concat(EngineerRequestsSeventhTests.Cases()).ToList();
        var refusals = new List<(string Request, string Text)>();
        var times = new List<double>();
        foreach (var (request, session, json) in cases)
        {
            var before = session.History.Current;
            var w = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                Proposal.Create(session.Document, "teste", request, ProposalTools.Read(json));
            }
            catch (Exception e) when (e is ProposalException or JsonException)
            {
                refusals.Add((request, e.Message));
            }

            times.Add(w.Elapsed.TotalMilliseconds);

            Assert.Same(before, session.History.Current); // nada pela metade: recusar ou propor não toca no modelo
        }

        bool Says(string t) => t.Contains("Operação ", StringComparison.Ordinal) || t.Contains("(em $", StringComparison.Ordinal)
            || t.Contains("Falta ", StringComparison.Ordinal) || t.Contains("Campo ", StringComparison.Ordinal) || t.Contains("campo \"tipo\"", StringComparison.Ordinal);
        bool Unchanged(string t) => t.Contains("Nada mudou no modelo", StringComparison.Ordinal);
        // sem "tipo" não há operação, e portanto nem tela a apontar
        bool Screen(string t) => t.Contains("na tela: ", StringComparison.Ordinal) || t.Contains("campo \"tipo\"", StringComparison.Ordinal);
        bool Good(string t) => Says(t) && Unchanged(t) && Screen(t);
        var says = refusals.Count(r => Says(r.Text));
        var unchanged = refusals.Count(r => Unchanged(r.Text));
        var screen = refusals.Count(r => Screen(r.Text));
        var report = $"{cases.Count} pedidos, {refusals.Count} recusas; dizem o que não deu: {says}; dizem que nada mudou: {unchanged}; apontam a tela: {screen}";
        times.Sort();
        TestContext.Current.TestOutputHelper?.WriteLine(report + $"; tempo por pedido: mediana {times[times.Count / 2]:0.0} ms, máximo {times[^1]:0} ms");
        var bad = refusals.Where(r => !Good(r.Text)).Select(r => $"- {r.Request}: {r.Text}").ToList();
        Assert.True(bad.Count == 0, report + "\n" + string.Join("\n", bad));
    }
}
