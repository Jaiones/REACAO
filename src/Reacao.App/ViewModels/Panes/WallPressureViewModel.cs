using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Empuxo de terra ou de água nas paredes selecionadas (<see cref="WallPressure"/>), num passo do desfazer.</summary>
public sealed partial class WallPressureViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<ModelDocument> _document;
    private readonly Func<IReadOnlyCollection<int>> _selected;
    private readonly Action<EditCommand> _run;

    public WallPressureViewModel(Localizer l, Func<ModelDocument> document, Func<IReadOnlyCollection<int>> selected, Action<EditCommand> run)
    {
        (_l, _document, _selected, _run) = (l, document, selected, run);
        Id = "WallPressure";
        CanClose = true;
        CanFloat = true;
        Title = l["wallPressure.title"];
        l.OnLanguageChange(this, () => Title = _l["wallPressure.title"]);
        Kinds = [new(l["wallPressure.kind.soil"], false), new(l["wallPressure.kind.water"], true)];
        _kind = Kinds[0];
        Sides = [new(l["wallPressure.side.outside"], false), new(l["wallPressure.side.inside"], true)];
        _side = Sides[0];
        _case = l["wallPressure.case.default"];
    }

    /// <summary>Verdadeiro na água.</summary>
    public IReadOnlyList<Choice<bool>> Kinds { get; }

    /// <summary>De que lado da parede está a terra ou a água: verdadeiro por dentro, que empurra para fora.</summary>
    public IReadOnlyList<Choice<bool>> Sides { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSoil))]
    private Choice<bool> _kind;

    [ObservableProperty]
    private Choice<bool> _side;

    [ObservableProperty]
    private string _k = 0.5.ToString(CultureInfo.CurrentCulture);

    [ObservableProperty]
    private string _unitWeight = "18";

    [ObservableProperty]
    private string _surcharge = "5";

    /// <summary>Cota do nível, m; vazia = o topo de cada parede.</summary>
    [ObservableProperty]
    private string _level = "";

    /// <summary>Cota do lençol, m; vazia = sem lençol.</summary>
    [ObservableProperty]
    private string _waterLevel = "";

    [ObservableProperty]
    private string _case;

    [ObservableProperty]
    private string _message = "";

    public bool IsSoil => Kind is not { Value: true };

    [RelayCommand]
    private void Apply()
    {
        if (!Optional(Level, out var level) || !Optional(WaterLevel, out var water))
        {
            Message = _l["wallPressure.error.level"];
            return;
        }

        var pressure = IsSoil ? new WallPressure(Number(K), Number(UnitWeight), Number(Surcharge), level, water, Side.Value)
            : new WallPressure(1, WallPressure.Water, 0, level, null, Side.Value);
        var d = _document();
        var walls = _selected().Where(id => d.Plates.TryGetValue(id, out var p) && p.Kind == PlateKind.Wall).ToList();
        if (walls.Count == 0 || pressure.Error() is not null || string.IsNullOrWhiteSpace(Case))
        {
            Message = _l[walls.Count == 0 ? "wallPressure.none" : pressure.Error() ?? "wallPressure.error.case"];
            return;
        }

        _run(WallPressureEdits.Put(walls, Case, pressure));
        var foot = pressure.Loads(d, walls).GroupBy(l => l.Plate).Max(g => Math.Abs(g.Sum(l => l.At(d.Plates[g.Key].Outline.Min(v => v.Z)))));
        Message = _l.Format("wallPressure.done", walls.Count, Case.Trim(), foot.ToString("0.#", _l.Culture));
    }

    // Texto que não é número vira NaN, que a conferência do empuxo recusa dizendo qual campo.
    private static double Number(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;

    private static bool Optional(string text, out double? value)
    {
        value = string.IsNullOrWhiteSpace(text) ? null : Number(text);
        return value is not { } v || double.IsFinite(v);
    }
}
