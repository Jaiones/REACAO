using Reacao.Connections.Design;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.App.ViewModels;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha da lista: uma barra com o maior aproveitamento e a verificação que governa.</summary>
public sealed record MemberCheckRow(int Member, string Section, string Code, double? Utilization, string Governing, string Combination,
    string Status, MemberCheckResult Result);

/// <summary>
/// Verificações por barra (roteiro 4.1b, issue #137): roda a fachada de normas (<see cref="IMemberDesigner"/>) sobre as
/// combinações calculadas, lista cada barra com o aproveitamento e a verificação que governa, pinta as barras pelo
/// aproveitamento e mostra a trilha de cálculo da barra escolhida (ADR 0019).
/// </summary>
public sealed partial class MemberChecksViewModel : Document
{
    // Cores do aproveitamento (ARGB), as mesmas da legenda: atende (até 100 %) e não atende (pedido do João, 20/12: só duas).
    public static readonly uint[] Bands = [0xFF2E9E3E, 0xFFD64545];
    public const uint Unchecked = 0xFF8A8F98;

    /// <summary>Atende com pendência (<see cref="PendingChecks"/>): laranja, entre o verde e o vermelho.</summary>
    public const uint Pending = 0xFFE08A1E;

    private readonly Localizer _l;
    private readonly IMemberDesigner? _designer;
    private readonly Func<Member, bool> _include;

    /// <summary>
    /// Sem verificador, a tela do aço (NBR 8800), que deixa de fora as barras de concreto; a do concreto passa
    /// <see cref="Concrete"/>.
    /// </summary>
    public MemberChecksViewModel(Localizer l, IMemberDesigner? designer = null, Func<Member, bool>? include = null,
        string titleKey = "checks.title", string id = "MemberChecks")
    {
        _l = l;
        _designer = designer;
        // A tabela padrão é a do aço (NBR 8800/14762): concreto e madeira ficam com as normas deles.
        _include = include ?? (m => m.Material.Kind != MaterialKind.Timber && !ConcreteMemberDesigner.IsConcrete(m.Material));
        Id = id;
        CanClose = true;
        CanFloat = true;
        Title = l[titleKey];
        l.OnLanguageChange(this, () => Title = _l[titleKey]);
    }

    /// <summary>Aço (NBR 8800) com os furos das ligações do modelo na área líquida da tração.</summary>
    internal static SteelMemberDesigner Steel(StructuralModel model) => new(new ConnectionNetSections(model));

    /// <summary>Tela do concreto (NBR 6118): só as barras de concreto.</summary>
    public static MemberChecksViewModel Concrete(Localizer l) =>
        new(l, new ConcreteMemberDesigner(), m => ConcreteMemberDesigner.IsConcrete(m.Material), "checks.title.concrete", "ConcreteChecks")
        {
            IsConcrete = true,
        };

    public ObservableCollection<MemberCheckRow> Rows { get; } = [];

    /// <summary>
    /// O que ainda não foi verificado (elementos não verificados ou com pendência, avisos do cálculo), em cima da lista; vazio
    /// quando não há.
    /// </summary>
    [ObservableProperty]
    private string _pendencies = "";

    private IReadOnlyCollection<MemberCheckResult>? _lastResults;
    private object? _coverageKey;

    /// <summary>
    /// Fundações e ligações gravadas depois da verificação não mudam os esforços, mas mudam a linha "N apoio(s) sem
    /// fundação gravada": refaz só as pendências com o modelo atual quando <paramref name="key"/> (as listas de fundações e
    /// ligações do documento) muda. Antes a linha ficava velha depois de gerar as sapatas (percurso de novato, 26/12).
    /// </summary>
    public void RefreshCoverage(ResultSet set, object key, Func<StructuralModel> model)
    {
        if (_lastResults is not { } results || !ReferenceEquals(Set, set) || Equals(key, _coverageKey))
            return;
        _coverageKey = key;
        _model = model();
        FillPendencies(results, set);
    }

