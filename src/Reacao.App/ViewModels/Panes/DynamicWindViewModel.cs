using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Nbr;
using Reacao.Codes.Wind;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma cota do vento dinâmico, já formatada (m, m², kN).</summary>
public sealed record DynamicWindRow(string Z, string Area, string Mean, string Fluctuating, string Total);

/// <summary>
/// Tela do vento dinâmico (NBR 6123:2023, 9.4, contrato do #808): V0, S1, S3 e categoria vêm do vento do projeto; o
/// usuário escolhe a direção, o tipo de edificação (ζ, Tabela 31) e o Ca (Figuras 4 e 5). A modal roda com as massas da
/// configuração e o caso do 1º modo na direção do vento pode ser gravado no modelo (um passo de desfazer).
/// </summary>
public sealed partial class DynamicWindViewModel : Document
{
    private readonly Localizer _l;
    private readonly Action<EditCommand> _run;
    private readonly Func<ModelDocument> _document;
    private ModelDocument? _computed; // documento do resultado mostrado
    private DynamicWindRunResult? _result;

    public DynamicWindViewModel(Localizer l, Func<ModelDocument> document, Action<EditCommand> run)
    {
        _l = l;
        _run = run;
        _document = document;
        Id = "DynamicWind";
        CanClose = true;
        CanFloat = true;
        Title = l["dynwind.title"];
        Directions = new double[] { 0, 90, 180, 270 }.Select(d => new Choice<double>($"{d}°", d)).ToList();
        _direction = Directions[0];
        Categories = Enum.GetValues<TerrainCategory>().Select(c => new Choice<TerrainCategory>(l["wind.category." + c], c)).ToList();
        _category = Categories[1];
        Types = new DynamicWind(Nbr6123.Edition2023).BuildingTypes
            .Select(t => new Choice<double>($"{t.Description} (ζ = {t.Zeta.ToString("0.###", l.Culture)})", t.Zeta)).ToList();
        _type = Types.FirstOrDefault();
    }

    public IReadOnlyList<Choice<double>> Directions { get; }

    public IReadOnlyList<Choice<TerrainCategory>> Categories { get; }

    public IReadOnlyList<Choice<double>> Types { get; }

    [ObservableProperty]
    private Choice<double> _direction;

    [ObservableProperty]
    private Choice<TerrainCategory> _category;

    [ObservableProperty]
    private Choice<double>? _type;

    [ObservableProperty]
    private string _v0 = "";

    [ObservableProperty]
    private string _s1 = "1";

    [ObservableProperty]
    private string _s3 = "1";

    [ObservableProperty]
    private string _ca = "1.3";

    /// <summary>Largura da face batida (m); vazio usa a extensão dos nós.</summary>
    [ObservableProperty]
    private string _width = "";

    [ObservableProperty]
    private string _summary = "";

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private bool _isBusy;

    public ObservableCollection<DynamicWindRow> Rows { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Lê o documento e traz V0, S1, S3 e a categoria do vento do projeto, quando há.</summary>
    public void Refresh()
    {
        if (_document().Wind is not { } w)
            return;
        var c = _l.Culture;
        V0 = w.V0.ToString("0.##", c);
        S1 = w.S1.ToString("0.###", c);
        S3 = Nbr6123.Edition2023.S3(w.S3Group).Value.ToString("0.##", c);
        Category = Categories.FirstOrDefault(x => x.Value.ToString() == w.Category) ?? Category;
    }

    [RelayCommand]
    public async Task ComputeAsync()
    {
        _result = null;
        Error = Summary = "";
        Rows.Clear();
        Warnings.Clear();
        double? width = null;
        if (!TryNumber(V0, out var v0) || v0 <= 0 || !TryNumber(S1, out var s1) || s1 <= 0 || !TryNumber(S3, out var s3) || s3 <= 0
            || !TryNumber(Ca, out var ca) || ca <= 0 || Type is null)
        {
            Error = _l["dynwind.error.data"];
            return;
        }

        if (Width.Trim().Length > 0)
        {
            if (!TryNumber(Width, out var b) || b <= 0)
            {
                Error = _l["dynwind.error.data"];
                return;
            }

            width = b;
        }

        IsBusy = true;
        try
        {
            var (document, direction, category, zeta) = (_document(), Direction.Value, Category.Value, Type.Value);
            var result = await Task.Run(() => DynamicWindRun.Run(document, direction, v0, s1, s3, category, zeta, ca, width));
            if (!ReferenceEquals(document, _document()))
            {
                Error = _l["dynwind.error.changed"];
                return;
            }

            (_result, _computed) = (result, document);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // Fora das Figuras 20 a 24 (h < 25 m, ζ < 1 %...) a norma não dá ξ: a mensagem da Codes já está em PT-BR.
            Error = e.Message;
            return;
        }
        finally
        {
            IsBusy = false;
        }

        var c = _l.Culture;
        var w = _result.Wind;
        foreach (var lv in w.Levels)
        {
            Rows.Add(new DynamicWindRow(lv.Z.ToString("0.##", c), lv.Area.ToString("0.#", c), lv.Mean.ToString("0.##", c),
                lv.Fluctuating.ToString("0.##", c), (lv.Mean + lv.Fluctuating).ToString("0.##", c)));
        }

        foreach (var warning in w.Warnings)
            Warnings.Add(warning);
        Summary = _l.Format("dynwind.summary", _result.Mode, _result.Frequency.ToString("0.###", c), _result.MassRatio.ToString("P0", c),
            w.Xi.ToString("0.###", c), w.ReferencePressure.ToString("0.###", c), w.Levels.Sum(l => l.Mean + l.Fluctuating).ToString("0.#", c));
        Summary += " " + (_result.Second is { } s
            ? _l.Format("dynwind.second", s.Mode, s.Frequency.ToString("0.###", c), s.MassRatio.ToString("P0", c), s.Wind.Xi.ToString("0.###", c),
                s.Wind.Levels.Sum(l => l.Mean + l.Fluctuating).ToString("0.#", c))
            : _l["dynwind.noSecond"]);
        Summary += " " + (_result.Comfort is { } k
            ? _l.Format("dynwind.comfort", (k.Displacement * 1000).ToString("0.#", c), k.Acceleration.ToString("0.000", c),
                k.OfficeLimit.ToString("0.000", c), _l[k.OfficeOk ? "dynwind.comfort.ok" : "dynwind.comfort.fails"],
                k.ResidentialLimit.ToString("0.000", c), _l[k.ResidentialOk ? "dynwind.comfort.ok" : "dynwind.comfort.fails"])
            : _l["dynwind.noComfort"]);
    }

    /// <summary>Grava o caso calculado no modelo (substitui o caso de mesmo nome).</summary>
    [RelayCommand]
    private void Save()
    {
        if (_result is null)
        {
            Error = _l["dynwind.error.compute"];
            return;
        }

        if (!ReferenceEquals(_computed, _document()))
        {
            Error = _l["dynwind.error.changed"];
            return;
        }

        LoadCase[] cases = _result.Second is { } s ? [_result.Wind.Case, s.Wind.Case] : [_result.Wind.Case];
        _run(SeismicEdits.PutForceCases(cases, "edit.dynamicWindCase"));
        _computed = _document();
        Summary += " " + _l.Format("dynwind.saved", string.Join("\", \"", cases.Select(x => x.Name)));
    }

    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}
