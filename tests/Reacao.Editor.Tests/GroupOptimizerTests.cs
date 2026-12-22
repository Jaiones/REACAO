using System.Diagnostics;
using System.Runtime.CompilerServices;
using Reacao.Codes.Design;
using Reacao.Core.IO;
using Reacao.Editor.Catalog;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Xunit;

namespace Reacao.Editor.Tests;

/// <summary>
/// Troca pelo mais leve por grupo no modelo inteiro: cada grupo fica com o perfil mais leve da família que atende a
/// todas as barras com os esforços recalculados, a proposta traz a massa antes e depois e entra num passo de desfazer.
/// </summary>
public sealed class GroupOptimizerTests(ITestOutputHelper output)
{
    private static string Example(string name, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Reacao.App", "Examples", name));

    // O galpão com mezanino (77 barras) leva cerca de 50 s, a maior parte na família das cantoneiras: medido fora da
    // suíte; aqui fica o galpão 20 × 18.
    [Theory]
    [InlineData("galpao-20x18.reacao")]
    public void Exemplo_fica_mais_leve_e_cada_grupo_atende_com_os_esforcos_finais(string file)
    {
        var doc = ModelBridge.FromModel(ModelFile.Load(Example(file)));
        var groups = GroupOptimizer.ByRole(doc);
        var watch = Stopwatch.StartNew();
        var r = GroupOptimizer.Run(doc, groups, cancellationToken: TestContext.Current.CancellationToken);
        watch.Stop();
        foreach (var g in r.Groups)
            output.WriteLine($"{g.Name}: {g.Before} -> {g.After}, {g.MassBefore:0} -> {g.MassAfter:0} kg, {g.Utilization:P0} {(g.Ok ? "" : "NÃO ATENDE")}");
        output.WriteLine($"{file}: {r.MassBefore:0} -> {r.MassAfter:0} kg, {r.Analyses} cálculos, convergiu {r.Converged}, {watch.Elapsed.TotalSeconds:0.0} s; fora: {string.Join(", ", r.Skipped)}");

        Assert.NotEmpty(r.Groups);
        Assert.True(r.Converged);

        // Conferência independente: aplicar a proposta, calcular de novo e verificar todas as barras dos grupos.
        var h = new DocumentHistory(doc);
        Assert.True(h.Execute(r.Edit));
        var after = h.Current;
        var forces = GroupOptimizer.Analyze(after)!;
        var model = ModelBridge.ToModel(after);
        var ids = r.Groups.Where(g => g.Ok).SelectMany(g => g.Members).ToList();
        Assert.All(GroupOptimizer.Steel(model).Check(model, forces, ids, TestContext.Current.CancellationToken), x => Assert.Equal(CheckStatus.Ok, x.Status));
        foreach (var g in r.Groups.Where(g => g.Ok))
            Assert.All(g.Members, id => Assert.Equal(g.After, after.Members[id].Section.Name));
        foreach (var g in r.Groups.Where(g => !g.Ok))
            Assert.All(g.Members, id => Assert.Equal(doc.Members[id].Section, after.Members[id].Section));
        Assert.Equal(r.MassAfter, Catalogs.Quantities.Quantities.Of(r.Groups.SelectMany(g => g.Members).Select(id => after.Members[id])).Sum(l => l.Mass), 6);
        Assert.Contains(r.Groups, g => g.Ok && g.MassAfter < g.MassBefore);

        // Um passo só de desfazer.
        Assert.True(h.Undo());
        Assert.Same(doc, h.Current);

        // Aceitar só alguns grupos: os outros ficam como estavam.
        var first = r.Groups.First(g => g.Before != g.After);
        Assert.True(h.Execute(GroupOptimizer.Accept([first])));
        Assert.All(first.Members, id => Assert.Equal(first.After, h.Current.Members[id].Section.Name));
        Assert.All(r.Groups.Where(g => g != first).SelectMany(g => g.Members), id => Assert.Equal(doc.Members[id].Section, h.Current.Members[id].Section));
    }
}

