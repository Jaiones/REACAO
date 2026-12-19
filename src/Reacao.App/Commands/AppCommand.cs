namespace Reacao.App.Commands;

/// <summary>
/// Estado de um comando no roteiro (ADR 0020, decisão 7).
/// </summary>
public enum CommandStatus
{
    /// <summary>Pronto: tem ação e pode ser usado.</summary>
    Ready,

    /// <summary>Previsto para a versão atual, ainda em desenvolvimento. Aparece desabilitado.</summary>
    InDevelopment,

    /// <summary>Previsto para uma versão futura. Aparece apagado, com a etiqueta da versão.</summary>
    Planned,
}

/// <summary>Tamanho do botão na faixa.</summary>
public enum CommandSize
{
    Large,
    Small,
}

/// <summary>
/// Comando da interface. É a fonte única para a faixa de abas, a barra de acesso rápido,
/// os atalhos e a busca de comandos (ADR 0020, decisão 3).
/// </summary>
/// <param name="Id">Identificador estável, por exemplo <c>file.open</c>.</param>
/// <param name="Tab">Aba da faixa onde o comando aparece.</param>
/// <param name="Group">Chave do texto do grupo dentro da aba.</param>
/// <param name="LabelKey">Chave do rótulo nos dicionários de idioma.</param>
/// <param name="Icon">Chave do ícone (geometria) em <c>Themes/Icons.axaml</c>.</param>
/// <param name="Status">Estado no roteiro.</param>
/// <param name="AvailableIn">Versão em que o comando fica pronto, por exemplo <c>0.4</c>.</param>
public sealed record AppCommand(
    string Id,
    RibbonTab Tab,
    string Group,
    string LabelKey,
    string Icon,
    CommandStatus Status,
    string AvailableIn)
{
    /// <summary>Ação do comando. Só comandos prontos têm ação.</summary>
    public Action? Execute { get; init; }

    /// <summary>Tamanho do botão na faixa.</summary>
    public CommandSize Size { get; init; } = CommandSize.Large;

    /// <summary>Atalho de teclado, no formato do Avalonia (por exemplo <c>Ctrl+S</c>).</summary>
    public string? Gesture { get; init; }

    /// <summary>Chave da descrição longa usada na dica de ferramenta.</summary>
    public string? TooltipKey { get; init; }

    /// <summary>O comando também aparece na barra de acesso rápido.</summary>
    public bool InQuickAccess { get; init; }

    /// <summary>Condição de uso no momento (por exemplo, há o que desfazer). Nulo: sempre.</summary>
    public Func<bool>? CanExecute { get; init; }

    /// <summary>Texto extra da dica no momento (por exemplo, "Desfazer: mover 2 nós"). Nulo: nenhum.</summary>
    public Func<string?>? Detail { get; init; }

    /// <summary>Itens do menu do botão (seta ▾): chave do texto, ação e ícone.</summary>
    public IReadOnlyList<MenuEntry> Menu { get; init; } = [];

    /// <summary>Menu montado na hora (arquivos recentes): texto pronto e ação. Refeito a cada atualização da faixa.</summary>
    public Func<IReadOnlyList<(string Label, Action Run)>>? DynamicMenu { get; init; }

    /// <summary>O botão grande também abre o menu, em vez de executar (Nova vista).</summary>
    public bool MenuOnly { get; init; }

    /// <summary>Aparece na faixa; falso: só na busca de comandos e nos atalhos.</summary>
    public bool InRibbon { get; init; } = true;

    /// <summary>Está pronto e tem ação (não depende do momento).</summary>
    public bool IsAvailable => Status == CommandStatus.Ready && Execute is not null;

    /// <summary>Pode ser executado agora.</summary>
    public bool IsEnabled => IsAvailable && (CanExecute?.Invoke() ?? true);
}

/// <summary>Item do menu ▾ de um comando: chave do texto, ação e chave do ícone (sem o "Icon.").</summary>
public sealed record MenuEntry(string LabelKey, Action Run, string? Icon = null);

/// <summary>Abas da faixa, na ordem do fluxo de trabalho.</summary>
public enum RibbonTab
{
    File,
    Criteria,
    View,
    Model,
    Loads,
    Analysis,
    Results,
}
