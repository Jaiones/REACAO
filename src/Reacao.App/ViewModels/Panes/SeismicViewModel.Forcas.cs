using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Seismic;
using Reacao.Editor.Editing;
using Reacao.Core.Model;
using Reacao.Editor.Results;
using Reacao.Solver;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Força de uma elevação no método das forças horizontais equivalentes, já formatada.</summary>
public sealed record SeismicForceRow(string Height, string Weight, string Force);

// 7.2b na tela de sismo: forças horizontais equivalentes da NBR 15421 (seção 9) pelo EquivalentLateralForce. Só consulta:
// nada entra no modelo; a torção acidental (9.4.2) e o C_d/I (9.5) ficam para quem aplicar as forças.
public sealed partial class SeismicViewModel
{
    /// <summary>Último resultado da análise, para o período do modo fundamental; nulo nos testes sem janela.</summary>
    public Func<ResultSet>? Results { get; init; }

    private IReadOnlyList<Choice<PeriodSystem>>? _periodSystems;

    /// <summary>Sistemas de C_T e x do período aproximado (9.2).</summary>
    public IReadOnlyList<Choice<PeriodSystem>> PeriodSystems => _periodSystems ??=
        Enum.GetValues<PeriodSystem>().Select(s => new Choice<PeriodSystem>(_l["seismic.elf.period." + s], s)).ToList();

    [ObservableProperty]
    private Choice<PeriodSystem>? _elfSystem;

    /// <summary>Uma elevação por linha, "altura; peso" (m acima da base; kN).</summary>
    [ObservableProperty]
    private string _elevations = "";

    /// <summary>Período do modo fundamental (s); vazio usa só o período aproximado T_a.</summary>
    [ObservableProperty]
    private string _modalPeriod = "";

    [ObservableProperty]
    private string _forceSummary = "";

    [ObservableProperty]
    private string _forceError = "";

    public ObservableCollection<SeismicForceRow> ForceRows { get; } = [];

