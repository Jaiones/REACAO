using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma etapa do projeto: feita ou não, o que se sabe dela e o botão que leva à tela onde se faz.</summary>
public sealed record ProjectStepRow(int Number, string Title, string Detail, bool Done, string Action, IRelayCommand Go)
{
    /// <summary>Primeira etapa por fazer: destacada no painel e dita na mensagem depois de aprovar a estrutura.</summary>
    public bool IsNext { get; init; }
}

/// <summary>
/// "O que falta" (pedido do coordenador, 26/12): dados da obra, estrutura, apoios, cargas, vento, combinações, cálculo,
/// verificação e memorial, cada uma com o estado lido do documento e do resultado e um botão que abre a tela certa.
/// Só consulta: não muda o modelo.
/// </summary>
public sealed partial class ProjectStepsViewModel : Document
{
    private readonly Localizer _l;
    private readonly Func<ModelDocument> _document;
    private readonly Func<ResultsState> _results;
    private readonly Func<IReadOnlyList<MemberCheckResult>?> _checks;
    private readonly Func<string, bool> _run;

    public ProjectStepsViewModel(Localizer l, Func<ModelDocument> document, Func<ResultsState> results, Func<IReadOnlyList<MemberCheckResult>?> checks, Func<string, bool> run)
    {
        (_l, _document, _results, _checks, _run) = (l, document, results, checks, run);
        Id = "ProjectSteps";
        CanClose = true;
        CanFloat = true;
        Title = l["steps.title"];
        l.LanguageChanged += (_, _) => Refresh();
        Refresh();
    }

    public ObservableCollection<ProjectStepRow> Rows { get; } = [];

    [ObservableProperty]
    private string _summary = "";

    /// <summary>A primeira etapa por fazer, ou nula com tudo feito.</summary>
    public ProjectStepRow? Next => Rows.FirstOrDefault(r => r.IsNext);

    public bool HasNext => Next is not null;

    [RelayCommand]
    public void Refresh()
    {
        Title = _l["steps.title"];
        var d = _document();
        var results = _results();
        var loaded = d.LoadCases.Count(c => c.WindOrigin is null && !c.Loads.IsEmpty);
        var wind = d.Wind is not null || d.LoadCases.Any(c => c.WindOrigin is not null);
        // Pano escolhido para o vento que nenhum caso carrega (telhado fora das tabelas): pendência, não etapa feita.
        var bare = d.LoadCases.Any(c => c.WindOrigin is not null) ? AnalysisRunner.UnloadedWindPanels(ModelBridge.ToModel(d)) : [];
        var concrete = d.Members.Values.Count(m => m.Material.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete) > d.Members.Count / 2 || (d.Members.Count == 0 && d.Plates.Count > 0);
        // "Feito" só quando tudo atende sem pendência: aberta com barras que não atendem não conta como aprovada (coordenador, 26/12).
        var checks = results == ResultsState.Available ? _checks() : null;
        var fails = checks?.Count(r => r.Status == CheckStatus.Fails) ?? 0;
        var pending = checks?.Count(r => r.Status != CheckStatus.Fails && r.Pending().Count > 0) ?? 0;
        var notChecked = checks?.Count(r => r.Status == CheckStatus.NotChecked) ?? 0;
        var checksDone = checks is { Count: > 0 } && fails == 0 && pending == 0 && notChecked == 0;
        var checksDetail = results != ResultsState.Available ? _l["steps.checks.needsAnalysis"]
            : checks is not { Count: > 0 } ? _l["steps.checks.todo"]
            : checksDone ? _l.Format("steps.checks.done", checks.Count)
            : _l.Format("steps.checks.open", checks.Count - fails - pending - notChecked, fails, pending, notChecked);
        var steps = new (string Key, bool Done, string Detail, string Command)[]
        {
            ("work", d.Project.Work.Trim().Length > 0, d.Project.Work.Trim().Length > 0 ? d.Project.Work : _l["steps.work.todo"], "criteria.project"),
            ("structure", d.Members.Count > 0 || d.Plates.Count > 0,
                d.Members.Count > 0 || d.Plates.Count > 0 ? _l.Format("steps.structure.done", d.Members.Count, d.Plates.Count) : _l["steps.structure.todo"], "model.generators"),
            ("supports", d.Supports.Count > 0, d.Supports.Count > 0 ? _l.Format("steps.supports.done", d.Supports.Count) : _l["steps.supports.todo"], "model.support"),
            ("loads", loaded > 0, loaded > 0 ? _l.Format("steps.loads.done", loaded, d.LoadCases.Count(c => c.WindOrigin is null)) : _l["steps.loads.todo"], "loads.manager"),
            ("wind", wind && bare.Count == 0, bare.Count > 0 ? _l.Format("steps.wind.bare", string.Join(", ", bare.Take(8).Select(id => "P" + id)) + (bare.Count > 8 ? "…" : ""))
                : wind ? _l.Format("steps.wind.done", d.LoadCases.Count(c => c.WindOrigin is not null))
                : d.LoadPanels.Count == 0 ? _l["steps.wind.noPanels"] : _l["steps.wind.todo"], "loads.wind"),
            ("combinations", d.Combinations.Count > 0, d.Combinations.Count > 0 ? _l.Format("steps.combinations.done", d.Combinations.Count) : _l["steps.combinations.todo"], "loads.combinations"),
            ("analysis", results == ResultsState.Available,
                results switch { ResultsState.Available => _l["steps.analysis.done"], ResultsState.Outdated => _l["steps.analysis.outdated"], _ => _l["steps.analysis.todo"] }, "analysis.run"),
            ("checks", checksDone, checksDetail, concrete ? "design.concrete" : "design.steel"),
            ("memorial", false, _l["steps.memorial.todo"], "report.memorial"),
        };

        Rows.Clear();
        var n = 0;
        // Os dados da obra só vão para o memorial: não são o próximo passo enquanto falta cargas, cálculo ou verificação.
        var next = Array.FindIndex(steps, s => !s.Done && s.Key != "work");
        if (next < 0)
            next = Array.FindIndex(steps, s => !s.Done);
        foreach (var s in steps)
        {
            var command = s.Command;
            Rows.Add(new ProjectStepRow(++n, _l["steps." + s.Key], s.Detail, s.Done, _l["steps.go"], new RelayCommand(() => _run(command))) { IsNext = n - 1 == next });
        }

        var missing = steps.Take(steps.Length - 1).Count(s => !s.Done);
        OnPropertyChanged(nameof(Next));
        OnPropertyChanged(nameof(HasNext));
        Summary = missing == 0 ? _l["steps.summary.ready"] : _l.Format("steps.summary", missing, steps.Length - 1);
    }
}
