using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Design;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Ligacoes;

/// <summary>Um tipo que pode trocar o do grupo: nome do modelo (ConnectionKind ou ClassicKind) e rótulo.</summary>
public sealed record ProjectAlternative(string Name, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Encontros iguais do quadro de ligações do projeto (mesmo tipo, mesmos perfis e mesma face): aproveitamento máximo, o
/// tipo que se pode trocar e a caixa de aprovar.
/// </summary>
public sealed partial class ProjectConnectionGroup : ObservableObject
{
    internal ProjectConnectionGroup(string name, string label, string detail, IReadOnlyList<Junction> junctions, IReadOnlyList<SteelConnection> connections)
    {
        (_name, _label, Detail, Junctions, _connections) = (name, label, detail, junctions, connections);
    }

    /// <summary>Modelo de ligação do grupo (nome de ConnectionKind ou ClassicKind; "base" nas bases).</summary>
    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _label;

    /// <summary>Perfis, face e quantidade.</summary>
    public string Detail { get; }

    /// <summary>Encontros do grupo (vazio nas bases, que não trocam de modelo).</summary>
    public IReadOnlyList<Junction> Junctions { get; }

    /// <summary>As ligações propostas, sem gravar.</summary>
    [ObservableProperty]
    private IReadOnlyList<SteelConnection> _connections;

    [ObservableProperty]
    private string _utilization = "";

    /// <summary>Todas atendem.</summary>
    [ObservableProperty]
    private bool _ok;

    [ObservableProperty]
    private bool _chosen = true;

    /// <summary>Tipos que atendem no primeiro encontro do grupo, para trocar o modelo do grupo inteiro.</summary>
    public ObservableCollection<ProjectAlternative> Alternatives { get; } = [];

    public bool CanSwap => Alternatives.Count > 1;

    [ObservableProperty]
    private ProjectAlternative? _alternative;

    internal Action<ProjectConnectionGroup, ProjectAlternative>? Swap;

    internal bool Loading;

    partial void OnAlternativeChanged(ProjectAlternative? value)
    {
        if (!Loading && value is not null && value.Name != Name)
            Swap?.Invoke(this, value);
    }

    internal void Loaded()
    {
        Loading = false;
        OnPropertyChanged(nameof(CanSwap));
    }
}

/// <summary>Encontro ou apoio que ficou sem ligação na proposta do projeto, com o motivo.</summary>
public sealed record ProjectUnresolvedRow(string Text);

// Ligações do projeto inteiro (pedido do coordenador, 26/12; API ConnectionChoices.Propose do #1251): o programa escolhe e
// dimensiona a ligação de cada encontro viga–apoio sem ligação e a base de cada apoio, agrupa os encontros iguais, mostra o
// aproveitamento, deixa trocar o modelo de um grupo e ver onde ficam na estrutura, e só grava os grupos aprovados.
public sealed partial class ConnectionsViewModel
{
    public ObservableCollection<ProjectConnectionGroup> ProjectGroups { get; } = [];

    public ObservableCollection<ProjectUnresolvedRow> ProjectUnresolved { get; } = [];

    public bool HasProjectUnresolved => ProjectUnresolved.Count > 0;

    /// <summary>O quadro cobre a vista 3D; "Ver na estrutura" esconde o quadro sem perder a proposta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnection3d))]
    [NotifyPropertyChangedFor(nameof(ShowStructureView))]
    private bool _showProjectBoard;

    /// <summary>Há proposta do projeto à espera (o botão de voltar ao quadro aparece).</summary>
    public bool HasProjectProposal => ProjectGroups.Count > 0 || ProjectUnresolved.Count > 0;

    public bool ShowStructureView => ShowStructure && !ShowProjectBoard;

    [ObservableProperty]
    private bool _isProposingProject;

    [ObservableProperty]
    private string _projectStatus = "";

    /// <summary>
    /// Nós com duas ou mais barras de aço que saíram sem ligação e sem motivo na lista (a barra que segue reta não conta):
    /// sem esta linha, o nó que nenhum modelo pronto liga passaria em silêncio.
    /// </summary>
    [ObservableProperty]
    private string _projectOutside = "";

    /// <summary>Andamento da proposta (0 a 1, um passo por encontro); zero = sem medida (barra contínua).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressKnown))]
    private double _projectProgress;

    public bool ProgressKnown => ProjectProgress > 0;

    /// <summary>Padronização: peso a mais aceito, em % do peso das ligações, para repetir detalhes (0 = sem padronizar).</summary>
    [ObservableProperty]
    private double _maxExtraPercent = 10;

    private CancellationTokenSource? _cancel;

    /// <summary>A proposta à espera é a de "Refazer pendentes": aprovar troca as gravadas pelo mesmo número.</summary>
    private bool _redo;

    /// <summary>Seleção na janela principal (a estrutura do módulo mostra a mesma), para "Ver na estrutura".</summary>
    public Action<SelectionSet>? Select { get; set; }

    /// <summary>Encontros sem ligação na proposta (a lista junta os de mesmo motivo).</summary>
    private int _unresolved;

    private StructuralModel? _projectModel;
    private IDesignForces? _projectForces;

    /// <summary>Propõe as ligações de todos os encontros sem ligação e as bases, fora do fio da tela, e abre o quadro.</summary>
    [RelayCommand]
    private Task ProposeProject() => RunProject(redo: false);

    /// <summary>Refaz só as ligações gravadas que reprovam ou ficaram pendentes (ConnectionChoices.Redo), com o mesmo número.</summary>
    [RelayCommand]
    private Task RedoProject() => RunProject(redo: true);

    /// <summary>Para a proposta em curso: o encontro cuja malha já roda termina antes (alguns segundos).</summary>
    [RelayCommand]
    private void StopProject() => _cancel?.Cancel();

    private async Task RunProject(bool redo)
    {
        if (IsProposingProject)
            return;
        Error = "";
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["connections.error.noResults"];
            return;
        }

        var model = ModelBridge.ToModel(_document);
        var forces = new ResultDesignForces(set);
        ClearProject();
        IsProposingProject = true;
        ProjectProgress = 0;
        ProjectStatus = _l[redo ? "connections.project.redoRunning" : "connections.project.running"];
        ShowProjectBoard = true;
        using var cancel = _cancel = new CancellationTokenSource();
        var progress = new Progress<double>(v => ProjectProgress = Math.Max(v, 0.001));
        var extra = MaxExtraPercent / 100;
        try
        {
            var (proposal, checks) = await Task.Run(() =>
            {
                var p = redo ? ConnectionChoices.Redo(model, forces, progress, cancel.Token) : ConnectionChoices.Propose(model, forces, progress, cancel.Token);
                if (!redo && extra > 0 && p.Connections.Count > 1)
                    p = ConnectionChoices.Standardize(model, forces, p, extra, cancel.Token);
                // Refazer troca as gravadas de mesmo número; propor acrescenta às gravadas.
                var ids = p.Connections.Select(c => c.Id).ToHashSet();
                var kept = redo ? model.Connections.Where(c => !ids.Contains(c.Id)) : model.Connections;
                return (p, ConnectionChecks.Run(model.WithConnections([.. kept, .. p.Connections]), forces, closedFormFirst: true));
            }, cancel.Token);
            (_projectModel, _projectForces, _redo) = (model, forces, redo);
            Fill(model, proposal, checks);
            var covered = model.Connections.Concat(proposal.Connections).Select(c => c.Node).ToHashSet();
            covered.UnionWith(proposal.Unresolved.Select(u => u.Node));
            var outside = model.Members.Where(m => m.Material.Kind == MaterialKind.Steel).SelectMany(m => new[] { (Node: m.Start, M: m), (Node: m.End, M: m) })
                .GroupBy(t => t.Node).Count(g => !covered.Contains(g.Key.Id) && g.Select(t => t.M).ToList() is { Count: > 1 } at && !(at.Count == 2 && Straight(at[0], at[1])));
            ProjectOutside = redo || outside == 0 ? "" : _l.Format("connections.project.outside", outside);
            if (redo && proposal.Connections.Count + proposal.Unresolved.Count == 0)
            {
                ShowProjectBoard = false;
                ProjectStatus = _l["connections.project.redoNone"];
            }
        }
        catch (OperationCanceledException)
        {
            ClearProject();
            ProjectStatus = _l["connections.project.stopped"];
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            ProjectStatus = "";
            Error = e.Message;
        }
        finally
        {
            _cancel = null;
            ProjectProgress = 0;
            IsProposingProject = false;
        }
    }

    private void Fill(StructuralModel model, ConnectionProposal proposal, IReadOnlyList<ConnectionCheckResult> checks)
    {
        ProjectGroups.Clear();
        ProjectUnresolved.Clear();
        var section = model.Members.ToDictionary(m => m.Id, m => m.Section.Name);
        foreach (var g in proposal.Connections.GroupBy(c => (Name: NameOf(c), Supporting: c.SupportingMember == 0 ? "" : section[c.SupportingMember],
                     Supported: section[c.SupportedMember], Face: Swappable(NameOf(c)) ? c.Face : default)).OrderByDescending(g => g.Count()))
        {
            var list = g.ToList();
            var swappable = g.Key.Supporting.Length > 0 && Swappable(g.Key.Name);
            var detail = g.Key.Supporting.Length == 0
                ? _l.Format("connections.project.baseDetail", g.Key.Supported, list.Count)
                : !swappable ? _l.Format("connections.project.nodeDetail", g.Key.Supporting, g.Key.Supported, list.Count)
                : _l.Format("connections.project.detail", g.Key.Supporting, g.Key.Supported, _l["connections.face." + g.Key.Face], list.Count);
            var junctions = !swappable ? [] : list.Select(c => new Junction(c.Node, c.SupportingMember, c.SupportedMember, c.Face)).ToList();
            var group = new ProjectConnectionGroup(g.Key.Name, ProjectLabel(g.Key.Name), detail, junctions, list) { Loading = true, Swap = SwapGroup };
            Grade(group, checks);
            ProjectGroups.Add(group);
        }

        // Motivos iguais numa linha só: uma treliça espacial inteira daria centenas de linhas.
        foreach (var g in proposal.Unresolved.GroupBy(u => u.Kind ?? u.Reason))
        {
            var (first, nodes) = (g.First(), g.Select(u => u.Node).Distinct().Order().ToList());
            ProjectUnresolved.Add(new ProjectUnresolvedRow(g.Count() == 1
                ? _l.Format("connections.project.unresolved", first.Node, first.Member, first.Reason)
                : _l.Format("connections.project.unresolvedMany", g.Count(), string.Join(", ", nodes.Take(12)) + (nodes.Count > 12 ? "…" : ""), first.Reason)));
        }

        ProjectStatus = _l.Format("connections.project.done", proposal.Connections.Count, ProjectGroups.Count, proposal.Unresolved.Count);
        _unresolved = proposal.Unresolved.Count;
        OnPropertyChanged(nameof(HasProjectUnresolved));
        OnPropertyChanged(nameof(HasProjectProposal));
        _ = LoadAlternatives(model);
    }

    /// <summary>Aproveitamento máximo do grupo, pela verificação das ligações propostas.</summary>
    private void Grade(ProjectConnectionGroup group, IReadOnlyList<ConnectionCheckResult> checks)
    {
        var ids = group.Connections.Select(c => c.Id).ToHashSet();
        var mine = checks.Where(r => ids.Contains(r.Connection.Id)).ToList();
        var worst = mine.Select(r => r.Trail?.Verdict?.Utilization).Where(u => u is not null).DefaultIfEmpty(null).Max();
        group.Ok = mine.Count == ids.Count && mine.All(r => r.Problem is null && r.Trail?.Verdict is { Ok: true });
        group.Utilization = worst is { } w ? _l.Format("connections.project.utilization", w.ToString("0.00", _l.Culture)) : _l["connections.project.notChecked"];
    }

    /// <summary>Os tipos que atendem no primeiro encontro de cada grupo (conta fechada, rápida), para a lista de troca.</summary>
    private async Task LoadAlternatives(StructuralModel model)
    {
        if (_projectForces is not { } forces)
            return;
        foreach (var group in ProjectGroups.ToList())
        {
            if (group.Junctions.Count == 0)
            {
                group.Alternatives.Add(new ProjectAlternative(group.Name, group.Label));
                group.Alternative = group.Alternatives[0];
                group.Loaded();
                continue;
            }

            var ranked = await Task.Run(() => ConnectionChoices.Rank(model, forces, group.Junctions[0]));
            foreach (var r in ranked.Where(r => r.Ok))
                group.Alternatives.Add(new ProjectAlternative(r.Name, LabelOf(r.Name)));
            if (group.Alternatives.All(a => a.Name != group.Name))
                group.Alternatives.Insert(0, new ProjectAlternative(group.Name, group.Label));
            group.Alternative = group.Alternatives.First(a => a.Name == group.Name);
            group.Loaded();
        }
    }

    /// <summary>Troca o modelo do grupo inteiro: cada encontro com o tipo escolhido dimensionado para ele, e a verificação refeita.</summary>
    private async void SwapGroup(ProjectConnectionGroup group, ProjectAlternative to)
    {
        if (_projectModel is not { } model || _projectForces is not { } forces)
            return;
        IsProposingProject = true;
        try
        {
            var ids = group.Connections.Select(c => c.Id).ToList();
            var made = await Task.Run(() => group.Junctions.Select((j, k) =>
                ConnectionChoices.Rank(model, forces, j).FirstOrDefault(r => r.Ok && r.Name == to.Name)?.Connection.WithId(ids[k])).ToList());
            if (made.Any(c => c is null))
            {
                ProjectStatus = _l.Format("connections.project.swapFailed", to.Label);
                group.Loading = true;
                group.Alternative = group.Alternatives.FirstOrDefault(a => a.Name == group.Name);
                group.Loaded();
                return;
            }

            var others = ProjectGroups.Where(g => g != group).SelectMany(g => g.Connections);
            var mine = ProjectGroups.SelectMany(g => g.Connections).Select(c => c.Id).ToHashSet();
            var kept = _redo ? model.Connections.Where(c => !mine.Contains(c.Id)) : model.Connections;
            var checks = await Task.Run(() => ConnectionChecks.Run(model.WithConnections([.. kept, .. others, .. made!]), forces, closedFormFirst: true));
            group.Connections = made!;
            group.Name = to.Name;
            group.Label = to.Label;
            Grade(group, checks);
            ProjectStatus = _l.Format("connections.project.swapped", group.Connections.Count, to.Label);
        }
        finally
        {
            IsProposingProject = false;
        }
    }

    /// <summary>Mostra na estrutura os nós do grupo (a seleção é a da janela principal).</summary>
    [RelayCommand]
    private void ShowGroup(ProjectConnectionGroup? group)
    {
        if (group is null)
            return;
        Select?.Invoke(SelectionSet.Of(nodes: [.. group.Connections.Select(c => c.Node).Distinct()]));
        ShowStructure = true;
        ShowProjectBoard = false;
    }

    [RelayCommand]
    private void OpenProjectBoard() => ShowProjectBoard = HasProjectProposal;

    /// <summary>Grava os grupos marcados, num passo só do desfazer, com números a partir do próximo livre.</summary>
    [RelayCommand]
    private void ApproveProject()
    {
        var chosen = ProjectGroups.Where(g => g.Chosen).SelectMany(g => g.Connections).ToList();
        if (chosen.Count == 0)
        {
            ProjectStatus = _l["connections.project.noneChosen"];
            return;
        }

        var id = _document.Connections.Select(c => c.Id).DefaultIfEmpty(0).Max();
        var numbered = _redo ? chosen : chosen.Select(c => c.WithId(++id)).ToList();
        // Refazer: cada uma troca a gravada de mesmo número, tudo num passo só do desfazer.
        if (!Execute(() => _redo
                ? new EditCommand("edit.connection", d => numbered.Aggregate(d, (x, c) => ConnectionEdits.Replace(c).Apply(x)), numbered.Count)
                : ConnectionEdits.AddAll(numbered)))
            return;
        var left = _unresolved;
        ClearProject();
        ProjectStatus = _l.Format("connections.project.approved", numbered.Count, left);
    }

    [RelayCommand]
    private void CancelProject()
    {
        ClearProject();
        ProjectStatus = "";
    }

    private void ClearProject()
    {
        ProjectGroups.Clear();
        ProjectUnresolved.Clear();
        (_projectModel, _projectForces, _redo) = (null, null, false);
        ProjectOutside = "";
        ShowProjectBoard = false;
        OnPropertyChanged(nameof(HasProjectUnresolved));
        OnPropertyChanged(nameof(HasProjectProposal));
    }

    private static string NameOf(SteelConnection c) => c switch
    {
        ShearPlateConnection => nameof(ConnectionKind.ShearPlate),
        DoubleAngleConnection => nameof(ConnectionKind.DoubleAngle),
        EndPlateConnection => nameof(ConnectionKind.EndPlate),
        ColumnBaseConnection => "base",
        GenericConnection { Template: { } t } => t,
        _ => c.GetType().Name,
    };

    // Modelo sem rótulo traduzido aparece com o nome do modelo.
    private string ProjectLabel(string name) => name == "base" ? _l["connections.kind.columnBase"]
        : _l.Has("connections.template." + name) ? _l["connections.template." + name]
        : LabelOf(name) is var s && s.StartsWith('[') ? name : s;

    /// <summary>Encontro viga–apoio, que tem outros tipos para trocar; treliça, diagonal, terça e cumeeira têm um só.</summary>
    private static bool Swappable(string name) => Enum.TryParse<ConnectionKind>(name, out _) || Enum.TryParse<ClassicKind>(name, out _);

    /// <summary>As duas barras são a mesma peça, reta, dividida no nó.</summary>
    private static bool Straight(Member a, Member b)
    {
        var (u, v) = ((a.EndPoint - a.StartPoint).Normalized(), (b.EndPoint - b.StartPoint).Normalized());
        return a.Section.Name == b.Section.Name && Math.Abs(Vector3.Dot(u, v)) > 0.999;
    }
}
