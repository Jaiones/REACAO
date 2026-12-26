namespace Reacao.App.Commands;

/// <summary>
/// Registro único dos comandos da interface (ADR 0020, decisão 3).
/// </summary>
public sealed class CommandRegistry
{
    /// <summary>Versão atual do aplicativo, comparada com <see cref="AppCommand.AvailableIn"/>.</summary>
    public const string CurrentVersion = "0.2";

    private readonly List<AppCommand> _commands = [];
    private readonly Dictionary<string, AppCommand> _byId = new(StringComparer.Ordinal);

    /// <summary>Todos os comandos, na ordem em que foram registrados.</summary>
    public IReadOnlyList<AppCommand> All => _commands;

    /// <summary>Registra um comando. O identificador precisa ser único.</summary>
    public AppCommand Register(AppCommand command)
    {
        if (!_byId.TryAdd(command.Id, command))
            throw new InvalidOperationException($"Comando registrado duas vezes: {command.Id}");
        _commands.Add(command);
        return command;
    }

    /// <summary>Troca a definição de um comando já registrado (por exemplo, para ligar a ação).</summary>
    public void Replace(AppCommand command)
    {
        if (!_byId.ContainsKey(command.Id))
            throw new KeyNotFoundException(command.Id);
        _byId[command.Id] = command;
        _commands[_commands.FindIndex(c => c.Id == command.Id)] = command;
    }

    /// <summary>Busca um comando pelo identificador.</summary>
    public AppCommand Get(string id) => _byId[id];

    /// <summary>Tenta buscar um comando pelo identificador.</summary>
    public bool TryGet(string id, out AppCommand command) => _byId.TryGetValue(id, out command!);

    /// <summary>Sem projeto aberto (início do programa): só os comandos da aba Arquivo rodam.</summary>
    public bool Locked { get; set; }

    /// <summary>O comando pode rodar agora: pronto, com a condição de uso atendida e fora do bloqueio de início.</summary>
    public bool CanRun(AppCommand command) => command.IsEnabled && (!Locked || command.Tab == RibbonTab.File);

    /// <summary>Executa um comando pronto. Devolve falso se ele não puder ser executado.</summary>
    public bool Run(string id)
    {
        if (!_byId.TryGetValue(id, out var command) || !CanRun(command))
            return false;
        command.Execute!();
        Ran?.Invoke(id);
        return true;
    }

    /// <summary>Depois de cada comando executado (a faixa recolhida se fecha de novo).</summary>
    public event Action<string>? Ran;

    /// <summary>Compara duas versões no formato "maior.menor".</summary>
    public static int CompareVersions(string a, string b)
    {
        var va = Version.Parse(a.Contains('.') ? a : a + ".0");
        var vb = Version.Parse(b.Contains('.') ? b : b + ".0");
        return va.CompareTo(vb);
    }
}
