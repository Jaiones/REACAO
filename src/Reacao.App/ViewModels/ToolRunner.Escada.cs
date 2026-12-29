using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

// Ferramenta Escada: forma por figura, medidas da próxima escada e os cliques (dois na reta, três no L e no U).
public sealed partial class ToolOptions
{
    public ObservableCollection<LoadTile> StairTiles { get; } = [];

    public StairShape StairShape { get; private set; } = StairShape.Straight;

    public bool IsStairStraight => StairShape == StairShape.Straight;

    public bool IsStairU => StairShape == StairShape.U;

    /// <summary>Largura do lance (m).</summary>
    [ObservableProperty] private double _stairWidth = 1.2;

    /// <summary>Quanto a escada sobe (m); 0 = até o nível de cima.</summary>
    [ObservableProperty] private double _stairRise;

    /// <summary>Espelho desejado (cm).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StairStepWarning))]
    private double _stairRiser = 17.5;

    /// <summary>Piso desejado (cm).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StairStepWarning))]
    private double _stairTread = 28;

    /// <summary>Espelho e piso digitados fora de Blondel; vazio quando atendem.</summary>
    public string StairStepWarning => StairStepText.Warning(Localizer.Instance, StairRiser / 100, StairTread / 100) ?? "";

    /// <summary>Espessura da laje do lance (cm); 0 = a menor que atende.</summary>
    [ObservableProperty] private double _stairThickness;

    /// <summary>Patamar do meio da escada em U (m).</summary>
    [ObservableProperty] private double _stairLanding = 1.2;

    /// <summary>Revestimento (kN/m²).</summary>
    [ObservableProperty] private double _stairFinish = 1;

    /// <summary>Carga de uso (kN/m²).</summary>
    [ObservableProperty] private double _stairLive = 3;

    /// <summary>O pé da escada apoia no terreno (a reação dele fica fora da estrutura).</summary>
    [ObservableProperty] private bool _stairOnGround;

    /// <summary>Lançar a viga do patamar do meio, de pilar a pilar, quando ela falta.</summary>
    [ObservableProperty] private bool _stairBeams = true;

    public ObservableCollection<Choice<StairLeftover>> StairLeftovers { get; } = [];

    [ObservableProperty] private Choice<StairLeftover>? _stairLeftover;

    /// <summary>Casos que podem receber a carga de uso; sem nenhum, o lançamento cria "Uso".</summary>
    public ObservableCollection<string> StairLiveCases { get; } = [];

    [ObservableProperty] private string? _stairLiveCase;

    public StairLaunchSpec StairSpec => new(StairShape, StairWidth, StairRise, StairRiser / 100, StairTread / 100, StairLanding,
        StairLeftover?.Value ?? Editor.Editing.StairLeftover.Above, StairOnGround, StairThickness / 100, StairFinish, StairLive, 25, 0.010);

    [RelayCommand]
    private void PickStair(LoadTile tile)
    {
        StairShape = (StairShape)tile.Value;
        foreach (var x in StairTiles)
            x.IsSelected = x == tile;
        OnPropertyChanged(nameof(StairShape));
        OnPropertyChanged(nameof(IsStairStraight));
        OnPropertyChanged(nameof(IsStairU));
    }

    /// <summary>Listas da ferramenta Escada: formas, para onde vai a sobra e o caso da carga de uso (o ativo, se servir).</summary>
    internal void StartStair(ModelDocument d, int? activeCase, Localizer l)
    {
        StairTiles.Clear();
        foreach (var s in Enum.GetValues<StairShape>())
            StairTiles.Add(new LoadTile(l["stairTool.shape." + s], s) { Icon = "stair" + s, IsSelected = s == StairShape });
        var leftover = StairLeftover?.Value ?? Editor.Editing.StairLeftover.Above;
        StairLeftovers.Clear();
        foreach (var x in Enum.GetValues<StairLeftover>())
            StairLeftovers.Add(new(l["stairTool.leftover." + x], x));
        StairLeftover = StairLeftovers.First(c => c.Value == leftover);
        var (keep, cases) = (StairLiveCase, StairEdits.LiveCases(d));
        StairLiveCases.Clear();
        foreach (var c in cases)
            StairLiveCases.Add(c.Name);
        if (cases.Count == 0)
            StairLiveCases.Add(StairEdits.LiveCase);
        StairLiveCase = cases.FirstOrDefault(c => c.Key == activeCase)?.Name ?? (keep is not null && StairLiveCases.Contains(keep) ? keep : StairLiveCases[0]);
    }
}

public sealed partial class ToolRunner
{
    /// <summary>Lances que o clique em <paramref name="p"/> lançaria, para a prévia da vista; vazio antes do último ponto.</summary>
    private IReadOnlyList<StairRun> StairPreview(Vec3 p) =>
        _i.Tool == ToolMode.Stair && _first is { } a && (Options.IsStairStraight || _second is not null)
            ? StairLaunch.Runs(_session.Document, a, _second ?? p, _second is null ? null : p, Options.StairSpec).Runs
            : [];

    private bool PlaceStair(Vec3 p)
    {
        if (Step == 0)
            return Begin(p);
        if (!Options.IsStairStraight && Step == 1)
        {
            if ((p - _first!.Value).Length < 0.05)
                return false;
            _second = p;
            _i.LastPoint = p;
            Step = 2;
            RefreshPrompt();
            return true;
        }

        var d = _session.Document;
        var (runs, error) = StairLaunch.Runs(d, _first!.Value, _second ?? p, _second is null ? null : p, Options.StairSpec);
        if (runs.Count == 0)
        {
            Message = error!;
            return false;
        }

        var had = d.Members.Keys.ToHashSet();
        var live = Options.StairLiveCase ?? StairEdits.LiveCase;
        try
        {
            _session.History.Execute(StairLaunch.Set(runs, StairEdits.DeadCase, live, Options.StairBeams));
        }
        catch (InvalidOperationException e)
        {
            Message = e.Message;
            return false;
        }

        d = _session.Document;
        string N(double v, string f = "0.#") => v.ToString(f, _l.Culture);
        var text = _l.Format("tool.stair.created", string.Join(", ", runs.Select(r => r.Id)), runs.Sum(r => r.Risers), N(runs[0].Riser * 100),
            string.Join(" / ", runs.Select(r => N(r.Tread * 100)).Distinct()), live, N(runs[0].Thickness * 100));
        if (runs.Count > 1 && runs.Any(r => StairEdits.Ends(d, r).Any(e => e.Beams.Any(b => !had.Contains(b)))))
            text += " " + _l["tool.stair.beam"];
        if (runs.Select(r => StairStepText.Warning(_l, r)).FirstOrDefault(w => w is not null) is { } step)
            text += " " + step;
        if (runs.SelectMany(r => StairEdits.Ends(d, r)).Sum(e => e.Missing) is > 0 and var missing)
            text += " " + _l.Format("tool.stair.missing", N(missing, "0.##"));
        _first = _second = null;
        Step = 0;
        _i.LastPoint = null;
        _i.Selection = SelectionSet.Of(stairs: runs.Select(r => r.Id));
        RefreshPrompt();
        Message = text;
        return true;
    }
}
