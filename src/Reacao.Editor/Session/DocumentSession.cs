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
        History.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Disparado depois de qualquer mudança: documento, arquivo ou situação de salvamento.</summary>
    public event EventHandler? Changed;

    public DocumentHistory History { get; }

    public ModelDocument Document => History.Current;

    /// <summary>Caminho do arquivo, ou nulo para um projeto ainda não salvo.</summary>
    public string? FilePath { get; private set; }

    /// <summary>Nome mostrado: o do arquivo, sem extensão, ou nulo se não salvo.</summary>
    public string? FileName => FilePath is null ? null : Path.GetFileNameWithoutExtension(FilePath);

    /// <summary>Há alterações depois da última vez que o arquivo foi aberto ou salvo.</summary>
    public bool IsDirty => History.Version != _savedVersion;

    /// <summary>Projeto novo, vazio.</summary>
    public void New(ModelSpace space = ModelSpace.Space)
    {
        FilePath = null;
        History.Reset(ModelDocument.Empty(space));
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Abre um arquivo <c>.reacao</c>. Erros de leitura chegam como <see cref="InvalidDataException"/> ou <see cref="IOException"/>.</summary>
    public void Open(string path) => Load(Read(File.ReadAllText(path)), path);

    /// <summary>Abre um modelo a partir do texto JSON (exemplos embutidos). Fica como projeto não salvo.</summary>
    public void OpenJson(string json) => Load(Read(json), null);

    /// <summary>Nome do bloco provisório com os dados gerais do projeto no .reacao (ADR 0021).</summary>
    public const string ProjectBlock = "projeto";

    /// <summary>Lê o arquivo: o modelo pelo núcleo e o bloco "projeto" (se houver) pela sessão.</summary>
    public static ModelDocument Read(string json)
    {
        System.Text.Json.Nodes.JsonObject? root;
        try
        {
            root = System.Text.Json.Nodes.JsonNode.Parse(json) as System.Text.Json.Nodes.JsonObject;
        }
        catch (System.Text.Json.JsonException e)
        {
            throw new InvalidDataException("O arquivo não é um modelo do Reação válido: " + e.Message, e);
        }

        if (root is null)
            throw new InvalidDataException("O arquivo não é um modelo do Reação.");
        var info = new ProjectInfo();
        if (root[ProjectBlock] is System.Text.Json.Nodes.JsonObject p)
        {
            string Get(string k) => p[k]?.GetValue<string>() ?? "";
            info = new ProjectInfo
            {
                Work = Get("obra"), Client = Get("cliente"), Location = Get("local"), Engineer = Get("responsavel"),
                Registration = Get("registro"), Revision = Get("revisao"), Date = Get("data"), Description = Get("descricao"),
            };
            root.Remove(ProjectBlock);
            json = root.ToJsonString();
        }

        return ModelBridge.FromModel(ModelFile.FromJson(json)) with { Project = info };
    }

    /// <summary>Texto do arquivo: o JSON do núcleo mais o bloco "projeto" quando há dados gerais.</summary>
    public static string Write(ModelDocument document)
    {
        var json = ModelFile.ToJson(ModelBridge.ToModel(document));
        var p = document.Project;
        if (p.IsEmpty)
            return json;
        var root = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
        root[ProjectBlock] = new System.Text.Json.Nodes.JsonObject
        {
            ["obra"] = p.Work, ["cliente"] = p.Client, ["local"] = p.Location, ["responsavel"] = p.Engineer,
            ["registro"] = p.Registration, ["revisao"] = p.Revision, ["data"] = p.Date, ["descricao"] = p.Description,
        };
        return root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Salva no arquivo atual ou no caminho informado (Salvar como).</summary>
    public void Save(string? path = null)
    {
        var target = path ?? FilePath ?? throw new InvalidOperationException("Projeto sem arquivo: use Salvar como.");
        var json = Write(Document);

        // Grava num arquivo temporário e troca no fim, para não deixar o projeto pela metade se algo falhar.
        var dir = Path.GetDirectoryName(Path.GetFullPath(target))!;
        var temp = Path.Combine(dir, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(temp, json);
        File.Move(temp, target, overwrite: true);

        FilePath = target;
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Modelo do núcleo para calcular ou validar.</summary>
    public StructuralModel BuildModel() => ModelBridge.ToModel(Document);

    private void Load(ModelDocument document, string? path)
    {
        FilePath = path;
        History.Reset(document);
        _savedVersion = History.Version;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
