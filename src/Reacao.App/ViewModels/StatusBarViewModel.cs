using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.App.Localization;

namespace Reacao.App.ViewModels;

/// <summary>Botão de liga/desliga da barra de status (estado só de tela).</summary>
public sealed partial class StatusToggleViewModel(string key, string icon, bool isOn, bool startsGroup = false) : ObservableObject
{
    /// <summary>Chave do texto e identificador do botão.</summary>
    public string Key { get; } = key;

    public string Icon { get; } = icon;

    /// <summary>Começa um novo grupo (separador antes).</summary>
    public bool StartsGroup { get; } = startsGroup;

    [ObservableProperty]
    private string _label = "";

    /// <summary>Explicação ao parar o mouse, quando o botão tem uma.</summary>
    [ObservableProperty]
    private string? _tip;

    [ObservableProperty]
    private bool _isOn = isOn;
}

/// <summary>Situação dos resultados, mostrada na barra de título (React Structures: nenhum, disponível, desatualizado).</summary>
public enum ResultsState
{
    None,
    Available,
    Outdated,
}

/// <summary>
/// Barra de status: coordenadas do cursor, mensagem, ajudas de desenho e de exibição, unidades e memória em uso.
/// Tema e idioma ficam só na aba Arquivo (avaliação de 05/12, item 11).
/// As ajudas de desenho só guardam o estado nesta etapa; o comportamento entra nos itens 3 e 4 do roteiro.
/// </summary>
public sealed partial class StatusBarViewModel : ObservableObject
{
    private readonly Localizer _l;

    public StatusBarViewModel(Localizer l)
    {
        _l = l;
        Toggles =
        [
            new("status.grid", "grid", true),
            new("status.snap", "snap", true),
            new("status.dynamicInput", "dynamicInput", false),
            new("status.ortho", "ortho", false),
            new("status.crossNodes", "crossNode", true),
            new("status.profiles", "beam", true, startsGroup: true),
            new("status.supports", "support", true),
            new("status.nodeNumbers", "node", false),
            new("status.names", "names", true),
            new("status.joints", "release", true),
            new("status.loads", "loadMember", false),
            new("status.layerColors", "layers", true),
            new("status.plateMesh", "slab", false),
            new("status.underlay", "dwg", true),
        ];
        Refresh();
        _l.LanguageChanged += (_, _) => Refresh();
    }

    public IReadOnlyList<StatusToggleViewModel> Toggles { get; }

    [ObservableProperty]
    private string _units = "kN · m · °C";

    [ObservableProperty]
    private string _cursor = "";

    [ObservableProperty]
    private string _analysis = "";


    /// <summary>Memória em uso pelo programa (conjunto de trabalho), atualizada pela janela a cada poucos segundos.</summary>
    [ObservableProperty]
    private string _memory = "";

    public void UpdateMemory(long bytes) => Memory = _l.Format("status.memory", (bytes / (1024.0 * 1024.0)).ToString("0", _l.Culture));

    /// <summary>Troca o estado de um botão pela chave.</summary>
    public void Toggle(string key)
    {
        var t = Toggles.First(t => t.Key == key);
        t.IsOn = !t.IsOn;
    }

    private void Refresh()
    {
        foreach (var t in Toggles)
        {
            t.Label = _l[t.Key];
            t.Tip = _l.Has(t.Key + ".tip") ? _l[t.Key + ".tip"] : null;
        }

        Cursor = _l["status.cursorNone"];
        Analysis = _l["status.noAnalysis"];
    }
}
