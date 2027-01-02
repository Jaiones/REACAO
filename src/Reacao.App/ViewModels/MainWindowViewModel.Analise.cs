using System.Globalization;
using Reacao.OpenSees;
using Reacao.Editor.Results;
using Reacao.Editor.Catalog;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Reacao.App.Commands;
using Reacao.App.Docking;
using Reacao.App.Localization;
using Reacao.App.Services;
using Reacao.App.Settings;
using Reacao.App.Themes;
using Reacao.App.ViewModels.Panes;
using Reacao.Editor.Assistant;
using Reacao.Editor.Editing;
using Reacao.Editor.Session;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels;

// Análise, resultados e comparação dos motores. Parte da MainWindowViewModel.cs: cada área num arquivo, para frentes em paralelo não mexerem no mesmo trecho.
public sealed partial class MainWindowViewModel
{
    // Análise e resultados (roteiro v0.2, item 7)

    /// <summary>Resultados na tela (estado, deformada, reações, diagramas), comuns às vistas.</summary>
    public ResultsDisplay ResultsView { get; }

    /// <summary>Resultados do último cálculo.</summary>
    public Reacao.Editor.Results.ResultSet LastResults { get; private set; } = Reacao.Editor.Results.ResultSet.Empty;

    // Documento cujo LastResults é a análise linear do Reação: a troca pelo mais leve começa dela, sem calcular de novo.
    private (Reacao.Editor.Document.ModelDocument Document, bool ConnectionStiffness)? _linearOf;

    /// <summary>O cálculo da tela, se for a análise linear do Reação deste documento com as opções de agora; senão nulo (calcular de novo).</summary>
    private Reacao.Editor.Results.ResultSet? LinearResults => _linearOf is { } of && ReferenceEquals(of.Document, Session.Document)
        && of.ConnectionStiffness == Reacao.Editor.Results.AnalysisRunner.UseConnectionStiffness ? LastResults : null;

    /// <summary>Cálculo em andamento.</summary>
    [ObservableProperty]
    private bool _isRunning;

    private CancellationTokenSource? _analysisCancel;

    public bool CanRunAnalysis => !IsRunning;

    public string EngineLabel => _l.Format("engines.current", _l["engines.mode." + Session.Document.Analysis.Engine.ToString().ToLowerInvariant()]);

    public void RunAnalysis() => Track(RunAnalysisAsync());

    public void RunPDelta() => Track(RunAnalysisAsync(secondOrder: true));

