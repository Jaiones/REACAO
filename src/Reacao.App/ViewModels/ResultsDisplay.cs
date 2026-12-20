using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;
using Reacao.Editor.Document;
using Reacao.Editor.Results;
using Reacao.Editor.Scene;
using Reacao.Solver;

namespace Reacao.App.ViewModels;

/// <summary>Tipo de resultado escolhido primeiro na barra de resultados (avaliação de 05/12, item 1).</summary>
public enum ResultGroup
{
    Cases,
    /// <summary>Casos sísmicos (espectro de resposta): máximos da combinação modal, deslocamentos já × Cd/I (7.2d).</summary>
    Seismic,
    Ultimate,
    Service,
    User,
    Envelope,
    Modes,
    Buckling,
}

/// <summary>
/// Resultados na tela (roteiro v0.2, item 7), comuns a todas as vistas: o estado escolhido (caso, combinação ou
/// envoltória), o que mostrar (deformada, reações, diagrama) e o desenho já montado no mundo (<see cref="Overlay"/>),
/// que as vistas só projetam. Também responde à sonda e aos extremos. Estado só de tela, fora do modelo.
/// </summary>
public sealed partial class ResultsDisplay : ObservableObject
{
    private readonly Localizer _l;
    private bool _building;

    public ResultsDisplay(Localizer l)
    {
        _l = l;
        RefreshChoices();
        _l.LanguageChanged += (_, _) =>
        {
            RefreshChoices();
            _building = true;
            RefreshGroups();
            _building = false;
            RefreshStates();
        };
    }

    public ResultSet Set { get; private set; } = ResultSet.Empty;

    /// <summary>Cena do documento calculado (sem cargas), para amostrar os resultados.</summary>
    public SceneModel Scene { get; private set; } = SceneModel.Empty;

    /// <summary>Tipos que têm resultado: casos isolados, ELU, ELS, combinações do usuário, envoltória.</summary>
    public ObservableCollection<Choice<ResultGroup>> Groups { get; } = [];

    [ObservableProperty]
    private Choice<ResultGroup>? _selectedGroup;

    /// <summary>Estados do tipo escolhido (o valor é o índice em <see cref="ResultSet.States"/>).</summary>
    public ObservableCollection<Choice<int>> States { get; } = [];

    private ResultGroup[] _groupOf = [];

    public ObservableCollection<Choice<DiagramQuantity>> Quantities { get; } = [];

    /// <summary>Grandezas do mapa de cores das cascas (7.1c).</summary>
    public ObservableCollection<Choice<ShellMapQuantity>> MapQuantities { get; } = [];

    [ObservableProperty]
    private Choice<ShellMapQuantity>? _map;

    partial void OnMapChanged(Choice<ShellMapQuantity>? value) => Rebuild();

    /// <summary>Escolhe o mapa pela grandeza (comando Mapas da aba Resultados).</summary>
    public void SetMap(ShellMapQuantity q) => Map = MapQuantities.First(c => c.Value == q);

    [ObservableProperty]
    private Choice<int>? _selectedState;

    [ObservableProperty]
    private Choice<DiagramQuantity>? _quantity;

    [ObservableProperty]
    private bool _showDeformed = true;

    [ObservableProperty]
    private bool _showReactions;

    /// <summary>Pinta a deformada pela escala de cores do deslocamento |u|, com a legenda.</summary>
    [ObservableProperty]
    private bool _colorScale = true;

    /// <summary>Ampliação da deformada em relação à escala automática.</summary>
    [ObservableProperty]
    private double _amplify = 1;

    /// <summary>Mostra os resultados nas vistas (há resultados e eles valem para o modelo atual).</summary>
    [ObservableProperty]
    private bool _isActive;

    /// <summary>
    /// Verificações abertas (pedido do João, 20/12): o desenho fica só com as cores do dimensionamento, sem deformada,
    /// diagramas nem a barra de resultados. Os resultados continuam valendo (<see cref="IsActive"/>).
    /// </summary>
    [ObservableProperty]
    private bool _designView;

    /// <summary>Esforços no ponto da barra sob o cursor, na barra de status.</summary>
    [ObservableProperty]
    private bool _probe = true;

    [ObservableProperty]
    private ResultOverlay? _overlay;

    /// <summary>Mapa de Cp do túnel virtual sobre os panos (tela do OpenFOAM), comum às vistas; vale sem mapa de resultados.</summary>
    [ObservableProperty]
    private ShellMap? _windMap;

    /// <summary>Fator de ampliação da deformada em uso (automático × <see cref="Amplify"/>).</summary>
    [ObservableProperty]
    private double _deformedScale;

