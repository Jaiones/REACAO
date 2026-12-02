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
public sealed class ReadOnlyField(string label, string value) : InspectorField(label)
{
    public string Value { get; } = value;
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

/// <summary>Título de um grupo de campos.</summary>
public sealed class HeaderField(string label) : InspectorField(label);
