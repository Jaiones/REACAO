using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Diagnostics;
using Reacao.Editor.Results;
using Reacao.OpenSees;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Linha do quadro por grandeza e análise.</summary>
public sealed record SummaryRow(string Quantity, string Analysis, int Count, string Tolerance, string MaxAbsolute, string MaxRelative,
    int OutOfTolerance, bool Agrees);

/// <summary>Um dos maiores desvios; o clique seleciona o nó ou a barra.</summary>
public sealed record DeviationRow(string Location, string Analysis, string Reference, string Other, string Absolute, string Relative,
    bool WithinTolerance, EntityRef? Entity);

/// <summary>Recurso sem equivalente no OpenSees, com os elementos a selecionar.</summary>
public sealed record BlockingRow(string Text, IReadOnlyList<EntityRef> Entities);

/// <summary>Diferença de formulação que pode explicar os desvios ("Por que difere?").</summary>
public sealed record ExplanationRow(string Title, string Text, string Reacao, string OpenSees, string Expected, IReadOnlyList<string> References);

/// <summary>Tolerância de uma grandeza; vazia usa a padrão.</summary>
public sealed partial class ToleranceRow(ComparedQuantity quantity, string label) : ObservableObject
{
    public ComparedQuantity Quantity { get; } = quantity;

    public string Label { get; } = label;

    [ObservableProperty]
    private string _text = "";
}

/// <summary>
/// Comparação dos motores (issue #46, item 6): cabeçalho com os dois motores e as versões, quadro por grandeza,
/// maiores desvios com seleção na vista, tolerância editável (compara de novo sem rodar), as diferenças de formulação
/// que se aplicam e o bloqueio, quando o OpenSees não pôde rodar. As mensagens vão para o painel Mensagens.
/// </summary>
public sealed partial class ComparisonViewModel : Document
{
    private EngineComparison? _comparison;

    public ComparisonViewModel(Localizer l)
    {
        L = l;
        Id = "Comparison";
        CanClose = true;
        CanFloat = true;
        Title = l["comparison.title"];
        L.OnLanguageChange(this, () =>
        {
            Title = L["comparison.title"];
            Refresh();
        });
    }

    public Localizer L { get; }

    /// <summary>Seleciona na vista os elementos de um desvio ou de um bloqueio.</summary>
    public Action<IReadOnlyList<EntityRef>>? SelectEntities { get; set; }

    /// <summary>Avisa a janela que o relatório mudou (as mensagens do painel acompanham).</summary>
    public Action<EngineComparison>? Recompared { get; set; }

    public ObservableCollection<SummaryRow> Summaries { get; } = [];

    public ObservableCollection<DeviationRow> Deviations { get; } = [];

    public ObservableCollection<BlockingRow> Blocking { get; } = [];

    public ObservableCollection<ExplanationRow> Explanations { get; } = [];

    public ObservableCollection<ToleranceRow> Tolerances { get; } = [];

    [ObservableProperty]
    private string _reference = "";

    [ObservableProperty]
    private string _other = "";

    [ObservableProperty]
    private string _verdict = "";

    [ObservableProperty]
    private bool _agrees;

    [ObservableProperty]
    private bool _isBlocked;

    [ObservableProperty]
    private bool _hasReport;

    [ObservableProperty]
    private bool _hasExplanations;

    /// <summary>Tolerância relativa padrão, como digitada (ex.: "1e-6" ou "0,001").</summary>
    [ObservableProperty]
    private string _defaultTolerance = "1e-6";

    [ObservableProperty]
    private string _toleranceError = "";

    [ObservableProperty]
    private DeviationRow? _selectedDeviation;

    public EngineComparison? Comparison => _comparison;

    partial void OnSelectedDeviationChanged(DeviationRow? value)
    {
        if (value?.Entity is { } e)
            SelectEntities?.Invoke([e]);
    }

    public void Show(EngineComparison comparison)
    {
        _comparison = comparison;
        if (comparison.Report is { } r)
        {
            DefaultTolerance = r.Options.RelativeTolerance.ToString("G6", L.Culture);
            Tolerances.Clear();
            foreach (var q in r.Summaries.Select(s => s.Quantity).Distinct())
            {
                Tolerances.Add(new ToleranceRow(q, QuantityLabel(q))
                {
                    Text = r.Options.Tolerances.TryGetValue(q, out var t) ? t.ToString("G6", L.Culture) : "",
                });
            }
        }

        Refresh();
    }

    [RelayCommand]
    private void Recompare() => ApplyTolerance();

