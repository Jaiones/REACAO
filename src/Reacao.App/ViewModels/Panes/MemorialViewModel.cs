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
        l.LanguageChanged += (_, _) => Title = _l["memorial.title"];
        Levels = Enum.GetValues<ApostilaLevel>().Select(v => new Choice<ApostilaLevel>(l["memorial.level." + v], v)).ToList();
        Level = Levels[1];
    }

    public IReadOnlyList<Choice<ApostilaLevel>> Levels { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTutorial))]
    private Choice<ApostilaLevel>? _level;

    public bool IsTutorial => Level?.Value == ApostilaLevel.Tutorial;

    /// <summary>Barra de exemplo da análise no nível apostila; vazia escolhe a de maior aproveitamento.</summary>
    [ObservableProperty]
    private string _exampleMember = "";

    [ObservableProperty]
    private string _message = "";

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Resultados do último cálculo e o modelo do documento (números como o usuário vê).</summary>
    public Func<(ResultSet Set, StructuralModel Document)>? Source { get; init; }

    /// <summary>Pergunta onde gravar o HTML (nulo: cancelado).</summary>
    public Func<string, Task<string?>>? PickPath { get; init; }

    /// <summary>Abre o arquivo gravado no navegador.</summary>
    public Action<string>? OpenFile { get; init; }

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
            return await Task.Run(() =>
            {
                var forces = new ResultDesignForces(set);
                var concrete = model.Members.Where(m => ConcreteMemberDesigner.IsConcrete(m.Material)).Select(m => m.Id).ToList();
                var timber = model.Members.Where(m => m.Material.Kind == MaterialKind.Timber).Select(m => m.Id).ToList();
                var steel = model.Members.Where(m => m.Material.Kind != MaterialKind.Timber && !ConcreteMemberDesigner.IsConcrete(m.Material))
                    .Select(m => m.Id).ToList();
                var results = new List<MemberCheckResult>();
                if (forces.Combinations.Any(c => c.Ultimate))
                {
                    if (steel.Count > 0)
                        results.AddRange(new SteelMemberDesigner(new ConnectionNetSections(model)).Check(model, forces, steel));
                    if (concrete.Count > 0)
                        results.AddRange(new ConcreteMemberDesigner().Check(model, forces, concrete));
                    if (timber.Count > 0)
                        results.AddRange(new Reacao.Codes.Timber.TimberMemberDesigner().Check(model, forces, timber));
                }

                var doc = ApostilaDocument.Build(model, results.OrderBy(r => r.MemberId), level);
                if (level != ApostilaLevel.Tutorial)
                    return doc;
                var member = chosen ?? results.Where(r => r.Checks.Count > 0).MaxBy(r => r.Utilization)?.MemberId ?? model.Members.FirstOrDefault()?.Id;
                var caseResult = set.States.FirstOrDefault(s => s.Kind == ResultKind.Case && s.State is AnalysisResult)?.State as AnalysisResult;
                return member is { } mid && caseResult is not null && set.Model!.Members.Any(m => m.Id == mid)
                    ? doc with { Analysis = MemberWalkthroughBuilder.Explain(set.Model!, caseResult, mid) }
                    : doc;
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task Generate()
    {
        var doc = await BuildAsync();
        if (doc is null || PickPath is null)
            return;
        var path = await PickPath(_l["memorial.fileName." + doc.Level]);
        if (path is null)
        {
            Message = "";
            return;
        }

        try
        {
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
