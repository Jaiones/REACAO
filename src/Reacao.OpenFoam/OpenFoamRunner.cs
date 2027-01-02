using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Reacao.OpenFoam;

/// <summary>
/// Cp médio de um pano numa direção de vento (ADR 0230, decisão 3): média, nas últimas iterações, da pressão média do
/// patch do pano sobre ½·Vk(h)², com a pressão de referência na saída do domínio (p = 0).
/// </summary>
/// <param name="StandardDeviation">Desvio padrão do Cp nas iterações usadas: mostra quanto a esteira oscila.</param>
public sealed record PanelPressureCoefficient(int Panel, double Direction, double Cp, double StandardDeviation);

/// <summary>Resultado de uma direção: Cp por pano, se o Cp se estabilizou e as mensagens para o memorial.</summary>
/// <param name="Stable">Erro padrão da média do Cp (médias por lotes na janela) até <see cref="OpenFoamRunner.StabilityTolerance"/> em todos os panos.</param>
public sealed record OpenFoamRun(IReadOnlyList<PanelPressureCoefficient> Coefficients, bool Stable, IReadOnlyList<string> Messages);

/// <summary>Andamento de uma direção: etapa do OpenFOAM, fração da direção já feita (0 a 1) e o texto para a tela.</summary>
public sealed record OpenFoamProgress(string Step, double Fraction, string Text)
{
    /// <summary>Resíduo inicial da pressão nas iterações do solver lidas desde o aviso anterior (para o gráfico).</summary>
    public IReadOnlyList<(int Iteration, double Residual)> Residuals { get; init; } = [];
}

/// <summary>
/// Roda o caso num processo separado (ADR 0230, decisão 10): <c>blockMesh</c>, <c>snappyHexMesh -overwrite</c>,
/// <c>checkMesh</c> e o solver, cada um com o seu <c>log.&lt;utilitário&gt;</c> na pasta do caso, com tempo limite e
/// cancelamento que matam a árvore de processos. Depois lê o Cp de cada pano (decisão 11).
/// </summary>
public static class OpenFoamRunner
{
    /// <summary>Tempo limite padrão por direção.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromHours(2);

    /// <summary>Fração final das iterações usada na média do Cp.</summary>
    public const double AveragingWindow = 0.4;

    /// <summary>
    /// Erro padrão máximo da média do Cp para o resultado contar como estável. A esteira do RANS permanente costuma
    /// oscilar; o que importa é a média, e o erro dela sai das médias de <see cref="Batches"/> lotes seguidos da janela
    /// (médias por lotes): uma oscilação em torno de um valor fixo dá erro pequeno, uma média que ainda anda dá erro grande.
    /// </summary>
    /// A tolerância é a ordem da diferença de Cp entre as malhas grossa e média no prisma da F.4 (benchmarks.md).
    public const double StabilityTolerance = 0.03;

    /// <summary>Lotes da janela nas médias por lotes.</summary>
    public const int Batches = 5;

    /// <summary>
    /// Parada antecipada do solver: a partir de <see cref="MinimumIterations"/>, o solver para quando, em todos os panos,
    /// o Cp já é estável (<see cref="StabilityTolerance"/>) e a média da janela mudou no máximo <see cref="StopTolerance"/>
    /// desde <see cref="StopLag"/> das iterações atrás. No galpão de exemplo (malha grossa, 4 direções) a parada veio entre
    /// as iterações 135 e 145 de 300, com o Cp a até 0,011 da rodada inteira (docs/benchmarks.md).
    /// </summary>
    public const int MinimumIterations = 100;

    /// <summary>Mudança máxima da média do Cp para a parada antecipada.</summary>
    public const double StopTolerance = 0.01;

    /// <summary>Fração das iterações em que a média do Cp é comparada na parada antecipada.</summary>
    public const double StopLag = 0.25;

    // Etapas de uma direção: utilitário (nome do log), comando e fração da direção ao fim da etapa. O solver pesa mais.
    // Com mais de um núcleo ($n, contado no script), o caso é dividido logo depois do blockMesh e a malha refinada
    // também roda em paralelo. Cada processor recebe o 0/ original (com o grupo "wall"), que serve aos panos que o snappy
    // cria; o 0/ que o decomposePar escreve lista só os patches do blockMesh.
    private static string Parallel(string tool) => $"if [ \"$n\" -gt 1 ]; then mpirun -np \"$n\" {tool} -parallel; else {tool}; fi";