    /// <summary>Compara de novo com as tolerâncias digitadas, sem rodar os motores.</summary>
    public bool ApplyTolerance()
    {
        if (_comparison is null)
            return false;
        if (!TryNumber(DefaultTolerance, out var def) || def < 0)
        {
            ToleranceError = L["comparison.tolerance.invalid"];
            return false;
        }

        var map = new Dictionary<ComparedQuantity, double>();
        foreach (var t in Tolerances)
        {
            if (t.Text.Trim().Length == 0)
                continue;
            if (!TryNumber(t.Text, out var v) || v < 0)
            {
                ToleranceError = L["comparison.tolerance.invalid"];
                return false;
            }

            map[t.Quantity] = v;
        }

        ToleranceError = "";
        var options = (_comparison.Report?.Options ?? new ComparisonOptions()) with { RelativeTolerance = def, Tolerances = map };
        _comparison.Recompare(options);
        Refresh();
        Recompared?.Invoke(_comparison);
        return true;
    }

    [RelayCommand]
    private void SelectBlocking(BlockingRow? row)
    {
        if (row is { Entities.Count: > 0 })
            SelectEntities?.Invoke(row.Entities);
    }

    private void Refresh()
    {
        Summaries.Clear();
        Deviations.Clear();
        Blocking.Clear();
        Explanations.Clear();
        var c = _comparison;
        if (c is null)
            return;
        var en = L.Language.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var culture = L.Culture;
        var r = c.Report;
        HasReport = r is not null;
        IsBlocked = c.Blocked;
        Reference = Short(r?.Reference ?? c.ReacaoResults?.Engine ?? EngineInfo.Reacao);
        Other = (r?.Other ?? c.OpenSees?.Results.Engine) is { } o ? Short(o) : "OpenSees";
        Agrees = r?.Agrees == true;

        if (c.Blocked)
        {
            foreach (var d in c.OpenSees!.Export.Blocking)
                Blocking.Add(new BlockingRow(BridgeDiagnostics.Text(d, L.Language), d.Entities));
        }

        if (r is not null)
        {
            foreach (var s in r.Summaries)
            {
                Summaries.Add(new SummaryRow(QuantityLabel(s.Quantity), s.Analysis, s.Count, s.Tolerance.ToString("G3", culture),
                    Num(s.MaxAbsoluteDifference, culture), Num(s.MaxRelativeDifference, culture), s.OutOfTolerance, s.Agrees));
            }

            foreach (var i in r.LargestDeviations)
            {
                Deviations.Add(new DeviationRow(Location(i), i.Analysis, Num(i.Reference, culture), Num(i.Other, culture),
                    Num(i.AbsoluteDifference, culture), Num(i.RelativeDifference, culture), i.WithinTolerance, i.Entity));
            }

            foreach (var x in r.Explanations)
            {
                Explanations.Add(new ExplanationRow(en ? x.TitleEnUs : x.TitlePtBr, en ? x.ExplanationEnUs : x.ExplanationPtBr,
                    x.Reacao, x.OpenSees, x.ExpectedEffect, x.References.Select(b => b.ToString()).ToList()));
            }
        }

        HasExplanations = Explanations.Count > 0;
        var outOf = r?.Summaries.Sum(s => s.OutOfTolerance) ?? 0;
        Verdict = c.Blocked ? L["comparison.verdict.blocked"]
            : r is null ? L["comparison.verdict.none"]
            : r.IsEmpty ? L["comparison.verdict.empty"]
            : r.Agrees ? L.Format("comparison.verdict.agrees", r.Items.Count)
            : L.Format("comparison.verdict.differs", outOf, r.Items.Count);
    }

    private string Location(ComparisonItem i) => i.Entity is { } e
        ? L.Format("comparison.entity." + e.Kind.ToString().ToLowerInvariant(), e.Number) + ", " + i.Component
        : i.Component;

    /// <summary>Motor com a versão sem o sufixo de compilação ("1.0.0+602e7ae..." vira "1.0.0").</summary>
    public static string Short(EngineInfo e) => (e with { Version = e.Version.Split('+')[0] }).ToString();

    private string QuantityLabel(ComparedQuantity q) => L["comparison.quantity." + q.ToString().ToLowerInvariant()];

    private static string Num(double v, CultureInfo c) => Math.Abs(v) >= 1e4 || (Math.Abs(v) < 1e-3 && v != 0) ? v.ToString("0.###E+0", c) : v.ToString("0.####", c);

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
