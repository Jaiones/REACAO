using System.Globalization;
using System.Text;
using Reacao.Codes.Memorial;
using Reacao.Core.IO;
using Reacao.Editor.Document;
using Reacao.Editor.Reports;
using Reacao.Editor.Results;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Vigia de resultado: calcula cada .reacao de uma pasta e guarda ao lado o aproveitamento de cada peça; na segunda vez compara, e acusa a
/// peça que muda de situação ("atende", "não atende"…) e o número que muda mais de 5 %. Quem roda é <c>scripts/resultados.sh</c>, que
/// calcula a pasta com o programa de antes e com o de agora: no CI de cada PR, e à mão com modelos de fora do repositório.
/// </summary>
public sealed class UtilizationWatchTests
{
    private const double Relative = 0.05;

    // Abaixo disto 5 % é arredondamento.
    private const double Absolute = 0.02;

    private const string Status = "situação";

    [Fact(Explicit = true)]
    public void Models_in_the_folder_keep_their_utilizations()
    {
        var folder = Environment.GetEnvironmentVariable("REACAO_MODELOS");
        Assert.True(Directory.Exists(folder), "Ponha em REACAO_MODELOS a pasta com os arquivos .reacao.");
        var files = Directory.GetFiles(folder!, "*.reacao").Order().ToList();
        Assert.NotEmpty(files);
        var reports = files.Select(f =>
        {
            try
            {
                return Report(Path.GetFileName(f), File.ReadAllText(f), Path.ChangeExtension(f, ".csv"));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                return $"{Path.GetFileName(f)}: {e.Message}"; // um arquivo com problema não esconde o resultado dos outros
            }
        }).OfType<string>().ToList();
        Assert.True(reports.Count == 0, string.Join("\n\n", reports));
    }

    [Fact]
    public void Status_changes_and_five_percent_are_reported_and_rounding_is_not()
    {
        var before = Parse("Barra 1|FLEXAO;0.980\nBarra 1|situação;atende\nBarra 2|FLEXAO;0.500\nBarra 3|FLEXAO;0.500\nBarra 4|CORTANTE;0.300\nBarra 5|CORTANTE;0.010");
        var after = Parse("Barra 1|FLEXAO;1.010\nBarra 1|situação;não atende\nBarra 2|FLEXAO;0.520\nBarra 3|FLEXAO;0.530\nBarra 5|CORTANTE;0.015");
        // A 1 muda 3 %, mas passa de 1 e deixa de atender; a 4 some; a 2 (4 %) e a 5 (arredondamento) não contam.
        Assert.Equal(["Barra 1|FLEXAO", "Barra 1|situação", "Barra 3|FLEXAO", "Barra 4|CORTANTE"], Changed(before, after).Order(StringComparer.Ordinal));
    }

