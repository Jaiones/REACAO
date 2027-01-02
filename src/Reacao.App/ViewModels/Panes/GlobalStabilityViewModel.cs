using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Codes.Stability;
using Reacao.Codes.Trail;
using Reacao.Editor.Results;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Uma combinação última numa direção: γz, α e B2, ou o motivo de não ter o valor.</summary>
public sealed record StabilityRow(string Combination, string Direction, double? GammaZ, string GammaZClass, double? Alpha, double? AlphaLimit,
    double? B2, string SwayClass, string Note, string Trail);

/// <summary>
/// Estabilidade global (roteiro 4.4d): para cada combinação última calculada e cada direção com força horizontal, monta
/// os pavimentos e andares pelo <see cref="StoreyBuilder"/> e mostra o γz e o α da NBR 6118 (15.5) e o B2 com a
/// classificação de deslocabilidade da NBR 8800 (4.10.4), pelo <see cref="GlobalStability"/>. Só consulta.
/// </summary>
public sealed partial class GlobalStabilityViewModel : Document
{
    private readonly Localizer _l;

    public GlobalStabilityViewModel(Localizer l, int imperfection = 0)
    {
        _l = l;
        _imperfection = imperfection;
        ImperfectionOptions = Imperfections.Select(i => l["stability.imperfection." + i]).ToList();
        Id = "GlobalStability";
        CanClose = true;
        CanFloat = true;
        Title = l["stability.title"];
        l.OnLanguageChange(this, () => Title = _l["stability.title"]);
    }

    public ObservableCollection<StabilityRow> Rows { get; } = [];

    /// <summary>Imperfeição geométrica inicial do próximo cálculo: nenhuma, desaprumo h/333 em +X, −X, +Y, −Y ou nas quatro direções.</summary>
    public static readonly string[] Imperfections = ["none", "xPos", "xNeg", "yPos", "yNeg", "all"];

    /// <summary>Opção da envoltória: +X, −X, +Y e −Y no mesmo cálculo.</summary>
    public const int AllDirections = 5;

    /// <summary>Direção horizontal do desaprumo de cada opção (nula na primeira).</summary>
    public static Reacao.Core.Model.SwayImperfection? SwayOf(int option) => option switch
    {
        1 => new(1, 0),
        2 => new(-1, 0),
        3 => new(0, 1),
        4 => new(0, -1),
        _ => null,
    };

    /// <summary>Opção da imperfeição gravada; outra direção ou razão (escrita no arquivo) mostra a mais próxima pelo sinal.</summary>
    public static int OptionOf(Reacao.Core.Model.SwayImperfection? sway) => sway switch
    {
        null => 0,
        _ when Math.Abs(sway.X) >= Math.Abs(sway.Y) => sway.X > 0 ? 1 : 2,
        _ => sway.Y > 0 ? 3 : 4,
    };

    public IReadOnlyList<string> ImperfectionOptions { get; }

    [ObservableProperty]
    private int _imperfection;

    /// <summary>Avisa a janela quando o usuário troca a imperfeição.</summary>
    public Action<int>? ImperfectionChanged { get; init; }

    partial void OnImperfectionChanged(int value) => ImperfectionChanged?.Invoke(value);

    [ObservableProperty]
    private StabilityRow? _selected;

    [ObservableProperty]
    private string _trail = "";

    [ObservableProperty]
    private string _message = "";

    partial void OnSelectedChanged(StabilityRow? value) => Trail = value?.Trail ?? "";

    [ObservableProperty]
    private bool _isBusy;

    private int _run;

