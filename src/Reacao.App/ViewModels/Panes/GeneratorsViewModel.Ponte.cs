using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Ponte rolante no gerador de galpão (GeneratorEdits.ShedCrane, pedido da frente Catálogo no #918). O usuário dá a
/// geometria, as cargas das rodas e os dados da ponte; impacto vertical (C.1), força transversal (C.2, Tabela C.1) e
/// longitudinal (C.2) saem da NBR 6120:2019. O regime da ponte dá a flecha limite da viga de rolamento (ABNT NBR 8800:2024,
/// Tabela B.1).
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

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private GeneratorChoice? _craneDuty;

    /// <summary>Regimes da Tabela B.1 da NBR 8800:2024, com a flecha vertical de cada um.</summary>
    public IReadOnlyList<GeneratorChoice> CraneDuties => _craneDuties ??=
    [
        new(L["gen.crane.duty.light"], GeneratorEdits.CraneDuty.Light),
        new(L["gen.crane.duty.moderate"], GeneratorEdits.CraneDuty.Moderate),
        new(L["gen.crane.duty.heavy"], GeneratorEdits.CraneDuty.Heavy),
        new(L["gen.crane.duty.severe"], GeneratorEdits.CraneDuty.Severe),
    ];
    private IReadOnlyList<GeneratorChoice>? _craneDuties;

    /// <summary>O peso total da ponte só entra no caso 2 da Tabela C.1, das pontes de cabine.</summary>
    public bool CraneIsCab => (CraneMode?.Value ?? Reacao.Codes.Nbr.CraneOperation.PendantOrRemote) is CraneOperation.Cab;

    partial void OnCraneSectionChanged(Section? value) => Remember(nameof(CraneSection), value);

    // Com a ponte e as cargas de cobertura da galeria, o pilar W 460 x 52,0 ia a 104 % no deslocamento no nível da viga (H/500).
    private const string CraneColumn = "W 460 x 60,0";

    partial void OnShedCraneChanged(bool value)
    {
        if (ColumnSection?.Name != (value ? ShedFrame : CraneColumn) || Catalogued(value ? CraneColumn : ShedFrame) is not { } x)
            return;
        if (GablePostSection?.Name == ColumnSection.Name)
            GablePostSection = x;
        ColumnSection = x;
    }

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
            var (vertical, horizontal) = GeneratorEdits.ShedCrane.Limits((GeneratorEdits.CraneDuty)(CraneDuty?.Value ?? GeneratorEdits.CraneDuty.Light));
            return new GeneratorEdits.ShedCrane(CraneHeight, CraneSection, wheels, Step: string.IsNullOrWhiteSpace(CraneStepText) ? null : Num(CraneStepText),
                DeflectionRatio: vertical, HorizontalRatio: horizontal);
        }
    }

    [RelayCommand]
    private async Task PickCraneSection()
    {
        if (_pickSection is not null && await _pickSection(CraneSection?.Name) is { } s)
            CraneSection = Add(s);
    }
}
