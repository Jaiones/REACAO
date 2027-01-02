using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.OpenFoam;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Cp médio de um pano numa direção, para a tabela da tela.</summary>
public sealed record OpenFoamCpRow(int Panel, string Direction, string Cp, string Deviation, bool Stable, string Ce = "", bool BelowTable = false, string Where = "");

/// <summary>
/// Túnel virtual pelo OpenFOAM do usuário (F.6, ADR 0230): acha a instalação, gera um caso por direção marcada sobre os
/// panos de carga e os dados de vento do projeto (formato 15), roda em processo separado e mostra o Cp médio por pano.
/// Os casos rodam numa pasta temporária interna, apagada no fim; o Cp, o σ e os campos de cada direção vão para o
/// documento (formato 22, <see cref="WindEdits.SetTunnel"/>) e voltam com o arquivo. Virar casos de carga é a F.5.
/// </summary>
public sealed partial class OpenFoamViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<IOpenFoamService> _service;
    private readonly Action<string?> _persistPath;
    private readonly Action<EditCommand> _edit;
    private readonly Action<EditCommand> _applyCases;
    private ModelDocument _document = new();

    /// <param name="path">Caminho das configurações (pasta da instalação ou etc/bashrc); vazio procura sozinho.</param>
    /// <param name="persistPath">Grava o caminho nas preferências (é da máquina, não do projeto).</param>
    /// <param name="edit">Aplica uma edição no documento (com desfazer).</param>
    /// <param name="applyCases">Aplica os casos de vento gerados; a janela principal refaz junto as combinações, como no vento da norma.</param>
    public OpenFoamViewModel(Localizer l, Func<IOpenFoamService> service, string? path, Action<string?> persistPath,
        Action<EditCommand> edit, Action<EditCommand>? applyCases = null)
    {
        _edit = edit;
        _applyCases = applyCases ?? edit;
        _l = l;
        _service = service;
        _persistPath = persistPath;
        _path = path ?? "";
        Id = "OpenFoam";
        CanClose = true;
        CanFloat = true;
        Title = l["openfoam.title"];
        l.OnLanguageChange(this, () => Title = _l["openfoam.title"]);
        Meshes = Enum.GetValues<MeshLevel>().Select(m => new Choice<MeshLevel>(l["openfoam.mesh." + m], m)).ToList();
        _mesh = Meshes.Single(m => m.Value == MeshLevel.Coarse);
        IterationChoices = new int?[] { null, 1000, 2000, 4000 }
            .Select(n => new Choice<int?>(n is { } k ? k.ToString(l.Culture) : l["openfoam.iterations.default"], n)).ToList();
        _iterations = IterationChoices[0];
        DeleteOldCaseFolders();
    }

    // A pasta da rodada fica até a próxima, para "Continuar cálculo"; as de sessões passadas (mais de 12 h) saem aqui.
    /// <summary>Pasta temporária onde ficam as rodadas do túnel, uma subpasta por projeto.</summary>
    public static string CaseRoot => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Reacao", "OpenFoam");

    private static void DeleteOldCaseFolders()
    {
        var root = CaseRoot;
        if (!System.IO.Directory.Exists(root)) return;
        foreach (var d in System.IO.Directory.EnumerateDirectories(root).Where(d => System.IO.Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddHours(-12)))
        {
            try
            {
                System.IO.Directory.Delete(d, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // presa por outra instância: fica para a próxima
            }
        }
    }

    public IReadOnlyList<Choice<MeshLevel>> Meshes { get; }

    /// <summary>Iterações do solver: o padrão da malha ou mais, para quando o Cp ainda varia (como o "continuar" do RWIND).</summary>
    public IReadOnlyList<Choice<int?>> IterationChoices { get; }

    [ObservableProperty]
    private Choice<int?> _iterations;

    public const double ResidualWidth = 480, ResidualHeight = 120;

    /// <summary>Resíduo inicial da pressão por iteração na direção que roda, em escala log de 1 (topo) a 1e-5 (base).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResiduals))]
    private IList<Avalonia.Point> _residualChart = [];

    public bool HasResiduals => ResidualChart.Count > 1;

    // Ponto do gráfico: x pela iteração sobre o total, y pelo log do resíduo entre 1 e 1e-5.
    internal static Avalonia.Point ResidualPoint(int iteration, double residual, int end) =>
        new(ResidualWidth * Math.Clamp((double)iteration / end, 0, 1),
            ResidualHeight * Math.Clamp(-Math.Log10(Math.Max(residual, 1e-12)) / 5, 0, 1));

    public ObservableCollection<WindDirectionRow> Directions { get; } = [];

    public ObservableCollection<OpenFoamCpRow> Results { get; } = [];

    /// <summary>Pasta da instalação ou o etc/bashrc; vazio procura sozinho.</summary>
    [ObservableProperty]
    private string _path;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallationText))]
    private OpenFoamInstallation? _installation;

    [ObservableProperty]
    private Choice<MeshLevel> _mesh;

    /// <summary>
    /// Pasta de trabalho interna, na pasta temporária do sistema, onde cada direção vira a subpasta dir_&lt;graus&gt;. O
    /// usuário não escolhe pasta: o que importa (Cp e casos de vento) vai para o documento. Cada rodada apaga a anterior.
    /// </summary>
    [ObservableProperty]
    private string _caseFolder = System.IO.Path.Combine(CaseRoot, Guid.NewGuid().ToString("N"));

    [ObservableProperty]
    private string _status = "";

    /// <summary>Andamento da rodada inteira (todas as direções), de 0 a 100.</summary>
    [ObservableProperty]
    private double _percent;

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _messages = "";

    /// <summary>Fecha as frestas entre panos só na geometria do túnel, sem mexer no modelo (fica registrado no resultado).</summary>
    [ObservableProperty]
    private bool _closeGaps;

    /// <summary>O que mudou no modelo desde as direções guardadas (Cp desatualizado); vazio quando ainda valem.</summary>
    [ObservableProperty]
    private string _outdated = "";

    /// <summary>
    /// Panos que o túnel vai ver com ar dos dois lados, avisados antes de rodar: a comparação com a tabela (edificação
    /// fechada) só vale para os panos da casca fechada. Casa com só paredes nos panos de vento dá todos soltos.
    /// </summary>
    [ObservableProperty]
    private string _freeWarning = "";

    private const string BareSuffix = "_sem";

    /// <summary>O projeto tem edificações vizinhas (formato 41): a tela oferece rodar também sem elas.</summary>
    public bool HasNeighbors => _document.NeighborBuildings.Count > 0;

    /// <summary>Rodar cada direção também sem os vizinhos e ficar com a maior carga por pano (ligado por padrão).</summary>
    [ObservableProperty]
    private bool _withoutNeighbors = true;

    /// <summary>
    /// Ao gerar os casos, cada pano fica com a maior carga entre o túnel e a tabela da NBR 6123 (o RANS dá menos sucção
    /// que a norma a jusante das quinas). Ligado por padrão; desligado quando o projeto já tem casos do túnel gerados
    /// sem essa opção, para não mudar um projeto gravado sem o usuário pedir.
    /// </summary>
    [ObservableProperty]
    private bool _tableFloor = true;

    // Casos do túnel já gravados sem a tabela como piso: o nome termina em "(OpenFOAM)" e nenhuma descrição lista panos da tabela.
    private static bool SavedWithoutFloor(ModelDocument d) =>
        d.LoadCases.Any(c => c.Nature == LoadNature.Wind && c.Name.EndsWith("(OpenFOAM)", StringComparison.Ordinal))
        && !d.LoadCases.Any(c => c.Description.Contains(OpenFoamWindCases.TableFloorPanels, StringComparison.Ordinal));

    partial void OnCloseGapsChanged(bool value) => FreeWarning = FreeText(_document);

    private string FreeText(ModelDocument d)
    {
        if (d.LoadPanels.Count == 0 || d.Wind is null) return "";
        try
        {
            var c = OpenFoamCaseBuilder.Build(ModelBridge.ToModel(d), 0, OpenFoamLine.OpenCfd, MeshLevel.Coarse, closeGaps: CloseGaps);
            if (c.FreePanels.Count == 0) return "";
            var list = string.Join(", ", c.FreePanels);
            return c.FreePanels.Count == c.Panels.Count ? _l.Format("openfoam.free.all", list) : _l.Format("openfoam.free.some", list);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return "";
        }
    }

    /// <summary>Frestas entre os panos, avisadas antes de rodar; vazio sem frestas.</summary>
    [ObservableProperty]
    private string _gapWarning = "";

    public string InstallationText => Installation is not { } i
        ? _l["openfoam.installation.none"]
        : _l.Format(i.IsTested ? "openfoam.installation.found" : "openfoam.installation.untested",
            i.Line == OpenFoamLine.OpenCfd ? "OpenCFD" : "Foundation", i.Version, i.Distro is { } d ? $"WSL {d}" : i.Bashrc);

    /// <summary>O projeto tem panos de carga e dados de vento (o caso precisa dos dois).</summary>
    public bool IsReady => _document.LoadPanels.Count > 0 && _document.Wind is not null;

    public void Refresh(ModelDocument d)
    {
        var first = Directions.Count == 0 || !Equals(d.Wind?.Directions, _document.Wind?.Directions);
        var tunnel = Results.Count == 0 && d.WindTunnel.Count > 0 || !ReferenceEquals(d.WindTunnel, _document.WindTunnel);
        var panels = !ReferenceEquals(d.LoadPanels, _document.LoadPanels) || Directions.Count == 0;
        var wind = !Equals(d.Wind, _document.Wind);
        var changed = panels || tunnel || wind;
        var cases = !ReferenceEquals(d.LoadCases, _document.LoadCases) || Directions.Count == 0;
        _document = d;
        if (cases)
            TableFloor = !SavedWithoutFloor(d);
        // Outro arquivo ou outros panos e vento: o erro da tentativa anterior não vale mais (no galpão aberto depois do
        // Superleste a tela ainda dizia "OpenFOAM não encontrado" antes de qualquer clique).
        if (panels || wind)
            Error = "";
        if (changed)
            Outdated = d.WindTunnel.Count == 0 ? "" : string.Join(Environment.NewLine, Stale(d));
        if (panels)
        {
            var gaps = OpenFoamCaseBuilder.Gaps(d.LoadPanels.Values.ToList(), close: false);
            GapWarning = gaps.Count > 0 ? OpenFoamCaseBuilder.GapText(gaps.List) : "";
            // Fresta até 0,5 m é quase sempre desenho (água que começa na terça): aberta, o túnel vê outro prédio.
            CloseGaps = gaps.Count > 0;
            FreeWarning = FreeText(d);
        }
        if (tunnel)
            ShowTunnel();
        if (panels)
            OnPropertyChanged(nameof(CpMap)); // panos mudaram: o mapa de Cp nas vistas é refeito sobre os novos
        OnPropertyChanged(nameof(CanApply));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(HasNeighbors));
        if (first)
        {
            Directions.Clear();
            foreach (var a in d.Wind?.Directions is { Count: > 0 } w ? w : [0.0, 90, 180, 270])
                Directions.Add(new WindDirectionRow(a));
        }
    }

    [RelayCommand]
    private async Task Locate()
    {
        Error = "";
        _persistPath(Path);
        Installation = await _service().LocateAsync(Path);
        if (Installation is null)
            Error = _l["openfoam.error.notFound"];
    }

    /// <summary>Só grava os casos, para rodar à mão (Allrun) ou em outra máquina.</summary>
    [RelayCommand]
    private void Generate()
    {
        if (Cases(Installation?.Line ?? OpenFoamLine.OpenCfd) is not { } cases)
            return;
        try
        {
            foreach (var (folder, c) in cases)
                c.WriteTo(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Error = e.Message;
            return;
        }

        Status = _l.Format("openfoam.generated", cases.Count, CaseFolder);
    }

    /// <summary>Gera, roda cada direção em sequência e lista o Cp por pano.</summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task Run(CancellationToken token)
    {
        // Projeto sem panos ou sem vento: diz isso antes de procurar o OpenFOAM, que o usuário talvez nem precise instalar ainda.
        if (!IsReady)
        {
            Error = _l["openfoam.error.notReady"];
            return;
        }

        if (Installation is null)
            await Locate();
        if (Installation is not { } installation || Cases(installation.Line) is not { } cases)
            return;
        DeleteCaseFolder(); // rodada anterior: não dá mais para continuar
        await RunCases(installation, cases, (c, folder, step) => _service().RunAsync(installation, c, folder, token, step));
    }

    /// <summary>
    /// "Continuar cálculo" (como no RWIND): as direções marcadas da última rodada seguem da última iteração, com mais
    /// as iterações escolhidas, sem refazer a malha. O caso sai do modelo atual; se ele mudou, rode de novo.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task Continue(CancellationToken token)
    {
        if (Installation is null)
            await Locate();
        if (Installation is not { } installation || Cases(installation.Line) is not { } all)
            return;
        var cases = all.Where(c => _service().CanContinue(c.Folder)).ToList();
        if (cases.Count == 0)
        {
            Error = _l["openfoam.error.nothingToContinue"];
            return;
        }

        await RunCases(installation, cases, (c, folder, step) => _service().ContinueAsync(installation, c, folder, OpenFoamRunner.EndTime(c), token, step));
    }

    // Roda cada direção, grava no documento e mostra o andamento. A pasta fica até a próxima rodada, para continuar.
    private async Task RunCases(OpenFoamInstallation installation, List<(string Folder, OpenFoamCase Case)> cases,
        Func<OpenFoamCase, string, IProgress<OpenFoamProgress>, Task<OpenFoamRun>> solve)
    {
        var notes = new List<string>();
        var saved = new List<double>();
        try
        {
            Percent = 0;
            for (var i = 0; i < cases.Count; i++)
            {
                var (folder, c) = cases[i];
                var bareRun = folder.EndsWith(BareSuffix, StringComparison.Ordinal);
                var running = _l.Format("openfoam.running", i + 1, cases.Count, Angle(c.Direction) + (bareRun ? " " + _l["openfoam.running.bare"] : ""), folder);
                Status = running;
                var done = i;
                var end = OpenFoamRunner.EndTime(c);
                var chart = new List<Avalonia.Point>();
                ResidualChart = [];
                var live = true; // Progress posta na fila da tela: um aviso atrasado não escreve "Rodando…" por cima do "Pronto" (o resíduo ainda entra)
                var step = new Progress<OpenFoamProgress>(s =>
                {
                    if (live)
                    {
                        Status = running + " " + _l.Format("openfoam.step", s.Text);
                        Percent = 100 * (done + s.Fraction) / cases.Count;
                    }

                    if (s.Residuals.Count == 0) return;
                    chart.AddRange(s.Residuals.Select(r => ResidualPoint(r.Iteration, r.Residual, end)));
                    ResidualChart = chart.ToList();
                });
                var run = await solve(c, folder, step);
                live = false;
                if (bareRun)
                {
                    // Rodada sem os vizinhos: junta à da mesma direção, já gravada, e regrava.
                    var with = _document.WindTunnel.Single(t => t.Direction == c.Direction);
                    var merged = OpenFoamWindTunnel.WithoutNeighbors(with, run, _document.Wind?.Cpi ?? [], c.FreePanels);
                    notes.AddRange((merged.Messages ?? []).Skip(with.Messages?.Count ?? 0).Select(m => $"{Angle(c.Direction)}: {m}"));
                    _edit(WindEdits.SetTunnel([merged]));
                    continue;
                }

                var direction = OpenFoamWindTunnel.ToDirection(installation, c, run, ReadFlow(c, folder));
                notes.AddRange((direction.Messages ?? []).Select(m => $"{Angle(c.Direction)}: {m}")); // com as frestas fechadas, se houve
                _edit(WindEdits.SetTunnel([direction]));
                saved.Add(c.Direction);
            }

            Percent = 100;
            Status = _l.Format("openfoam.done", cases.Select(x => x.Case.Direction).Distinct().Count());
        }
        catch (OperationCanceledException)
        {
            Status = _l["openfoam.cancelled"] + Resume(saved, cases.Count);
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or IOException or UnauthorizedAccessException or NotSupportedException
                                       or System.ComponentModel.Win32Exception)
        {
            Error = e.Message;
            Status = Resume(saved, cases.Count).Trim();
        }

        Messages = string.Join(Environment.NewLine, notes);
    }

    // Rodada interrompida: as direções já gravadas no arquivo saem da seleção, e "Rodar" continua só com as que faltam.
    private string Resume(List<double> saved, int total)
    {
        if (saved.Count == 0)
            return "";
        foreach (var row in Directions.Where(r => saved.Contains(r.Angle)))
            row.IsChecked = false;
        return " " + _l.Format("openfoam.resume", saved.Count, total);
    }

    /// <summary>Campos da janela do escoamento; sem eles (caso antigo, saída faltando) a direção guarda só o Cp.</summary>
    private static FlowField? ReadFlow(OpenFoamCase c, string folder)
    {
        try
        {
            return OpenFoamFlowField.Read(c, folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private void DeleteCaseFolder()
    {
        try
        {
            if (System.IO.Directory.Exists(CaseFolder))
                System.IO.Directory.Delete(CaseFolder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // pasta presa (arquivo aberto): a próxima rodada sobrescreve
        }
    }

    /// <summary>Tabela do Cp e direções da vista do escoamento pelo que o documento guarda.</summary>
    private void ShowTunnel()
    {
        Results.Clear();
        var model = _document.WindTunnel.Count > 0 && _document.Wind is not null ? ModelBridge.ToModel(_document) : null;
        var where = PanelWhere.For(_document, _l);
        foreach (var t in _document.WindTunnel)
        {
            // Pano a pano pelas mensagens; arquivo sem elas marca a direção inteira.
            var unconverged = OpenFoamRunner.UnconvergedPanels(t.Messages);
            var table = NormCe(model, t);
            var foamCase = table is null ? null : SavedCase(model!, t);
            foreach (var cp in t.Panels)
            {
                var ce = double.NaN;
                var hasCe = table?.TryGetValue(cp.Panel, out ce) == true;
                // Pano solto mostra o líquido no sentido da tabela, para a comparação com o Ce fazer sentido.
                var value = foamCase is null ? cp.Cp : OpenFoamWindCases.AsTable(model!, foamCase, cp.Panel, cp.Cp);
                var free = foamCase?.FreePanels.Contains(cp.Panel) == true;
                Results.Add(new OpenFoamCpRow(cp.Panel, Angle(t.Direction), value.ToString("+0.00;-0.00;0.00", _l.Culture),
                    cp.StandardDeviation.ToString("0.000", _l.Culture),
                    t.Stable || (unconverged.Count > 0 && !unconverged.Contains(cp.Panel)),
                    hasCe ? ce.ToString("+0.00;-0.00;0.00", _l.Culture) : "—",
                    hasCe && OpenFoamWindCases.BelowTable(value, ce),
                    free ? where(cp.Panel) + " · " + _l["openfoam.freePanel"] : where(cp.Panel)));
            }
        }
        ShowFlowDirections();
    }

    /// <summary>Ce da tabela da norma ao lado do Cp (o mesmo do aviso de carga menor); nulo quando a norma não cobre.</summary>
    private IReadOnlyDictionary<int, double>? NormCe(StructuralModel? model, WindTunnelDirection t)
    {
        if (model is null || _document.Wind is not { } wind) return null;
        try
        {
            var code = wind.Edition == "NBR6123:1988" ? Nbr6123.Edition1988 : Nbr6123.Edition2023;
            return OpenFoamWindCases.TableCe(model, code, t.Direction, t.Panels.Select(p => p.Panel).ToList());
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException)
        {
            return null; // forma que as tabelas não cobrem: a coluna fica com traço
        }
    }

    /// <summary>O projeto guarda direções rodadas para virar casos de carga.</summary>
    public bool CanApply => _document.WindTunnel.Count > 0;

    /// <summary>
    /// Troca os casos de vento gerados pelos casos com o Cp do OpenFOAM (F.5, <see cref="OpenFoamWindCases"/>), com os Cpi
    /// do assistente de vento, num passo do desfazer. As direções que não foram ao túnel ficam com os casos das tabelas.
    /// </summary>
    [RelayCommand]
    private void Apply()
    {
        Error = "";
        if (_document.Wind is not { } wind || _document.WindTunnel.Count == 0)
            return;
        Reacao.Codes.Wind.WindGeneration g;
        List<OpenFoamWindCases.Direction> runs;
        try
        {
            var code = wind.Edition == "NBR6123:1988" ? Nbr6123.Edition1988 : Nbr6123.Edition2023;
            var model = ModelBridge.ToModel(_document);
            var installation = Saved(_document.WindTunnel[0].Version);
            runs = _document.WindTunnel.Select(t => Saved(model, installation.Line, t)).ToList();
            // Tabela em todas as direções: dá os Cpi de cada uma (abertura dominante muda o Cpi por direção), os casos de
            // atrito (6.1.5 e 7.2.2), que o Cp do túnel não tem, e os casos das direções que não foram ao túnel.
            var rest = wind.Directions.Where(a => runs.All(r => Math.Abs(r.Case.Direction - a) > 1e-6)).ToList();
            Reacao.Codes.Wind.WindGeneration? table = null;
            if (model.Wind is { } settings)
            {
                model.Wind = settings with { Directions = [.. wind.Directions.Union(runs.Select(r => r.Case.Direction))] };
                try
                {
                    table = Reacao.Codes.Wind.WindCaseGenerator.Generate(model);
                }
                catch (Exception e) when (rest.Count == 0 && e is ArgumentException or InvalidOperationException)
                {
                    // Forma que as tabelas não cobrem, só com direções do túnel: segue só com o túnel e os Cpi informados.
                }
            }

            g = OpenFoamWindCases.Merge(runs.Select(r => OpenFoamWindCases.Generate(model, code, installation, [r],
                OpenFoamWindCases.CpiAt(table, r.Case.Direction) ?? wind.Cpi, tableFloor: TableFloor)).ToList());
            if (table is not null)
                g = OpenFoamWindCases.KeepFromTable(g, table, runs.Select(r => r.Case.Direction).ToList());
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Error = e.Message;
            return;
        }

        var directions = wind.Directions.Concat(runs.Select(r => r.Case.Direction)).Distinct().Order().ToList();
        _applyCases(WindEdits.ApplyGenerated(wind with { Directions = directions }, g.Cases.Select(c => c.Case).ToList()));
        Status = _l.Format("openfoam.applied", g.Cases.Count);
        Messages = string.Join(Environment.NewLine, g.Warnings);
    }

    /// <summary>A instalação que rodou, pelo texto guardado ("OpenCfd v2506"); só a linha e a versão contam na descrição.</summary>
    private static OpenFoamInstallation Saved(string version)
    {
        var parts = version.Split(' ', 2);
        var line = Enum.TryParse<OpenFoamLine>(parts[0], out var l) ? l : OpenFoamLine.OpenCfd;
        return new OpenFoamInstallation("", line, parts.Length > 1 ? parts[1] : version, OpenFoamHost.Native);
    }

    /// <summary>
    /// Direção guardada como se tivesse acabado de rodar: o caso é refeito pelo modelo atual (panos e Vk(h) do projeto,
    /// malha da tela) e o Cp vem do arquivo, então gerar os casos não pede rodar de novo.
    /// </summary>
    private OpenFoamWindCases.Direction Saved(StructuralModel model, OpenFoamLine line, WindTunnelDirection t) => new(
        OpenFoamCaseBuilder.Build(model, t.Direction, line, Mesh.Value, closeGaps: GapsClosed(t)),
        new OpenFoamRun(t.Panels.Select(p => new PanelPressureCoefficient(p.Panel, t.Direction, p.Cp, p.StandardDeviation)).ToList(), t.Stable, t.Messages ?? []),
        "");

    // Fresta fechada ou não como na rodada guardada: muda quais panos são soltos, e com eles o sentido do Cp.
    private static bool GapsClosed(WindTunnelDirection t) =>
        t.Messages?.Any(m => m.StartsWith(OpenFoamCase.ClosedGapsNote, StringComparison.Ordinal)) == true;

    private OpenFoamCase? SavedCase(StructuralModel model, WindTunnelDirection t)
    {
        try
        {
            return OpenFoamCaseBuilder.Build(model, t.Direction, OpenFoamLine.OpenCfd, Mesh.Value, closeGaps: GapsClosed(t));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    // Uma linha por mudança, com as direções a que vale.
    private IEnumerable<string> Stale(ModelDocument d)
    {
        var model = ModelBridge.ToModel(d);
        return d.WindTunnel.SelectMany(t => OpenFoamWindTunnel.Outdated(model, t).Select(r => (t.Direction, r)))
            .GroupBy(x => x.r)
            .Select(g => _l.Format("openfoam.outdated", string.Join(", ", g.Select(x => Angle(x.Direction))), g.Key));
    }

    private string Angle(double degrees) => $"{degrees.ToString("0.#", _l.Culture)}°";

    /// <summary>Um caso por direção marcada; nulo (com <see cref="Error"/>) quando falta algo.</summary>
    private List<(string Folder, OpenFoamCase Case)>? Cases(OpenFoamLine line)
    {
        Error = "";
        if (!IsReady)
            return Fail(_l["openfoam.error.notReady"]);
        var directions = Directions.Where(r => r.IsChecked).Select(r => r.Angle).ToList();
        if (directions.Count == 0)
            return Fail(_l["openfoam.error.directions"]);
        try
        {
            var model = ModelBridge.ToModel(_document);
            // Com vizinhos, cada direção roda também sem eles logo depois (pasta dir_XXX_sem), e o pano fica com a maior carga.
            var bare = HasNeighbors && WithoutNeighbors ? ModelBridge.ToModel(_document with { NeighborBuildings = [] }) : null;
            var list = directions
                .SelectMany(a => new[] { (Model: model, Suffix: "") }.Concat(bare is null ? [] : [(bare, BareSuffix)])
                    .Select(m => (System.IO.Path.Combine(CaseFolder.Trim(), $"dir_{a:000}{m.Suffix}"), OpenFoamCaseBuilder.Build(m.Model, a, line, Mesh.Value, Iterations.Value, CloseGaps))))
                .ToList();
            Messages = string.Join(Environment.NewLine, list[0].Item2.Warnings);
            return list;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return Fail(e.Message);
        }

        List<(string, OpenFoamCase)>? Fail(string message)
        {
            Error = message;
            return null;
        }
    }
}
