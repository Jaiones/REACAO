using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Reacao.App.ViewModels;
using Xunit;

namespace Reacao.App.Tests;

/// <summary>
/// Vigia de desempenho: o caminho do usuário em cinco modelos, com teto de tempo e de memória alocada por passo. Roda à
/// parte (.github/workflows/desempenho.yml), e à mão, em Release e sem outro programa pesado aberto, com
/// <c>DOTNET_gcServer=1 dotnet test tests/Reacao.App.Tests -c Release --filter PerformanceWatch -- xUnit.Explicit=on</c>.
/// O tempo varia com a máquina: o teto é 3 vezes o medido em 25/12/2026 (4 núcleos, 16 GB), com no mínimo 5 s. A memória
/// alocada quase não varia: 1,5 vez. Passo que ficou mais rápido de propósito: baixe a medida dele aqui.
/// Medidas de novo em 01/01/2027: o galpão gerado passou a calcular em 2ª ordem (26/12), e a verificação do concreto passou a achar o lugar
/// de cada barra nos nós e a conferir ancoragem, torção e emendas com as barras de verdade (27 a 31/12).
/// </summary>
public sealed class PerformanceWatchTests : IDisposable
{
    private readonly Shell _s = new();
    private readonly List<string> _table = [];
    private readonly List<string> _exceeded = [];

    public void Dispose() => _s.Dispose();

    private MainWindowViewModel Vm => _s.Vm;

    [Fact(Explicit = true)]
    public async Task Full_example()
    {
        await Step("abrir", 0.5, 0.01, () => Vm.OpenExampleAsync(MainWindowViewModel.FullExample));
        await Step("calcular", 3.7, 2.4, () => Vm.RunAnalysisAsync());
        await Step("verificar", 1.7, 1.6, () => Vm.OpenMemberChecksAsync());
        await Step("gerar ligações", 3.7, 1.5, GenerateConnections);
        await Step("calcular com as ligações", 1.1, 2.3, () => Vm.RunAnalysisAsync());
        await Step("memorial", 7.5, 7.6, Memorial);
        await Step("P-Delta", 2.7, 7.8, () => Vm.RunAnalysisAsync(secondOrder: true));
        await Close();
    }

    [Fact(Explicit = true)]
    public async Task Concrete_building()
    {
        await Step("abrir", 0.6, 0.02, () => Open("predio-concreto-8-pavimentos"));
        await Step("calcular", 8.1, 6.3, () => Vm.RunAnalysisAsync());
        await Step("verificar", 30, 29, () => Vm.OpenConcreteChecksAsync());
        await Step("memorial", 7.3, 8.7, Memorial);
        await Step("P-Delta", 20, 17, () => Vm.RunAnalysisAsync(secondOrder: true));
        await Close();
    }

    /// <summary>O mesmo prédio com malha de laje de 1 m: a malha fina junto aos pilares (#1228) não pode comer o ganho da malha grossa.</summary>
    [Fact(Explicit = true)]
    public async Task Concrete_building_with_coarse_slab_mesh()
    {
        await Open("predio-concreto-8-pavimentos");
        Vm.Session.History.Execute(Reacao.Editor.Editing.PlateEdits.SetPlates([.. Vm.Session.Document.Plates.Keys], meshSize: 1));
        await Step("calcular", 5, 3.9, () => Vm.RunAnalysisAsync());
        await Step("verificar", 20, 27, () => Vm.OpenConcreteChecksAsync());
        await Step("P-Delta", 12, 12, () => Vm.RunAnalysisAsync(secondOrder: true));
        await Close();
    }

    [Fact(Explicit = true)]
    public async Task Steel_building()
    {
        await Step("abrir", 0.1, 0.01, () => Open("predio-aco-5-pavimentos"));
        await Step("calcular", 46, 49, () => Vm.RunAnalysisAsync());
        await Step("verificar", 2.3, 1.9, () => Vm.OpenMemberChecksAsync());
        await Step("gerar ligações", 14, 28, GenerateConnections);
        await Step("calcular com as ligações", 46, 49, () => Vm.RunAnalysisAsync());
        await Step("memorial", 45, 59, Memorial);
        await Close();
    }

