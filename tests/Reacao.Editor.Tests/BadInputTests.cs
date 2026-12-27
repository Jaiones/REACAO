using Xunit;
using System.Text.Json.Nodes;
using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.Editor.Tests;

/// <summary>
/// Entradas ruins: cada valor de um modelo pequeno trocado, um de cada vez, por zero, negativo, enorme, vazio, ausente ou
/// repetido. O programa tem de recusar com uma mensagem ou calcular com números finitos; nunca cair nem devolver NaN.
/// </summary>
/// <remarks>REACAO_SEMENTES aumenta a parte sorteada das trocas (o CI usa o padrão).</remarks>
public class BadInputTests
{
    private static readonly int Count = int.TryParse(Environment.GetEnvironmentVariable("REACAO_SEMENTES"), out var n) ? n : 250;

    private static StructuralModel Model()
    {
        var model = new StructuralModel();
        var steel = new Material("ASTM A572 Gr. 50", 2e8, 77, 7.7e7, 1.2e-5) { Kind = MaterialKind.Steel };
        var concrete = new Material("C30", 2.7e7, 25, 1.1e7, 1e-5);
        var beam = new Section("Viga", 5e-3, 5e-5, 5e-6, 1e-7);
        var column = new Section("Pilar", 8e-3, 8e-5, 2e-5, 2e-7);
        Node[] low = [.. new[] { (0, 0), (5, 0), (5, 4), (0, 4) }.Select((p, i) => model.AddNode(i + 1, p.Item1, p.Item2, 0))];
        Node[] top = [.. new[] { (0, 0), (5, 0), (5, 4), (0, 4) }.Select((p, i) => model.AddNode(i + 5, p.Item1, p.Item2, 3))];
        for (var i = 0; i < 4; i++)
        {
            model.AddMember(new Member(i + 1, low[i], top[i], column, steel));
            model.AddMember(new Member(i + 5, top[i], top[(i + 1) % 4], beam, steel) { OffsetAtStart = new(0, 0, 0.1), ConnectionAtEnd = i == 0 ? EndConnection.Pinned : EndConnection.Rigid });
            model.AddSupport(i == 3 ? new Support(low[i], new bool[6], [1e5, 1e5, 1e5, 1e4, 1e4, 1e4]) : Support.Fixed(low[i]));
        }

        model.SetPlate(new Plate(1, [new(0, 0, 3), new(5, 0, 3), new(5, 4, 3), new(0, 4, 3)], 0.12, concrete, 1.5));
        model.SetLoadPanel(new LoadPanel(1, [new(0, 0, 0), new(5, 0, 0), new(5, 0, 3), new(0, 0, 3)]));
        var g = model.AddLoadCase(new LoadCase("G", true) { Nature = LoadNature.Permanent });
        var q = model.AddLoadCase(new LoadCase("Q") { Nature = LoadNature.Variable });
        g.Add(new MemberUniformLoad(model.GetMember(5), LoadDirection.GlobalZ, -3));
        q.Add(new MemberDistributedLoad(model.GetMember(6), LoadDirection.GlobalZ, -3, -5, 0.5, 3));
        q.Add(new MemberPointLoad(model.GetMember(7), LoadDirection.GlobalZ, -8, 2));
        q.Add(new MemberTemperatureLoad(model.GetMember(8), 15, 5, 0));
        q.Add(new NodalLoad(top[0], 4, 0, -10, 0, 1, 0));
        q.Add(new SupportDisplacement(low[1], 0, 0, -0.005, 0, 0, 0));
        q.Add(new PlatePressure(1, -2));
        q.Add(new PanelLoad(1, 0.8, LoadDirection.GlobalY));
        model.AddCombination(new LoadCombination("ELU", [new(g, 1.35), new(q, 1.5)]));
        return model;
    }

    [Fact]
    public void Valor_ruim_e_recusado_ou_calculado_nunca_derruba() =>
        Check(ModelFile.ToJson(Model()), 2 * Count);

