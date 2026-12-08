using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Tipo de gerador na galeria: o pórtico plano agora; os outros com a versão prevista.</summary>
public sealed record GeneratorKind(string Label, string? Version)
{
    public bool IsReady => Version is null;
}

public sealed record GeneratorChoice(string Label, object Value);

/// <summary>
/// Geradores paramétricos pela tela (issue #121, ADR 0094): o pórtico plano com vãos e alturas no formato dos eixos
/// ("3x6 5"), esboço ao vivo e "Gerar" como um passo do desfazer. Geometria, validação e limites ficam no Editor
/// (<see cref="GeneratorEdits"/>), os mesmos da IA e dos scripts.
/// </summary>
public sealed partial class GeneratorsViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private readonly Func<string?, Task<Section?>>? _pickSection;

    public GeneratorsViewModel(Localizer l, ObservableCollection<Section> sections, ObservableCollection<Material> materials,
        Func<EditCommand, bool> execute, Func<string?, Task<Section?>>? pickSection)
    {
        L = l;
        Sections = sections;
        Materials = materials;
        _execute = execute;
        _pickSection = pickSection;
        Id = "Generators";
        CanClose = true;
        CanFloat = true;
        Title = l["gen.title"];
        Kinds = [new(l["gen.kind.frame"], null), new(l["gen.kind.truss"], "0.5"), new(l["gen.kind.grid"], "0.5"), new(l["gen.kind.shed"], "0.5")];
        Directions = [new(l["gen.dir.x"], false), new(l["gen.dir.y"], true)];
        Supports = [new(l["support.fixed"], SupportType.Fixed), new(l["support.pinned"], SupportType.Pinned)];
        _direction = Directions[0];
        _support = Supports[0];
        Refresh();
    }

    public Localizer L { get; }
    public IReadOnlyList<GeneratorKind> Kinds { get; }
    public IReadOnlyList<GeneratorChoice> Directions { get; }
    public IReadOnlyList<GeneratorChoice> Supports { get; }

    /// <summary>Seções e materiais da ferramenta Barra (os do modelo, os do catálogo e os escolhidos no catálogo).</summary>
    public ObservableCollection<Section> Sections { get; }

    public ObservableCollection<Material> Materials { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Spans), nameof(Summary), nameof(CanGenerate))] private string _spansText = "3x6 8";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Heights), nameof(Summary), nameof(CanGenerate))] private string _heightsText = "4,5 3,5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary))] private GeneratorChoice _direction;
    [ObservableProperty] private GeneratorChoice _support;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _originX = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _originY = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _originZ = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Section? _columnSection;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Section? _beamSection;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Material? _material;

    /// <summary>Resultado do último "Gerar" (pronto ou o motivo do erro).</summary>
    [ObservableProperty] private string _message = "";

    [ObservableProperty] private bool _messageIsError;

    public IReadOnlyList<double> Spans => ReferenceGenerator.ParseSpacings(SpansText).Spacings ?? [];
    public IReadOnlyList<double> Heights => ReferenceGenerator.ParseSpacings(HeightsText).Spacings ?? [];

    /// <summary>Barras do pórtico com as medidas atuais (vazio quando alguma medida não vale).</summary>
    public IReadOnlyList<GeneratorEdits.Line> Lines
    {
        get
        {
            if (Problem() is not null)
                return [];
            try
            {
                return GeneratorEdits.PlaneFrameLines(Origin!.Value, Spans, Heights, (bool)Direction.Value);
            }
            catch (ArgumentException)
            {
                return [];
            }
        }
    }

    public string Summary => Problem() ?? (Lines.Count == 0 ? L["gen.invalid"]
        : L.Format("gen.summary", Spans.Count, Heights.Count, Lines.Count, (Spans.Count + 1) * (Heights.Count + 1), Spans.Count + 1));

    public bool CanGenerate => Lines.Count > 0 && ColumnSection is not null && BeamSection is not null && Material is not null;

    private Vec3? Origin => Num(OriginX) is { } x && Num(OriginY) is { } y && Num(OriginZ) is { } z ? new Vec3(x, y, z) : null;

    /// <summary>Primeiro problema das medidas, na língua da tela; nulo quando estão boas.</summary>
    private string? Problem()
    {
        var (spans, e1) = ReferenceGenerator.ParseSpacings(SpansText);
        if (e1 is not null || spans!.Count == 0)
            return L["gen.spans"] + ": " + (e1 ?? L["gen.invalid"]);
        var (heights, e2) = ReferenceGenerator.ParseSpacings(HeightsText);
        if (e2 is not null || heights!.Count == 0)
            return L["gen.heights"] + ": " + (e2 ?? L["gen.invalid"]);
        return Origin is null ? L["gen.origin.invalid"] : null;
    }

    /// <summary>Escolhas padrão pelas listas: pilar e viga do maior perfil W, o primeiro material.</summary>
    public void Refresh()
    {
        if (ColumnSection is null || !Sections.Contains(ColumnSection))
            ColumnSection = Sections.LastOrDefault(s => s.Name.StartsWith('W')) ?? Sections.FirstOrDefault();
        if (BeamSection is null || !Sections.Contains(BeamSection))
            BeamSection = Sections.LastOrDefault(s => s.Name.StartsWith('W')) ?? Sections.FirstOrDefault();
        if (Material is null || !Materials.Contains(Material))
            Material = Materials.FirstOrDefault();
    }

    /// <summary>Gera o pórtico no modelo: um passo do desfazer ("gerar pórtico (N barras)").</summary>
    [RelayCommand]
    private void GenerateFrame() => Generate();

    public bool Generate()
    {
        if (!CanGenerate)
        {
            (Message, MessageIsError) = (Summary, true);
            return false;
        }

        try
        {
            var count = Lines.Count;
            var ok = _execute(GeneratorEdits.PlaneFrame(Origin!.Value, Spans, Heights, (bool)Direction.Value, ColumnSection!, BeamSection!, Material!,
                (SupportType)Support.Value));
            (Message, MessageIsError) = ok ? (L.Format("gen.done", count), false) : ("", false);
            return ok;
        }
        catch (ArgumentException e)
        {
            (Message, MessageIsError) = (e.Message, true);
            return false;
        }
    }

    [RelayCommand]
    private async Task PickColumnSection()
    {
        if (_pickSection is not null && await _pickSection(ColumnSection?.Name) is { } s)
            ColumnSection = Add(s);
    }

    [RelayCommand]
    private async Task PickBeamSection()
    {
        if (_pickSection is not null && await _pickSection(BeamSection?.Name) is { } s)
            BeamSection = Add(s);
    }

    private Section Add(Section s)
    {
        var known = Sections.FirstOrDefault(x => x.Name == s.Name);
        if (known is null)
            Sections.Add(known = s);
        return known;
    }

    private static double? Num(string s) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}
