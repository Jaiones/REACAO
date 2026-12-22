using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Reacao.Codes.Timber;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

// Opções da NBR 7190-1:2022 na página Madeira (TimberCriteriaFields, ADR 0202), gravadas em todos os critérios de madeira.
public sealed partial class CriteriaViewModel
{
    /// <summary>Classe de carregamento 1 a 5, como índice 0 a 4 (padrão: 2, longa duração).</summary>
    [ObservableProperty]
    private int _timberLoadClass = 1;

    /// <summary>Classe de umidade 1 a 4, como índice 0 a 3.</summary>
    [ObservableProperty]
    private int _timberMoisture;

    /// <summary>Madeira colada (MLC, MLCC, LVL): βc = 0,1.</summary>
    [ObservableProperty]
    private bool _timberGlued;

    /// <summary>Há critério de madeira onde gravar as opções.</summary>
    [ObservableProperty]
    private bool _hasTimberCriteria;

    public IReadOnlyList<string> TimberLoadClasses => [.. Enumerable.Range(1, 5).Select(i => L["timber.loadClass." + i])];

    public IReadOnlyList<string> TimberMoistureClasses => [.. Enumerable.Range(1, 4).Select(i => L["timber.moistureClass." + i])];

    private void BuildTimberSettings()
    {
        HasTimberCriteria = TimberSettingsEdits.Criteria(_document).Count > 0;
        var c = Reacao.Codes.Timber.TimberCriteria.Default;
        try
        {
            c = Reacao.Codes.Timber.TimberCriteria.FromOptions(new Dictionary<string, string>(
                new[] { TimberCriteriaKeys.LoadClass, TimberCriteriaKeys.MoistureClass, TimberCriteriaKeys.Glued }
                    .Select(k => (k, v: TimberSettingsEdits.Value(_document, k))).Where(t => t.v is not null)
                    .Select(t => KeyValuePair.Create(t.k, t.v!))));
        }
        catch (FormatException e)
        {
            CriterionError = e.Message;
        }

        TimberLoadClass = (int)c.Load;
        TimberMoisture = c.Moisture - 1;
        TimberGlued = c.Product == TimberProduct.Glued;
        OnPropertyChanged(nameof(TimberLoadClasses));
        OnPropertyChanged(nameof(TimberMoistureClasses));
    }

    partial void OnTimberLoadClassChanged(int value) => SaveTimber(TimberCriteriaKeys.LoadClass, value + 1);

    partial void OnTimberMoistureChanged(int value) => SaveTimber(TimberCriteriaKeys.MoistureClass, value + 1);

    partial void OnTimberGluedChanged(bool value) => SaveTimber(TimberCriteriaKeys.Glued, value ? "true" : null);

    private void SaveTimber(string key, int value)
    {
        if (value > 0)
            SaveTimber(key, value.ToString(CultureInfo.InvariantCulture));
    }

    private void SaveTimber(string key, string? value)
    {
        if (_loading || !HasTimberCriteria)
            return;
        RunCriterion(TimberSettingsEdits.SetOptions(new Dictionary<string, string?> { [key] = value }));
    }
}
