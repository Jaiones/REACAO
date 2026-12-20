using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Codes;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Solver;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Esforços no topo da fundação numa combinação (kN e kN·m); de serviço vão ao solo ou às estacas, últimos ao concreto.</summary>
public sealed partial class FootingLoadRow(string name, string n, string ma, string mb, bool ultimate, string ha = "0", string hb = "0") : ObservableObject
{
    [ObservableProperty]
    private string _name = name;

    [ObservableProperty]
    private string _n = n;

    /// <summary>Momento no plano de a (gira em torno do eixo paralelo a b).</summary>
    [ObservableProperty]
    private string _ma = ma;

    [ObservableProperty]
    private string _mb = mb;

    /// <summary>Força horizontal na direção de a, no topo.</summary>
    [ObservableProperty]
    private string _ha = ha;

    [ObservableProperty]
    private string _hb = hb;

    [ObservableProperty]
    private bool _ultimate = ultimate;
}

/// <summary>Tipo de fundação da janela.</summary>
public enum FoundationKind
{
    Footing,
    PileCap,

    /// <summary>Sapata de divisa com viga alavanca (AssociatedFootings.Edge).</summary>
    Edge,

    /// <summary>Sapata associada de dois pilares (AssociatedFootings.Combined).</summary>
    Combined,
}

/// <summary>Uma verificação da fundação: título, combinação que governa, aproveitamento e a trilha do cálculo.</summary>
public sealed record FootingCheckRow(string Item, string Combination, string Utilization, bool Ok, string Trail);

