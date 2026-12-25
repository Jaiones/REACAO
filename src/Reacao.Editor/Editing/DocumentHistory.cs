using Reacao.Editor.Document;

namespace Reacao.Editor.Editing;

/// <summary>
/// Histórico de edições com desfazer e refazer. Guarda os documentos (imutáveis), não diferenças:
/// como as coleções compartilham estrutura, cada passo custa pouco em memória.
/// Uma transação (por exemplo, arrastar um nó) junta vários passos num só.
/// Cada estado tem um número de versão, usado para saber se há alterações não salvas.
/// </summary>
public sealed class DocumentHistory
{
    /// <summary>Limite de passos guardados para desfazer.</summary>
    public const int MaxSteps = 500;

    private readonly LinkedList<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private Transaction? _transaction;
    private long _nextVersion = 1;

    public DocumentHistory(ModelDocument initial)
    {
        Current = initial;
        Version = 0;
    }

    /// <summary>Disparado depois de qualquer mudança do documento atual.</summary>
    public event EventHandler? Changed;

    public ModelDocument Current { get; private set; }

    /// <summary>Versão do documento atual. Muda a cada edição, desfazer ou refazer.</summary>
    public long Version { get; private set; }

    public bool CanUndo => _transaction is null && _undo.Count > 0;

    public bool CanRedo => _transaction is null && _redo.Count > 0;

    /// <summary>Edição que será desfeita, ou nulo.</summary>
    public EditCommand? UndoCommand => CanUndo ? _undo.Last!.Value.Command : null;

    /// <summary>Edição que será refeita, ou nulo.</summary>
    public EditCommand? RedoCommand => CanRedo ? _redo.Peek().Command : null;

    public bool InTransaction => _transaction is not null;

    /// <summary>Aplica uma edição. Devolve falso se ela não mudou o documento.</summary>
    public bool Execute(EditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        var next = command.Apply(Current);
        if (ReferenceEquals(next, Current))
            return false;

        // Objeto apagado sai da camada: um nó ou uma barra nova com o mesmo número não herda a camada (ADR 0026).
        if (!next.LayerAssignments.IsEmpty && LayerEdits.Prune(next) is var pruned && !ReferenceEquals(pruned, next.LayerAssignments))
            next = next with { LayerAssignments = pruned };

        // Registro que aponta para o que foi apagado sai já, como sairia ao salvar.
        next = ModelEdits.DropDangling(next);

        // Grupos de barras: a mudança de uma barra vai para as outras do grupo.
        next = MemberGroupEdits.Sync(Current, next);

        if (_transaction is not null)
        {
            Current = next;
            _transaction.Touched = true;
            Version = _nextVersion++;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        Push(new Step(Current, Version, command));
        Current = next;
        Version = _nextVersion++;
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Undo()
    {
        if (!CanUndo)
            return false;
        var step = _undo.Last!.Value;
        _undo.RemoveLast();
        _redo.Push(new Step(Current, Version, step.Command));
        Current = step.Before;
        Version = step.BeforeVersion;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
            return false;
        var step = _redo.Pop();
        Push(new Step(Current, Version, step.Command));
        Current = step.Before;
        Version = step.BeforeVersion;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Começa uma transação: as edições seguintes viram um passo só no histórico.</summary>
    public void BeginTransaction(string nameKey, params object[] args)
    {
        if (_transaction is not null)
            throw new InvalidOperationException("Já existe uma transação aberta.");
        _transaction = new Transaction(Current, Version, new EditCommand(nameKey, d => d, args));
    }

    /// <summary>Fecha a transação. Devolve falso se nada mudou (nenhum passo é criado).</summary>
    public bool Commit()
    {
        var t = _transaction ?? throw new InvalidOperationException("Não há transação aberta.");
        _transaction = null;
        if (!t.Touched || ReferenceEquals(t.Before, Current))
        {
            Changed?.Invoke(this, EventArgs.Empty);
            return false;
        }

        Push(new Step(t.Before, t.BeforeVersion, t.Command));
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Cancela a transação e volta ao documento de antes dela.</summary>
    public void Cancel()
    {
        var t = _transaction ?? throw new InvalidOperationException("Não há transação aberta.");
        _transaction = null;
        Current = t.Before;
        Version = t.BeforeVersion;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Recomeça o histórico com outro documento (abrir ou novo).</summary>
    public void Reset(ModelDocument document)
    {
        _undo.Clear();
        _redo.Clear();
        _transaction = null;
        Current = document;
        Version = _nextVersion++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Passos que ficam mesmo com a memória apertada.</summary>
    public const int MinSteps = 20;

    /// <summary>
    /// Verdadeiro quando a memória está apertada. Num modelo grande, trocar a seção de todas as barras guarda ~12 MB por
    /// passo (47 mil barras); com o padrão, passa da metade da memória disponível depois da última coleta.
    /// </summary>
    public Func<bool> MemoryTight { get; set; } = () =>
        GC.GetGCMemoryInfo() is { TotalAvailableMemoryBytes: > 0 } info && info.HeapSizeBytes > info.TotalAvailableMemoryBytes / 2;

    private void Push(Step step)
    {
        _undo.AddLast(step);
        if (_undo.Count > MaxSteps)
            _undo.RemoveFirst();
        // Memória apertada: os passos mais antigos saem (um quarto de cada vez) antes que falte memória e o programa caia.
        if (_undo.Count > MinSteps && MemoryTight())
            for (var drop = Math.Max(1, (_undo.Count - MinSteps) / 4); drop > 0; drop--)
                _undo.RemoveFirst();
    }

    private sealed record Step(ModelDocument Before, long BeforeVersion, EditCommand Command);

    private sealed class Transaction(ModelDocument before, long beforeVersion, EditCommand command)
    {
        public ModelDocument Before { get; } = before;
        public long BeforeVersion { get; } = beforeVersion;
        public EditCommand Command { get; } = command;
        public bool Touched { get; set; }
    }
}
