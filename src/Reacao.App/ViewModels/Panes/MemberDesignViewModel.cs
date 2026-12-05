using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Campo de texto da janela Tipo de barra: começa com o valor comum das barras selecionadas (vazio, com "vários",
/// quando diferem). Só os campos mudados são aplicados.
/// </summary>
public sealed partial class DesignText(string label, string unit, string initial, bool mixed) : ObservableObject
{
    public string Label { get; } = label;

    public string Unit { get; } = unit;

    public string Initial { get; } = initial;

    public string Placeholder { get; } = mixed ? "vários" : "";

    [ObservableProperty]
    private string _text = initial;

    public bool Dirty => Text.Trim() != Initial;

    /// <summary>Número digitado (vírgula ou ponto); vazio dá nulo; texto inválido dá NaN.</summary>
    public double? Value => Parse(Text);

    public static double? Parse(string text)
    {
        var t = text.Trim().Replace(',', '.');
        if (t.Length == 0)
            return null;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : double.NaN;
    }
}

/// <summary>Opção liga/desliga: nula quando as barras selecionadas diferem (caixa em três estados).</summary>
public sealed partial class DesignFlag(string label, bool? initial) : ObservableObject
{
    public string Label { get; } = label;

    public bool? Initial { get; } = initial;

    [ObservableProperty]
    private bool? _value = initial;

    public bool Dirty => Value is not null && Value != Initial;
}

/// <summary>Botão de ponto de inserção (grade 3 × 3 e centroide).</summary>
public sealed partial class InsertionTile(InsertionPoint point, string label) : ObservableObject
{
    public InsertionPoint Point { get; } = point;

    public string Label { get; } = label;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// Janela "Tipo de barra" (item 3 da segunda avaliação de 03/12, ADR 0030): projeto da barra e disposição da seção do
/// formato 7, para as barras selecionadas. Uma edição com desfazer; os valores são conferidos pelas regras do núcleo.
/// </summary>
public sealed partial class MemberDesignViewModel : Document
{
    private readonly Func<EditCommand, bool> _execute;
    private ModelDocument _document = ModelDocument.Empty();
    private IReadOnlyList<Member> _members = [];
    private InsertionPoint? _initialPoint;

    public MemberDesignViewModel(Localizer l, Func<EditCommand, bool> execute)
    {
        L = l;
        _execute = execute;
        Id = "MemberDesign";
        CanClose = true;
        CanFloat = true;
        Title = l["design.title"];
        Roles = Enum.GetValues<MemberRole>().Select(r => new Choice<MemberRole>(l["role." + r], r)).ToList();
        // Grade como se vê a seção: 7 8 9 em cima, 1 2 3 embaixo; o centroide (padrão) à parte.
        Tiles = [new(InsertionPoint.Centroid, "CG"), .. new[] { 7, 8, 9, 4, 5, 6, 1, 2, 3 }.Select(i => new InsertionTile((InsertionPoint)i, i.ToString(CultureInfo.InvariantCulture)))];
    }

    public Localizer L { get; }

    public IReadOnlyList<Choice<MemberRole>> Roles { get; }

    [ObservableProperty]
    private Choice<MemberRole>? _role;

    private MemberRole? _initialRole;

    [ObservableProperty]
    private string _header = "";

    [ObservableProperty]
    private string _error = "";

    [ObservableProperty]
    private string _message = "";

    public bool HasMembers => _members.Count > 0;

    /// <summary>As quatro opções, trocadas de uma vez: a tela as lê por índice (Flags[2]) e uma lista pela metade quebra a ligação.</summary>
    [ObservableProperty]
    private IReadOnlyList<DesignFlag> _flags = [];

    public ObservableCollection<DesignText> Buckling { get; } = [];

    public ObservableCollection<DesignText> Lateral { get; } = [];

    public ObservableCollection<DesignText> Deflection { get; } = [];

    public ObservableCollection<DesignText> Offsets { get; } = [];

    /// <summary>Pontos de inserção 7-8-9 / 4-5-6 / 1-2-3, na ordem da grade; o centroide vem à parte.</summary>
    public IReadOnlyList<InsertionTile> Tiles { get; }

    public IEnumerable<InsertionTile> GridTiles => Tiles.Where(t => t.Point != InsertionPoint.Centroid);

    public InsertionTile CentroidTile => Tiles.Single(t => t.Point == InsertionPoint.Centroid);

    [ObservableProperty]
    private InsertionPoint? _point;

    partial void OnPointChanged(InsertionPoint? value)
    {
        foreach (var t in Tiles)
            t.IsSelected = t.Point == value;
    }

    [RelayCommand]
    private void PickPoint(InsertionTile tile) => Point = tile.Point;

    /// <summary>Monta os campos para as barras selecionadas.</summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        _members = selection.Members.Where(d.Members.ContainsKey).Select(id => d.Members[id]).ToList();
        Error = "";
        Header = _members.Count switch
        {
            0 => L["design.none"],
            1 => L.Format("design.one", _members[0].Id, _members[0].Section.Name),
            _ => L.Format("design.many", _members.Count),
        };
        OnPropertyChanged(nameof(HasMembers));

        var designs = _members.Select(m => m.Design ?? MemberDesign.Default).ToList();
        var places = _members.Select(m => m.Placement ?? new SectionPlacement()).ToList();
        var c = L.Culture;
        string N(double? v) => v is { } x ? x.ToString("0.###", c) : "";

        DesignText Text<T>(IReadOnlyList<T> items, Func<T, double?> get, string label, string unit)
        {
            var values = items.Select(get).Distinct().ToList();
            return new DesignText(L[label], unit, values.Count == 1 ? N(values[0]) : "", values.Count > 1);
        }

        DesignText List(Func<MemberDesign, FlangeBracing?> get, string label)
        {
            var values = designs.Select(x => string.Join("; ", get(x)?.BracePositions?.Select(p => p.ToString("0.###", c)) ?? [])).Distinct().ToList();
            return new DesignText(L[label], "m", values.Count == 1 ? values[0] : "", values.Count > 1);
        }

        DesignFlag Flag(Func<MemberDesign, bool> get, string label)
        {
            var values = designs.Select(get).Distinct().ToList();
            return new DesignFlag(L[label], values.Count == 1 ? values[0] : null);
        }

        var roles = designs.Select(x => x.Role).Distinct().ToList();
        _initialRole = roles.Count == 1 ? roles[0] : null;
        Role = Roles.FirstOrDefault(r => r.Value == _initialRole);

        var consider = Flag(x => !x.ExcludeFromDesign, "design.consider");
        var checkOnly = Flag(x => x.CheckOnly, "design.checkOnly");
        var skipBuckling = Flag(x => x.SkipBuckling, "design.skipBuckling");

        Buckling.Clear();
        Buckling.Add(Text(designs, x => x.BucklingY?.Factor, "design.ky", ""));
        Buckling.Add(Text(designs, x => x.BucklingY?.Length, "design.ly", "m"));
        Buckling.Add(Text(designs, x => x.BucklingZ?.Factor, "design.kz", ""));
        Buckling.Add(Text(designs, x => x.BucklingZ?.Length, "design.lz", "m"));

        Lateral.Clear();
        Lateral.Add(Text(designs, x => x.LateralBuckling?.Top?.UnbracedLength, "design.lbTop", "m"));
        Lateral.Add(List(x => x.LateralBuckling?.Top, "design.bracesTop"));
        Lateral.Add(Text(designs, x => x.LateralBuckling?.Bottom?.UnbracedLength, "design.lbBottom", "m"));
        Lateral.Add(List(x => x.LateralBuckling?.Bottom, "design.bracesBottom"));
        Lateral.Add(Text(designs, x => x.LateralBuckling?.Cb, "design.cb", ""));

        Deflection.Clear();
        Deflection.Add(Text(designs, x => x.Deflection?.Total?.Ratio, "design.totalRatio", ""));
        Deflection.Add(Text(designs, x => x.Deflection?.Total?.Absolute * 1000, "design.totalAbs", "mm"));
        Deflection.Add(Text(designs, x => x.Deflection?.Active?.Ratio, "design.activeRatio", ""));
        Deflection.Add(Text(designs, x => x.Deflection?.Active?.Absolute * 1000, "design.activeAbs", "mm"));

        var points = places.Select(p => p.Point).Distinct().ToList();
        _initialPoint = points.Count == 1 ? points[0] : null;
        Point = _initialPoint;
        Offsets.Clear();
        Offsets.Add(Text(places, p => p.LocalOffsetAtStart.Y * 1000, "design.dyStart", "mm"));
        Offsets.Add(Text(places, p => p.LocalOffsetAtStart.Z * 1000, "design.dzStart", "mm"));
        Offsets.Add(Text(places, p => p.LocalOffsetAtEnd.Y * 1000, "design.dyEnd", "mm"));
        Offsets.Add(Text(places, p => p.LocalOffsetAtEnd.Z * 1000, "design.dzEnd", "mm"));
        var affects = places.Select(p => p.AffectsAnalysis).Distinct().ToList();
        Flags = [consider, checkOnly, skipBuckling, new DesignFlag(L["design.affectsAnalysis"], affects.Count == 1 ? affects[0] : null)];
    }

    private DesignFlag Consider => Flags[0];

    private DesignFlag CheckOnly => Flags[1];

    private DesignFlag SkipBuckling => Flags[2];

    private DesignFlag AffectsAnalysis => Flags[3];

    /// <summary>Grava nas barras os campos mudados (uma edição). Devolve falso com a mensagem de erro.</summary>
    [RelayCommand]
    private void Apply() => ApplyChanges();

    public bool ApplyChanges()
    {
        Message = "";
        IReadOnlyList<double>? Positions(DesignText f) =>
            f.Text.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => DesignText.Parse(x) ?? double.NaN).ToList() is { Count: > 0 } v ? v : null;

        // Números digitados: as listas de travamentos (Lateral 1 e 3) são conferidas item a item.
        var braces = new[] { Lateral[1], Lateral[3] };
        var bad = Buckling.Concat(Lateral).Concat(Deflection).Concat(Offsets)
            .FirstOrDefault(f => f.Dirty && (braces.Contains(f) ? Positions(f)?.Any(double.IsNaN) == true : f.Value is double.NaN));
        if (bad is not null)
        {
            Error = L.Format("design.error.number", bad.Label);
            return false;
        }

        var changes = new Dictionary<int, (MemberDesign, SectionPlacement)>();
        foreach (var m in _members)
        {
            var d = m.Design ?? MemberDesign.Default;
            if (Role is { } r && r.Value != _initialRole)
                d = d with { Role = r.Value };
            if (Consider.Dirty)
                d = d with { ExcludeFromDesign = Consider.Value == false };
            if (CheckOnly.Dirty)
                d = d with { CheckOnly = CheckOnly.Value == true };
            if (SkipBuckling.Dirty)
                d = d with { SkipBuckling = SkipBuckling.Value == true };

            BucklingAxis? Axis(DesignText k, DesignText len, BucklingAxis? current)
            {
                if (!k.Dirty && !len.Dirty)
                    return current;
                var factor = k.Dirty ? k.Value : current?.Factor;
                var length = len.Dirty ? len.Value : current?.Length;
                return factor is null && length is null ? null : new BucklingAxis { Factor = factor, Length = length };
            }

            d = d with { BucklingY = Axis(Buckling[0], Buckling[1], d.BucklingY), BucklingZ = Axis(Buckling[2], Buckling[3], d.BucklingZ) };

            FlangeBracing? Flange(DesignText lb, DesignText braces, FlangeBracing? current)
            {
                if (!lb.Dirty && !braces.Dirty)
                    return current;
                var length = lb.Dirty ? lb.Value : current?.UnbracedLength;
                var positions = braces.Dirty ? Positions(braces) : current?.BracePositions;
                return length is null && positions is null ? null : new FlangeBracing { UnbracedLength = length, BracePositions = positions };
            }

            var lat = d.LateralBuckling ?? new LateralBuckling();
            lat = lat with
            {
                Top = Flange(Lateral[0], Lateral[1], lat.Top),
                Bottom = Flange(Lateral[2], Lateral[3], lat.Bottom),
                Cb = Lateral[4].Dirty ? Lateral[4].Value : lat.Cb,
            };
            d = d with { LateralBuckling = lat == new LateralBuckling() ? null : lat };

            DeflectionLimit? Limit(DesignText ratio, DesignText abs, DeflectionLimit? current)
            {
                if (!ratio.Dirty && !abs.Dirty)
                    return current;
                var n = ratio.Dirty ? ratio.Value : current?.Ratio;
                var a = abs.Dirty ? abs.Value / 1000 : current?.Absolute;
                return n is null && a is null ? null : new DeflectionLimit(n, a);
            }

            var lim = d.Deflection ?? new DeflectionLimits();
            lim = lim with { Total = Limit(Deflection[0], Deflection[1], lim.Total), Active = Limit(Deflection[2], Deflection[3], lim.Active) };
            d = d with { Deflection = lim == new DeflectionLimits() ? null : lim };

            var p = m.Placement ?? new SectionPlacement();
            if (Point is { } pt && pt != _initialPoint)
                p = p with { Point = pt };
            double Mm(DesignText f, double current) => f.Dirty ? (f.Value ?? 0) / 1000 : current;
            p = p with
            {
                LocalOffsetAtStart = new Vector3(p.LocalOffsetAtStart.X, Mm(Offsets[0], p.LocalOffsetAtStart.Y), Mm(Offsets[1], p.LocalOffsetAtStart.Z)),
                LocalOffsetAtEnd = new Vector3(p.LocalOffsetAtEnd.X, Mm(Offsets[2], p.LocalOffsetAtEnd.Y), Mm(Offsets[3], p.LocalOffsetAtEnd.Z)),
            };
            if (AffectsAnalysis.Dirty)
                p = p with { AffectsAnalysis = AffectsAnalysis.Value == true };
            changes[m.Id] = (d, p);
        }

        if (MemberDesignEdits.Problems(_document, changes) is { Count: > 0 } problems)
        {
            Error = string.Join("\n", problems.Take(4)) + (problems.Count > 4 ? "\n…" : "");
            return false;
        }

        Error = "";
        var done = _execute(MemberDesignEdits.Set(changes));
        Message = done ? L.Format("design.applied", _members.Count) : L["design.unchanged"];
        return true;
    }
}
