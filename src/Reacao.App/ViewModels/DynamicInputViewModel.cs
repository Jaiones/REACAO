using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

/// <summary>Um campo da entrada dinâmica (comprimento, ângulo, ΔX…).</summary>
public sealed partial class DynamicField(string key, string label, string unit) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    public string Unit { get; } = unit;

    [ObservableProperty]
    private string _text = "";
}

/// <summary>Botão de um modo da entrada dinâmica.</summary>
public sealed partial class DynamicModeChoice(DynamicInputMode mode, string label, string tip) : ObservableObject
{
    public DynamicInputMode Mode { get; } = mode;

    public string Label { get; } = label;

    public string Tip { get; } = tip;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Entrada dinâmica junto do cursor, como no CYPE 3D (tela de 08/12, item 2): comprimento, comprimento e ângulo,
/// deslocamento ou coordenadas. Enter põe o ponto pela ferramenta ativa. A conta fica em <see cref="DynamicInput"/>.
/// </summary>
public sealed partial class DynamicInputViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly InteractionState _i;
    private readonly Func<WorkPlane?> _plane;
    private readonly Func<Vec3, WorkPlane, bool> _place;
    private readonly Action<string> _message;

    public DynamicInputViewModel(Localizer l, InteractionState interaction, Func<WorkPlane?> plane, Func<Vec3, WorkPlane, bool> place,
        Action<string> message)
    {
        _l = l;
        _i = interaction;
        _plane = plane;
        _place = place;
        _message = message;
        foreach (var m in Enum.GetValues<DynamicInputMode>())
            Modes.Add(new DynamicModeChoice(m, l["dyn.mode." + m], l["dyn.mode." + m + ".tip"]));
        Mode = DynamicInputMode.Length;
        OnModeChanged(Mode);
    }

    /// <summary>Unidades de exibição: os comprimentos se digitam nelas (padrão m).</summary>
    public Func<DisplayUnits> Units
    {
        get => _units;
        init
        {
            _units = value;
            Refresh();
        }
    }

    private Func<DisplayUnits> _units = () => DisplayUnits.Default;

    /// <summary>Troca de unidades: refaz os campos com o símbolo novo.</summary>
    public void Refresh() => OnModeChanged(Mode);

    public ObservableCollection<DynamicModeChoice> Modes { get; } = [];

    public ObservableCollection<DynamicField> Fields { get; } = [];

    [ObservableProperty]
    private DynamicInputMode _mode;

    [RelayCommand]
    public void SelectMode(DynamicModeChoice choice) => Mode = choice.Mode;

    partial void OnModeChanged(DynamicInputMode value)
    {
        foreach (var m in Modes)
            m.IsSelected = m.Mode == value;
        Fields.Clear();
        foreach (var key in DynamicInput.Fields(value))
            Fields.Add(new DynamicField(key, _l["dyn.field." + key], key == "angle" ? "°" : Units().LengthSymbol));
    }

    /// <summary>Enter: calcula o ponto e entrega à ferramenta; com erro, diz o motivo e deixa os campos.</summary>
    public bool Submit()
    {
        if (_plane() is not { } plane)
            return false;
        var r = DynamicInput.Place(Mode, Fields.Select(f => f.Text).ToList(), _i.LastPoint, _i.CursorPoint, plane, Units().MetersPerUnit);
        if (!r.Ok)
        {
            _message(_l[r.ErrorKey!]);
            return false;
        }

        foreach (var f in Fields)
            f.Text = "";
        return _place(r.Point!.Value, plane);
    }
}