    /// <summary>O que mudou contra <paramref name="path"/>, ou nulo; sem o arquivo, grava.</summary>
    private static string? Report(string name, string json, string path)
    {
        var now = Utilizations(json);
        Assert.NotEmpty(now);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, string.Concat(now.Select(p => $"{p.Key};{p.Value}\n")));
            return null;
        }

        var old = Parse(File.ReadAllText(path));
        var changed = Changed(old, now);
        return changed.Count == 0 ? null : Describe(name, old, now, changed);
    }

    private static HashSet<string> Changed(Dictionary<string, string> old, Dictionary<string, string> now) =>
        [.. old.Keys.Union(now.Keys).Where(k => Differs(old.GetValueOrDefault(k), now.GetValueOrDefault(k)))];

    private static bool Differs(string? a, string? b)
    {
        if (a == b)
            return false;
        if (!Number(a ?? "0", out var x) || !Number(b ?? "0", out var y))
            return true;
        var change = Math.Abs(x - y);
        return change > Absolute && change > Relative * Math.Max(Math.Abs(x), Math.Abs(y)) || x <= 1 != y <= 1;
    }

    private static bool Number(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    private static string Describe(string name, Dictionary<string, string> old, Dictionary<string, string> now, HashSet<string> changed)
    {
        string Line(string k) => $"  {k.Replace("|", ", ", StringComparison.Ordinal)}: {old.GetValueOrDefault(k, "não havia")} para {now.GetValueOrDefault(k, "sumiu")}";
        var text = new StringBuilder($"{name}: {changed.Count} de {now.Count} números mudaram.\n");
        // Por verificação, da que mudou em mais peças para a que mudou em menos, com as três maiores mudanças de cada.
        foreach (var g in changed.GroupBy(k => k[(k.LastIndexOf('|') + 1)..]).OrderByDescending(g => g.Key == Status).ThenByDescending(g => g.Count()))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{g.Key} ({g.Count()}):");
            foreach (var k in g.OrderByDescending(k => now.GetValueOrDefault(k) == "não atende").ThenByDescending(Size).ThenBy(k => k, StringComparer.Ordinal).Take(g.Key == Status ? 30 : 3))
                text.AppendLine(Line(k));
        }

        return text.ToString().TrimEnd();

        double Size(string k) => Number(old.GetValueOrDefault(k, "0"), out var a) && Number(now.GetValueOrDefault(k, "0"), out var b) ? Math.Abs(a - b) : 0;
    }

    private static Dictionary<string, string> Parse(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToDictionary(l => l[..l.LastIndexOf(';')], l => l[(l.LastIndexOf(';') + 1)..]);

    /// <summary>"grupo|peça|verificação" e o aproveitamento (o maior, se a verificação sai mais de uma vez), e a situação da peça.</summary>
    private static Dictionary<string, string> Utilizations(string json)
    {
        var document = ModelBridge.FromModel(ModelFile.FromJson(json));
        using var profiles = Reacao.Editor.Catalog.ProfileScope.For(document);
        var set = AnalysisRunner.Run(document, 1, TestContext.Current.CancellationToken, null, document.Analysis.PDelta.Enabled);
        Assert.True(set.HasResults, string.Join("\n", set.Messages.Select(m => m.Text)));
        var model = ModelBridge.ToModel(document);
        var all = new Dictionary<string, string>();

        // O nome sem o parêntese: a seção e o vão não fazem parte de quem a peça é.
        foreach (var e in ProjectMemorial.Build(model, set, ApostilaLevel.Summary).Elements.GroupBy(e => $"{e.Group}|{e.Name.Split(" (")[0]}").SelectMany(g => g.Select((e, i) => (Key: i == 0 ? g.Key : $"{g.Key} {i + 1}", Element: e))))
        {
            foreach (var c in e.Element.Checks.GroupBy(c => c.Id))
                Add(e.Key, c.Key, c.Max(x => x.Utilization));
            all[$"{e.Key}|{Status}"] = ChecksCsv.Situation(e.Element);
        }

        foreach (var s in SlabChecks.Flexure(model, set))
        {
            var key = $"Lajes|{s.Plate}";
            Add(key, "As baixo x (cm²/m)", s.AsBottomX * 1e4);
            Add(key, "As baixo y (cm²/m)", s.AsBottomY * 1e4);
            Add(key, "As cima x (cm²/m)", s.AsTopX * 1e4);
            Add(key, "As cima y (cm²/m)", s.AsTopY * 1e4);
            Add(key, "malha gravada", s.MeshUtilization);
            Add(key, "cortante", s.ShearUtilization);
            all[$"{key}|{Status}"] = Word(s.MeshOk, s.Error);
        }

        foreach (var s in SlabChecks.Ribbed(model, set))
        {
            var key = $"Lajes|{s.Plate} nervurada";
            Add(key, "As baixo (cm²)", s.AsPositive * 1e4);
            Add(key, "As cima (cm²)", s.AsNegative * 1e4);
            Add(key, "cortante", s.ShearUtilization);
            if (s.Service is { Error: null } v)
                Service(key, v);
            all[$"{key}|{Status}"] = Word(s.Ok, s.Error);
        }

        foreach (var s in SlabChecks.Serviceability(model, set))
        {
            var key = $"Lajes|{s.Plate} em serviço";
            if (s.Error is null)
                Service(key, s);
            all[$"{key}|{Status}"] = Word(s.Ok, s.Error);
        }

        foreach (var p in SlabChecks.PunchingChecks(model, set))
        {
            Add($"Punção|pilar {p.Column}", "aproveitamento", p.Utilization);
            all[$"Punção|pilar {p.Column}|{Status}"] = Word(p.Ok, p.Error);
        }

        return all;

        void Service(string key, SlabServiceRow s)
        {
            Add(key, "flecha", s.Deflection / s.DeflectionLimit);
            Add(key, "fissura", s.Wk / s.WkLimit);
        }

        void Add(string key, string check, double value) => all[$"{key}|{check}"] = value.ToString("0.000", CultureInfo.InvariantCulture);

        static string Word(bool ok, string? error) => error is not null ? "não verificado" : ok ? "atende" : "não atende";
    }
}