    /// <summary>
    /// Monta as linhas em segundo plano (com muitas combinações o corte por pavimento leva tempo) e mostra no fim; a
    /// janela abre na hora com o aviso de cálculo.
    /// </summary>
    public async Task ShowAsync(ResultSet set)
    {
        var run = ++_run; // só o último cálculo preenche a tela
        Rows.Clear();
        Trail = "";
        if (set.Model is not { } model)
            return;
        IsBusy = true;
        Message = _l["stability.running"];
        try
        {
            var rows = await Task.Run(() =>
            {
                var list = new List<StabilityRow>();
                var forces = new ResultDesignForces(set);
                var states = set.States.Where(s => s.Kind == ResultKind.Combination && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
                var cases = set.States.Where(s => s.Kind == ResultKind.Case && s.State is not null).ToDictionary(s => s.Name, s => s.State!);
                var storeys = new[] { StoreyBuilder.For(set, 0), StoreyBuilder.For(set, 1) };
                foreach (var c in forces.Combinations.Where(c => c.Ultimate))
                {
                    foreach (var axis in new[] { 0, 1 })
                    {
                        if (storeys[axis](c.Name, states[c.Name]) is { } input)
                            list.Add(RowOf(c.Name, axis == 0 ? "X" : "Y", input, StoreyBuilder.CharacteristicVerticalLoad(model, input, c.Name, states[c.Name], cases), set.Reduced is not null));
                    }
                }

                return list;
            });
            if (run != _run)
                return;
            foreach (var r in rows)
                Rows.Add(r);
        }
        finally
        {
            if (run == _run)
                IsBusy = false;
        }

        // Casos de imperfeição do modelo (forças nocionais nas combinações últimas) também atendem 4.10.7, como no memorial.
        var imperfection = " " + _l[set.Sway is not null ? "stability.withImperfection"
            : model.LoadCases.Any(c => c.Imperfection is not null) ? "stability.withImperfectionCases" : "stability.withoutImperfection"];
        // A 2ª ordem já reduz a rigidez do aço a 80% (NBR 8800, 4.10.7.1.2) quando precisa; na 1ª, a tela pede a 2ª.
        if (set.Reduced is not null)
            imperfection += " " + _l["stability.stiffnessReduced"];
        else if (Rows.Any(r => r.SwayClass == _l["stability.sway." + Codes.Stability.SwayClass.Medium] || r.SwayClass == _l["stability.sway." + Codes.Stability.SwayClass.Large]))
            imperfection += " " + _l["stability.reducedStiffness"];
        Message = Rows.Count > 0 ? _l.Format("stability.summary", Rows.Count) + imperfection
            : StoreyBuilder.Levels(model).Levels.Count == 0 ? _l["stability.noLevels"] : _l["stability.noHorizontal"];
    }

    private StabilityRow RowOf(string combination, string direction, StoreyInput input, double characteristicLoad, bool reducedStiffness)
    {
        var notes = new List<string>();
        var trails = new List<CalcStep>();
        double? gz = null, alpha = null, alphaLimit = null, b2 = null;
        string gzClass = "", sway = "";
        try
        {
            var r = GlobalStability.GammaZ(input.Storeys);
            (gz, gzClass) = (r.GammaZ, _l["stability.gammaZ." + r.Class]);
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("γz: " + e.Message.Split(" (Parameter")[0]);
        }

        try
        {
            var stiffness = GlobalStability.EquivalentStiffness(input.HorizontalForce, input.Height, input.TopDisplacement);
            var r = GlobalStability.Alpha(input.Height, characteristicLoad, stiffness, input.Storeys.Count);
            (alpha, alphaLimit) = (r.Alpha, r.Limit);
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("α: " + e.Message.Split(" (Parameter")[0]);
        }

        try
        {
            var r = GlobalStability.Sway(input.Drifts, reducedStiffness);
            (b2, sway) = (r.B2.Max(), _l["stability.sway." + r.Class]);
            trails.Add(r.Trail);
        }
        catch (ArgumentException e)
        {
            notes.Add("B2: " + e.Message.Split(" (Parameter")[0]);
        }

        var storeys = string.Join("\n", input.Storeys.Select((s, i) => string.Format(CultureInfo.InvariantCulture,
            "  {0}: z = {1:0.###} m, P_d = {2:0.##} kN, H_d = {3:0.##} kN, u = {4:0.#####} m", i + 1, s.Elevation, s.VerticalLoad, s.HorizontalForce, s.Displacement)));
        var trail = string.Join("\n\n", new[] { _l["stability.storeys"] + "\n" + storeys }.Concat(trails.Select(t => t.ToText(1))).Concat(notes));
        return new StabilityRow(combination, direction, Round(gz), gzClass, Round(alpha), Round(alphaLimit), Round(b2), sway, string.Join(" ", notes), trail);
    }

    private static double? Round(double? v) => v is { } x ? Math.Round(x, 3) : null;
}
