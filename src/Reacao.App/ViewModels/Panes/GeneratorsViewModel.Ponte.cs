using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Ponte rolante no gerador de galpão (GeneratorEdits.ShedCrane, pedido da frente Catálogo no #918). O usuário dá a
/// geometria, as cargas das rodas e os dados da ponte; impacto vertical (C.1), força transversal (C.2, Tabela C.1) e
/// longitudinal (C.2) saem da NBR 6120:2019. Flecha L/750, a dos regimes leve e moderado
/// (ABNT NBR 8800:2024, Tabela B.1); nos regimes pesado e severo o usuário muda no critério.
/// </summary>
public sealed partial class GeneratorsViewModel
{
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private bool _shedCrane;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _craneHeightText = "4.5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneWheelSpacingText = "2.5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneMaxWheelText = "60";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneMinWheelText = "20";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneLiftedText = "100";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneTrolleyText = "15";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneTotalText = "";
    /// <summary>Passo das posições do trem ao longo da viga de rolamento. Vazio (padrão) = só as posições críticas de cada
    /// tramo (momento máximo e cortante junto aos apoios), sem perder o pico e com poucos casos.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _craneStepText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Section? _craneSection;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate), nameof(CraneIsCab))] private GeneratorChoice? _craneMode;

    /// <summary>Só as pontes motorizadas da Tabela C.1 (cabine; controle pendente ou remoto): monoviga e manual não têm
    /// força transversal na norma.</summary>
    public IReadOnlyList<GeneratorChoice> CraneOperations => _craneOperations ??=
    [
        new(L["gen.crane.pendant"], CraneOperation.PendantOrRemote),
        new(L["gen.crane.cab"], CraneOperation.Cab),
    ];
    private IReadOnlyList<GeneratorChoice>? _craneOperations;

    /// <summary>O peso total da ponte só entra no caso 2 da Tabela C.1, das pontes de cabine.</summary>
    public bool CraneIsCab => (CraneMode?.Value ?? Reacao.Codes.Nbr.CraneOperation.PendantOrRemote) is CraneOperation.Cab;

    partial void OnCraneSectionChanged(Section? value) => Remember(nameof(CraneSection), value);

    private double CraneHeight => ShedCrane && Num(CraneHeightText) is > 0 and var h ? h : 0;

    /// <summary>Ponte pedida e com dados válidos; nulo quando desligada ou com campo inválido.</summary>
    private GeneratorEdits.ShedCrane? CraneInput
    {
        get
        {
            if (!ShedCrane || CraneSection is null || CraneHeight <= 0 || Num(CraneWheelSpacingText) is not { } s || s < 0
                || Num(CraneMaxWheelText) is not { } max || max <= 0 || Num(CraneMinWheelText) is not { } min || min < 0 || min > max
                || Num(CraneLiftedText) is not { } lifted || lifted <= 0 || Num(CraneTrolleyText) is not { } trolley || trolley < 0
                || Optional(CraneTotalText) is not { } total
                || (!string.IsNullOrWhiteSpace(CraneStepText) && Num(CraneStepText) is not > 0))
                return null;
            var op = (CraneOperation)(CraneMode?.Value ?? Reacao.Codes.Nbr.CraneOperation.PendantOrRemote);
            var annexes = Nbr6120.Edition2019.Rules.Annexes;
            double[] offsets = s > 0 ? [0.0, s] : [0.0];
            var wheels = new CraneWheels(offsets, max, min, annexes.CraneVerticalImpact(op),
                annexes.CraneTransverseForce(op, lifted, trolley, total).Force, annexes.CraneLongitudinalForce(offsets.Length * max));
            return new GeneratorEdits.ShedCrane(CraneHeight, CraneSection, wheels, Step: string.IsNullOrWhiteSpace(CraneStepText) ? null : Num(CraneStepText), DeflectionRatio: 750);
        }
    }

    [RelayCommand]
    private async Task PickCraneSection()
    {
        if (_pickSection is not null && await _pickSection(CraneSection?.Name) is { } s)
            CraneSection = Add(s);
    }
}
