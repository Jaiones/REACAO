using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>
/// Campo de texto da janela Tipo de barra: começa com o valor comum das barras selecionadas (vazio, com "vários",
/// quando diferem). Só os campos mudados são aplicados.
/// </summary>
public sealed partial class DesignText(string label, string unit, string initial, string placeholder) : ObservableObject
{
    public string Label { get; } = label;

    public string Unit { get; } = unit;

    public string Initial { get; } = initial;

    public string Placeholder { get; } = placeholder;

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

/// <summary>
/// O que os desenhos das abas mostram: comprimento (m), coeficientes de flambagem, travamentos de cada mesa (m a partir
/// do nó inicial) e limites de flecha (L/n e absoluta em mm).
/// </summary>
public sealed record MemberSketchData(double Length, double Ky, double Kz, IReadOnlyList<double> TopBraces,
    IReadOnlyList<double> BottomBraces, double? Ratio, double? Absolute);

/// <summary>Cartão de um tipo de barra na aba Verificação: desenho, o que muda na verificação e as limitações.</summary>
public sealed partial class RoleCard(Choice<MemberRole> role, string text, string icon) : ObservableObject
{
    public Choice<MemberRole> Role { get; } = role;

    public string Title => Role.Label;

    public string Text { get; } = text;

    /// <summary>Chave do ícone (Icon.role.*).</summary>
    public string Icon { get; } = icon;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Botão de caso de flambagem (vínculos nas pontas e o K teórico), com o desenho.</summary>
public sealed record BucklingPreset(string Label, string Icon, string Factor);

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
        RoleCards = Roles.Select(r => new RoleCard(r, l["role." + r.Value + ".text"], "role." + r.Value.ToString().ToLowerInvariant())).ToList();
        BucklingPresets =
        [
            new(l["design.k.fixedFixed"], "k05", "0,5"),
            new(l["design.k.fixedPinned"], "k07", "0,7"),
            new(l["design.k.pinnedPinned"], "k10", "1"),
            new(l["design.k.fixedFree"], "k20", "2"),
        ];
        // Grade como se vê a seção: 7 8 9 em cima, 1 2 3 embaixo; o centroide (padrão) à parte.
        Tiles = [new(InsertionPoint.Centroid, "CG"), .. new[] { 7, 8, 9, 4, 5, 6, 1, 2, 3 }.Select(i => new InsertionTile((InsertionPoint)i, i.ToString(CultureInfo.InvariantCulture)))];
    }

    public Localizer L { get; }

    public IReadOnlyList<Choice<MemberRole>> Roles { get; }

    /// <summary>Os tipos com desenho e explicação (item 7 de 05/12).</summary>
    public IReadOnlyList<RoleCard> RoleCards { get; }

    /// <summary>Casos de flambagem prontos (K teórico pelos vínculos das pontas, item 8 de 05/12).</summary>
    public IReadOnlyList<BucklingPreset> BucklingPresets { get; }

    [RelayCommand]
    private void PickRole(RoleCard card) => Role = card.Role;

    partial void OnRoleChanged(Choice<MemberRole>? value)
    {
        foreach (var c in RoleCards)
            c.IsSelected = c.Role.Value == value?.Value;
    }

    /// <summary>Escolhe o caso de flambagem no eixo y ou z: preenche o K e limpa o comprimento.</summary>
    public void PickBuckling(char axis, BucklingPreset preset)
    {
        var (k, length) = axis == 'y' ? (Buckling[0], Buckling[1]) : (Buckling[2], Buckling[3]);
        k.Text = preset.Factor;
        length.Text = "";
    }

    [RelayCommand]
    private void PickBucklingY(BucklingPreset preset) => PickBuckling('y', preset);

    [RelayCommand]
    private void PickBucklingZ(BucklingPreset preset) => PickBuckling('z', preset);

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

    /// <summary>Deslocamentos nos eixos locais: y e z no início e y e z no fim (mm). Trocados de uma vez: a tela os lê por índice.</summary>
    [ObservableProperty]
    private IReadOnlyList<DesignText> _offsets = [];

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

    /// <summary>Aba aberta: 0 verificação, 1 flambagem, 2 flambagem lateral, 3 flecha, 4 disposição.</summary>
    [ObservableProperty]
    private int _selectedTab;

    /// <summary>Contorno do perfil da primeira barra (desenho da disposição e dos botões de giro).</summary>
    [ObservableProperty]
    private ProfileOutline? _outline;

    /// <summary>Comprimento da primeira barra (m), para os desenhos.</summary>
    [ObservableProperty]
    private double _length = 1;