    internal static (string Log, string Command, double End)[] Steps(string solver)
    {
        return
        [
            ("blockMesh", "blockMesh", 0.02),
            ("decomposePar", "if [ \"$n\" -gt 1 ]; then sed -i \"s/^numberOfSubdomains .*/numberOfSubdomains $n;/\" system/decomposeParDict && " +
                             "decomposePar -force && for d in processor*; do cp -r constant/boundaryData \"$d\"/constant/; rm -rf \"$d\"/0; cp -r 0 \"$d\"/; done; else echo serial; fi", 0.03),
            ("snappyHexMesh", Parallel("snappyHexMesh -overwrite"), 0.15),
            ("checkMesh", Parallel("checkMesh"), 0.17),
            (solver, Parallel(solver), 1.0),
        ];
    }

    /// <summary>
    /// Grava o caso em <paramref name="directory"/>, roda e lê os Cp. O solver roda em paralelo nos núcleos físicos da
    /// máquina. <paramref name="progress"/> recebe cada etapa que começa e, no solver, a iteração.
    /// </summary>
    public static async Task<OpenFoamRun> RunAsync(
        OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null, bool stopWhenStable = true)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(foamCase);
        foamCase.WriteTo(directory);
        File.Delete(Path.Combine(directory, ResumeFile));
        if (Directory.Exists(Path.Combine(directory, "postProcessing"))) // sobra de outra rodada na mesma pasta entraria na média
            Directory.Delete(Path.Combine(directory, "postProcessing"), recursive: true);
        var work = WorkDirectory(installation, directory);
        await RunSteps(installation, foamCase, directory, work, Steps(foamCase.Solver), EndTime(foamCase), timeout, cancellationToken, progress, stopWhenStable)
            .ConfigureAwait(false);
        File.WriteAllText(Path.Combine(directory, ResumeFile), work ?? "");
        return Read(foamCase, directory);
    }

    /// <summary>
    /// Continua a rodada anterior da direção a partir da última iteração gravada, com mais <paramref name="iterations"/>
    /// (o "Continuar cálculo" do RWIND): sem refazer a malha, e a média do Cp sai das iterações de antes e de agora.
    /// Precisa da pasta da rodada (e, no WSL, da pasta de trabalho, que some quando o WSL reinicia).
    /// </summary>
    public static async Task<OpenFoamRun> ContinueAsync(
        OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, int iterations, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, IProgress<OpenFoamProgress>? progress = null, bool stopWhenStable = true)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(foamCase);
        ArgumentOutOfRangeException.ThrowIfLessThan(iterations, 1);
        if (!CanContinue(directory))
            throw new InvalidOperationException("Não há rodada desta direção para continuar: rode de novo.");
        var work = File.ReadAllText(Path.Combine(directory, ResumeFile)).Trim() is { Length: > 0 } w ? w : null;
        var end = Series(foamCase, directory).Min(x => x.Count) + iterations;
        // Começa da última iteração gravada; a gravação passa a ser pelo tempo, a cada "iterations" a partir do início,
        // para o fim ser gravado (pelo passo, contaria desde a iteração 0). stopAt volta a endTime depois de uma parada antecipada.
        var resume = "t=$(ls -1 processor0 2>/dev/null | grep -E '^[0-9]+$' | sort -n | tail -1); " +
                     "[ -n \"$t\" ] || t=$(ls -1 | grep -E '^[0-9]+$' | sort -n | tail -1); [ -n \"$t\" ] || exit 1; " +
                     $"sed -i \"s/^startFrom .*/startFrom latestTime;/; s/^endTime .*/endTime $((t + {iterations}));/; s/^stopAt .*/stopAt endTime;/; " +
                     $"s/^writeControl .*/writeControl runTime;/; s/^writeInterval .*/writeInterval {OpenFoamCaseBuilder.WriteInterval(iterations)};/\" system/controlDict && " + Parallel(foamCase.Solver);
        await RunSteps(installation, foamCase, directory, work, [(foamCase.Solver, resume, 1.0)], end, timeout, cancellationToken, progress, stopWhenStable, copy: false)
            .ConfigureAwait(false);
        return Read(foamCase, directory, end);
    }

    /// <summary>A pasta guarda uma rodada que pode ser continuada (<see cref="ContinueAsync"/>).</summary>
    public static bool CanContinue(string directory) => File.Exists(Path.Combine(directory, ResumeFile));

    /// <summary>Marca da rodada terminada, com a pasta de trabalho no Linux (vazia quando rodou na própria pasta).</summary>
    internal const string ResumeFile = "continuar";

    private static async Task RunSteps(
        OpenFoamInstallation installation, OpenFoamCase foamCase, string directory, string? work, (string Log, string Command, double End)[] steps,
        int endTime, TimeSpan? timeout, CancellationToken cancellationToken, IProgress<OpenFoamProgress>? progress, bool stopWhenStable, bool copy = true)
    {
        File.Delete(Path.Combine(directory, StopFile));
        File.Delete(Path.Combine(directory, CancelFile));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout ?? DefaultTimeout);
        var begin = 0.0;
        for (var k = 0; k < steps.Length; k++)
        {
            var (utility, command, end) = steps[k];
            // A pasta de trabalho fica depois da rodada, para continuar; a próxima rodada apaga as que passaram de 12 h.
            var (file, args) = Command(installation, directory, command, work, first: copy && k == 0, log: utility);
            progress?.Report(new OpenFoamProgress(utility, begin, utility));
            int code;
            string stderr;
            using var watch = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
            var iterations = utility == foamCase.Solver && progress is not null
                ? WatchIterations(Path.Combine(directory, "log." + utility), endTime, utility, begin, end, progress, watch.Token)
                : Task.CompletedTask;
            var stability = utility == foamCase.Solver && stopWhenStable
                ? WatchStability(foamCase, directory, work, watch.Token)
                : Task.CompletedTask;
            var alive = KeepAlive(directory, watch.Token);
            try
            {
                (code, stderr) = await RunProcessAsync(file, args, directory, limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"O OpenFOAM passou do tempo limite em {utility} (pasta {directory}).");
            }
            finally
            {
                await watch.CancelAsync().ConfigureAwait(false);
                await iterations.ConfigureAwait(false);
                await stability.ConfigureAwait(false);
                await alive.ConfigureAwait(false);
            }

            if (code != 0)
                throw new InvalidOperationException(Failure(utility, code, Path.Combine(directory, "log." + utility), stderr));
            begin = end;
        }

        progress?.Report(new OpenFoamProgress(foamCase.Solver, 1, foamCase.Solver));
    }

    /// <summary>
    /// Mensagem de falha com o trecho do log que diz o motivo, porque a pasta do caso costuma ser apagada no fim da rodada:
    /// o bloco <c>FOAM FATAL ERROR</c> (até 8 linhas) ou, sem ele, as últimas 5 linhas, e uma dica para os casos conhecidos.
    /// </summary>
    internal static string Failure(string utility, int code, string logPath, string stderr = "")
    {
        // Continuar sem a pasta de trabalho do WSL (some quando o WSL reinicia ou depois de 12 h): o log na pasta é o da
        // rodada anterior e enganaria; o motivo é o "cd" que falhou.
        if (stderr.Contains(WorkRoot, StringComparison.Ordinal) && (stderr.Contains("No such file", StringComparison.Ordinal) || stderr.Contains("inexistente", StringComparison.Ordinal)))
            return $"{utility} falhou (código {code})." + Environment.NewLine +
                   "A rodada anterior não está mais no Linux (o WSL reiniciou, o computador foi desligado ou passaram 12 h). Use Rodar em vez de Continuar.";
        // Sem log (a cópia para a pasta de trabalho falhou, por exemplo), o motivo vem da saída de erro do script.
        var lines = (File.Exists(logPath) ? File.ReadAllLines(logPath) : stderr.Split('\n'))
            .Select(l => l.Trim()).Where(l => l.Length > 0 && !l.All(c => c is '-' or '=')).ToList();
        var fatal = lines.FindIndex(l => l.Contains("FOAM FATAL", StringComparison.Ordinal));
        var excerpt = fatal >= 0 ? lines.Skip(fatal).Take(8) : lines.TakeLast(5);
        var text = string.Join(Environment.NewLine, excerpt);
        var hint = text.Contains("No space left", StringComparison.Ordinal) || text.Contains("Disk quota", StringComparison.Ordinal)
                   || stderr.Contains("No space left", StringComparison.Ordinal)
            ? "Faltou espaço em disco (no WSL, o /tmp da distribuição). Libere espaço ou use a malha grossa e rode de novo."
            : text.Contains("Floating point exception", StringComparison.Ordinal) || text.Contains("sigFpe", StringComparison.Ordinal)
            ? "O cálculo divergiu. Confira panos muito pequenos, sobrepostos ou com vértices repetidos, ou tente a malha grossa."
            : utility == "snappyHexMesh"
                ? "A malha não aceitou a geometria. Confira se os panos fecham a edificação sem frestas e sem panos sobrepostos."
                : text.Contains("No matching patches", StringComparison.Ordinal)
                    // Galpão IBLab (25/12): águas a 0,25 m das paredes; o túnel viu as paredes como panos soltos e a face
                    // de um deles ficou sem células.
                    ? "Um pano sumiu da malha. Costuma ser fresta entre panos, como água do telhado que não encosta na parede: o túnel vê a edificação aberta e trata as paredes como panos soltos (veja os avisos do caso). Feche as frestas e rode de novo."
                    : utility == "decomposePar" || text.Contains("mpirun", StringComparison.Ordinal)
                        ? "A divisão em núcleos falhou. Confira se o OpenMPI da instalação do OpenFOAM está instalado."
                        : "";
        return $"{utility} falhou (código {code})."
            + (text.Length > 0 ? Environment.NewLine + text : " O log não foi gravado.")
            + (hint.Length > 0 ? Environment.NewLine + hint : "");
    }

    /// <summary>Iterações pedidas no <c>controlDict</c> do caso (o passo de tempo é 1).</summary>
    public static int EndTime(OpenFoamCase foamCase) =>
        int.Parse(Regex.Match(foamCase.Files["system/controlDict"], @"^\s*endTime\s+(\d+);", RegexOptions.Multiline).Groups[1].Value, CultureInfo.InvariantCulture);

    /// <summary>Última iteração escrita no log do solver ("Time = 120" ou "Time = 120s"), lida no fim do arquivo.</summary>
    internal static int? LastIteration(string logTail) =>
        Regex.Matches(logTail, @"^Time = (\d+)", RegexOptions.Multiline) is { Count: > 0 } m
            ? int.Parse(m[^1].Groups[1].Value, CultureInfo.InvariantCulture)
            : null;

    /// <summary>
    /// Resíduo inicial da primeira solução da pressão em cada iteração ("Time = 120" ou "120s", depois "Solving for p,
    /// Initial residual = ..."), como o gráfico de resíduo do RWIND.
    /// </summary>
    internal static IEnumerable<(int Iteration, double Residual)> PressureResiduals(string log)
    {
        int? time = null;
        foreach (var line in log.Split('\n'))
        {
            if (Regex.Match(line, @"^Time = (\d+)") is { Success: true } t)
                time = int.Parse(t.Groups[1].Value, CultureInfo.InvariantCulture);
            else if (time is { } i && Regex.Match(line, @"Solving for p, Initial residual = ([-+.\deE]+)") is { Success: true } r)
            {
                yield return (i, double.Parse(r.Groups[1].Value, CultureInfo.InvariantCulture));
                time = null;
            }
        }
    }

    // O script devolve o log à pasta do caso a cada 5 s; aqui ele é lido no mesmo ritmo para mostrar a porcentagem.
    private static async Task WatchIterations(
        string log, int end, string solver, double from, double to, IProgress<OpenFoamProgress> progress, CancellationToken token)
    {
        var last = -1;
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                if (!File.Exists(log)) continue;
                string tail;
                try
                {
                    using var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    f.Seek(Math.Max(0, f.Length - 64 * 1024), SeekOrigin.Begin);
                    tail = await new StreamReader(f).ReadToEndAsync(token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    continue; // o cp está trocando o arquivo
                }

                if (LastIteration(tail) is { } i && i != last)
                {
                    var residuals = PressureResiduals(tail).Where(r => r.Iteration > last).ToList();
                    last = i;
                    var done = Math.Min(1, (double)i / end);
                    progress.Report(new OpenFoamProgress(solver, from + (to - from) * done, $"{solver}, iteração {i} de {end}") { Residuals = residuals });
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Lê o Cp de cada pano da saída do function object <c>surfaceFieldValue</c> gravada pelo caso.</summary>
    public static OpenFoamRun Read(OpenFoamCase foamCase, string directory, int? endTime = null)
    {
        var requested = endTime ?? EndTime(foamCase);
        var q = 0.5 * foamCase.Inlet.ReferenceSpeed * foamCase.Inlet.ReferenceSpeed;
        var list = new List<PanelPressureCoefficient>();
        var messages = new List<string>();
        var stable = true;
        var all = Series(foamCase, directory);
        foreach (var (panel, series) in foamCase.Panels.Zip(all))
        {
            if (series.Count < 10) throw new InvalidOperationException($"Poucas iterações gravadas para o pano {panel} ({series.Count}).");
            var window = series.Skip(series.Count - Math.Max(10, (int)(series.Count * AveragingWindow))).ToList();
            var mean = window.Average();
            var sd = Math.Sqrt(window.Sum(c => (c - mean) * (c - mean)) / window.Count);
            var error = StandardError(window);
            if (error > StabilityTolerance)
            {
                stable = false;
                messages.Add($"Pano {panel}: {Unconverged} (erro da média {error:0.###} nas últimas {window.Count} iterações).");
            }

            list.Add(new PanelPressureCoefficient(panel, foamCase.Direction, mean, sd));
        }

        var count = all.Count > 0 ? all.Min(s => s.Count) : 0;
        if (count < requested)
            messages.Add($"O solver parou na iteração {count} de {requested}: o Cp de todos os panos já estava estável e a média " +
                         $"mudou no máximo {StopTolerance:0.###} nas últimas {count - (int)(count * (1 - StopLag))} iterações.");
        messages.Add($"Cp pela média das últimas {AveragingWindow:P0} das iterações, com ½·Vk(h)² = {q:0.##} m²/s² (Vk(h) = {foamCase.Inlet.ReferenceSpeed:0.###} m/s).");
        return new OpenFoamRun(list, stable, messages);
    }

    // Texto da mensagem de pano sem convergência; a tela acha os panos por ele (UnconvergedPanels).
    private const string Unconverged = "Cp ainda variando";

    /// <summary>
    /// Panos cuja média do Cp ainda variava no fim (mensagens "Pano N: Cp ainda variando" de <see cref="Read"/>, que vão
    /// para o arquivo com a direção).
    /// </summary>
    /// shortcut: lido das mensagens porque o formato 22 guarda só a estabilidade da direção; virar campo do pano se o formato mudar.
    public static IReadOnlySet<int> UnconvergedPanels(IEnumerable<string>? messages) =>
        (messages ?? []).Select(m => Regex.Match(m, $@"^Pano (\d+): {Unconverged}"))
            .Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();

    /// <summary>Série do Cp de cada pano, na ordem de <see cref="OpenFoamCase.Panels"/>; pano solto dá o Cp líquido.</summary>
    internal static List<List<double>> Series(OpenFoamCase foamCase, string directory)
    {
        var q = 0.5 * foamCase.Inlet.ReferenceSpeed * foamCase.Inlet.ReferenceSpeed;
        List<double> Of(string patch)
        {
            var root = Path.Combine(directory, "postProcessing", patch);
            var first = Path.Combine(root, "0", "surfaceFieldValue.dat");
            if (!File.Exists(first)) throw new FileNotFoundException("O OpenFOAM não gravou a pressão do pano.", first);
            // Rodada continuada grava em postProcessing/<pano>/<iteração de partida>/; a iteração repetida fica com o arquivo mais novo.
            var byTime = new SortedDictionary<double, double>();
            foreach (var file in Directory.EnumerateFiles(root, "surfaceFieldValue*.dat", SearchOption.AllDirectories).OrderBy(File.GetLastWriteTimeUtc))
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var lines = new List<string>();
                while (reader.ReadLine() is { } l) lines.Add(l);
                foreach (var (time, p) in ParsePairs(lines)) byTime[time] = p;
            }

            return byTime.Values.Select(p => p / q).ToList();
        }

        return foamCase.Panels.Select(panel =>
        {
            var series = Of(OpenFoamCase.PatchName(panel));
            // Pano solto: Cp líquido, frente menos verso, iteração a iteração.
            return foamCase.FreePanels.Contains(panel)
                ? series.Zip(Of(OpenFoamCase.BackName(panel)), (f, b) => f - b).ToList()
                : series;
        }).ToList();
    }

    /// <summary>
    /// Se o solver já pode parar (<see cref="MinimumIterations"/>, <see cref="StopTolerance"/>, <see cref="StopLag"/>):
    /// as séries são cortadas no tamanho da menor, porque os panos são gravados um a um.
    /// </summary>
    internal static bool CanStop(IReadOnlyList<IReadOnlyList<double>> series)
    {
        if (series.Count == 0) return false;
        var n = series.Min(s => s.Count);
        if (n < MinimumIterations) return false;
        var earlier = (int)(n * (1 - StopLag));
        return series.All(s =>
        {
            var now = Window(s.Take(n).ToList());
            return StandardError(now) <= StabilityTolerance && Math.Abs(now.Average() - Window(s.Take(earlier).ToList()).Average()) <= StopTolerance;
        });
    }

    private static List<double> Window(List<double> series) => series.Skip(series.Count - Math.Max(10, (int)(series.Count * AveragingWindow))).ToList();

    // O Cp é conferido a cada 5 s; quando pode parar, o solver recebe "stopAt writeNow" (o controlDict é relido a cada
    // passo) e grava o passo atual, com os campos da janela do vento.
    private static async Task WatchStability(OpenFoamCase foamCase, string directory, string? work, CancellationToken token)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                List<List<double>> series;
                try
                {
                    series = Series(foamCase, directory);
                }
                catch (Exception e) when (e is IOException or FormatException)
                {
                    continue; // ainda não gravado, ou a última linha pela metade
                }

                if (!CanStop(series)) continue;
                RequestStop(directory, work);
                return;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Pede ao solver que grave o passo atual e pare: na pasta do caso, direto no controlDict; na pasta de trabalho, pelo arquivo <see cref="StopFile"/>, que o script confere.</summary>
    internal static void RequestStop(string directory, string? work)
    {
        if (work is not null)
        {
            File.WriteAllText(Path.Combine(directory, StopFile), "");
            return;
        }

        var path = Path.Combine(directory, "system", "controlDict");
        File.WriteAllText(path, StopNow(File.ReadAllText(path)));
    }

    internal static string StopNow(string controlDict) =>
        Regex.Replace(controlDict, @"^stopAt\s+\w+;", "stopAt writeNow;", RegexOptions.Multiline);

    /// <summary>Arquivo que pede a parada do solver quando o caso roda numa pasta de trabalho.</summary>
    internal const string StopFile = "parar";

    /// <summary>Arquivo que o programa cria na pasta do caso para o script matar a etapa (Cancelar).</summary>
    internal const string CancelFile = "cancelar";

    /// <summary>Arquivo que o programa toca a cada <see cref="AliveInterval"/>; parado há mais de <see cref="AliveLimit"/> s, o script mata a etapa.</summary>
    internal const string AliveFile = "vivo";

    internal const int AliveLimit = 60;

    internal static readonly TimeSpan AliveInterval = TimeSpan.FromSeconds(10);

    // Médias por lotes: o desvio das médias de lotes seguidos, sobre √lotes, ou metade da diferença entre o primeiro e o
    // último lote, o que for maior. Sobra do fim fica no último lote.
    internal static double StandardError(IReadOnlyList<double> window)
    {
        var size = window.Count / Batches;
        var means = Enumerable.Range(0, Batches)
            .Select(b => window.Skip(b * size).Take(b == Batches - 1 ? int.MaxValue : size).Average()).ToList();
        var mean = means.Average();
        var spread = Math.Sqrt(means.Sum(m => (m - mean) * (m - mean)) / (Batches - 1) / Batches);
        // Uma média que ainda anda aparece entre o primeiro e o último lote, mesmo com o desvio dos lotes pequeno.
        return Math.Max(spread, Math.Abs(means[^1] - means[0]) / 2);
    }

    // Colunas: tempo (iteração) e a pressão cinemática média do patch; linhas com # são cabeçalho.
    internal static IEnumerable<double> ParseSeries(IEnumerable<string> lines) => ParsePairs(lines).Select(x => x.Value);

    private static IEnumerable<(double Time, double Value)> ParsePairs(IEnumerable<string> lines) =>
        lines.Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(c => c.Length >= 2)
            .Select(c => (double.Parse(c[0], CultureInfo.InvariantCulture), double.Parse(c[1], CultureInfo.InvariantCulture)));

    /// <summary>
    /// Pasta de trabalho no Linux onde o caso roda, ou nulo para rodar na própria pasta do caso. O OpenFOAM recusa
    /// caminho com espaço ou aspas (<c>fileName::stripInvalid</c>, fatal na Foundation: código 134); no WSL o caso roda
    /// sempre no <c>/tmp</c> da distribuição, que também é bem mais rápido que o <c>/mnt/c</c>.
    /// </summary>
    /// <summary>Pasta do Linux onde as rodadas pelo WSL (ou com espaço no caminho) trabalham.</summary>
    internal const string WorkRoot = "/tmp/reacao-openfoam";

    internal static string? WorkDirectory(OpenFoamInstallation installation, string directory) =>
        installation.Host == OpenFoamHost.Wsl || !IsFoamPath(directory)
            ? WorkRoot + "/" + Guid.NewGuid().ToString("N")[..12]
            : null;

    internal static bool IsFoamPath(string path) => !path.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'');

    /// <summary>
    /// Linha de comando de um utilitário, com o ambiente da instalação carregado. Com <paramref name="work"/>, o primeiro
    /// passo copia o caso para lá, cada passo devolve os <c>log.*</c> e o <c>postProcessing</c> à pasta do caso e o último
    /// apaga a pasta de trabalho.
    /// </summary>
    internal static (string File, string[] Args) Command(
        OpenFoamInstallation installation, string directory, string step, string? work = null, bool first = false, bool last = false,
        string? log = null)
    {
        log = "log." + (log ?? step.Split(' ')[0]);
        // No WSL o processo já começa na pasta do caso (--cd traduz o caminho do Windows).
        var source = installation.Host == OpenFoamHost.Wsl ? "\"$PWD\"" : Quote(directory);
        // n = núcleos físicos (lscpu), ou os lógicos se o lscpu faltar; o OpenMPI recusa root sem as duas variáveis.
        var script = $"source {Quote(installation.Bashrc)} >/dev/null 2>&1; " +
                     "n=$(lscpu -p=core 2>/dev/null | grep -v '^#' | sort -u | wc -l); [ \"$n\" -ge 1 ] 2>/dev/null || n=$(nproc); " +
                     "export OMPI_ALLOW_RUN_AS_ROOT=1 OMPI_ALLOW_RUN_AS_ROOT_CONFIRM=1; ";
        var w = work is null ? null : Quote(work);
        var dir = w ?? "\"$src\"";
        // Cancelar (arquivo "cancelar") ou programa fechado (o "vivo" parou de ser tocado há mais de 60 s) matam a etapa e
        // os filhos (mpirun e os processos do solver), também no WSL, onde matar o wsl.exe não chega ao Linux. Um salto
        // no relógio do laço (computador suspenso) adia a conferência, para o programa ter tempo de tocar o "vivo".
        var abandon = $"if [ -f \"$src\"/{CancelFile} ] || {{ [ $((now - t)) -lt 30 ] && [ -f \"$src\"/{AliveFile} ] && " +
                      $"[ $((now - $(stat -c %Y \"$src\"/{AliveFile} 2>/dev/null || echo $now))) -gt {AliveLimit} ]; }}; then " +
                      $"k $pid; wait $pid 2>/dev/null; {(w is null ? "" : $"cp -f log.* \"$src\"/ 2>/dev/null; cd /; rm -rf {w}; ")}exit 130; fi; t=$now; ";
        script += (w is not null && first ? "find /tmp/reacao-openfoam -mindepth 1 -maxdepth 1 -mmin +720 -exec rm -rf {} + 2>/dev/null; " : "") +
                  $"src={source}; " +
                  (w is not null && first ? $"rm -rf {w} && mkdir -p {w} && cp -a \"$src\"/. {w}/ || exit 1; " : "") +
                  "k(){ for c in $(pgrep -P $1); do k $c; done; kill $1 2>/dev/null; }; " +
                  $"cd {dir} || exit 1; {step} > {log} 2>&1 & pid=$!; " +
                  // O laço confere o fim a cada segundo: com "sleep 5", cada etapa esperava até 5 s depois de terminar (~45 s a
                  // mais por direção na Foundation 14 pela pasta de trabalho, 25/12).
                  "i=0; t=$(date +%s); while kill -0 $pid 2>/dev/null; do sleep 1; i=$((i+1)); now=$(date +%s); " + abandon +
                  "[ $((i % 5)) -eq 0 ] || continue; " +
                  (w is null ? "" :
                      // Na pasta de trabalho, o log e o postProcessing voltam à pasta do caso a cada 5 s, para a tela acompanhar
                      // a etapa e para a parada antecipada, que responde com o arquivo "parar".
                      $"cp -f {log} \"$src\"/ 2>/dev/null; if [ -d postProcessing ]; then cp -a postProcessing \"$src\"/ 2>/dev/null; fi; " +
                      $"if [ -f \"$src\"/{StopFile} ]; then sed -i 's/^stopAt .*/stopAt writeNow;/' system/controlDict; rm -f \"$src\"/{StopFile}; fi; ") +
                  "done; wait $pid; rc=$?; " +
                  (w is null ? "" : "cp -f log.* \"$src\"/; if [ -d postProcessing ]; then cp -a postProcessing \"$src\"/; fi; ") +
                  (w is not null && last ? $"cd /; rm -rf {w}; " : "") + "exit $rc";

        return installation.Host switch
        {
            OpenFoamHost.Native => ("bash", ["-c", script]),
            // --exec, não "--": com "--" o wsl.exe passa a linha pelo shell padrão, que expandia $src e $rc vazios antes do
            // bash -c (o cp copiava a raiz "/" inteira para a pasta de trabalho e a etapa não terminava; relato do João, 20/12).
            OpenFoamHost.Wsl => ("wsl.exe", ["-d", installation.Distro ?? throw new InvalidOperationException("Distribuição do WSL não informada."),
                "--cd", directory, "--exec", "bash", "-c", script]),
            _ => throw new NotSupportedException("O blueCFD-Core ainda não roda pela ponte; use o WSL ou rode o Allrun do caso."),
        };
    }

    private static string Quote(string s) => "'" + s.Replace("'", "'\\''") + "'";

    private static async Task<(int Code, string Error)> RunProcessAsync(string file, string[] args, string directory, CancellationToken token)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException($"Não consegui iniciar {file}.");
        // Sem console e com a entrada fechada: o wsl.exe aberto por um programa de janela abria um console vazio e ficava
        // parado esperando a entrada (relato do João, 19/12).
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // O script mata a etapa e os filhos ao ver o arquivo (no WSL, matar o wsl.exe deixaria o solver rodando no Linux);
            // a árvore do lado de cá só é morta se ele não sair em 15 s.
            try
            {
                File.WriteAllText(Path.Combine(directory, CancelFile), "");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }

            using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            }

            throw;
        }

        await output.ConfigureAwait(false);
        return (process.ExitCode, await error.ConfigureAwait(false));
    }

    // Toca o arquivo "vivo" enquanto a etapa roda: se o programa fechar ou cair, o script para o solver sozinho.
    private static async Task KeepAlive(string directory, CancellationToken token)
    {
        var path = Path.Combine(directory, AliveFile);
        try
        {
            while (true)
            {
                try
                {
                    File.WriteAllText(path, "");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // disco cheio ou pasta sumindo: a etapa falha por conta própria
                }

                await Task.Delay(AliveInterval, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Procura instalações dentro das distribuições do WSL (só no Windows): <c>wsl.exe -l -q</c> e, em cada uma, os
    /// <c>etc/bashrc</c> dos pacotes da OpenCFD e da Foundation, com a versão lida pelo <c>grep</c>.
    /// </summary>
    public static async Task<IReadOnlyList<OpenFoamInstallation>> LocateWslAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) return [];
        var found = new List<OpenFoamInstallation>();
        foreach (var distro in ParseWslList(await CaptureAsync("wsl.exe", ["-l", "-q"], Encoding.Unicode, cancellationToken).ConfigureAwait(false)))
        {
            var output = await CaptureAsync("wsl.exe",
                ["-d", distro, "--", "bash", "-c", "grep -H '^ *export WM_PROJECT_VERSION=' /usr/lib/openfoam/openfoam*/etc/bashrc /opt/openfoam*/etc/bashrc 2>/dev/null"],
                Encoding.UTF8, cancellationToken).ConfigureAwait(false);
            found.AddRange(ParseWslBashrcs(distro, output));
        }

        return found;
    }

    // O wsl.exe escreve a lista em UTF-16 e pode trazer NUL e espaços; linhas vazias ficam de fora.
    internal static IEnumerable<string> ParseWslList(string output) =>
        output.Replace("\0", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    // Linhas "caminho/etc/bashrc:export WM_PROJECT_VERSION=v2606".
    internal static IEnumerable<OpenFoamInstallation> ParseWslBashrcs(string distro, string output)
    {
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = line.IndexOf(":", StringComparison.Ordinal);
            if (colon < 0) continue;
            var version = line[(line.IndexOf('=', colon) + 1)..].Trim('\'', '"', ' ', ';');
            var openCfd = version.StartsWith('v');
            yield return new OpenFoamInstallation(line[..colon], openCfd ? OpenFoamLine.OpenCfd : OpenFoamLine.Foundation, version, OpenFoamHost.Wsl) { Distro = distro };
        }
    }

    private static async Task<string> CaptureAsync(string file, string[] args, Encoding encoding, CancellationToken token)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardOutputEncoding = encoding,
        };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(info);
            if (process is null) return "";
            process.StandardInput.Close();
            var text = await process.StandardOutput.ReadToEndAsync(token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            return text;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return ""; // sem WSL na máquina
        }
    }
}