    private void FillPendencies(IReadOnlyCollection<MemberCheckResult> results, ResultSet set)
    {
        _lastResults = results;
        var lines = new List<string>();
        if (results.Count(r => r.Status == CheckStatus.NotChecked) is > 0 and var n)
            lines.Add(_l.Format("pend.notChecked", n));
        // Quais barras e o que falta (a pendência mais comum): só "4 barras com pendência" não dizia onde olhar (percurso de
        // novato, 26/12; a lista vem pelo aproveitamento e as pendentes ficavam escondidas).
        if (results.Where(r => r.Pending().Count > 0).ToList() is { Count: > 0 } pending)
        {
            var ids = pending.Select(r => r.MemberId).Order().ToList();
            var what = pending.SelectMany(r => r.Pending()).GroupBy(i => i.Message).MaxBy(g => g.Count())!.Key;
            lines.Add(_l.Format("pend.pendingWhich", ids.Count, string.Join(", ", ids.Take(12)) + (ids.Count > 12 ? "…" : ""), what.TrimEnd('.')));
        }
        if (_model is { } model)
            // As mesmas linhas do resumo e do memorial: sem os nomes das ferramentas da IA, e as lajes contam como verificadas
            // (aba Lajes do concreto e memorial), senão a tela do aço mandava o usuário a "reacao_concreto".
            lines.AddRange(Reacao.Editor.Reports.DesignCoverage.Outside(model, slabsChecked: true).Select(Reacao.Editor.Reports.ProjectMemorial.WithoutTools));
        // Nó soldado de tubo que não fecha (reprova ou fica fora do domínio da tabela) é pendência da estrutura, mesmo antes de
        // abrir a janela de Ligações: as barras atendem, mas o nó não monta como está.
        if (_model is { } tubes && !IsConcrete && tubes.Members.Count(m => Reacao.Editor.Catalog.ProfileFamilies.Of(m.Section)?.Current.Shape is Reacao.Catalogs.Profiles.ProfileShape.CircularTube or Reacao.Catalogs.Profiles.ProfileShape.RectangularTube) > 1)
        {
            static string Nodes(List<int> n) => string.Join(", ", n.Take(12)) + (n.Count > 12 ? "…" : "");
            var joints = TubeJoints.Check(tubes, new Reacao.Editor.Results.ResultDesignForces(set), remedies: false).Where(j => j.Utilization > 1).ToList();
            // Nó em vários planos fora das tabelas da norma: linha própria, com o motivo (não é reprovação de conta).
            var planes = joints.Where(j => j.Trail.All().Any(x => x.Id == BracingDesign.MultiplanarId)).Select(j => j.Node).Distinct().Order().ToList();
            if (planes.Count > 0)
                lines.Add(_l.Format("pend.multiplanar", planes.Count, Nodes(planes)));
            if (joints.Select(j => j.Node).Distinct().Except(planes).Order().ToList() is { Count: > 0 } open)
                lines.Add(_l.Format("pend.tubeJoints", open.Count, Nodes(open)));
        }
        if (set.Messages.Count(m => m.Severity is MessageSeverity.Error or MessageSeverity.Warning) is > 0 and var w)
            lines.Add(_l.Format("pend.messages", w));
        Pendencies = lines.Count == 0 ? "" : _l["pend.title"] + " " + string.Join(" ", lines);
    }

    /// <summary>Cálculo da última verificação (a comparação de cálculos lê o maior aproveitamento dele).</summary>
    public ResultSet? Set
    {
        get => _set.TryGetTarget(out var set) ? set : null;
        private set => _set.SetTarget(value!);
    }

    // Fraco: o Dock guarda a tela depois de fechada, e o cálculo de um prédio passa de 1 GB.
    private readonly WeakReference<ResultSet> _set = new(null!);

    [ObservableProperty]
    private MemberCheckRow? _selected;

    /// <summary>Trilha da barra escolhida: cada verificação com a conta, e as notas.</summary>
    [ObservableProperty]
    private string _trail = "";

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Cor de cada barra pelo aproveitamento, para as vistas (vazia: cores normais).</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<int, uint>? _colors;