    public ResultState? Current => SelectedState is { } c && c.Value >= 0 && c.Value < Set.States.Count ? Set.States[c.Value] : null;

    partial void OnSelectedStateChanged(Choice<int>? value)
    {
        OnPropertyChanged(nameof(IsMode));
        Rebuild();
    }

    /// <summary>O estado escolhido é um modo de vibração ou de flambagem (pode ser animado).</summary>
    public bool IsMode => Current?.Kind is ResultKind.Mode or ResultKind.Buckling;

    /// <summary>Anima o modo: a deformada oscila em sen(2πt/<see cref="AnimationPeriod"/>).</summary>
    [ObservableProperty]
    private bool _animate;

    /// <summary>Duração de um ciclo da animação na tela (s), sem relação com o período do modo.</summary>
    public const double AnimationPeriod = 1.6;

    private double _time, _wave = 1;
    private Avalonia.Threading.DispatcherTimer? _timer;

    partial void OnAnimateChanged(bool value)
    {
        _time = 0;
        _wave = 1;
        if (value && _timer is null && Avalonia.Application.Current is not null)
            _timer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(40), Avalonia.Threading.DispatcherPriority.Render, (_, _) => Step(0.04));
        if (value)
            _timer?.Start();
        else
            _timer?.Stop();
        Rebuild();
    }

    /// <summary>Avança a animação <paramref name="seconds"/> e redesenha (chamado pelo relógio da tela).</summary>
    public void Step(double seconds)
    {
        if (!Animate || !IsMode)
            return;
        _time += seconds;
        _wave = Math.Sin(2 * Math.PI * _time / AnimationPeriod);
        Rebuild();
    }

    partial void OnSelectedGroupChanged(Choice<ResultGroup>? value)
    {
        if (!_building)
            RefreshStates();
    }

    /// <summary>Escolhe um estado pelo índice no conjunto, trocando o tipo se for preciso.</summary>
    public void SelectState(int index)
    {
        if (index < 0 || index >= _groupOf.Length)
            return;
        _building = true;
        SelectedGroup = Groups.First(g => g.Value == _groupOf[index]);
        _building = false;
        RefreshStates();
        SelectedState = States.First(c => c.Value == index);
    }

    partial void OnQuantityChanged(Choice<DiagramQuantity>? value) => Rebuild();

    partial void OnShowDeformedChanged(bool value) => Rebuild();

    partial void OnShowReactionsChanged(bool value) => Rebuild();

    partial void OnColorScaleChanged(bool value) => Rebuild();

    partial void OnAmplifyChanged(double value) => Rebuild();

    partial void OnIsActiveChanged(bool value) => Rebuild();

    partial void OnDesignViewChanged(bool value) => Rebuild();

    /// <summary>Troca os resultados (cálculo novo) e liga a exibição se houver estados.</summary>
    public void SetResults(ResultSet set, ModelDocument document)
    {
        Set = set;
        Scene = SceneModel.Build(document);
        var kinds = document.Combinations.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First().Kind);
        _groupOf = set.States.Select(s => s.Kind switch
        {
            ResultKind.Case => ResultGroup.Cases,
            ResultKind.Seismic => ResultGroup.Seismic,
            ResultKind.Envelope => ResultGroup.Envelope,
            ResultKind.Mode => ResultGroup.Modes,
            ResultKind.Buckling => ResultGroup.Buckling,
            _ => kinds.GetValueOrDefault(s.Name) switch
            {
                // Combinação do usuário: o nome diz o estado-limite quando começa por ELU ou ELS (como no exemplo).
                Reacao.Core.Model.CombinationKind.User => s.Name.StartsWith("ELU", StringComparison.OrdinalIgnoreCase) ? ResultGroup.Ultimate
                    : s.Name.StartsWith("ELS", StringComparison.OrdinalIgnoreCase) ? ResultGroup.Service : ResultGroup.User,
                >= Reacao.Core.Model.CombinationKind.ServiceQuasiPermanent => ResultGroup.Service,
                _ => ResultGroup.Ultimate,
            },
        }).ToArray();
        _building = true;
        RefreshGroups();
        RefreshStates();
        _building = false;
        IsActive = set.HasResults;
        Rebuild();
    }

    /// <summary>Esconde os resultados (o modelo mudou depois do cálculo); continuam guardados.</summary>
    public void Hide() => IsActive = false;

    public void SetQuantity(DiagramQuantity q) => Quantity = Quantities.First(x => x.Value == q);

    private void RefreshGroups()
    {
        var keep = SelectedGroup?.Value;
        Groups.Clear();
        foreach (var g in Enum.GetValues<ResultGroup>().Where(g => _groupOf.Contains(g)))
            Groups.Add(new Choice<ResultGroup>(_l["results.group." + g], g));
        SelectedGroup = Groups.FirstOrDefault(c => c.Value == keep) ?? Groups.FirstOrDefault();
    }

    private void RefreshStates()
    {
        var keep = SelectedState?.Value;
        States.Clear();
        for (var i = 0; i < Set.States.Count && i < _groupOf.Length; i++)
        {
            if (_groupOf[i] != SelectedGroup?.Value)
                continue;
            var s = Set.States[i];
            States.Add(new Choice<int>(Label(s), i));
        }

        SelectedState = States.FirstOrDefault(c => c.Value == keep) ?? States.FirstOrDefault();
    }

    /// <summary>Rótulo do estado: o nome, ou o modo com a frequência e o período (modal) ou o fator λ (flambagem).</summary>
    private string Label(ResultState s) => s switch
    {
        { IsEnvelope: true } => _l["results.state.envelope"],
        { Kind: ResultKind.Mode, Mode: { } m } => _l.Format("results.state.mode", m.Number, m.Value.ToString("0.###", _l.Culture),
            (m.Period ?? 0).ToString("0.###", _l.Culture), ((m.MassRatio?.Max() ?? 0) * 100).ToString("0", _l.Culture)),
        { Kind: ResultKind.Buckling, Mode: { } m } => _l.Format("results.state.buckling", m.Number, m.Value.ToString("0.###", _l.Culture)),
        { Kind: ResultKind.Seismic, State: Reacao.Solver.SeismicResult r } => _l.Format("results.state.seismic", s.Name,
            r.DisplacementFactor.ToString("0.###", _l.Culture)),
        _ => s.Name,
    };

    private void RefreshChoices()
    {
        var keep = Quantity?.Value ?? DiagramQuantity.None;
        Quantities.Clear();
        foreach (var q in Enum.GetValues<DiagramQuantity>())
            Quantities.Add(new Choice<DiagramQuantity>(_l["results.quantity." + q], q));
        _building = true;
        Quantity = Quantities.First(c => c.Value == keep);
        var keepMap = Map?.Value ?? ShellMapQuantity.None;
        MapQuantities.Clear();
        foreach (var q in Enum.GetValues<ShellMapQuantity>().Where(q => q != ShellMapQuantity.Cp))
            MapQuantities.Add(new Choice<ShellMapQuantity>(_l["results.map." + q], q));
        Map = MapQuantities.First(c => c.Value == keepMap);
        _building = false;
    }

    /// <summary>Remonta o desenho no mundo para o estado e as opções atuais.</summary>
    public void Rebuild()
    {
        if (_building)
            return;
        if (!IsActive || DesignView || Current is not { } state)
        {
            Overlay = null;
            return;
        }

        var deformed = ShowDeformed && !state.IsEnvelope;
        DeformedScale = deformed ? ResultSampler.AutoDeformedScale(Scene, state) * Amplify : 0;
        var scale = Animate && IsMode ? DeformedScale * _wave : DeformedScale;
        Overlay = ResultSampler.Build(Scene, state, scale, Quantity?.Value ?? DiagramQuantity.None, ShowReactions) with
        {
            Map = ShellMaps.Build(Set.Model, state, Map?.Value ?? ShellMapQuantity.None),
        };
    }

    /// <summary>Unidades de exibição (sonda e extremos).</summary>
    public Reacao.Editor.Scene.DisplayUnits Units { get; set; } = Reacao.Editor.Scene.DisplayUnits.Default;

    private string FQ(double v, DiagramQuantity q) => Units.Format(v,
        q is DiagramQuantity.My or DiagramQuantity.Mz or DiagramQuantity.T ? Reacao.Editor.Scene.Quantity.Moment : Reacao.Editor.Scene.Quantity.Force, _l.Culture);

    /// <summary>Texto da sonda numa barra, na posição x (m) a partir do início.</summary>
    public string? ProbeMember(int memberId, double x)
    {
        if (!IsActive || !Probe || Current is not { } state || ResultSampler.ForcesAt(state, memberId, x) is not { } f)
            return null;
        var c = _l.Culture;
        string F(double v) => v.ToString("0.##", c);
        var head = _l.Format("results.probe.member", memberId, x.ToString("0.00", c));
        if (state.IsEnvelope)
        {
            var q = Quantity?.Value is { } v && v != DiagramQuantity.None ? v : DiagramQuantity.My;
            return $"{head} · {q} {FQ(ResultSampler.Value(f.Min, q), q)} … {FQ(ResultSampler.Value(f.Max, q), q)}";
        }

        var m = f.Max;
        // Deslocamento do ponto ao longo da barra (também sem passar o cursor na deformada).
        var dq = Reacao.Editor.Scene.Quantity.Displacement;
        var u = ResultSampler.DisplacementAt(state, memberId, x) is { } d
            ? $" · |u| {Math.Round(Units.Convert(d.Length, dq), 3).ToString("0.###", c)} {Units.Unit(dq)}"
            : "";
        if (Units == Reacao.Editor.Scene.DisplayUnits.Default)
            return $"{head} · N {F(m.N)} · Vy {F(m.Vy)} · Vz {F(m.Vz)} kN · T {F(m.T)} · My {F(m.My)} · Mz {F(m.Mz)} kN·m{u}";
        return $"{head} · N {FQ(m.N, DiagramQuantity.N)} · Vy {FQ(m.Vy, DiagramQuantity.Vy)} · Vz {FQ(m.Vz, DiagramQuantity.Vz)} · "
               + $"T {FQ(m.T, DiagramQuantity.T)} · My {FQ(m.My, DiagramQuantity.My)} · Mz {FQ(m.Mz, DiagramQuantity.Mz)}{u}";
    }

    /// <summary>
    /// Sonda na deformada: o deslocamento no ponto da barra (a x metros do início), com as componentes globais e o
    /// módulo, na unidade de deslocamento da tela.
    /// </summary>
    public string? ProbeDeformed(int memberId, double x)
    {
        if (!IsActive || !Probe || Current is not { IsEnvelope: false } state || ResultSampler.DisplacementAt(state, memberId, x) is not { } u)
            return null;
        var c = _l.Culture;
        var q = Reacao.Editor.Scene.Quantity.Displacement;
        string D(double v)
        {
            var r = Math.Round(Units.Convert(v, q), 3);
            return (r == 0 ? 0 : r).ToString("0.###", c); // sem "-0"
        }
        return _l.Format("results.probe.deformed", memberId, x.ToString("0.00", c), D(u.Length), D(u.X), D(u.Y), D(u.Z), Units.Unit(q));
    }

    /// <summary>Deslocamento |u| no ponto (m), para o marcador da sonda; nulo sem resultado.</summary>
    public double? DisplacementMagnitude(int memberId, double x) =>
        IsActive && Current is { IsEnvelope: false } state && ResultSampler.DisplacementAt(state, memberId, x) is { } u ? u.Length : null;

    /// <summary>Texto da sonda num nó: deslocamentos (mm) e, se for apoio, a reação.</summary>
    public string? ProbeNode(int nodeId)
    {
        if (!IsActive || !Probe || Current is not { State: { } s } state)
            return null;
        var c = _l.Culture;
        try
        {
            var d = s.Displacement(nodeId);
            var text = _l.Format("results.probe.node", nodeId, (d.Ux * 1000).ToString("0.###", c), (d.Uy * 1000).ToString("0.###", c),
                (d.Uz * 1000).ToString("0.###", c));
            if (Scene.Supports.Any(x => x.NodeId == nodeId))
            {
                var r = s.Reaction(nodeId);
                text += " · " + _l.Format("results.probe.reaction", r.Fx.ToString("0.##", c), r.Fy.ToString("0.##", c), r.Fz.ToString("0.##", c));
            }

            return text;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Máximo e mínimo do esforço escolhido (ou do fletor My) no estado atual, já em texto, com as barras.</summary>
    public (string Text, int MaxMember, int MinMember)? Extremes()
    {
        if (Current is not { } state)
            return null;
        var q = Quantity?.Value is { } v && v != DiagramQuantity.None ? v : DiagramQuantity.My;
        if (ResultSampler.Extremes(Scene, state, q) is not { } e)
            return null;
        var c = _l.Culture;
        var moment = q is DiagramQuantity.My or DiagramQuantity.Mz or DiagramQuantity.T;
        var kind = moment ? Reacao.Editor.Scene.Quantity.Moment : Reacao.Editor.Scene.Quantity.Force;
        var unit = Units.Unit(kind);
        var text = _l.Format("results.extremes", q, Units.Convert(e.Max.Value, kind).ToString("0.##", c), unit, e.Max.MemberId, e.Max.X.ToString("0.00", c),
            Units.Convert(e.Min.Value, kind).ToString("0.##", c), e.Min.MemberId, e.Min.X.ToString("0.00", c));
        return (text, e.Max.MemberId, e.Min.MemberId);
    }
}