    /// <summary>Galpão 20 × 30 m do gerador ao PDF, só pela tela.</summary>
    [Fact(Explicit = true)]
    public async Task Shed_from_generator_to_pdf()
    {
        Vm.Registry.Run("file.new");
        Vm.Registry.Run("model.generators");
        var g = Vm.Generators!;
        g.Kind = g.Kinds.Single(k => k.Key == "shed");
        g.ShedSagRodsText = "1";
        g.ShedGirtsText = "3";
        g.ShedGableEnds = true;
        Assert.True(g.Generate(), g.Message);
        Vm.Registry.Run("loads.wind");
        Vm.Wind!.V0 = "30";
        Vm.Wind.GenerateCommand.Execute(null);
        await Step("calcular", 2.8, 5.1, () => Vm.RunAnalysisAsync());
        await Step("verificar", 2.9, 1.8, () => Vm.OpenMemberChecksAsync());
        await Step("gerar ligações", 9.8, 8.5, GenerateConnections);
        await Step("calcular com as ligações", 1.9, 5.2, () => Vm.RunAnalysisAsync());
        await Step("verificar ligações", 6.3, 11, () => Vm.OpenConnectionChecksAsync());
        var html = "";
        await Step("memorial", 2.5, 2.2, async () =>
        {
            Vm.OpenMemorial();
            html = (await Vm.Memorial!.BuildAsync())!.ToHtml();
        });
        await Step("PDF", 6.5, 1.5, () => Task.Run(() => Reacao.App.Services.MemorialPdf.Write(html, Stream.Null)));
        await Close();
    }

    private Task Open(string model)
    {
        using var gz = new GZipStream(typeof(PerformanceWatchTests).Assembly.GetManifestResourceStream(model + ".reacao.gz")!, CompressionMode.Decompress);
        Vm.Session.OpenJson(new StreamReader(gz, Encoding.UTF8).ReadToEnd());
        return Task.CompletedTask;
    }

    private Task GenerateConnections()
    {
        Vm.OpenConnections();
        return Vm.Connections!.GenerateCommand.ExecuteAsync(null);
    }

    private async Task Memorial()
    {
        Vm.OpenMemorial();
        Assert.NotNull(await Vm.Memorial!.BuildAsync());
    }

    /// <param name="seconds">Tempo medido na máquina de referência.</param>
    /// <param name="allocated">Memória alocada medida (GB).</param>
    private async Task Step(string name, double seconds, double allocated, Func<Task> action)
    {
        GC.Collect();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        var clock = Stopwatch.StartNew();
        await action();
        Assert.True(name == "abrir" || Vm.LastResults.HasResults, name + ": " + Vm.Message);
        Compare(name, "s", clock.Elapsed.TotalSeconds, Math.Max(5, 3 * seconds));
        Compare(name, "GB alocados", (GC.GetTotalAllocatedBytes(precise: true) - before) / 1e9, Math.Max(0.5, 1.5 * allocated));
    }

    private void Compare(string step, string unit, double measured, double limit)
    {
        _table.Add($"| {step} | {measured:0.0} | {limit:0.0} | {unit} |");
        if (measured > limit)
            _exceeded.Add($"{step}: {measured:0.0} {unit}, limite {limit:0.0}");
    }

    /// <summary>Projeto novo no fim: o que o modelo ocupava tem de sair. Aí a tabela sai e os tetos são cobrados.</summary>
    private async Task Close([CallerMemberName] string model = "")
    {
        var dialogs = new FakeDialogs();
        dialogs.Answers.Enqueue(Reacao.App.Services.SaveChoice.Discard);
        Vm.Dialogs = dialogs;
        await Vm.NewProjectAsync();
        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Compare("memória que fica ao fechar", "GB", GC.GetTotalMemory(true) / 1e9, 0.5);
        var table = $"### {model}\n\n| Passo | Medido | Limite | Unidade |\n|---|---|---|---|\n{string.Join("\n", _table)}\n\n";
        TestContext.Current.TestOutputHelper!.WriteLine(table);
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
            await File.AppendAllTextAsync(summary, table, TestContext.Current.CancellationToken);
        Assert.True(_exceeded.Count == 0, string.Join("\n", _exceeded));
    }
}
