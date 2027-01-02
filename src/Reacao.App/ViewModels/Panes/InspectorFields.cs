using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Campo do inspetor. Em lote, valores diferentes aparecem vazios com a dica "vários".</summary>
public abstract partial class InspectorField(string label) : ObservableObject
{
    public string Label { get; } = label;
}

/// <summary>Valor só de leitura.</summary>
public sealed partial class ReadOnlyField(string label, string value) : InspectorField(label)
{
    /// <summary>Muda depois quando o valor é calculado fora da tela (elementos da laje).</summary>
    [ObservableProperty] private string _value = value;
}

/// <summary>Aviso na largura toda, em destaque.</summary>
public sealed class WarningField(string text) : InspectorField("")
{
    public string Text { get; } = text;
}

/// <summary>
/// Número ou texto editável. O valor é aplicado no Enter ou ao sair do campo (<see cref="CommitCommand"/>); texto
/// inválido volta ao valor anterior e mostra o erro.
/// </summary>
public sealed partial class TextField : InspectorField
{
    private readonly Func<string, string?> _commit;
    private string _original;

    /// <param name="commit">Aplica o texto; devolve a mensagem de erro, ou nulo se deu certo.</param>
    public TextField(string label, string text, string placeholder, Func<string, string?> commit, string unit = "") : base(label)
    {
        _commit = commit;
        _original = text;
        _text = text;
        Placeholder = placeholder;
        Unit = unit;
    }

    public string Placeholder { get; }

    public string Unit { get; }

    [ObservableProperty]
    private string _text;

    [ObservableProperty]
    private string _error = "";

    [RelayCommand]
    public void Commit()
    {
        if (Text == _original)
            return;
        var error = _commit(Text);
        if (error is null)
        {
            _original = Text;
            Error = "";
        }
        else
        {
            Error = error;
            Text = _original;
        }
    }
}

/// <summary>Lista de escolha; escolher aplica na hora. Em lote, sem escolha quando os valores diferem.</summary>
public sealed partial class ChoiceField : InspectorField
{
    private readonly Action<object> _commit;
    private bool _ready;

    public ChoiceField(string label, IEnumerable<Choice<object>> items, object? current, Action<object> commit, string placeholder = "") : base(label)
    {
        _commit = commit;
        Items = new ObservableCollection<Choice<object>>(items);
        Placeholder = placeholder;
        _selected = Items.FirstOrDefault(i => Equals(i.Value, current));
        _ready = true;
    }

    public ObservableCollection<Choice<object>> Items { get; }

    public string Placeholder { get; }

    [ObservableProperty]
    private Choice<object>? _selected;

    partial void OnSelectedChanged(Choice<object>? value)
    {
        if (_ready && value is not null)
            _commit(value.Value);
    }
}

/// <summary>Valor mostrado com um botão que abre uma escolha (seção do catálogo).</summary>
public sealed class PickerField(string label, string value, string placeholder, Func<Task> pick) : InspectorField(label)
{
    public string Value { get; } = value;

    public string Placeholder { get; } = placeholder;

    public IAsyncRelayCommand PickCommand { get; } = new AsyncRelayCommand(pick);
}

/// <summary>Valor com um botão de ação ao lado (declarar ou desfazer o par de contraventamento).</summary>
public sealed class ActionField(string label, string value, string action, Action run) : InspectorField(label)
{
    public string Value { get; } = value;

    public string Action { get; } = action;

    public IRelayCommand RunCommand { get; } = new RelayCommand(run);
}

/// <summary>Título de um grupo de campos.</summary>
public sealed class HeaderField(string label) : InspectorField(label);

/// <summary>Uma carga do pano: caso, texto (valor, direção e sentido) e os botões de inverter e apagar.</summary>
public sealed record PanelLoadRow(string Text, string CaseName, IRelayCommand Flip, IRelayCommand Delete);

/// <summary>
/// Cargas do pano em todos os casos (avaliação de 05/12, item 2): a lista, com inverter o sentido e apagar, e a linha
/// para acrescentar uma carga num caso, com o valor e a direção (gravidade, +Z, ±X, ±Y).
/// </summary>
public sealed partial class PanelLoadsField : InspectorField
{
    private readonly Func<int, double, int, string?> _add;
    private readonly string _invalid;

    public PanelLoadsField(string label, IReadOnlyList<PanelLoadRow> rows, IReadOnlyList<Choice<int>> cases, int? activeCase,
        IReadOnlyList<Choice<int>> directions, Func<int, double, int, string?> add, string invalid) : base(label)
    {
        _invalid = invalid;
        Rows = rows;
        Cases = cases;
        Directions = directions;
        _add = add;
        _case = cases.FirstOrDefault(c => c.Value == activeCase) ?? cases.FirstOrDefault();
        _direction = directions.FirstOrDefault();
    }

    public IReadOnlyList<PanelLoadRow> Rows { get; }

    public bool HasRows => Rows.Count > 0;

    public IReadOnlyList<Choice<int>> Cases { get; }

    public IReadOnlyList<Choice<int>> Directions { get; }

    [ObservableProperty]
    private Choice<int>? _case;

    [ObservableProperty]
    private Choice<int>? _direction;

    [ObservableProperty]
    private string _magnitude = "";

    [ObservableProperty]
    private string _error = "";

    [RelayCommand]
    private void Add()
    {
        if (Case is null || Direction is null)
            return;
        var t = Magnitude.Trim().Replace(',', '.');
        if (!double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v) || v <= 0)
        {
            Error = _invalid;
            return;
        }

        Error = _add(Case.Value, v, Direction.Value) ?? "";
    }
}