    /// <summary>
    /// Preenche as elevações com as cotas dos pavimentos do modelo (<see cref="StoreyBuilder.Levels"/>) e o peso de cada
    /// uma pelas massas da modal (<see cref="MassSource.FromLoads"/>; sem massas configuradas, os casos permanentes),
    /// cada nó somado ao pavimento de cota mais próxima. Traz também o período do modo 1 da última modal.
    /// </summary>
    [RelayCommand]
    private void FillFromModel()
    {
        ForceError = "";
        var (model, _, _) = AnalysisRunner.Prepare(_document);
        if (model is null)
        {
            ForceError = _l["seismic.elf.error.model"];
            return;
        }

        double z0;
        IReadOnlyList<SeismicFloor> floors;
        try
        {
            (z0, floors) = SeismicLevels.Build(model);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            ForceError = e.Message;
            return;
        }

        if (floors.Count == 0)
        {
            ForceError = _l["seismic.elf.error.levels"];
            return;
        }

        var c = _l.Culture;
        Elevations = string.Join(Environment.NewLine,
            floors.Select(f => $"{(f.Z - z0).ToString("0.###", c)}; {f.Weight.ToString("0.#", c)}"));
        var first = Results?.Invoke().States.Where(s => s.Kind == ResultKind.Mode && s.Mode?.Period is not null)
            .MinBy(s => s.Mode!.Number);
        ModalPeriod = first?.Mode?.Period is { } t ? t.ToString("0.###", c) : "";
    }

    /// <summary>Calcula T, C_s, H, k e a força de cada elevação com os dados da NBR 15421 da tela.</summary>
    [RelayCommand]
    private void ComputeForces() => Compute();

    private (EquivalentLateralForces Result, double Ratio)? Compute()
    {
        ForceError = "";
        ForceSummary = "";
        ForceRows.Clear();
        if (!TryNumber(GroundAcceleration, out var ag) || ag is <= 0 or > 0.15)
        {
            ForceError = _l["seismic.error.ag"];
            return null;
        }

        var levels = new List<SeismicLevel>();
        foreach (var line in Elevations.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !TryNumber(parts[0], out var h) || !TryNumber(parts[1], out var w) || h <= 0 || w < 0)
            {
                ForceError = _l["seismic.elf.error.elevations"];
                return null;
            }

            levels.Add(new SeismicLevel(h, w));
        }

        double? modal = null;
        if (ModalPeriod.Trim().Length > 0)
        {
            if (!TryNumber(ModalPeriod, out var tm) || tm <= 0)
            {
                ForceError = _l["seismic.elf.error.period"];
                return null;
            }

            modal = tm;
        }

        if (levels.Count == 0)
        {
            ForceError = _l["seismic.elf.error.elevations"];
            return null;
        }

        var spectrum = new Nbr15421Spectrum(ag, Site?.Value ?? SiteClass.C)
        {
            Importance = Nbr15421Spectrum.ImportanceFactor(Category?.Value ?? 1),
            System = System?.Value ?? SeismicSystem.All[0],
        };
        var ta = EquivalentLateralForce.ApproximatePeriod(ElfSystem?.Value ?? PeriodSystem.Other, levels.Max(l => l.Height));
        var period = EquivalentLateralForce.DesignPeriod(ta, spectrum.Zone, modal);
        var r = EquivalentLateralForce.Compute(spectrum, levels, period);

        var c = _l.Culture;
        string F(double v, string f = "0.###") => v.ToString(f, c);
        ForceSummary = _l.Format("seismic.elf.summary", F(ta), F(r.Period), F(r.Cs, "0.####"), F(levels.Sum(l => l.Weight), "0.#"),
            F(r.BaseShear, "0.##"), F(r.K));
        for (var i = 0; i < levels.Count; i++)
            ForceRows.Add(new SeismicForceRow(F(levels[i].Height, "0.##"), F(levels[i].Weight, "0.#"), F(r.Forces[i], "0.##")));
        return (r, spectrum.System!.Cd / spectrum.Importance);
    }

    /// <summary>
    /// Grava as forças como casos de carga (natureza sísmica), um por direção e sentido da torção acidental (9.4.2):
    /// "&lt;nome&gt; X +e", "X −e", "Y +e" e "Y −e". As elevações da tela precisam ser as do modelo (Preencher pelo modelo),
    /// na mesma ordem. O C_d/I dos deslocamentos (9.5) vai na descrição de cada caso.
    /// </summary>
    [RelayCommand]
    private void GenerateCases()
    {
        if (Compute() is not { } computed)
            return;
        var (model, _, _) = AnalysisRunner.Prepare(_document);
        if (model is null)
        {
            ForceError = _l["seismic.elf.error.model"];
            return;
        }

        double z0;
        IReadOnlyList<SeismicFloor> floors;
        try
        {
            (z0, floors) = SeismicLevels.Build(model, _document.Nodes.Keys.ToHashSet());
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            ForceError = e.Message;
            return;
        }

        var heights = ForceRows.Select(r => TryNumber(r.Height, out var h) ? h : double.NaN).ToList();
        if (floors.Count != heights.Count || floors.Where((f, k) => Math.Abs(f.Z - z0 - heights[k]) > 0.01).Any())
        {
            ForceError = _l["seismic.elf.error.match"];
            return;
        }

        var (r, ratio) = computed;
        var c = _l.Culture;
        var name = Name.Trim().Length > 0 ? Name.Trim() : _l["seismic.default"];
        var cases = new List<LoadCase>();
        foreach (var (axis, dir) in new[] { (0, "X"), (1, "Y") })
        {
            foreach (var sign in new[] { 1, -1 })
            {
                var description = _l.Format("seismic.elf.case.description", r.Period.ToString("0.###", c), r.BaseShear.ToString("0.##", c),
                    sign > 0 ? "+" : "−", ratio.ToString("0.##", c));
                cases.Add(SeismicLevels.Case($"{name} {dir} {(sign > 0 ? "+" : "−")}e", floors, r.Forces, axis, sign, description));
            }
        }

        _run(SeismicEdits.PutForceCases(cases));
        ForceSummary += " " + _l.Format("seismic.elf.generated", cases.Count, ratio.ToString("0.##", c));
    }
}