    public void RunModal() => Track(RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Mode));

    public void RunBuckling() => Track(RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind.Buckling));

    /// <summary>
    /// Modal ou flambagem pelo motor do Reação, com as configurações do projeto. Os modos entram junto dos resultados da
    /// estática do mesmo documento (calcular de novo troca os modos) e a tela vai para o primeiro deles.
    /// </summary>
    public async Task RunModeAnalysisAsync(Reacao.Editor.Results.ResultKind kind)
    {
        if (IsRunning)
            return;
        IsRunning = true;
        Ribbon.RefreshState();
        _analysisCancel = new CancellationTokenSource();
        var doc = Session.Document;
        // A versão do cálculo que segue valendo: Append só junta resultados da mesma versão.
        var version = LastResults.HasResults && ResultsAreCurrent ? LastResults.Version : Session.History.Version;
        StartProgress(_l["status.analysis.mode." + kind]);
        try
        {
            var token = _analysisCancel.Token;
            var set = await Task.Run(() => kind == Reacao.Editor.Results.ResultKind.Mode
                ? Reacao.Editor.Results.AnalysisRunner.RunModal(doc, version, token)
                : Reacao.Editor.Results.AnalysisRunner.RunBuckling(doc, version, token), token);
            token.ThrowIfCancellationRequested();
            var merged = set.HasResults ? LastResults.Append(set) : set;
            ApplyResults(merged, doc);
            var first = merged.States.ToList().FindIndex(s => s.Kind == kind);
            if (first >= 0)
                ResultsView.SelectState(first);
        }
        catch (OperationCanceledException)
        {
            StatusBar.Analysis = _l["status.analysis.cancelled"];
            Message = _l["analysis.cancelled"];
        }
        finally
        {
            IsRunning = false;
            _analysisCancel.Dispose();
            _analysisCancel = null;
            Ribbon.RefreshState();
        }
    }

    /// <summary>
    /// Calcula em segundo plano pelo motor escolhido e mostra os resultados. No modo Reação: casos, combinações e
    /// envoltória pelo motor próprio. No modo OpenSees: o mesmo pedido pela ponte (ADR 0080). No modo Comparação: os
    /// resultados do Reação nas vistas e a comparação dos dois motores num documento. O documento é o do momento do
    /// clique; se ele mudar depois, os resultados ficam marcados como desatualizados.
    /// </summary>
    /// <param name="secondOrder">Botão P-Delta: combinações em 2ª ordem pelo motor do Reação (a configuração do projeto
    /// também liga, no Calcular com o motor do Reação).</param>
    public async Task RunAnalysisAsync(bool secondOrder = false)
    {
        if (IsRunning)
            return;
        IsRunning = true;
        Ribbon.RefreshState();
        _previousRun = null; // o penúltimo cálculo (1 GB numa casa com 1 484 combinações) sai antes; o último passa a ser o anterior
        _analysisCancel = new CancellationTokenSource();
        var (combined, combinationFailure) = GenerateMissingCombinations();
        var doc = Session.Document;
        var version = Session.History.Version;
        // Sem contexto de interface (testes), o aviso de progresso chega numa thread qualquer e podia sobrescrever o resumo
        // final ("9 estados calculados…") depois do fim: o teste ResultsWorkflowTests falhava de vez em quando na suíte
        // inteira. Depois do fim, o progresso atrasado é ignorado.
        StartProgress(_l["status.analysis.preparing"]);
        var gate = new object();
        var finished = false;
        var progress = new Progress<Reacao.Editor.Results.AnalysisProgress>(p =>
        {
            lock (gate)
            {
                if (!finished)
                {
                    StatusBar.Analysis = p.Current.Length == 0 ? _l["status.analysis.done"] : _l.Format("status.analysis.running", p.Done + 1, p.Total, p.Current);
                    ProgressPercent = p.Total > 0 ? 100.0 * p.Done / p.Total : null;
                }
            }
        });
        try
        {
            var token = _analysisCancel.Token;
            var mode = secondOrder ? Reacao.Core.Model.AnalysisEngine.Reacao : doc.Analysis.Engine;
            if (mode == Reacao.Core.Model.AnalysisEngine.Reacao)
            {
                var pDelta = secondOrder || doc.Analysis.PDelta.Enabled;
                var stiffness = Reacao.Editor.Results.AnalysisRunner.UseConnectionStiffness;
                var set = await Task.Run(() => Reacao.Editor.Results.AnalysisRunner.Run(doc, version, token, progress, pDelta), token);
                token.ThrowIfCancellationRequested(); // cancelado (ou outro projeto aberto) com a conta já no fim
                lock (gate)
                    finished = true;
                ApplyResults(set, doc);
                _linearOf = pDelta ? null : (doc, stiffness);
                Message += EscapeNotes(doc, set);
                if (set.HasResults)
                    Message += RevisionNotes(doc, set);
                if (!set.HasResults && ModelScan.IsPlanarIn3D(doc))
                    Message += " " + _l["scan.planarIn3d"];
                if (combined > 0 && set.HasResults)
                    Message += " " + _l.Format("analysis.combinationsGenerated", combined);
                if (combinationFailure is not null)
                    Message += " " + _l.Format("analysis.combinationsFailed", combinationFailure);
                return;
            }

            StatusBar.Analysis = _l["status.analysis.locating"];
            var installation = await Engines.EnsureAsync();
            if (installation is null)
            {
                Message = _l["analysis.opensees.missing"];
                StatusBar.Analysis = _l["status.analysis.noOpenSees"];
                OpenEngines();
                return;
            }

            OpenSeesRun run = (model, analyses, ct) => OpenSees.RunAsync(model, analyses, installation, ct);
            StartProgress(_l.Format("status.analysis.engine", installation.Engine.ToString()));
            if (mode == Reacao.Core.Model.AnalysisEngine.OpenSees)
            {
                var set = await Task.Run(() => EngineRunner.RunOpenSeesAsync(doc, version, run, _l.Language, token), token);
                token.ThrowIfCancellationRequested();
                ApplyResults(set, doc);
            }
            else
            {
                var comparison = await Task.Run(() => EngineRunner.CompareAsync(doc, version, run, _l.Language, cancellationToken: token), token);
                token.ThrowIfCancellationRequested();
                ApplyComparison(comparison, doc);
            }
        }
        catch (OperationCanceledException)
        {
            lock (gate)
                finished = true;
            StatusBar.Analysis = _l["status.analysis.cancelled"];
            Message = _l["analysis.cancelled"];
        }
        finally
        {
            IsRunning = false;
            _analysisCancel.Dispose();
            _analysisCancel = null;
            Ribbon.RefreshState();
        }
    }

    /// <summary>
    /// Teste de usuário novo (22/12): quem calcula sem nenhuma combinação não consegue verificar as barras ("calcule com
    /// pelo menos uma combinação última"). Sem combinação alguma e com casos de natureza definida, Calcular gera as da
    /// NBR 8681 antes, num passo do desfazer. Também gera de novo quando a sobrecarga, o piso ou o critério mudou depois dos
    /// casos da sobrecarga alternada, que são cópias parciais dela. Devolve quantas gerou e, quando a norma recusou (caso com
    /// classe de ψ que pede o nível avançado, por exemplo), o porquê: antes o cálculo seguia sem combinação e a verificação
    /// ficava vazia, sem aviso.
    /// </summary>
    private (int Count, string? Failure) GenerateMissingCombinations()
    {
        var d = Session.Document;
        if (!CombinationEdits.ArrangementsAreStale(d)
            && (d.Combinations.Count > 0 || !d.LoadCases.Any(c => c.Nature != Reacao.Core.Model.LoadNature.Unspecified)))
            return (0, null);
        var (edit, count, _, notes, failed) = CombinationEdits.Generate(d);
        if (edit is null)
            return (0, failed ? string.Join(" ", notes) : null);
        Session.History.Execute(edit);
        return (count, null);
    }

    /// <summary>Última comparação dos motores (documento criado na primeira comparação).</summary>
    public ComparisonViewModel? Comparison { get; private set; }

    private EngineComparison? _lastComparison;

    public bool HasComparison => _lastComparison is not null;

    public void OpenComparison()
    {
        if (_lastComparison is null)
            return;
        Comparison ??= new ComparisonViewModel(_l)
        {
            SelectEntities = SelectEntities,
            Recompared = c => Dock.Messages!.Show(c.Messages),
        };
        if (Comparison.Comparison != _lastComparison)
            Comparison.Show(_lastComparison);
        Dock.AddDocument(Comparison);
    }

    private void ApplyComparison(EngineComparison comparison, Reacao.Editor.Document.ModelDocument doc)
    {
        ApplyResults(comparison.Reacao, doc);
        Dock.Messages!.Show(comparison.Messages);
        if (comparison.Report is null)
            return;
        _lastComparison = comparison;
        Comparison?.Show(comparison);
        OpenComparison();
        Message = comparison.Blocked ? _l["comparison.message.blocked"]
            : comparison.Report.Agrees ? _l.Format("comparison.message.agrees", comparison.Report.Other.ToString())
            : _l.Format("comparison.message.differs", comparison.Report.Summaries.Sum(s => s.OutOfTolerance));
        Ribbon.RefreshState();
    }

    /// <summary>Cálculo no mesmo fio (para os testes e para modelos pequenos).</summary>
    public void RunAnalysisNow()
    {
        var doc = Session.Document;
        ApplyResults(Reacao.Editor.Results.AnalysisRunner.Run(doc, Session.History.Version), doc);
        _linearOf = doc.Analysis.PDelta.Enabled ? null : (doc, Reacao.Editor.Results.AnalysisRunner.UseConnectionStiffness);
    }

    public void CancelAnalysis() => _analysisCancel?.Cancel();

    /// <summary>
    /// O que ficou velho depois de uma revisão do projeto (mudar vão, pé-direito, perfil, carga): o vento gerado para a
    /// geometria antiga e as sapatas que não atendem mais com as reações novas. Antes nada avisava (revisão do galpão, 25/12).
    /// </summary>
    private string RevisionNotes(Reacao.Editor.Document.ModelDocument doc, Reacao.Editor.Results.ResultSet set)
    {
        var notes = "";
        if (Reacao.Editor.Editing.WindEdits.IsStale(doc))
            notes += " " + _l["scan.windStale"];
        if (doc.Foundations.Count > 0 && set.Model is { } model)
        {
            var failing = Reacao.Editor.Results.FoundationChecks.Run(model, set).Count(c => c.Result.Status != Reacao.Codes.Design.CheckStatus.Ok);
            if (failing > 0)
                notes += " " + _l.Format("analysis.foundationsFail", failing);
        }

        // Pilar de concreto em apoio rotulado (o padrão da ferramenta de apoio): a base sai sem momento e a sapata só com a
        // normal. Pode ser intenção, então só avisa (casa lançada do zero pela tela, 01/01/2027).
        var core = Reacao.Editor.Document.ModelBridge.ToModel(doc);
        var pinned = core.Supports.Count(sp => sp.Fixes.Skip(3).All(f => !f) && sp.Springs.Skip(3).All(k => k == 0)
            && core.Members.Any(m => (m.Start == sp.Node || m.End == sp.Node) && core.EffectiveDesign(m).Role == Reacao.Core.Model.MemberRole.Column
                                     && Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(m.Material)));
        if (pinned > 0)
            notes += " " + _l.Format("analysis.pinnedConcreteColumns", pinned);

        if (doc.StripFootings.Count > 0 && set.Model is not null)
        {
            var failing = Reacao.Editor.Results.StripFootingChecks.Run(core, set).Count(c => c.Result.Status != Reacao.Codes.Design.CheckStatus.Ok);
            if (failing > 0)
                notes += " " + _l.Format("analysis.stripsFail", failing);
        }

        if (doc.PileGroups.Count > 0 && set.Model is not null)
        {
            var failing = Reacao.Editor.Results.SlabChecks.PileGroups(Reacao.Editor.Document.ModelBridge.ToModel(doc), set)
                .Count(g => g.Result.Checks.Any(c => !c.Ok));
            if (failing > 0)
                notes += " " + _l.Format("analysis.pilesFail", failing);
        }

        var rafts = Reacao.Editor.Results.SlabChecks.RaftSoil(core, set).Count(r => !r.Ok);
        if (rafts > 0)
            notes += " " + _l.Format("analysis.raftsFail", rafts);

        return notes;
    }

    /// <summary>
    /// Conferência rápida junto do cálculo (<see cref="ModelScan.Escapes"/>): as linhas vão para o painel de mensagens, com
    /// clique que leva ao elemento, e a mensagem diz quantas há. Não impede o cálculo.
    /// </summary>
    private string EscapeNotes(Reacao.Editor.Document.ModelDocument doc, Reacao.Editor.Results.ResultSet set)
    {
        var escapes = ModelScan.Escapes(doc, _l);
        if (escapes.Count == 0)
            return "";
        Dock.Messages!.Show([.. set.Messages, .. escapes]);
        return " " + _l.Format("scan.escapes", escapes.Count);
    }

    private void ApplyResults(Reacao.Editor.Results.ResultSet set, Reacao.Editor.Document.ModelDocument doc)
    {
        RememberRun(set, doc);
        LastResults = set;
        _resultsDocument = doc;
        _linearOf = null; // o OpenSees e a comparação também passam por aqui; quem fez a linear do Reação marca depois
        Dock.Messages!.Show([.. set.Messages, .. SafetyRedoRows()]);
        ResultsView.SetResults(set, doc);
        RefreshResultTables(); // o estado escolhido pode ser igual ao de antes, e aí ninguém avisa as tabelas
        if (set.HasResults && ResultsView.Quantity?.Value == Reacao.Editor.Results.DiagramQuantity.None && !ResultsView.ShowDeformed)
            ResultsView.ShowDeformed = true;
        UpdateResultsState();
        Foundations?.ResultsChanged();
        var errors = set.Messages.Count(m => m.Severity == Reacao.Editor.Results.MessageSeverity.Error);
        StatusBar.Analysis = set.HasResults
            ? _l.Format("status.analysis.states", set.States.Count, set.Engine.Name + " " + set.Engine.Version.Split('+')[0])
            : _l.Format("status.analysis.failed", errors);
        Message = set.HasResults ? _l.Format("analysis.done", set.States.Count) : _l.Format("analysis.failed", errors);
        if (set.Messages.Any(m => m.Code == Reacao.Editor.Results.AnalysisRunner.CombinationsMissingCode))
            Message += " " + _l["checks.combinationsNotGenerated"];
        // P-Delta com rigidez única (#1312): o aviso vai para a mensagem, com o texto inteiro do de compressão (contra a segurança).
        if (set.Messages.FirstOrDefault(m => m.Code == "PDELTA_RIGIDEZ_UNICA_COMPRESSAO") is { } squeezed)
            Message += " " + _l["analysis.pdelta.single.warning"] + " " + squeezed.Text;
        else if (set.Messages.Any(m => m.Code == "PDELTA_RIGIDEZ_UNICA"))
            Message += " " + _l["analysis.pdelta.single.used"];
        // Projeto gravado antes de correções contra a segurança: o cálculo novo já as usa, mas o gerado e o entregue não.
        if (set.HasResults && SafetyRedoMessage() is { Length: > 0 } redo)
            Message += " " + redo;
        if (set.HasResults)
        {
            Ribbon.Select(RibbonTab.Results);
            // Com uma tela de dados na frente (vento, geradores), o resultado só aparecia ao clicar na aba da vista.
            if (Dock.Views?.ActiveDockable is not ViewDocumentViewModel)
                Dock.ActivateView(Dock.View3D);
        }

        Ribbon.RefreshState();
    }

    /// <summary>Só a verificação do modelo; as mensagens vão para o painel.</summary>
    public void VerifyModel()
    {
        var messages = ModelScan.Run(Session.Document, _l);
        Dock.Messages!.Show(messages);
        var (ok, errors, warnings) = ModelScan.Summary(messages);
        Message = errors + warnings == 0 ? _l.Format("verify.scan.ok", ok) : _l.Format("verify.scan.issues", ok, errors, warnings);
    }

    /// <summary>Documento do último cálculo.</summary>
    private Reacao.Editor.Document.ModelDocument? _resultsDocument;

    private bool ResultsAreCurrent => LastResults.Version == Session.History.Version
        || (_resultsDocument is { } calculated && AnalysisInput(calculated) == AnalysisInput(Session.Document));

    /// <summary>
    /// O documento sem o que o cálculo não lê: fundações, armaduras adotadas, vistas, máscaras, camadas, grupos de barras, dados do projeto,
    /// usos dos pisos da redução de cargas, nível das correções (formato 50) e registro do assistente. Gravar uma sapata não pode esconder resultados que continuam certos.
    /// </summary>
    private static Reacao.Editor.Document.ModelDocument AnalysisInput(Reacao.Editor.Document.ModelDocument d)
    {
        var empty = Reacao.Editor.Document.ModelDocument.Empty();
        return d with
        {
            Foundations = empty.Foundations,
            StripFootings = empty.StripFootings,
            Reinforcements = empty.Reinforcements,
            SlabReinforcements = empty.SlabReinforcements,
            Views = empty.Views,
            Underlays = empty.Underlays,
            Layers = empty.Layers,
            LayerAssignments = empty.LayerAssignments,
            MemberGroups = empty.MemberGroups,
            Project = empty.Project,
            AssistantLog = empty.AssistantLog,
            LoadReductionFloors = empty.LoadReductionFloors,
            SavedFixLevel = empty.SavedFixLevel, // subir o nível ao refazer a conferência não invalida os resultados
        };
    }

    /// <summary>Resultados valem se nada do que o cálculo lê mudou desde então.</summary>
    private void UpdateResultsState()
    {
        if (!LastResults.HasResults)
        {
            Results = ResultsState.None;
            ResultsView.Hide();
            MarkOutdatedPanes();
            return;
        }

        var current = ResultsAreCurrent;
        // A mensagem "Cálculo concluído" não fica ao lado de resultados que a edição tornou velhos (troca de perfil em lote).
        if (!current && Results == ResultsState.Available)
            Message = _l["results.changed"];
        Results = current ? ResultsState.Available : ResultsState.Outdated;
        if (current && !ResultsView.IsActive)
            ResultsView.IsActive = true;
        else if (!current)
            ResultsView.Hide();
        MarkOutdatedPanes();
    }

    public void ToggleDeformed() => ResultsView.ShowDeformed = !ResultsView.ShowDeformed;

    public void ToggleReactions() => ResultsView.ShowReactions = !ResultsView.ShowReactions;

    public void ToggleDiagrams() => ResultsView.SetQuantity(ResultsView.Quantity?.Value is null or Reacao.Editor.Results.DiagramQuantity.None
        ? Reacao.Editor.Results.DiagramQuantity.My
        : Reacao.Editor.Results.DiagramQuantity.None);

    public void ToggleProbe()
    {
        ResultsView.Probe = !ResultsView.Probe;
        Message = _l[ResultsView.Probe ? "results.probe.on" : "results.probe.off"];
    }

    public void ShowExtremes()
    {
        if (ResultsView.Extremes() is not { } e)
            return;
        Message = e.Text;
        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = SelectionSet.Of(members: new[] { e.MaxMember, e.MinMember }.Distinct());
    }

    public bool HasResults => ResultsView.IsActive;

    /// <summary>
    /// Mensagem escolhida no painel: seleciona os elementos, marca-os em laranja (aviso) ou vermelho (erro) e enquadra a
    /// vista neles, para achar o nó ou a barra com problema num modelo grande.
    /// </summary>
    public void ShowMessageEntities(MessageRow row)
    {
        SelectEntities(row.Entities);
        var d = Session.Document;
        static Vec3 At(Reacao.Core.Model.Node n) => new(n.X, n.Y, n.Z);
        var points = Interaction.Selection.Nodes.Where(d.Nodes.ContainsKey).Select(n => At(d.Nodes[n])).ToList();
        var segments = Interaction.Selection.Members.Where(d.Members.ContainsKey)
            .Select(m => (At(d.Members[m].Start), At(d.Members[m].End))).ToList();
        // Laje e pano: o contorno vira segmentos, para marcar e enquadrar.
        var outlines = Interaction.Selection.Plates.Where(d.Plates.ContainsKey).Select(p => d.Plates[p].Outline)
            .Concat(Interaction.Selection.Panels.Where(d.LoadPanels.ContainsKey).Select(p => d.LoadPanels[p].Outline));
        foreach (var o in outlines)
            segments.AddRange(o.Select((v, i) => (new Vec3(v.X, v.Y, v.Z), new Vec3(o[(i + 1) % o.Count].X, o[(i + 1) % o.Count].Y, o[(i + 1) % o.Count].Z))));
        if (points.Count + segments.Count == 0)
            return;
        Interaction.Flagged = new FlaggedElements(points, segments, row.Severity == Reacao.Editor.Results.MessageSeverity.Error);
        ActiveView?.FitTo(points.Concat(segments.SelectMany(s => new[] { s.Item1, s.Item2 })).ToList());
    }

    /// <summary>Seleciona os elementos citados por uma mensagem.</summary>
    public void SelectEntities(IReadOnlyList<Reacao.Core.Diagnostics.EntityRef> entities)
    {
        var d = Session.Document;
        var nodes = entities.Where(e => e.Kind is Reacao.Core.Diagnostics.EntityKind.Node or Reacao.Core.Diagnostics.EntityKind.Support)
            .Select(e => e.Number).Where(d.Nodes.ContainsKey);
        var members = entities.Where(e => e.Kind == Reacao.Core.Diagnostics.EntityKind.Member).Select(e => e.Number).Where(d.Members.ContainsKey);
        var plates = entities.Where(e => e.Kind == Reacao.Core.Diagnostics.EntityKind.Plate).Select(e => e.Number).Where(d.Plates.ContainsKey);
        var panels = entities.Where(e => e.Kind == Reacao.Core.Diagnostics.EntityKind.Panel).Select(e => e.Number).Where(d.LoadPanels.ContainsKey);
        Interaction.Tool = ToolMode.Select;
        Interaction.Selection = SelectionSet.Of(nodes, members, panels, plates);
    }
}
