namespace Reacao.App.Services;

/// <summary>Resposta à pergunta de salvar antes de continuar.</summary>
public enum SaveChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>Janelas de diálogo. Separadas para os view-models serem testados sem tela.</summary>
public interface IDialogs
{
    /// <summary>"O projeto tem alterações não salvas": salvar, não salvar ou cancelar.</summary>
    Task<SaveChoice> AskSaveChangesAsync(string projectName);

    /// <summary>Mensagem de erro com um botão OK.</summary>
    Task ShowErrorAsync(string title, string message);

    /// <summary>Escolha de seção no catálogo; nulo se o usuário cancelar.</summary>
    /// <param name="composite">Seção composta atual (formato 11): a janela reabre na disposição gravada.</param>
    Task<Reacao.Core.Model.Section?> PickSectionAsync(string? current, Reacao.Core.Model.CatalogReference? composite = null, bool lying = false);

    /// <summary>Janelinha de troca de perfil pela família do catálogo; devolve a seção escolhida ou nulo.</summary>
    Task<Reacao.Core.Model.Section?> PickReplacementAsync(ViewModels.Panes.ProfileSwapViewModel swap) =>
        Task.FromResult<Reacao.Core.Model.Section?>(null);

    /// <summary>Janela da troca pelo mais leve por grupo; verdadeiro quando o usuário aplica.</summary>
    Task<bool> ConfirmGroupOptimizationAsync(ViewModels.Panes.GroupOptimizeViewModel optimize) => Task.FromResult(false);

    /// <summary>Conferência das seções da proposta; verdadeiro para aplicar as trocas marcadas.</summary>
    Task<bool> ConfirmSectionReviewAsync(ViewModels.Panes.SectionReviewViewModel review) => Task.FromResult(false);

    /// <summary>Quadro do cálculo anterior ao lado do atual.</summary>
    Task ShowRunComparisonAsync(string title, IReadOnlyList<ViewModels.RunComparisonRow> rows) => Task.CompletedTask;

    /// <summary>Pergunta de sim ou não; verdadeiro só quando o usuário escolhe <paramref name="yes"/>.</summary>
    Task<bool> AskYesNoAsync(string title, string message, string yes, string no) => Task.FromResult(false);
}

/// <summary>Seleção de arquivos .reacao. Devolve nulo se o usuário cancelar.</summary>
public interface IFileDialogs
{
    Task<string?> PickOpenAsync();

    Task<string?> PickSaveAsync(string suggestedName);

    /// <summary>Escolhe um desenho DWG ou DXF para a máscara de lançamento.</summary>
    Task<string?> PickDrawingAsync() => Task.FromResult<string?>(null);

    /// <summary>Escolhe onde gravar uma planilha CSV (exportação dos resultados).</summary>
    Task<string?> PickCsvSaveAsync(string suggestedName) => Task.FromResult<string?>(null);

    /// <summary>Escolhe um arquivo de troca (extensão sem ponto: ifc, dxf, csv) para importar.</summary>
    Task<string?> PickExchangeOpenAsync(string extension) => Task.FromResult<string?>(null);

    /// <summary>Escolhe onde gravar um arquivo de troca (extensão sem ponto: ifc, dxf, csv).</summary>
    Task<string?> PickExchangeSaveAsync(string suggestedName, string extension) => Task.FromResult<string?>(null);
}

/// <summary>Sem tela: não salva, não escolhe arquivo, ignora erros. Usada quando nada for informado.</summary>
public sealed class NullDialogs : IDialogs, IFileDialogs
{
    public static NullDialogs Instance { get; } = new();

    public Task<SaveChoice> AskSaveChangesAsync(string projectName) => Task.FromResult(SaveChoice.Cancel);

    public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

    public Task<Reacao.Core.Model.Section?> PickSectionAsync(string? current, Reacao.Core.Model.CatalogReference? composite = null, bool lying = false) =>
        Task.FromResult<Reacao.Core.Model.Section?>(null);

    public Task<string?> PickOpenAsync() => Task.FromResult<string?>(null);

    public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
}
