using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Session;

/// <summary>
/// Projeto aberto: documento com histórico, caminho do arquivo e alterações não salvas.
/// Ler e gravar passam pelo <see cref="ModelFile"/> do núcleo, via <see cref="ModelBridge"/>.
/// </summary>
public sealed class DocumentSession
{
    private long _savedVersion;

    public DocumentSession()
    {
        History = new DocumentHistory(ModelDocument.Empty());
        History.Changed += (_, _) =>
        {
            RegisterDocumentProfiles();
            Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>Disparado depois de qualquer mudança: documento, arquivo ou situação de salvamento.</summary>
    public event EventHandler? Changed;

    /// <summary>Outro projeto vai entrar no lugar do atual (novo ou aberto): hora de soltar o que era só dele.</summary>
    public event EventHandler? Replacing;

    public DocumentHistory History { get; }

    public ModelDocument Document => History.Current;

    /// <summary>Caminho do arquivo, ou nulo para um projeto ainda não salvo.</summary>
    public string? FilePath { get; private set; }

    /// <summary>Nome mostrado: o do arquivo, sem extensão, ou nulo se não salvo.</summary>
    public string? FileName => FilePath is null ? null : Path.GetFileNameWithoutExtension(FilePath);

    /// <summary>Há alterações depois da última vez que o arquivo foi aberto ou salvo.</summary>
    public bool IsDirty => History.Version != _savedVersion;

    /// <summary>Projeto novo, vazio.</summary>
    public void New(ModelSpace space = ModelSpace.Space, Func<ModelDocument, ModelDocument>? start = null)
    {
        Replacing?.Invoke(this, EventArgs.Empty);
        FilePath = null;
        Profiles.SetFromFile([]);
        var empty = ModelDocument.Empty(space);
        History.Reset(start is null ? empty : start(empty));
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Abre um arquivo <c>.reacao</c>. Erros de leitura chegam como <see cref="InvalidDataException"/> ou <see cref="IOException"/>.</summary>
    public void Open(string path)
    {
        var document = Read(File.ReadAllText(path), out var migration);
        Load(document, path);
        _older = migration is null ? null : (Path.GetFullPath(path), migration.FromVersion);
        RecheckPunching = migration is { FromVersion: < 45 } && Results.SlabChecks.PunchingWasWrong(BuildModel());
        var format = migration?.FromVersion ?? Core.IO.ModelFile.FormatVersion;
        var model = BuildModel();
        SafetyRedo = SafetyFixes.Missing(format, model);
        SafetyMaybe = SafetyFixes.Uncertain(format, model);
    }

    /// <summary>O usuário diz que já refez o que o aviso pede: o projeto passa ao nível atual (um passo do desfazer; vale ao salvar).</summary>
    public void MarkSafetyFixesDone()
    {
        History.Execute(new EditCommand("edit.safetyFixes.done", d => d with { SavedFixLevel = SafetyFixLevel.Current }));
        SafetyRedo = [];
        SafetyMaybe = [];
    }

    /// <summary>Correções do mesmo formato do arquivo aberto: pode ter sido gravado antes delas.</summary>
    public IReadOnlyList<SafetyFixes.Fix> SafetyMaybe { get; private set; } = [];

    /// <summary>Correções contra a segurança que entraram depois que o arquivo aberto foi gravado, e o que refazer.</summary>
    public IReadOnlyList<SafetyFixes.Fix> SafetyRedo { get; private set; } = [];

    /// <summary>O arquivo aberto é da época em que a punção de alguns pilares saía com força zero: verificar de novo.</summary>
    public bool RecheckPunching { get; private set; }

    // Arquivo aberto que estava num formato anterior: antes de o primeiro Salvar trocá-lo pelo formato atual, o original
    // fica guardado ao lado (uma atualização com defeito não pode levar o projeto do usuário).
    private (string Path, int Format)? _older;

    /// <summary>Cópia do arquivo no formato antigo feita pelo último Salvar, ou nulo se não houve.</summary>
    public string? LastBackup { get; private set; }

    /// <summary>Nome da cópia guardada de um arquivo de formato anterior: <c>nome.formato-NN.reacao</c>, na mesma pasta.</summary>
    public static string BackupPath(string path, int format) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, $"{Path.GetFileNameWithoutExtension(path)}.formato-{format:00}{Path.GetExtension(path)}");

    /// <summary>Abre um modelo a partir do texto JSON (exemplos embutidos). Fica como projeto não salvo.</summary>
    public void OpenJson(string json) => Load(Read(json), null);

    /// <summary>Abre uma cópia recuperada: sem arquivo e já com alterações, para que fechar sem salvar pergunte antes.</summary>
    public void OpenRecovered(string json)
    {
        Load(Read(json), null);
        _savedVersion = -1;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Seções de aço ligadas ao catálogo na última abertura (e as que ficaram sem par), para avisar o usuário.</summary>
    public Catalog.CatalogLinkReport LastCatalogLinks { get; private set; } = Catalog.CatalogLinkReport.None;

    // O arquivo é lido e gravado só pelo núcleo (ModelFile, formato 4 com os dados gerais do projeto, ADR 0047). Seções
    // sem referência ao catálogo (arquivos antigos, importados) são ligadas aqui; a referência entra no próximo Salvar.
    private ModelDocument Read(string json) => Read(json, out _);

    private ModelDocument Read(string json, out FileMigration? migration)
    {
        var model = ModelFile.FromJson(json, out migration);
        // Perfis do usuário que vieram no arquivo: registrados antes de ligar as seções ao catálogo.
        Profiles.SetFromFile(model.ProfileDefinitions.Select(Catalog.UserProfiles.FromDefinition).ToList());
        var (document, report) = Catalog.CatalogLinks.Link(ModelBridge.FromModel(model));
        LastCatalogLinks = report;
        return document;
    }

    // Perfil cadastrado no documento por uma proposta do assistente: entra nos do arquivo, para a tela, o desenho e a
    // verificação acharem as cotas como as de um perfil que veio no arquivo.
    private void RegisterDocumentProfiles()
    {
        var known = Profiles.FromFile;
        var added = Document.ProfileDefinitions.Where(p => known.All(k => k.Designation != p.Designation)).ToList();
        if (added.Count > 0)
            Profiles.SetFromFile([.. known, .. added.Select(Catalog.UserProfiles.FromDefinition)]);
    }

    private string Write(ModelDocument document) => ModelFile.ToJson(ModelBridge.ToModel(Catalog.UserProfiles.WithDefinitions(document, Profiles)));

    /// <summary>
    /// Cadastro de perfis do usuário que a sessão usa para gravar e abrir os perfis do arquivo. Cada sessão tem o seu,
    /// com o cadastro do computador lido do <see cref="Catalog.UserProfileRegistry.Shared"/>: abrir um arquivo não troca
    /// os perfis de outra sessão. A janela do programa passa o Shared.
    /// </summary>
    public Catalog.UserProfileRegistry Profiles { get; init; } = new(Catalog.UserProfileRegistry.Shared);

    /// <summary>Salva no arquivo atual ou no caminho informado (Salvar como).</summary>
    public void Save(string? path = null)
    {
        var target = path ?? FilePath ?? throw new InvalidOperationException("Projeto sem arquivo: use Salvar como.");
        var json = Write(Document);
        try
        {
            ModelFile.FromJson(json); // o que a leitura recusa não substitui o arquivo bom (caso do vento com V0 = 0, #833)
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"O projeto não foi salvo porque o arquivo não abriria de volta: {e.Message} O arquivo anterior ficou como estava.", e);
        }

        LastBackup = null;
        if (_older is var (oldPath, format) && string.Equals(Path.GetFullPath(target), oldPath, StringComparison.Ordinal) && File.Exists(oldPath))
        {
            var backup = BackupPath(oldPath, format);
            if (!File.Exists(backup))
            {
                File.Copy(oldPath, backup);
                LastBackup = backup;
            }
        }

        WriteSafely(target, json);
        _older = null;

        FilePath = target;
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Grava <paramref name="text"/> em <paramref name="target"/> sem deixar o arquivo pela metade: escreve num temporário
    /// na mesma pasta, força a ida ao disco e só então troca. Se algo falhar, o arquivo anterior fica como estava e o
    /// temporário é apagado.
    /// </summary>
    public static void WriteSafely(string target, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(target))!;
        var temp = Path.Combine(dir, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(text);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, target, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Modelo do núcleo para calcular ou validar.</summary>
    public StructuralModel BuildModel() => ModelBridge.ToModel(Catalog.UserProfiles.WithDefinitions(Document, Profiles));

    private void Load(ModelDocument document, string? path)
    {
        Replacing?.Invoke(this, EventArgs.Empty);
        _older = null;
        SafetyRedo = [];
        SafetyMaybe = [];
        FilePath = path;
        History.Reset(document);
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