    /// <summary>Cor de cada laje verificada (id da placa), com as mesmas cores das barras; nula sem lajes.</summary>
    public IReadOnlyDictionary<int, uint>? PlateColors { get; private set; }

    /// <summary>Seleciona a barra nas vistas.</summary>
    public Action<int>? SelectMember { get; set; }

    /// <summary>Abre o detalhamento do elemento de concreto (duplo clique nas abas Vigas e Pilares).</summary>
    public Action<int>? OpenElement { get; set; }

    /// <summary>Abre a folha da barra (duplo clique na tabela do aço e da madeira).</summary>
    public Action<int>? OpenSheet { get; set; }

    /// <summary>Abre a troca de perfil da barra (só no aço; a janela é do shell).</summary>
    public Func<int, Task>? SwapProfile { get; set; }

    [RelayCommand]
    private Task SwapSelected() => Selected is { } row && SwapProfile is { } swap ? swap(row.Member) : Task.CompletedTask;

    partial void OnSelectedChanged(MemberCheckRow? value)
    {
        Trail = value is null ? "" : TrailOf(value.Result);
        FillSheet(value);
        if (value is not null)
            SelectMember?.Invoke(value.Member);
    }

    /// <summary>Mostra a verificação da barra (clique no desenho); sem linha para ela, nada muda.</summary>
    public void ShowMember(int member)
    {
        if (Rows.FirstOrDefault(r => r.Member == member) is not { } row || row == Selected)
            return;
        Selected = row;
        SelectedBeam = BeamRows.FirstOrDefault(b => b.Row == row) ?? SelectedBeam;
        SelectedColumn = ColumnRows.FirstOrDefault(c => c.Row == row) ?? SelectedColumn;
    }

    private int _run;

    /// <summary>Tela fechada: a verificação em andamento não preenche nem pinta mais nada.</summary>
    public void Abandon() => _run++;

    // Verificação das barras por resultado, modelo e tela: fechar e reabrir a faixa refazia tudo (38 s no concreto da casa
    // Beach Life, 1 484 combinações). O modelo da tela é o mesmo objeto enquanto o documento não muda (MemorialModel).
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ResultSet, List<(StructuralModel Model, string Key, object Value)>> Kept = new();

    private static T? KeptOf<T>(ResultSet set, StructuralModel model, string key) where T : class
    {
        var kept = Kept.GetOrCreateValue(set);
        lock (kept)
            return kept.FirstOrDefault(k => ReferenceEquals(k.Model, model) && k.Key == key).Value as T;
    }

    private static T Keep<T>(ResultSet set, StructuralModel model, string key, T value) where T : class
    {
        var kept = Kept.GetOrCreateValue(set);
        lock (kept)
            kept.Add((model, key, value));
        return value;
    }