    [Fact]
    public void Valor_ruim_no_galpao_e_recusado_ou_calculado_nunca_derruba() =>
        Check(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Reacao.App", "Examples", "galpao-20x18.reacao")), Count);

    private static void Check(string text, int count)
    {
        Assert.Null(Try(text)); // o modelo de partida calcula
        var swaps = new List<(string Path, string Label, string Json)>();
        var root = JsonNode.Parse(text)!;
        var paths = new List<string[]>();
        Walk(root, [], paths);
        var random = new Random(7);
        var all = paths.SelectMany(p => Values(At(root, p)).Select(v => (Path: p, v.Label, v.Value))).ToList();
        var chosen = all.Count <= count ? all : all.OrderBy(_ => random.Next()).Take(count).ToList();
        var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
        var late = new System.Collections.Concurrent.ConcurrentBag<(string Name, Task<string?> Run)>();
        // Sem o limite, a espera bloqueia o pool, que abre dezenas de cálculos de uma vez: em máquina carregada, todos passam dos 60 s.
        Parallel.ForEach(chosen, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, c =>
        {
            var copy = JsonNode.Parse(text)!;
            var parent = At(copy, c.Path[..^1])!;
            var key = c.Path[^1];
            if (parent is JsonArray array)
            {
                if (c.Label == "ausente") array.RemoveAt(int.Parse(key));
                else if (c.Label == "repetido") array.Add(array[int.Parse(key)]!.DeepClone());
                else array[int.Parse(key)] = c.Value?.DeepClone();
            }
            else if (c.Label == "ausente") parent.AsObject().Remove(key);
            else if (c.Label == "repetido") return;
            else parent[key] = c.Value?.DeepClone();
            // Valor que faz o cálculo não acabar também é defeito: a tarefa fica para trás e o teste acusa.
            var run = Task.Factory.StartNew(() => Try(copy.ToJsonString()), TaskCreationOptions.LongRunning);
            if (!run.Wait(TimeSpan.FromSeconds(60)))
                late.Add(($"{string.Join('/', c.Path)} {c.Label}", run));
            else if (run.Result is { } error)
                failures.Add($"{string.Join('/', c.Path)} {c.Label}: {error}");
        });
        // Caso pesado em máquina carregada (6 s sozinho) passa dos 60 s: ganha outros 60 s com os demais já encerrados. O que não acaba nunca segue acusado.
        foreach (var (name, run) in late)
        {
            if ((run.Wait(TimeSpan.FromSeconds(60)) ? run.Result : "não terminou em 120 s") is { } error)
                failures.Add($"{name}: {error}");
        }
        Assert.True(failures.IsEmpty, $"{failures.Count} de {chosen.Count} trocas:\n" + string.Join("\n", failures.Order().Take(80)));
    }

    /// <summary>Abre, confere e calcula como a tela faz; nulo quando recusa com mensagem ou dá números finitos.</summary>
    private static string? Try(string json)
    {
        try
        {
            ModelDocument document;
            try
            {
                document = ModelBridge.FromModel(ModelFile.FromJson(json));
            }
            catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or ArgumentException)
            {
                return e.Message.Length == 0 ? "recusou sem mensagem" : null; // o que MainWindowViewModel.OpenProjectAsync mostra
            }

            AnalysisRunner.Verify(document);
            var set = AnalysisRunner.Run(document, 1);
            foreach (var s in set.States)
                foreach (var node in set.Model!.Nodes)
                {
                    if (s.State?.Displacement(node.Id) is { } d && !double.IsFinite(d.Ux + d.Uy + d.Uz + d.Rx + d.Ry + d.Rz))
                        return $"deslocamento não finito em {s.Name}, nó {node.Id}, sem erro";
                }

            return null;
        }
        catch (Exception e)
        {
            return $"{e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("Reacao."))?.Trim()}";
        }
    }

    private static void Walk(JsonNode? node, string[] path, List<string[]> paths)
    {
        if (path.Length > 0)
            paths.Add(path);
        if (node is JsonObject o)
            foreach (var (key, value) in o)
                Walk(value, [.. path, key], paths);
        else if (node is JsonArray a)
            for (var i = 0; i < a.Count; i++)
                Walk(a[i], [.. path, i.ToString()], paths);
    }

    private static JsonNode? At(JsonNode? node, string[] path) =>
        path.Aggregate(node, (n, key) => n is JsonArray a ? a[int.Parse(key)] : n![key]);

    private static IEnumerable<(string Label, JsonNode? Value)> Values(JsonNode? node)
    {
        yield return ("ausente", null);
        yield return ("nulo", null);
        switch (node)
        {
            case JsonValue v when v.TryGetValue<double>(out var x):
                yield return ("zero", 0);
                yield return ("negativo", x == 0 ? -1 : -x);
                yield return ("enorme", 1e30);
                yield return ("minúsculo", 1e-30);
                yield return ("mil vezes", 1000 * x); // milímetro digitado como metro
                break;
            case JsonValue v when v.TryGetValue<string>(out _):
                yield return ("vazio", "");
                yield return ("outro texto", "não existe");
                break;
            case JsonArray:
                yield return ("lista vazia", new JsonArray());
                break;
        }

        if (node is JsonObject)
            yield return ("repetido", null);
    }
}