/// <summary>
/// Módulo auxiliar de Fundações (ADR 0131, molde da ADR 0100): sapata isolada rígida ou bloco sobre estacas num nó de
/// apoio, com os esforços trazidos das reações do último resultado ou digitados, verificados pela fachada
/// <see cref="FoundationDesigner"/> da frente Concreto (NBR 6118:2023, 22.6 e 22.7): solo ou estacas no serviço,
/// bielas e tirantes no ELU, com a trilha de cada verificação. Nada vai para o arquivo: o modelo da fundação e o formato
/// ficam com o futuro Reacao.Foundations (ADR 0131, item 2).
/// </summary>
public sealed partial class FoundationsViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly Func<ResultSet> _results;

    public FoundationsViewModel(Localizer l, Func<ResultSet>? results = null)
    {
        _l = l;
        _results = results ?? (() => ResultSet.Empty);
        Kinds =
        [
            new(l["foundations.kind.footing"], FoundationKind.Footing), new(l["foundations.kind.pileCap"], FoundationKind.PileCap),
            new(l["foundations.kind.edge"], FoundationKind.Edge), new(l["foundations.kind.combined"], FoundationKind.Combined),
        ];
        _kind = Kinds[0];
    }

    public IReadOnlyList<Choice<FoundationKind>> Kinds { get; }

    public ObservableCollection<FootingLoadRow> Loads { get; } = [];

    public ObservableCollection<FootingCheckRow> Checks { get; } = [];

    /// <summary>Avisos e recusas da fachada (sapata flexível, ângulo da biela, falta de combinação).</summary>
    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPileCap), nameof(IsFooting), nameof(IsEdge), nameof(IsCombined), nameof(IsCentered), nameof(UsesSoil), nameof(IsPair))]
    private Choice<FoundationKind> _kind;

    public bool IsPileCap => Kind.Value == FoundationKind.PileCap;

    public bool IsFooting => Kind.Value == FoundationKind.Footing;

    public bool IsEdge => Kind.Value == FoundationKind.Edge;

    public bool IsCombined => Kind.Value == FoundationKind.Combined;

    /// <summary>Sapata ou bloco com o pilar centrado, verificados pela fachada (altura, pilar, concreto).</summary>
    public bool IsCentered => IsFooting || IsPileCap;

    public bool UsesSoil => !IsPileCap;

    /// <summary>Divisa ou associada: dois pilares a uma distância, pré-dimensionadas no serviço.</summary>
    public bool IsPair => IsEdge || IsCombined;

    [ObservableProperty] private string _node = "";
    [ObservableProperty] private string _a = "2,0";
    [ObservableProperty] private string _b = "1,6";
    [ObservableProperty] private string _h = "0,6";
    [ObservableProperty] private string _ap = "0,4";
    [ObservableProperty] private string _bp = "0,2";
    [ObservableProperty] private string _cover = "0,05";
    [ObservableProperty] private string _fck = "25";
    [ObservableProperty] private string _soil = "300";
    [ObservableProperty] private string _piles = "4";
    [ObservableProperty] private string _spacing = "1,2";
    [ObservableProperty] private string _pileDiameter = "0,4";
    [ObservableProperty] private string _pileCapacity = "600";
    /// <summary>Distância entre os eixos dos dois pilares (vão da viga alavanca ou da associada), m.</summary>
    [ObservableProperty] private string _span = "4,0";
    /// <summary>Folga entre a face do pilar de divisa e a divisa, m.</summary>
    [ObservableProperty] private string _gap = "0";
    /// <summary>Segundo pilar da associada: nó (para trazer a reação) e carga de serviço, kN.</summary>
    [ObservableProperty] private string _node2 = "";
    [ObservableProperty] private string _n2 = "0";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _error = "";

    [ObservableProperty]
    private FootingCheckRow? _selectedCheck;

    /// <summary>Relê o documento; um só nó com apoio selecionado vira o nó da fundação.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        if (selection.Nodes.Count == 1 && d.Supports.ContainsKey(selection.Nodes.First()))
            Node = selection.Nodes.First().ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>As reações do nó em cada combinação do último resultado, no lugar das linhas de antes.</summary>
    [RelayCommand]
    private void FromModel()
    {
        Error = "";
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["foundations.error.noResults"];
            return;
        }

        if (!int.TryParse(Node.Trim(), out var node) || set.Model.Supports.All(s => s.Node.Id != node))
        {
            Error = _l["foundations.error.node"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (forces.Combinations.Count == 0)
        {
            Error = _l["foundations.error.noCombinations"];
            return;
        }

        Loads.Clear();
        foreach (var c in forces.Combinations)
        {
            if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                continue;
            var r = state.Reaction(node);
            // O pilar age na fundação com o oposto da reação: N = Fz (compressão), Ha = −Fx, Hb = −Fy, Ma = −My
            // (plano de a, x) e Mb = Mx (plano de b, y), para que Ma + Ha·h e Mb + Hb·h sejam os momentos na base.
            Loads.Add(new FootingLoadRow(c.Name, Text(r.Fz), Text(-r.My), Text(r.Mx), c.Ultimate, Text(-r.Fx), Text(-r.Fy)));
        }

        // Associada: o segundo pilar entra pela maior reação de serviço do nó 2.
        if (IsCombined && int.TryParse(Node2.Trim(), out var node2) && set.Model.Supports.Any(s => s.Node.Id == node2))
        {
            var service = forces.Combinations.Where(c => !c.Ultimate)
                .Select(c => set.States.FirstOrDefault(s => s.Name == c.Name)?.State).OfType<IResultState>()
                .Select(s => s.Reaction(node2).Fz).DefaultIfEmpty().Max();
            N2 = Text(service);
        }
    }

    [RelayCommand]
    private void AddLoad() => Loads.Add(new FootingLoadRow(_l.Format("foundations.load.typed", Loads.Count + 1), "0", "0", "0", false));

    [RelayCommand]
    private void RemoveLoad(FootingLoadRow? row)
    {
        if (row is not null)
            Loads.Remove(row);
    }

    /// <summary>Verifica a fundação com todas as linhas de esforços.</summary>
    [RelayCommand]
    private void Check()
    {
        Error = "";
        Summary = "";
        Checks.Clear();
        Notes.Clear();
        if (Loads.Count == 0)
        {
            Error = _l["foundations.error.noLoads"];
            return;
        }

        var loads = new List<FoundationLoad>();
        foreach (var row in Loads)
        {
            if (!(Parse(row.N) is { } n && Parse(row.Ma) is { } ma && Parse(row.Mb) is { } mb && Parse(row.Ha) is { } ha && Parse(row.Hb) is { } hb))
            {
                Error = _l.Format("foundations.error.load", row.Name);
                return;
            }

            loads.Add(new FoundationLoad(row.Name, row.Ultimate, n, ma, mb, ha, hb));
        }

        if (IsPair)
        {
            CheckPair(loads);
            return;
        }

        var node = int.TryParse(Node.Trim(), out var id) ? id : 0;
        MemberCheckResult result;
        if (IsPileCap)
        {
            if (!(int.TryParse(Piles.Trim(), out var piles) && Read(Spacing, H, Ap, Bp, PileDiameter, PileCapacity, Cover, Fck) is { } v))
            {
                Error = _l["foundations.error.number"];
                return;
            }

            // Espaçamento entre estacas vizinhas → raio do polígono; com 4 estacas, lados paralelos a a e b.
            var radius = piles >= 2 ? v[0] / (2 * Math.Sin(Math.PI / piles)) : 0;
            result = FoundationDesigner.PileCapCheck(node, new PileCapData(piles, radius, piles == 4 ? Math.PI / 4 : 0, v[1], v[2], v[3], v[4], v[5], v[6], v[7]), loads);
        }
        else
        {
            if (Read(A, B, H, Ap, Bp, Cover, Fck, Soil) is not { } v)
            {
                Error = _l["foundations.error.number"];
                return;
            }

            result = FoundationDesigner.Footing(node, new FootingData(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7]), loads);
        }

        foreach (var c in result.Checks)
            Checks.Add(new FootingCheckRow(c.Title, c.Combination, double.IsFinite(c.Utilization) ? c.Utilization.ToString("0.00", _l.Culture) : "∞", c.Ok, c.Trail.ToText()));
        foreach (var n in result.Notes)
            Notes.Add(n.Message);
        SelectedCheck = Checks.FirstOrDefault(c => !c.Ok) ?? Checks.FirstOrDefault();
        var errors = result.Notes.Count(n => n.Kind == CriteriaIssueKind.Error);
        var fails = Checks.Count(c => !c.Ok);
        Summary = errors + fails == 0 ? _l["foundations.ok"] : _l.Format("foundations.fail", errors + fails);
    }

    /// <summary>
    /// Divisa ou associada (22.6, pelo equilíbrio de AssociatedFootings): pré-dimensionamento com a maior carga de serviço
    /// do pilar 1 (linhas não marcadas como Última); a armadura da sapata e da viga sai das funções de sapata e de viga.
    /// </summary>
    private void CheckPair(List<FoundationLoad> loads)
    {
        var governing = loads.Where(l => !l.Ultimate).OrderByDescending(l => l.N).FirstOrDefault();
        if (governing is null)
        {
            Error = _l["foundations.error.noService"];
            return;
        }

        if (Read(Span, A, Ap, Gap, Soil, N2) is not { } v)
        {
            Error = _l["foundations.error.number"];
            return;
        }

        var c = governing.Combination;
        string F(double x, string unit) => x.ToString("0.00", _l.Culture) + " " + unit;
        void Row(string key, double x, string unit, string trail) => Checks.Add(new FootingCheckRow(_l[key], c, F(x, unit), true, trail));
        try
        {
            if (IsEdge)
            {
                var r = AssociatedFootings.Edge(governing.N, v[0], v[1], v[2], v[3], v[4]);
                var trail = _l.Format("foundations.edge.trail", F(v[1], "m"), F(v[3], "m"), F(v[2], "m"), F(r.Eccentricity, "m"),
                    F(governing.N, "kN"), F(v[0], "m"), F(r.EdgeReaction, "kN"), F(v[4], "kPa"), F(r.Width, "m"), F(r.Relief, "kN"), F(r.BeamMoment, "kN·m"));
                Row("foundations.edge.width", r.Width, "m", trail);
                Row("foundations.edge.eccentricity", r.Eccentricity, "m", trail);
                Row("foundations.edge.reaction", r.EdgeReaction, "kN", trail);
                Row("foundations.edge.relief", r.Relief, "kN", trail);
                Row("foundations.edge.moment", r.BeamMoment, "kN·m", trail);
            }
            else
            {
                var r = AssociatedFootings.Combined(governing.N, 0, v[5], v[0], v[1], v[4]);
                var trail = _l.Format("foundations.combined.trail", F(governing.N, "kN"), F(v[5], "kN"), F(v[0], "m"), F(v[1], "m"),
                    F(r.Start, "m"), F(r.LineLoad, "kN/m"), F(v[4], "kPa"), F(r.Width, "m"));
                Row("foundations.combined.start", r.Start, "m", trail);
                Row("foundations.combined.width", r.Width, "m", trail);
                Row("foundations.combined.lineLoad", r.LineLoad, "kN/m", trail);
                Row("foundations.combined.positive", r.MaxPositive, "kN·m", trail);
                Row("foundations.combined.negative", r.MaxNegative, "kN·m", trail);
                Row("foundations.combined.shear", r.MaxShear, "kN", trail);
            }
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
            return;
        }

        SelectedCheck = Checks[0];
        Summary = _l["foundations.pair.done"];
    }

    private string Text(double v) => v.ToString("0.0", _l.Culture);

    private static double? Parse(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static double[]? Read(params string[] texts)
    {
        var values = texts.Select(Parse).ToList();
        return values.Any(v => v is null) ? null : values.Select(v => v!.Value).ToArray();
    }
}