    // Giro: em pé (0°), deitado (90°) ou outro ângulo; nulo = barras com giros diferentes.
    public const int RollStanding = 0, RollLying = 1, RollFree = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RollRadians), nameof(IsRollFree), nameof(IsRollStanding), nameof(IsRollLying))]
    private int? _rollMode;

    public bool IsRollStanding => RollMode == RollStanding;

    public bool IsRollLying => RollMode == RollLying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RollRadians))]
    private string _rollText = "";

    private double? _initialRoll;

    public bool IsRollFree => RollMode == RollFree;

    /// <summary>Giro escolhido em graus (nulo se não mudou ou se o texto não é número).</summary>
    private double? RollDegrees => RollMode switch
    {
        RollStanding => 0,
        RollLying => 90,
        RollFree => DesignText.Parse(RollText) is { } v && !double.IsNaN(v) ? v : null,
        _ => null,
    };

    /// <summary>Giro mostrado nos desenhos (o comum das barras enquanto nada muda).</summary>
    public double RollRadians => (RollDegrees ?? _initialRoll ?? 0) * Math.PI / 180;

    [RelayCommand]
    private void PickRoll(string mode) => RollMode = int.Parse(mode, CultureInfo.InvariantCulture);

    /// <summary>Deslocamentos iguais nas duas pontas (uma coluna só na tela).</summary>
    [ObservableProperty]
    private bool _sameLocal = true;

    [ObservableProperty]
    private bool _sameGlobal = true;

    private bool _initialSameLocal = true, _initialSameGlobal = true;

    /// <summary>Deslocamentos nos eixos globais: X, Y, Z no início e X, Y, Z no fim (mm). Trocados de uma vez.</summary>
    [ObservableProperty]
    private IReadOnlyList<DesignText> _globalOffsets = [];

    /// <summary>Dados dos desenhos das abas (mudam conforme o que se digita).</summary>
    public MemberSketchData Sketch
    {
        get
        {
            double K(DesignText k, DesignText l) =>
                k.Value is > 0 and var kv ? kv : l.Value is > 0 and var lv && Length > 0 ? lv / Length : 1;
            IReadOnlyList<double> Braces(DesignText f) =>
                f.Text.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => DesignText.Parse(x) ?? double.NaN)
                    .Where(v => v > 0 && v < Length).ToList();
            return Buckling.Count < 4 || Lateral.Count < 5 || Deflection.Count < 4
                ? new MemberSketchData(Length, 1, 1, [], [], null, null)
                : new MemberSketchData(Length, K(Buckling[0], Buckling[1]), K(Buckling[2], Buckling[3]), Braces(Lateral[1]), Braces(Lateral[3]),
                    Deflection[0].Value is > 0 and var n ? n : null, Deflection[1].Value is > 0 and var a ? a : null);
        }
    }

    private void Watch(IEnumerable<DesignText> fields)
    {
        foreach (var f in fields)
            f.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Sketch));
    }

    /// <summary>Contornos das seções (o programa usa o do catálogo e dos perfis do usuário; os testes, o padrão).</summary>
    public IProfileOutlineSource Outlines { get; init; } = CatalogOutlineSource.Instance;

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

        // Barra ligada a critério (formato 14): mostra o projeto que vale para ela, não só o que ela guarda.
        var designs = _members.Select(m => CriterionEdits.Effective(d, m)).ToList();
        RefreshCriterion();
        var places = _members.Select(m => m.Placement ?? new SectionPlacement()).ToList();
        var c = L.Culture;
        string N(double? v) => v is { } x ? x.ToString("0.###", c) : "";

        DesignText Text<T>(IReadOnlyList<T> items, Func<T, double?> get, string label, string unit)
        {
            var values = items.Select(get).Distinct().ToList();
            return new DesignText(L[label], unit, values.Count == 1 ? N(values[0]) : "", values.Count > 1 ? L["properties.many.placeholder"] : "");
        }

        DesignText List(Func<MemberDesign, FlangeBracing?> get, string label)
        {
            var values = designs.Select(x => string.Join("; ", get(x)?.BracePositions?.Select(p => p.ToString("0.###", c)) ?? [])).Distinct().ToList();
            return new DesignText(L[label], "m", values.Count == 1 ? values[0] : "", values.Count > 1 ? L["properties.many.placeholder"] : "");
        }

        DesignFlag Flag(Func<MemberDesign, bool> get, string label)
        {
            var values = designs.Select(get).Distinct().ToList();
            return new DesignFlag(L[label], values.Count == 1 ? values[0] : null);
        }

        var roles = designs.Select(x => x.Role).Distinct().ToList();
        _initialRole = roles.Count == 1 ? roles[0] : null;
        Role = Roles.FirstOrDefault(r => r.Value == _initialRole);
        RefreshOptions();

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
        Offsets =
        [
            Text(places, p => p.LocalOffsetAtStart.Y * 1000, "design.dyStart", "mm"),
            Text(places, p => p.LocalOffsetAtStart.Z * 1000, "design.dzStart", "mm"),
            Text(places, p => p.LocalOffsetAtEnd.Y * 1000, "design.dyEnd", "mm"),
            Text(places, p => p.LocalOffsetAtEnd.Z * 1000, "design.dzEnd", "mm"),
        ];
        GlobalOffsets =
        [
            Text(places, p => p.GlobalOffsetAtStart.X * 1000, "design.dxStart", "mm"),
            Text(places, p => p.GlobalOffsetAtStart.Y * 1000, "design.dyGlobalStart", "mm"),
            Text(places, p => p.GlobalOffsetAtStart.Z * 1000, "design.dzGlobalStart", "mm"),
            Text(places, p => p.GlobalOffsetAtEnd.X * 1000, "design.dxEnd", "mm"),
            Text(places, p => p.GlobalOffsetAtEnd.Y * 1000, "design.dyGlobalEnd", "mm"),
            Text(places, p => p.GlobalOffsetAtEnd.Z * 1000, "design.dzGlobalEnd", "mm"),
        ];
        SameLocal = _initialSameLocal = places.All(p => p.LocalOffsetAtStart == p.LocalOffsetAtEnd);
        SameGlobal = _initialSameGlobal = places.All(p => p.GlobalOffsetAtStart == p.GlobalOffsetAtEnd);

        var rolls = _members.Select(m => Math.Round(m.RollAngle * 180 / Math.PI, 6)).Distinct().ToList();
        _initialRoll = rolls.Count == 1 ? rolls[0] : null;
        RollMode = _initialRoll switch { 0 => RollStanding, 90 => RollLying, null => null, _ => RollFree };
        RollText = _initialRoll is { } r0 ? r0.ToString("0.##", c) : "";
        Outline = _members.Count > 0 ? Outlines.Find(_members[0].Section) : null;
        Length = _members.Count > 0 ? Math.Max(1e-6, Math.Sqrt(Math.Pow(_members[0].End.X - _members[0].Start.X, 2)
            + Math.Pow(_members[0].End.Y - _members[0].Start.Y, 2) + Math.Pow(_members[0].End.Z - _members[0].Start.Z, 2))) : 1;
        Watch(Buckling.Concat(Lateral).Concat(Deflection));
        OnPropertyChanged(nameof(Sketch));
        OnPropertyChanged(nameof(RollRadians));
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

    /// <summary>
    /// Aplica só a aba aberta (avaliação de 05/12, item 8): as mudanças das outras abas saem da conta e voltam depois,
    /// ainda por aplicar, mesmo que a janela se refaça com o modelo novo.
    /// </summary>
    public bool ApplyChanges()
    {
        var restore = HoldOtherTabs();
        try
        {
            return ApplyAll();
        }
        finally
        {
            restore();
        }
    }

    /// <summary>Tira das contas o que foi mudado fora da aba aberta e devolve como pôr de volta (pela posição).</summary>
    private Action HoldOtherTabs()
    {
        var tab = SelectedTab;
        var texts = new List<(Func<IReadOnlyList<DesignText>> List, int Index, string Text)>();
        void Texts(int owner, Func<IReadOnlyList<DesignText>> list)
        {
            if (owner == tab)
                return;
            var l = list();
            for (var i = 0; i < l.Count; i++)
            {
                if (!l[i].Dirty)
                    continue;
                texts.Add((list, i, l[i].Text));
                l[i].Text = l[i].Initial;
            }
        }

        Texts(1, () => Buckling);
        Texts(2, () => Lateral);
        Texts(3, () => Deflection);
        Texts(4, () => Offsets);
        Texts(4, () => GlobalOffsets);

        var flags = new List<(int Index, bool? Value)>();
        foreach (var (index, owner) in new[] { (0, 0), (1, 0), (2, 1), (3, 4) })
        {
            if (owner == tab || index >= Flags.Count || !Flags[index].Dirty)
                continue;
            flags.Add((index, Flags[index].Value));
            Flags[index].Value = Flags[index].Initial;
        }

        var role = tab != 0 && Role?.Value != _initialRole ? Role : null;
        if (role is not null)
            Role = Roles.FirstOrDefault(r => r.Value == _initialRole);
        var placement = tab != 4 ? (Point, RollMode, RollText, SameLocal, SameGlobal) : default;
        if (tab != 4)
        {
            Point = _initialPoint;
            RollMode = _initialRoll switch { 0 => RollStanding, 90 => RollLying, null => null, _ => RollFree };
            RollText = _initialRoll is { } r0 ? r0.ToString("0.##", L.Culture) : "";
            (SameLocal, SameGlobal) = (_initialSameLocal, _initialSameGlobal);
        }

        return () =>
        {
            foreach (var (list, index, text) in texts)
                if (list() is { } l && index < l.Count)
                    l[index].Text = text;
            foreach (var (index, value) in flags)
                if (index < Flags.Count)
                    Flags[index].Value = value;
            if (role is not null)
                Role = Roles.FirstOrDefault(r => r.Value == role.Value);
            if (tab != 4)
                (Point, RollMode, RollText, SameLocal, SameGlobal) = placement;
        };
    }

    private bool ApplyAll()
    {
        Message = "";
        IReadOnlyList<double>? Positions(DesignText f) =>
            f.Text.Split([';', ' '], StringSplitOptions.RemoveEmptyEntries).Select(x => DesignText.Parse(x) ?? double.NaN).ToList() is { Count: > 0 } v ? v : null;

        // Números digitados: as listas de travamentos (Lateral 1 e 3) são conferidas item a item.
        var braces = new[] { Lateral[1], Lateral[3] };
        var bad = Buckling.Concat(Lateral).Concat(Deflection).Concat(Offsets).Concat(GlobalOffsets)
            .FirstOrDefault(f => f.Dirty && (braces.Contains(f) ? Positions(f)?.Any(double.IsNaN) == true : f.Value is double.NaN));
        if (bad is not null)
        {
            Error = L.Format("design.error.number", bad.Label);
            return false;
        }

        var changes = new Dictionary<int, (MemberDesign, SectionPlacement)>();
        foreach (var m in _members)
        {
            var d = CriterionEdits.Effective(_document, m);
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
            var localStart = new Vector3(p.LocalOffsetAtStart.X, Mm(Offsets[0], p.LocalOffsetAtStart.Y), Mm(Offsets[1], p.LocalOffsetAtStart.Z));
            var globalStart = new Vector3(Mm(GlobalOffsets[0], p.GlobalOffsetAtStart.X), Mm(GlobalOffsets[1], p.GlobalOffsetAtStart.Y),
                Mm(GlobalOffsets[2], p.GlobalOffsetAtStart.Z));
            // "Iguais nas duas pontas": o fim copia o início; senão cada ponta tem os seus campos.
            p = p with
            {
                LocalOffsetAtStart = localStart,
                LocalOffsetAtEnd = SameLocal ? localStart
                    : new Vector3(p.LocalOffsetAtEnd.X, Mm(Offsets[2], p.LocalOffsetAtEnd.Y), Mm(Offsets[3], p.LocalOffsetAtEnd.Z)),
                GlobalOffsetAtStart = globalStart,
                GlobalOffsetAtEnd = SameGlobal ? globalStart
                    : new Vector3(Mm(GlobalOffsets[3], p.GlobalOffsetAtEnd.X), Mm(GlobalOffsets[4], p.GlobalOffsetAtEnd.Y), Mm(GlobalOffsets[5], p.GlobalOffsetAtEnd.Z)),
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

        if (RollMode == RollFree && RollDegrees is null)
        {
            Error = L.Format("design.error.number", L["design.rollFree"]);
            return false;
        }

        Error = "";
        // O giro vai no mesmo passo do desfazer que o projeto e a disposição.
        var edit = MemberDesignEdits.Set(changes);
        if (RollDegrees is { } deg && deg != _initialRoll)
        {
            var roll = PropertyEdits.SetMembers(_members.Select(m => m.Id).ToList(), new MemberChanges { RollAngle = deg * Math.PI / 180 });
            var design = edit;
            edit = new EditCommand("edit.memberDesign", d => roll.Apply(design.Apply(d)), _members.Count);
        }

        // Tirante, como o "Tie" do CYPE 3D: treliça que só trabalha tracionada também na análise (lote C, ADR 0037).
        if (Role?.Value == MemberRole.Tie && Role.Value != _initialRole)
        {
            var tension = MemberKinds.Set(_members.Select(m => m.Id).ToList(), MemberKind.Bracing);
            var before = edit;
            edit = new EditCommand("edit.memberDesign", d => tension.Apply(before.Apply(d)), _members.Count);
        }

        var done = _execute(edit);
        Message = done ? L.Format("design.applied", _members.Count) : L["design.unchanged"];
        return true;
    }
}