    /// <summary>
    /// Verifica todas as barras em segundo plano (algumas contas levam segundos) e mostra o resultado. As barras são as do
    /// documento (<paramref name="document"/>): a barra que o cálculo dividiu em trechos é verificada inteira, com o
    /// comprimento real e os esforços de todos os trechos (<see cref="ResultDesignForces"/> lê pelo número do documento).
    /// </summary>
    public async Task RunAsync(ResultSet set, StructuralModel document)
    {
        var run = ++_run; // só a última verificação preenche a tela
        Rows.Clear();
        Pendencies = "";
        ClearConcrete();
        Trail = "";
        Set = set;
        if (set.Model is null)
            return;
        var model = document;
        _model = model;
        (_lastResults, _coverageKey) = (null, null);
        IsBusy = true;
        Message = _l["checks.running"];
        try
        {
            var forces = new ResultDesignForces(set);
            if (!forces.Combinations.Any(c => c.Ultimate))
            {
                Message = set.Messages.FirstOrDefault(m => m.Code == MemoryShortCode) is { } memory ? memory.Text
                    : _l[set.Messages.Any(m => m.Code == Reacao.Editor.Results.AnalysisRunner.CombinationsMissingCode) ? "checks.combinationsNotGenerated" : "checks.noCombinations"];
                Colors = null;
                return;
            }

            // Lajes e punção (só na tela do concreto) saem mesmo sem barras de concreto.
            var (slabs, ribbed, punching, deck, service, prestress) = KeptOf<SlabResults>(set, model, "slabs" + IsConcrete)?.Value
                ?? Keep(set, model, "slabs" + IsConcrete, new SlabResults(await Task.Run(() => CheckSlabs(set, model)))).Value;
            if (run != _run)
                return;
            FillSlabs(slabs, ribbed, punching);
            FillDeck(deck);
            FillService([.. service, .. ribbed.Select(r => r.Service).OfType<SlabServiceRow>()]);
            FillPrestress(prestress);
            _slabStatus = SlabStatus(slabs, ribbed, punching, deck, service, prestress);
            if (IsConcrete)
            {
                var fire = await Task.Run(() => SlabChecks.Fire(model, slabs, ribbed));
                if (run != _run)
                    return;
                FillFire(fire);
                var walls = await Task.Run(() => SlabChecks.Walls(model, set));
                if (run != _run)
                    return;
                FillWalls(walls);
                _slabStatus = [.. _slabStatus, .. WallStatus(walls)];
                _slabStatus = [.. _slabStatus, .. FireStatus(fire.WithWalls(walls))];
                var floor = await Task.Run(() => SlabChecks.Vibration(model, service, ribbed, set));
                if (run != _run)
                    return;
                FillFloor(floor);
                _slabStatus = [.. _slabStatus, .. FloorStatus(floor)];
                var rafts = await Task.Run(() => SlabChecks.RaftSoil(model, set));
                if (run != _run)
                    return;
                FillRafts(rafts);
                _slabStatus = [.. _slabStatus, .. RaftStatus(rafts)];
                var (ultimate, cracking, shear) = await Task.Run(() => (SlabChecks.PrestressedUltimate(model, set), SlabChecks.PrestressedCracking(model, set), SlabChecks.PrestressedShear(model, set)));
                if (run != _run)
                    return;
                FillPrestressDesign(ultimate, cracking, shear);
                _slabStatus = [.. _slabStatus, .. PrestressDesignStatus(ultimate, cracking, shear)];
            }
            PlateColors = PlateColorsOf([.. slabs.Select(x => (x.Plate, x.Name)), .. ribbed.Select(x => (x.Plate, x.Name)), .. deck.Select(x => (x.Plate, x.Name))]);
            IReadOnlyList<(string, MemberCheckResult)> foundations = IsConcrete ? await Task.Run(() => FoundationChecks.Run(model, set).Select(f => ($"F{f.Foundation.Id}", f.Result))
                .Concat(StripFootingChecks.Run(model, set).Select(f => ($"SC{f.Footing.Id}", f.Result))).ToList()) : [];
            if (run != _run)
                return;
            _foundations = foundations;

            var ids = model.Members.Where(_include).Select(m => m.Id).ToList();
            if (ids.Count == 0)
            {
                FillConcrete(model); // as fundações aparecem no status mesmo sem barras de concreto
                Message = _l["checks.noMembers"] + OtherElements();
                Colors = null;
                return;
            }

            var designer = _designer ?? Steel(model);
            var key = $"members {IsConcrete} {IsTimber} {designer.GetType().FullName}"; // a madeira usa a fachada do aço com outras barras
            var again = KeptOf<IReadOnlyList<MemberCheckResult>>(set, model, key);
            var results = again ?? await Work.RunAsync(_l["progress.stage.members"], (progress, token) =>
            {
                var done = 0;
                using var profiles = Reacao.Editor.Catalog.ProfileScope.For(model); // perfis do usuário gravados no arquivo
                var checks = Reacao.Editor.Reports.ProjectMemorial.CheckWithProgress(designer, model, forces, ids,
                    n => progress.Report(new AnalysisProgress(done += n, ids.Count, "")), token);
                // Espaçamento livre (18.3.2.2) como pendência da viga, como no memorial e no assistente.
                return IsConcrete ? ConcreteMemberDesigner.WithDetailing(checks, model, forces, ConcreteMemberDesigner.SpacingIssues(model, forces, token)) : checks;
            });
            if (again is null)
                Keep(set, model, key, results);
            if (run != _run)
                return;
            var sections = model.Members.ToDictionary(m => m.Id, m => m.Section.Name);
            foreach (var r in results.OrderByDescending(r => r.Status == CheckStatus.NotChecked ? -1 : r.Utilization))
                Rows.Add(RowOf(r, sections[r.MemberId]));
            FillConcrete(model);
            HoverNotes = Rows.ToDictionary(r => r.Member, HoverOf);
            FillPendencies(results, set);
            Colors = results.ToDictionary(r => r.MemberId, r => ColorOf(r));
            var pending = results.Count(r => r.Pending().Count > 0);
            Message = _l.Format("checks.summary", results.Count(r => r.Status == CheckStatus.Ok) - pending, results.Count(r => r.Status == CheckStatus.Fails),
                results.Count(r => r.Status == CheckStatus.NotChecked))
                + (pending > 0 ? " " + _l.Format("checks.summaryPending", pending) : "") + OtherElements();
        }
        catch (OperationCanceledException) when (run == _run)
        {
            Rows.Clear();
            Colors = null;
            Message = _l["checks.cancelled"];
        }
        finally
        {
            if (run == _run)
                IsBusy = false;
        }
    }

