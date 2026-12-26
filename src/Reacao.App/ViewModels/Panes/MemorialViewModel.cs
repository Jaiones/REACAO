using Reacao.Connections.Design;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Design;
using Reacao.Codes.Memorial;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;

using Reacao.App.ViewModels;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Memorial e apostila (roteiro 10.2b): escolhe o nível do documento (ADR 0019), verifica as barras de aço e de concreto
/// com os resultados do último cálculo e grava o HTML da <see cref="ApostilaDocument"/>, que abre no navegador (o PDF
/// sai pela impressão dele). No nível apostila entra a barra de exemplo da análise (<see cref="MemberWalkthroughBuilder"/>).
/// </summary>
public sealed partial class MemorialViewModel : Document
{
    private readonly Localizer _l;

    public MemorialViewModel(Localizer l)
    {
        _l = l;
        Id = "Memorial";
        CanClose = true;
        CanFloat = true;
        Title = l["memorial.title"];
        l.OnLanguageChange(this, () => Title = _l["memorial.title"]);
        Levels = Enum.GetValues<ApostilaLevel>().Select(v => new Choice<ApostilaLevel>(l["memorial.level." + v], v)).ToList();
        Level = Levels[1];
    }

    public IReadOnlyList<Choice<ApostilaLevel>> Levels { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTutorial))]
    [NotifyPropertyChangedFor(nameof(IsSummary))]
    private Choice<ApostilaLevel>? _level;

    public bool IsTutorial => Level?.Value == ApostilaLevel.Tutorial;

    public bool IsSummary => Level?.Value == ApostilaLevel.Summary;

    /// <summary>No resumido, o memorial técnico completo vai junto, como anexo depois da assinatura.</summary>
    [ObservableProperty]
    private bool _withAnnex;

    /// <summary>Barra de exemplo da análise no nível apostila; vazia escolhe a de maior aproveitamento.</summary>
    [ObservableProperty]
    private string _exampleMember = "";

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Resultados do último cálculo e o modelo do documento (números como o usuário vê): os mesmos objetos enquanto nada mudar.</summary>
    public Func<(ResultSet Set, StructuralModel Document)>? Source { get; init; }

    /// <summary>Monta o memorial (padrão: <see cref="Reacao.Editor.Reports.ProjectMemorial.Build"/>); a janela passa a montagem guardada.</summary>
    public MemorialBuild? Builder { get; init; }

    /// <summary>Quem mostra o andamento e o Cancelar (a janela principal); sem janela, roda direto.</summary>
    public ILongWork Work { get; init; } = DirectWork.Instance;

    /// <summary>Pergunta onde gravar o HTML (nulo: cancelado).</summary>
    public Func<string, Task<string?>>? PickPath { get; init; }

    /// <summary>Pergunta onde gravar o PDF (nulo: cancelado).</summary>
    public Func<string, Task<string?>>? PickPdfPath { get; init; }

    /// <summary>Abre o arquivo gravado no navegador.</summary>
    public Action<string>? OpenFile { get; init; }

    /// <summary>
    /// Pergunta, com a lista do que falta na capa, se o usuário quer preencher os dados do projeto antes (true) ou gerar
    /// assim mesmo (false). Sem ela, gera direto.
    /// </summary>
    public Func<string, Task<bool>>? AskFillCover { get; init; }

    /// <summary>Abre Configuração > Dados do projeto.</summary>
    public Action? OpenProjectData { get; init; }

    /// <summary>Campos da capa em branco, na ordem em que aparecem nela.</summary>
    public IReadOnlyList<string> MissingCover(Reacao.Core.Model.ProjectInfo p) =>
        new[] { ("work", p.Work), ("client", p.Client), ("location", p.Location), ("engineer", p.Engineer), ("registration", p.Registration), ("revision", p.Revision), ("date", p.Date) }
            .Where(f => string.IsNullOrWhiteSpace(f.Item2)).Select(f => _l["memorial.cover." + f.Item1]).ToList();

    /// <summary>Monta o documento; separado para os testes.</summary>
    public async Task<ApostilaDocument?> BuildAsync()
    {
        if (Source?.Invoke() is not { Set.Model: not null } source)
        {
            Message = _l["memorial.noResults"];
            return null;
        }

        var (set, model) = source;
        var level = Level?.Value ?? ApostilaLevel.Technical;
        int? chosen = int.TryParse(ExampleMember.Trim(), out var id) ? id : null;
        IsBusy = true;
        Message = _l["memorial.running"];
        try
        {
            var build = Builder ?? Reacao.Editor.Reports.ProjectMemorial.BuildWithProgress;
            return await Work.RunAsync(_l["progress.stage.memorial"], (progress, token) => build(model, set, level, chosen, progress, token));
        }
        catch (OperationCanceledException)
        {
            Message = _l["checks.cancelled"];
            return null;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool _abandoned;

    /// <summary>Tela fechada: o memorial que ainda está sendo montado não pergunta onde gravar.</summary>
    public void Abandon() => _abandoned = true;

    [RelayCommand]
    private Task Generate() => SaveAsync(pdf: false);

    /// <summary>PDF direto, sem passar pela impressão do navegador (o mesmo conteúdo do HTML).</summary>
    [RelayCommand]
    private Task GeneratePdf() => SaveAsync(pdf: true);

    private async Task SaveAsync(bool pdf)
    {
        var pick = pdf ? PickPdfPath : PickPath;
        var before = Source?.Invoke();
        var doc = await BuildAsync();
        if (doc is null || pick is null || _abandoned)
            return;
        var now = Source?.Invoke();
        if (!ReferenceEquals(before?.Set, now?.Set) || !ReferenceEquals(before?.Document, now?.Document))
        {
            Message = _l["memorial.changed"];
            return;
        }

        // Ninguém entrega capa em branco sem saber: avisa o que falta e leva aos dados do projeto.
        if (AskFillCover is not null && MissingCover(doc.Project) is { Count: > 0 } missing
            && await AskFillCover(_l.Format("memorial.cover.missing", string.Join(", ", missing))))
        {
            OpenProjectData?.Invoke();
            Message = _l["memorial.cover.opened"];
            return;
        }

        doc = doc with { Annex = WithAnnex && doc.Level == ApostilaLevel.Summary };
        var path = await pick(_l["memorial.fileName." + doc.Level]);
        if (path is null)
        {
            Message = "";
            return;
        }

        try
        {
            if (pdf)
            {
                var html = doc.ToHtml();
                await Task.Run(() =>
                {
                    using var file = File.Create(path);
                    Reacao.App.Services.MemorialPdf.Write(html, file);
                });
            }
            else
                await File.WriteAllTextAsync(path, doc.ToHtml(), new System.Text.UTF8Encoding(true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Message = e.Message;
            return;
        }

        Message = _l.Format("memorial.saved", path, doc.Elements.Count);
        OpenFile?.Invoke(path);
    }
}