    // shortcut: o código do Motor em texto; trocar por AnalysisRunner.MemoryShortCode quando o PR #1101 entrar.
    internal const string MemoryShortCode = "MEMORIA_INSUFICIENTE";

    /// <summary>Quem mostra o andamento e o Cancelar da verificação (a janela principal); sem janela, roda direto.</summary>
    public ILongWork Work { get; set; } = DirectWork.Instance;

    [RelayCommand]
    private void ClearColors() => Colors = null;

    public static uint ColorOf(MemberCheckResult r) => r.Status switch
    {
        CheckStatus.NotChecked => Unchecked,
        CheckStatus.Fails => Bands[^1],
        _ when r.Pending().Count > 0 => Pending,
        _ => BandOf(r.Utilization),
    };

    /// <summary>Verde até 100 %, vermelho acima.</summary>
    public static uint BandOf(double utilization) => Bands[utilization > 1 ? 1 : 0];

    /// <summary>Texto de cada barra ao passar o mouse no 3D: aproveitamento e a verificação que governa.</summary>
    public IReadOnlyDictionary<int, string> HoverNotes { get; private set; } = new Dictionary<int, string>();

    private string HoverOf(MemberCheckRow row) => _l.Format("checks.hover", row.Member, row.Section,
        row.Utilization is { } u ? u.ToString("P0", _l.Culture) + (row.Status == _l["checks.status.Ok"] ? "" : " " + row.Status) : row.Status, row.Governing);

    private MemberCheckRow RowOf(MemberCheckResult r, string section) => new(
        r.MemberId,
        section,
        r.Code?.ToString() ?? "",
        r.Status == CheckStatus.NotChecked ? null : Math.Round(r.Utilization, 3),
        r.Governing?.Title ?? r.Notes.FirstOrDefault()?.Message ?? "",
        r.Governing?.Combination ?? "",
        StatusOf(r),
        r);

    /// <summary>"atende", "atende com pendência", "não atende" ou "não verificada".</summary>
    public string StatusOf(MemberCheckResult r) => r.Pending().Count > 0 ? _l["checks.status.Pending"] : _l["checks.status." + r.Status];

    private string TrailOf(MemberCheckResult r)
    {
        var parts = r.Checks.Select(c => string.Format(CultureInfo.InvariantCulture, "{0} ({1}), {2}, x = {3:0.###} m: {4:0.000}\n{5}",
            c.Title, c.Reference, c.Combination, c.X, c.Utilization, c.Trail.ToText(1)));
        var notes = r.Notes.Select(n => $"• {n.Message}{(n.Reference is { } refn ? $" ({refn})" : "")}");
        return string.Join("\n\n", parts.Concat(notes.Any() ? [string.Join("\n", notes)] : []));
    }
}
