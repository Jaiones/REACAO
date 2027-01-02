using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;
using Reacao.Editor.Session;

namespace Reacao.App.ViewModels;

/// <summary>Opção de lista com texto traduzido.</summary>
public sealed record Choice<T>(string Label, T Value)
{
    public override string ToString() => Label;
}

/// <summary>Botão da janela de carga: tipo de carga ou direção, com o desenho e a marca de escolhido.</summary>
public sealed partial class LoadTile(string label, object value) : ObservableObject
{
    public string Label { get; } = label;

    public object Value { get; } = value;

    /// <summary>Eixo e sentido (botões de direção).</summary>
    public int Axis { get; init; }

    public int Sign { get; init; }

    public bool IsLocal { get; init; }

    public MemberLoadType? LoadType => Value as MemberLoadType?;

    /// <summary>Apoio do botão (nulo no personalizado).</summary>
    public SupportType? Support => Value as SupportType?;

    /// <summary>Chave do ícone (sem o "Icon."), nos botões com ícone.</summary>
    public string? Icon { get; init; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Estado de um grau de liberdade no apoio personalizado.</summary>
public enum DofState
{
    Free,
    Fixed,
    Elastic,
}

/// <summary>Grau de liberdade do apoio personalizado (Dx, Dy, Dz, Gx, Gy, Gz): livre, fixo ou elástico com a rigidez.</summary>
public sealed partial class DofRow(string name, string unit) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>kN/m para translação, kN·m/rad para rotação.</summary>
    public string Unit { get; } = unit;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree), nameof(IsFixed), nameof(IsElastic))]
    private DofState _state = DofState.Fixed;

    [ObservableProperty]
    private double _stiffness = 10000;

    public bool IsFree { get => State == DofState.Free; set { if (value) State = DofState.Free; } }

    public bool IsFixed { get => State == DofState.Fixed; set { if (value) State = DofState.Fixed; } }

    public bool IsElastic { get => State == DofState.Elastic; set { if (value) State = DofState.Elastic; } }
}

/// <summary>
/// Opções das ferramentas, mostradas no painel Propriedades enquanto a ferramenta está ativa (estado só de tela).
/// A escolha de seção e material no catálogo completo entra com o inspetor (item 6); aqui a lista traz as seções e
/// materiais em uso e alguns perfis e aços comuns do catálogo.
/// </summary>
/// <summary>Pano de carga na lista da ferramenta: texto e os botões de somar carga e apagar.</summary>
public sealed partial class PanelRow(ToolOptions owner, int id, string text)
{
    public int Id { get; } = id;

    public string Text { get; } = text;

    [RelayCommand]
    private void AddLoad() => owner.Runner?.LoadPanel(Id);

    [RelayCommand]
    private void Delete() => owner.Runner?.DeletePanel(Id);
}

public sealed partial class ToolOptions : ObservableObject
{
    /// <summary>Perfis oferecidos quando o modelo ainda não tem barras (designações dos catálogos embutidos).</summary>
    public static readonly string[] CommonProfiles = ["W 150 x 13,0", "W 200 x 15,0", "W 200 x 22,5", "W 250 x 25,3", "W 310 x 32,7", "U 152 x 12,2", "L 50,80 x 4,76", "Ue 200 x 75 x 20 x 2,00", "Redondo 12,70"];

    /// <summary>Retângulos de concreto oferecidos depois dos perfis de aço (pilares e vigas de prédio pequeno).</summary>
    public static readonly string[] CommonConcrete = ["Ret 20×40", "Ret 20×50", "Ret 25×50", "Ret 30×30", "Ret 30×60"];

    public ObservableCollection<Section> Sections { get; } = [];

    /// <summary>Perfis do usuário, oferecidos depois dos comuns.</summary>
    public Reacao.Editor.Catalog.UserProfileRegistry? UserProfiles { get; init; }

    public ObservableCollection<Material> Materials { get; } = [];

    public ObservableCollection<Choice<SupportType>> SupportTypes { get; } = [];


    [ObservableProperty]
    private Section? _section;

    [ObservableProperty]
    private Material? _material;

    // Perfil de madeira ou de concreto não fica com o aço da barra anterior (e vice-versa).
    partial void OnSectionChanged(Section? value)
    {
        if (value is not null && Reacao.Editor.Catalog.MaterialChoices.Matching(value, Materials, Material) is { } m)
            Material = m;
    }

    // Escolher um concreto com perfil de aço na barra leva ao primeiro retângulo de concreto (e o aço, ao perfil de aço).
    private bool _refreshing;

    partial void OnMaterialChanged(Material? value)
    {
        if (_refreshing || value is null || Section is null)
            return;
        var concrete = ConcreteSections.TryParse(Section.Name, out _);
        if (value.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete && !concrete)
            Section = Sections.FirstOrDefault(s => ConcreteSections.TryParse(s.Name, out _)) ?? Section;
        else if (value.Kind == MaterialKind.Steel && concrete)
            Section = Sections.FirstOrDefault(s => ProfileCatalogs.FindAll(s.Name).Any()) ?? Section;
    }

    /// <summary>Barra encadeada: o fim de uma é o começo da próxima.</summary>
    [ObservableProperty]
    private bool _chain = true;

    [ObservableProperty]
    private Choice<SupportType>? _supportType;

    // Panos de carga (formato 7, ADR 0031).

    /// <summary>Pano numa direção (senão, duas direções: áreas de influência).</summary>
    [ObservableProperty]
    private bool _panelOneWay;

    /// <summary>Pano numa direção: vão ao longo de X global (senão, de Y).</summary>
    [ObservableProperty]
    private bool _panelSpanAlongX = true;

    /// <summary>Carga do pano no caso ativo (kN/m², Z global, negativa para baixo).</summary>
    [ObservableProperty]
    private double _panelLoad = -1;

    public ObservableCollection<PanelRow> Panels { get; } = [];

    public bool HasPanels => Panels.Count > 0;

    /// <summary>Executor das ferramentas, para os botões da lista de panos.</summary>
    internal ToolRunner? Runner { get; set; }

    public void RefreshPanels(ModelDocument d, int? caseKey, Localizer l)
    {
        Panels.Clear();
        foreach (var p in d.LoadPanels.Values)
        {
            var load = caseKey is { } k ? PanelEdits.LoadIn(d, p.Id, k) : 0;
            var text = l.Format(p.Distribution == Core.Model.PanelDistribution.OneWay ? "panel.row.oneWay" : "panel.row.twoWay",
                p.Id, PanelEdits.Area(p).ToString("0.##", l.Culture), load.ToString("0.##", l.Culture));
            Panels.Add(new PanelRow(this, p.Id, text));
        }

        OnPropertyChanged(nameof(HasPanels));
    }

    // Placa (item 6 da segunda avaliação, ADR 0029).

    /// <summary>Espessura da placa (m).</summary>
    [ObservableProperty]
    private double _plateThickness = 0.12;

    /// <summary>Tamanho máximo do elemento da malha (m).</summary>
    [ObservableProperty]
    private double _meshSize = 0.5;

    /// <summary>Espessura da parede (m), separada da laje.</summary>
    [ObservableProperty]
    private double _wallThickness = 0.15;

    /// <summary>Altura da parede (m), da cota do primeiro ponto da base para cima.</summary>
    [ObservableProperty]
    private double _wallHeight = 3.0;

    public ObservableCollection<Material> PlateMaterials { get; } = [];

    /// <summary>Materiais de laje: concretos em uso e os usuais do catálogo (já com o tipo "moldado no local").</summary>
    internal static IReadOnlyList<Material> PlateMaterialChoices(ModelDocument document)
    {
        var list = document.MaterialsInUse.Where(m => m.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete
                       || (m.Kind == MaterialKind.Unspecified && MaterialEdits.Suggest(m) == MaterialKind.CastInPlaceConcrete)).ToList();
        foreach (var fck in new[] { 25.0, 30, 35, 40 })
        {
            var c = Concrete.FromFck(fck).ToCoreMaterial() with { Kind = MaterialKind.CastInPlaceConcrete };
            if (list.All(m => m.Name != c.Name))
                list.Add(c);
        }

        return list;
    }

    [ObservableProperty]
    private Material? _plateMaterial;

    /// <summary>Pressão nas placas (kN/m²): vertical (Z global, negativa para baixo) ou normal à placa.</summary>
    [ObservableProperty]
    private double _surfaceLoad = -2;

    [ObservableProperty]
    private bool _surfaceNormal;

    /// <summary>Carga em linha na laje (kN/m, vertical: negativa para baixo), como o peso de uma parede.</summary>
    [ObservableProperty]
    private double _slabLineLoad = -5;

    /// <summary>Direção da pressão quando não é normal à placa: Z (padrão), X ou Y globais.</summary>
    public ObservableCollection<Choice<Core.Model.ShellLoadDirection>> SurfaceAxes { get; } = [];

    [ObservableProperty]
    private Choice<Core.Model.ShellLoadDirection>? _surfaceAxis;

    /// <summary>Direção da pressão na casca: normal (z local) ou o eixo global escolhido.</summary>
    public Core.Model.ShellLoadDirection SurfaceDirection =>
        SurfaceNormal ? Core.Model.ShellLoadDirection.LocalZ : SurfaceAxis?.Value ?? Core.Model.ShellLoadDirection.GlobalZ;

    /// <summary>Tipo da barra nova: pórtico, treliça, contraventamento (só tração) ou escora (só compressão).</summary>
    public ObservableCollection<Choice<MemberKind>> MemberKindChoices { get; } = [];

    [ObservableProperty]
    private Choice<MemberKind>? _memberKind;

    /// <summary>Tipo da barra nova (pilar, viga, contraventamento…), em botões com ícone; já escolhe o tipo de análise.</summary>
    public ObservableCollection<LoadTile> RoleTiles { get; } = [];

    public MemberRole Role { get; private set; } = MemberRole.Generic;

    /// <summary>Barra nova que cruza outra de pórtico: nó no cruzamento e as duas divididas (botão da barra de status).</summary>
    public bool NodeAtCrossings { get; set; } = true;

    [RelayCommand]
    private void PickRole(LoadTile tile)
    {
        Role = (MemberRole)tile.Value;
        var kind = MemberKinds.ForRole(Role);
        MemberKind = MemberKindChoices.FirstOrDefault(c => c.Value == kind);
        foreach (var x in RoleTiles)
            x.IsSelected = x == tile;
        OnPropertyChanged(nameof(Role));
    }

    [ObservableProperty]
    private double _fx;

    [ObservableProperty]
    private double _fy;

    [ObservableProperty]
    private double _fz = -10;

    [ObservableProperty]
    private double _mx;

    [ObservableProperty]
    private double _my;

    [ObservableProperty]
    private double _mz;

    /// <summary>Ferramenta Carga nodal em modo deslocamento prescrito (recalque) em vez de força e momento.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNodalForce))]
    private bool _prescribed;

    public bool IsNodalForce
    {
        get => !Prescribed;
        set => Prescribed = !value;
    }

    /// <summary>Deslocamento prescrito: translações em mm na tela (o núcleo recebe m) e rotações em rad.</summary>
    [ObservableProperty]
    private double _ux;

    [ObservableProperty]
    private double _uy;

    [ObservableProperty]
    private double _uz = -10;

    [ObservableProperty]
    private double _rx;

    [ObservableProperty]
    private double _ry;

    [ObservableProperty]
    private double _rz;

    // Carga em barra (janela visual, itens 15 e 17 da avaliação): tipo, eixos, direção e sentido, valores e trecho.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec), nameof(IsDistributed), nameof(IsTrapezoidal), nameof(HasPosition), nameof(HasDirection),
        nameof(ValueUnit), nameof(CanProject), nameof(HasPositionOrRange), nameof(ShowAxes))]
    private MemberLoadType _loadType = MemberLoadType.Uniform;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec), nameof(CanProject), nameof(AxisNames))]
    private LoadAxes _loadAxes = LoadAxes.Global;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private int _loadAxis = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private int _loadSign = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private double _loadValue = 5;

    /// <summary>Carga em barra na viga inteira: o clique num trecho leva os trechos alinhados (viga contínua de nó em nó).</summary>
    [ObservableProperty]
    private bool _wholeBeam;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private double _loadEndValue = 5;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private double _loadStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private double _loadEnd = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private bool _relativePositions = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadSpec))]
    private bool _projected;

    /// <summary>Carga descrita pela janela.</summary>
    public MemberLoadSpec LoadSpec => new()
    {
        Type = LoadType,
        Axes = LoadAxes,
        Axis = LoadAxis,
        // Temperatura e alongamento não têm sentido na tela: o sinal é o do valor digitado (+20 °C aquece).
        Sign = HasDirection ? LoadSign : LoadValue < 0 ? -1 : 1,
        Value = Math.Abs(ValueQuantityOrNull is { } q ? Units.ToBase(LoadValue, q) : LoadValue),
        EndValue = Math.Abs(ValueQuantityOrNull is { } q2 ? Units.ToBase(LoadEndValue, q2) : LoadEndValue),
        Start = RelativePositions ? LoadStart : Units.ToBase(LoadStart, Quantity.Length),
        End = IsTrapezoidal ? (RelativePositions ? LoadEnd : Units.ToBase(LoadEnd, Quantity.Length)) : null,
        RelativePositions = RelativePositions,
        Projected = Projected,
    };

    public bool IsDistributed => LoadType is MemberLoadType.Uniform or MemberLoadType.Trapezoidal;

    /// <summary>Carga com valor final e trecho: trapezoidal e momento distribuído.</summary>
    public bool IsTrapezoidal => LoadType is MemberLoadType.Trapezoidal or MemberLoadType.DistributedMoment;

    public bool HasPosition => LoadType is MemberLoadType.Point or MemberLoadType.Moment;

    public bool HasDirection => LoadType is not (MemberLoadType.Temperature or MemberLoadType.Elongation);

    /// <summary>Globais ou locais: o gradiente de temperatura é sempre local (y ou z).</summary>
    public bool ShowAxes => HasDirection && LoadType != MemberLoadType.TemperatureGradient;

    public bool HasPositionOrRange => HasPosition || IsTrapezoidal;

    public string PositionUnit => RelativePositions ? "× L" : Units.LengthSymbol;

    partial void OnRelativePositionsChanged(bool value) => OnPropertyChanged(nameof(PositionUnit));

    public bool CanProject => IsDistributed && LoadAxes == LoadAxes.Global;

    public string ValueUnit => LoadType switch
    {
        MemberLoadType.Temperature or MemberLoadType.TemperatureGradient => "°C",
        MemberLoadType.Elongation => "mm",
        MemberLoadType.DistributedMoment => "kN·m/m", // shortcut: sem unidade de exibição, como a temperatura
        _ => Units.Unit(ValueQuantity),
    };

    /// <summary>Grandeza do valor da carga em barra (temperatura e alongamento não mudam de unidade).</summary>
    private Quantity? ValueQuantityOrNull => LoadType switch
    {
        MemberLoadType.Point => Quantity.Force,
        MemberLoadType.Moment => Quantity.Moment,
        MemberLoadType.Temperature or MemberLoadType.Elongation or MemberLoadType.TemperatureGradient
            or MemberLoadType.DistributedMoment => null,
        _ => Quantity.ForcePerLength,
    };

    private Quantity ValueQuantity => ValueQuantityOrNull ?? Quantity.Force;

    // ------------------------------------------------------------------ unidades de exibição

    private DisplayUnits _units = DisplayUnits.Default;

    /// <summary>
    /// Unidades de exibição: as caixas de carga e as posições em metro se digitam nelas, e o que vai para o modelo volta
    /// para kN e m. Trocar a unidade converte o que já está digitado (a carga continua a mesma).
    /// </summary>
    public DisplayUnits Units
    {
        get => _units;
        set
        {
            if (value == _units)
                return;
            double Re(double v, Quantity q) => value.Convert(_units.ToBase(v, q), q);
            Fx = Re(Fx, Quantity.Force);
            Fy = Re(Fy, Quantity.Force);
            Fz = Re(Fz, Quantity.Force);
            Mx = Re(Mx, Quantity.Moment);
            My = Re(My, Quantity.Moment);
            Mz = Re(Mz, Quantity.Moment);
            if (ValueQuantityOrNull is { } q)
            {
                LoadValue = Re(LoadValue, q);
                LoadEndValue = Re(LoadEndValue, q);
            }

            if (!RelativePositions)
            {
                LoadStart = Re(LoadStart, Quantity.Length);
                LoadEnd = Re(LoadEnd, Quantity.Length);
            }

            _units = value;
            OnPropertyChanged(nameof(Units));
            OnPropertyChanged(nameof(ValueUnit));
            OnPropertyChanged(nameof(PositionUnit));
            OnPropertyChanged(nameof(ForceUnit));
            OnPropertyChanged(nameof(MomentUnit));
        }
    }

    public string ForceUnit => Units.ForceSymbol;

    public string MomentUnit => Units.Unit(Quantity.Moment);

    /// <summary>Forças e momentos nodais em kN e kN·m, para o modelo.</summary>
    public (double Fx, double Fy, double Fz, double Mx, double My, double Mz) NodalInBase =>
        (Units.ToBase(Fx, Quantity.Force), Units.ToBase(Fy, Quantity.Force), Units.ToBase(Fz, Quantity.Force),
            Units.ToBase(Mx, Quantity.Moment), Units.ToBase(My, Quantity.Moment), Units.ToBase(Mz, Quantity.Moment));

    /// <summary>Nomes dos eixos nos botões de direção (maiúsculos globais, minúsculos locais).</summary>
    public IReadOnlyList<string> AxisNames => LoadAxes == LoadAxes.Global ? ["X", "Y", "Z"] : ["x", "y", "z"];

    /// <summary>Carga uniforme com sinal no eixo Z global (atalho das versões anteriores).</summary>
    public double LineLoad
    {
        get => LoadSign * LoadValue;
        set
        {
            LoadType = MemberLoadType.Uniform;
            LoadAxes = LoadAxes.Global;
            LoadAxis = 2;
            LoadSign = value < 0 ? -1 : 1;
            LoadValue = Math.Abs(value);
        }
    }

    /// <summary>Botões de apoio pronto (com desenho), como a lista do CYPE 3D, e o personalizado por último.</summary>
    public ObservableCollection<LoadTile> SupportTiles { get; } = [];

    /// <summary>Graus de liberdade do apoio personalizado.</summary>
    public ObservableCollection<DofRow> Dofs { get; } =
    [
        new("Dx", "kN/m"), new("Dy", "kN/m"), new("Dz", "kN/m"), new("Gx", "kN·m/rad"), new("Gy", "kN·m/rad"), new("Gz", "kN·m/rad"),
    ];

    /// <summary>O apoio é o personalizado (graus de liberdade um a um).</summary>
    [ObservableProperty]
    private bool _customSupport;

    [RelayCommand]
    private void PickSupportTile(LoadTile tile)
    {
        if (tile.Value is SupportType t)
        {
            CustomSupport = false;
            SupportType = SupportTypes.FirstOrDefault(c => c.Value == t);
            if (t != Editor.Editing.SupportType.None)
            {
                // O personalizado parte do último pronto escolhido.
                var f = SupportPresets.Of(t).Fixes;
                for (var i = 0; i < 6; i++)
                    Dofs[i].State = f[i] ? DofState.Fixed : DofState.Free;
            }
        }
        else
        {
            CustomSupport = true;
        }

        foreach (var x in SupportTiles)
            x.IsSelected = x == tile;
    }

    /// <summary>Restrições e molas do personalizado (molas só nas direções elásticas).</summary>
    public (bool[] Fixes, double[] Springs) CustomRestraints =>
        (Dofs.Select(d => d.State == DofState.Fixed).ToArray(), Dofs.Select(d => d.State == DofState.Elastic ? Math.Max(0, d.Stiffness) : 0).ToArray());

    /// <summary>Botões de tipo de carga (com desenho), na ordem do enum.</summary>
    public ObservableCollection<LoadTile> LoadTypeTiles { get; } = [];

    /// <summary>Botões de direção e sentido: +X, −X, +Y, −Y, +Z, −Z (ou x, y, z locais).</summary>
    public ObservableCollection<LoadTile> DirectionTiles { get; } = [];

    [RelayCommand]
    private void PickLoadTile(LoadTile tile)
    {
        switch (tile.Value)
        {
            case MemberLoadType t:
                LoadType = t;
                if (t == MemberLoadType.TemperatureGradient)
                {
                    LoadAxes = LoadAxes.Local;
                    if (LoadAxis == 0)
                        LoadAxis = 2;
                }

                break;
            case (int axis, int sign):
                SetDirection(axis, sign);
                break;
        }

        SyncTiles();
    }

    [RelayCommand]
    private void PickAxes(string axes)
    {
        LoadAxes = axes == "local" ? LoadAxes.Local : LoadAxes.Global;
        SyncTiles();
    }

    /// <summary>Monta os botões (textos no idioma da tela) e marca os escolhidos.</summary>
    public void BuildTiles(Localizer l)
    {
        LoadTypeTiles.Clear();
        foreach (var t in Enum.GetValues<MemberLoadType>())
            LoadTypeTiles.Add(new LoadTile(l["load.type." + t.ToString().ToLowerInvariant()], t));
        SyncTiles();
    }

    private void SyncTiles()
    {
        foreach (var t in LoadTypeTiles)
            t.IsSelected = Equals(t.Value, LoadType);
        DirectionTiles.Clear();
        var names = AxisNames;
        foreach (var axis in LoadType == MemberLoadType.TemperatureGradient ? new[] { 1, 2 } : [0, 1, 2])
        foreach (var sign in new[] { 1, -1 })
        {
            DirectionTiles.Add(new LoadTile((sign > 0 ? "+" : "−") + names[axis], (axis, sign))
            {
                Axis = axis, Sign = sign, IsLocal = LoadAxes == LoadAxes.Local, IsSelected = axis == LoadAxis && sign == LoadSign,
            });
        }

        OnPropertyChanged(nameof(IsGlobal));
    }

    public bool IsGlobal => LoadAxes == LoadAxes.Global;

    /// <summary>Escolhe direção e sentido pelo botão (eixo e sinal).</summary>
    public void SetDirection(int axis, int sign)
    {
        LoadAxis = Math.Clamp(axis, 0, 2);
        LoadSign = sign >= 0 ? 1 : -1;
        SyncTiles();
    }

    [ObservableProperty]
    private int _arrayCount = 3;

    /// <summary>Tipo da matriz (5.4b): 0 linear, 1 polar, 2 retangular.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPolarArray), nameof(IsRectangularArray))]
    private int _arrayKind;

    public bool IsPolarArray => ArrayKind == 1;

    public bool IsRectangularArray => ArrayKind == 2;

    /// <summary>Ângulo entre cópias da matriz polar (graus), em torno da normal do plano da vista.</summary>
    [ObservableProperty]
    private double _arrayAngle = 90;

    /// <summary>Cópias na segunda direção da matriz retangular (perpendicular ao vetor clicado, no plano da vista).</summary>
    [ObservableProperty]
    private int _arrayRows = 1;

    /// <summary>Espaçamento na segunda direção da matriz retangular (m).</summary>
    [ObservableProperty]
    private double _arrayRowSpacing = 5;

    partial void OnArrayCountChanged(int value)
    {
        if (value < 1)
            ArrayCount = 1;
        else if (value > 200)
            ArrayCount = 200;
    }

    /// <summary>Esquece a seção e o material escolhidos (projeto novo ou aberto): voltam a ser os mais usados do modelo.</summary>
    public void Reset()
    {
        Section = null;
        Material = null;
    }

    /// <summary>Seção escolhida no catálogo (botão "…"): entra na lista, se ainda não estiver, e fica escolhida.</summary>
    public void UseSection(Section section)
    {
        var known = Sections.FirstOrDefault(s => s.Name == section.Name);
        if (known is null)
            Sections.Add(known = section);
        Section = known;
    }

    /// <summary>As listas foram refeitas: quem mostra as mesmas listas repõe as suas escolhas.</summary>
    public event Action? Refreshed;

    /// <summary>Atualiza as listas pelo documento e pelo idioma, mantendo as escolhas quando possível.</summary>
    public void Refresh(ModelDocument document, Localizer l)
    {
        var keepSection = Section?.Name;
        Sections.Clear();
        foreach (var s in document.SectionsInUse.OrderBy(s => s.Name, StringComparer.Ordinal))
            Sections.Add(s);
        foreach (var name in CommonProfiles)
        {
            if (Sections.Any(s => s.Name == name))
                continue;
            if (ProfileCatalogs.FindAll(name).FirstOrDefault() is { } p)
                Sections.Add(p.ToCoreSection());
        }

        // Seções de concreto usuais: sem elas o prédio de concreto do zero começava com um W 150 (percurso de 25/12).
        foreach (var name in CommonConcrete)
        {
            if (Sections.All(s => s.Name != name) && ConcreteSections.TryParse(name, out var c))
                Sections.Add(c!.ToCoreSection());
        }

        foreach (var p in UserProfiles?.Catalog?.Profiles ?? [])
        {
            if (Sections.All(s => s.Name != p.Designation))
                Sections.Add(p.ToCoreSection());
        }

        var used = MostUsed(document);
        Section = Sections.FirstOrDefault(s => s.Name == keepSection)
                  ?? Sections.FirstOrDefault(s => s.Name == used)
                  ?? Sections.FirstOrDefault();

        var keepMaterial = Material?.Name;
        Materials.Clear();
        // Em uso, todos os aços, os concretos usuais e as madeiras da NBR 7190-1.
        foreach (var m in Reacao.Editor.Catalog.MaterialChoices.For(document))
            Materials.Add(m);

        _refreshing = true;
        Material = Materials.FirstOrDefault(m => m.Name == keepMaterial)
                   ?? (Section is { } sec ? Reacao.Editor.Catalog.MaterialChoices.Matching(sec, Materials, null) : null) ?? Materials.First();
        _refreshing = false;

        // Placas: concretos em uso e os usuais do catálogo (já com o tipo "moldado no local").
        var keepPlate = PlateMaterial?.Name;
        PlateMaterials.Clear();
        foreach (var m in PlateMaterialChoices(document))
            PlateMaterials.Add(m);

        // O concreto que a estrutura já usa vem antes do C30 fixo: a casa com vigas e pilares C25 ganhava lajes C30 caladas.
        var concretes = document.Plates.Values.Select(p => p.Material.Name)
            .Concat(document.Members.Values.Where(m => Reacao.Codes.Concrete.ConcreteMemberDesigner.IsConcrete(m.Material)).Select(m => m.Material.Name))
            .GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        PlateMaterial = PlateMaterials.FirstOrDefault(m => m.Name == keepPlate && (concretes.Count == 0 || concretes.Contains(m.Name)))
                        ?? PlateMaterials.FirstOrDefault(m => concretes.Count > 0 && m.Name == concretes[0])
                        ?? PlateMaterials.FirstOrDefault(m => m.Name == keepPlate) ?? PlateMaterials.FirstOrDefault(m => m.Name == "C30") ?? PlateMaterials.First();

        var kind = MemberKind?.Value ?? Editor.Editing.MemberKind.Frame;
        MemberKindChoices.Clear();
        foreach (var k in Enum.GetValues<MemberKind>())
            MemberKindChoices.Add(new(l["memberKind." + k], k));
        MemberKind = MemberKindChoices.First(c => c.Value == kind);
        RoleTiles.Clear();
        foreach (var r in Enum.GetValues<MemberRole>())
            RoleTiles.Add(new LoadTile(l["role." + r + ".short"], r) { Icon = "role." + r.ToString().ToLowerInvariant(), IsSelected = r == Role });

        var axis = SurfaceAxis?.Value ?? Core.Model.ShellLoadDirection.GlobalZ;
        SurfaceAxes.Clear();
        foreach (var a in new[] { Core.Model.ShellLoadDirection.GlobalZ, Core.Model.ShellLoadDirection.GlobalX, Core.Model.ShellLoadDirection.GlobalY })
            SurfaceAxes.Add(new(l["shellLoad.axis." + a], a));
        SurfaceAxis = SurfaceAxes.First(c => c.Value == axis);

        var support = SupportType?.Value ?? Editor.Editing.SupportType.Pinned;
        SupportTypes.Clear();
        foreach (var t in Enum.GetValues<SupportType>())
            SupportTypes.Add(new(l["support." + t.ToString().ToLowerInvariant()], t));
        SupportType = SupportTypes.First(c => c.Value == support);
        SupportTiles.Clear();
        foreach (var t in Enum.GetValues<SupportType>())
            SupportTiles.Add(new LoadTile(l["support." + t.ToString().ToLowerInvariant()], t) { IsSelected = !CustomSupport && t == support });
        SupportTiles.Add(new LoadTile(l["support.custom"], "custom") { IsSelected = CustomSupport });
        BuildTiles(l);
        Refreshed?.Invoke();
    }

    private static string? MostUsed(ModelDocument d) =>
        d.Members.Values.GroupBy(m => m.Section.Name).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
}

/// <summary>
/// Executa as ferramentas de desenho e edição (roteiro v0.2, item 5) a partir dos pontos e cliques das vistas. Fica
/// fora da tela para ser testado: as vistas só entregam o ponto já atraído (<see cref="Point"/>) ou os elementos
/// clicados (<see cref="Pick"/>).
/// </summary>
public sealed partial class ToolRunner : ObservableObject
{
    private readonly DocumentSession _session;
    private readonly InteractionState _i;
    private readonly Localizer _l;
    private readonly Func<int?> _activeCase;
    private Vec3? _first;
    private Vec3? _second;

    /// <summary>Dois pontos das ferramentas da máscara DWG (medir para escalar, mover).</summary>
    public event Action<ToolMode, Vec3[]>? UnderlayPointsPicked;

    /// <summary>Pontos dados nas ferramentas de nova vista: dois (linha do corte) ou três (plano), já conferidos.</summary>
    public event Action<ToolMode, Vec3[]>? ViewPlanePicked;

    public ToolRunner(DocumentSession session, InteractionState interaction, ToolOptions options, Localizer l, Func<int?> activeCase)
    {
        _session = session;
        _i = interaction;
        Options = options;
        _l = l;
        _activeCase = activeCase;
        _i.PlacePoint = Point;
        _i.Confirm = Enter;
        _i.PickElements = Pick;
        _i.StairPreview = StairPreview;
        _l.LanguageChanged += (_, _) => RefreshPrompt();
        Options.PropertyChanged += (_, e) =>
        {
            // Outra forma de escada pede outro número de pontos: recomeça.
            if (e.PropertyName == nameof(ToolOptions.StairShape) && _i.Tool == ToolMode.Stair)
                (Step, _first, _second, _i.LastPoint) = (0, null, null, null);
            if (e.PropertyName == nameof(ToolOptions.StairShape))
                RefreshPrompt();
            if (e.PropertyName == nameof(ToolOptions.ArrayKind) && _i.Tool == ToolMode.Array)
            {
                Finish();
                RefreshPrompt();
            }
        };
    }

    public ToolOptions Options { get; }

    /// <summary>Mensagem da última ação (vai para a barra de status).</summary>
    [ObservableProperty]
    private string _message = "";

    /// <summary>Etapa da ferramenta (0 = esperando o primeiro ponto).</summary>
    public int Step { get; private set; }

    /// <summary>Ferramentas que pedem pontos; as demais pedem elementos.</summary>
    public static bool IsPointTool(ToolMode t) => t is ToolMode.Node or ToolMode.Member or ToolMode.ViewSection or ToolMode.ViewPlane or ToolMode.UnderlayMeasure or ToolMode.UnderlayMove or ToolMode.Move or ToolMode.Copy
        or ToolMode.Mirror or ToolMode.Array or ToolMode.Measure or ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Wall or ToolMode.Opening or ToolMode.Stair
        or ToolMode.SlabLine;

    /// <summary>Que elementos a ferramenta de clique aceita.</summary>
    public static ElementKinds PickKinds(ToolMode t) => t switch
    {
        ToolMode.Support or ToolMode.NodalLoad => ElementKinds.Nodes,
        // Laje (placa) só vira cascas no cálculo: a carga vai na laje inteira; cascas soltas pelos nós.
        ToolMode.ShellLoad => ElementKinds.Nodes | ElementKinds.Plates,
        ToolMode.MemberLoad => ElementKinds.Members,
        _ => ElementKinds.All,
    };

    /// <summary>Liga a ferramenta. Devolve falso (com a mensagem) se faltar seleção ou caso de carga.</summary>
    public bool Start(ToolMode tool)
    {
        Message = "";
        if (tool is ToolMode.Move or ToolMode.Copy or ToolMode.Mirror or ToolMode.Array && _i.Selection.IsEmpty)
        {
            Message = _l["tool.needSelection"];
            return false;
        }

        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad or ToolMode.ShellLoad or ToolMode.SlabLine && _activeCase() is null)
        {
            Message = _l["tool.needCase"];
            return false;
        }

        Options.Refresh(_session.Document, _l);
        Options.RefreshPanels(_session.Document, _activeCase(), _l);
        Options.Runner = this;
        if (tool == ToolMode.Stair)
            Options.StartStair(_session.Document, _activeCase(), _l);
        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad or ToolMode.ShellLoad or ToolMode.SlabLine && CaseName() is { } active)
            Message = _l.Format("tool.load.case", active);
        _first = null;
        _second = null;
        Step = 0;
        _i.LastPoint = null;
        _i.Tool = tool;
        if (tool is ToolMode.Node or ToolMode.Member or ToolMode.Measure or ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Wall or ToolMode.Opening or ToolMode.Stair
            or ToolMode.SlabLine)
            _i.Selection = SelectionSet.Empty;
        _outline.Clear();
        _i.Outline = [];
        RefreshPrompt();

        // Apoio e cargas com elementos já selecionados: aplica na hora e segue com a ferramenta para mais cliques.
        if (!IsPointTool(tool) && !_i.Selection.Filter(PickKinds(tool)).IsEmpty)
            Pick(_i.Selection);
        return true;
    }

    /// <summary>
    /// Enter (ou botão direito sem arrastar, como no CYPE e no AutoCAD): fecha o contorno da laje ou do pano com três
    /// cantos ou mais; nas outras ferramentas encerra a etapa em andamento, como o Esc.
    /// </summary>
    public void Enter()
    {
        // Corte: Enter (ou clique direito) no terceiro passo cria sem profundidade, olhando para o lado padrão.
        if (_i.Tool == ToolMode.ViewSection && Step == 2 && _second is { } b)
        {
            FinishViewPlane(b);
            return;
        }

        if (_i.Tool is ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Opening && _outline.Count >= 3)
        {
            FinishOutline();
            return;
        }

        Escape();
    }

    /// <summary>Esc: volta uma etapa; na primeira, sai da ferramenta.</summary>
    public void Escape()
    {
        if (_i.Tool is ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Opening && _outline.Count > 0)
        {
            // Esc tira o último canto; sem cantos, sai.
            _outline.RemoveAt(_outline.Count - 1);
            _i.Outline = [.. _outline];
            _i.LastPoint = _outline.Count > 0 ? _outline[^1] : null;
            Step = _outline.Count > 0 ? 1 : 0;
            RefreshPrompt();
            return;
        }

        if (Step > 0)
        {
            Step = 0;
            _first = null;
            _second = null;
            _i.LastPoint = null;
            RefreshPrompt();
            return;
        }

        _i.Tool = ToolMode.Select;
        _i.Prompt = "";
    }

    // Nó ou cruzamento de eixos: o clique ali é canto de contorno, não "dentro do vão".
    private bool OnReference(Vec3 p)
    {
        const double tol = 1e-3;
        var d = _session.Document;
        if (d.Nodes.Values.Any(n => Math.Abs(n.X - p.X) < tol && Math.Abs(n.Y - p.Y) < tol && Math.Abs(n.Z - p.Z) < tol))
            return true;
        var axes = d.GridAxes;
        for (var i = 0; i < axes.Count; i++)
            for (var j = i + 1; j < axes.Count; j++)
            {
                var (a, b) = (axes[i], axes[j]);
                double dx1 = a.EndX - a.StartX, dy1 = a.EndY - a.StartY, dx2 = b.EndX - b.StartX, dy2 = b.EndY - b.StartY;
                var den = dx1 * dy2 - dy1 * dx2;
                if (Math.Abs(den) < 1e-12)
                    continue;
                var t = ((b.StartX - a.StartX) * dy2 - (b.StartY - a.StartY) * dx2) / den;
                if (Math.Abs(a.StartX + t * dx1 - p.X) < tol && Math.Abs(a.StartY + t * dy1 - p.Y) < tol)
                    return true;
            }

        return false;
    }

    private double? NextLevel(double z)
    {
        var above = _session.Document.Levels.Select(l => l.Elevation).Where(e => e > z + 1e-3).ToList();
        return above.Count > 0 ? above.Min() : null;
    }

    /// <summary>Ponto dado na vista (já atraído) ou digitado.</summary>
    public bool Point(Vec3 p, WorkPlane plane)
    {
        switch (_i.Tool)
        {
            case ToolMode.Node:
                return PlaceNode(p);

            case ToolMode.Plate when _outline.Count == 0 && !OnReference(p) && DrawEdits.FaceAt(_session.Document, p) is { Count: >= 3 } face:
                // Clique dentro do vão fechado pelas vigas (fora de nó e de cruzamento de eixos): a laje sai do contorno delas.
                _outline.AddRange(face);
                return FinishPlate();

            case ToolMode.Plate or ToolMode.LoadPanel or ToolMode.Opening:
                // Clique no primeiro canto (com três ou mais) fecha o contorno e gera a placa, o pano ou a abertura.
                if (_outline.Count >= 3 && (p - _outline[0]).Length < 1e-3)
                    return FinishOutline();
                if (_outline.Count > 0 && (p - _outline[^1]).Length < 1e-3)
                    return false;
                _outline.Add(p);
                _i.Outline = [.. _outline];
                _i.LastPoint = p;
                Step = 1;
                Message = _l.Format("tool.plate.corner", _outline.Count);
                RefreshPrompt();
                return true;

            case ToolMode.Wall:
                return Step == 0 ? Begin(p) : PlaceWall(p);

            case ToolMode.SlabLine:
                return Step == 0 ? Begin(p) : PlaceSlabLine(p);

            case ToolMode.Stair:
                return PlaceStair(p);

            case ToolMode.Member:
                // Pilar com níveis no modelo: um clique na planta lança o lance até o nível de cima (planta do Paiva, 26/12).
                if (Step == 0 && Options.Role == MemberRole.Column && NextLevel(p.Z) is { } top && Options.Section is not null && Options.Material is not null)
                {
                    var had = _session.Document.Members.Count;
                    _session.History.Execute(DrawEdits.AddMember(p, p with { Z = top }, Options.Section, Options.Material,
                        Options.MemberKind?.Value ?? MemberKind.Frame, Options.Role, Options.NodeAtCrossings));
                    var made = _session.Document.Members.Count > had;
                    Message = made ? _l.Format("tool.member.column", _session.Document.Members.Keys.Max(), Options.Section.Name, top.ToString("0.###", _l.Culture))
                        : _l["tool.member.skipped"];
                    RefreshPrompt();
                    return made;
                }

                if (Step == 0)
                    return Begin(p);
                var count = _session.Document.Members.Count;
                if (Options.Section is null || Options.Material is null)
                    return false;
                _session.History.Execute(DrawEdits.AddMember(_first!.Value, p, Options.Section, Options.Material,
                    Options.MemberKind?.Value ?? MemberKind.Frame, Options.Role, Options.NodeAtCrossings));
                var created = _session.Document.Members.Count > count;
                Message = created
                    ? _l.Format("tool.member.created", _session.Document.Members.Keys.Max(), Options.Section.Name)
                    : _l["tool.member.skipped"];
                if (Options.Chain)
                {
                    _first = p;
                    _i.LastPoint = p;
                }
                else
                {
                    Step = 0;
                    _first = null;
                    _i.LastPoint = null;
                }

                RefreshPrompt();
                return created;

            case ToolMode.UnderlayMeasure or ToolMode.UnderlayMove:
            {
                if (Step == 0)
                    return Begin(p);
                var tool = _i.Tool;
                var first = _first!.Value;
                _first = null;
                Step = 0;
                _i.LastPoint = null;
                _i.Tool = ToolMode.Select;
                _i.Prompt = "";
                UnderlayPointsPicked?.Invoke(tool, [first, p]);
                return true;
            }

            case ToolMode.ViewSection or ToolMode.ViewPlane:
                if (Step == 0)
                    return Begin(p);
                if (Step == 1)
                {
                    if ((p - _first!.Value).Length < 1e-6)
                        return false;
                    _second = p;
                    _i.LastPoint = p;
                    if (_i.Tool == ToolMode.ViewSection)
                    {
                        // Prévia do corte: a linha fica marcada e a caixa da profundidade segue o cursor.
                        _i.Outline = [_first!.Value, p];
                        _i.LastPoint = null;
                    }

                    Step = 2;
                    RefreshPrompt();
                    return true;
                }

                return FinishViewPlane(p);

            case ToolMode.Array when Options.IsPolarArray:
            {
                // Um clique só: o centro; o eixo é a normal do plano da vista.
                var doc = _session.Document;
                var picked = _i.Selection;
                var done = _session.History.Execute(DrawEdits.PolarArray(picked, p, plane.Normal, Options.ArrayAngle * Math.PI / 180, Options.ArrayCount));
                if (done)
                    _i.Selection = Added(doc, _session.Document);
                Message = _l.Format("tool.done.polarArray", picked.Count, Options.ArrayAngle.ToString("0.##", _l.Culture));
                Finish();
                return done;
            }

            case ToolMode.Move or ToolMode.Copy or ToolMode.Array:
                if (Step == 0)
                    return Begin(p);
                var delta = p - _first!.Value;
                var before = _session.Document;
                var selection = _i.Selection;
                var edit = _i.Tool switch
                {
                    ToolMode.Move => DrawEdits.Move(selection, delta),
                    ToolMode.Copy => DrawEdits.Copy(selection, delta),
                    _ when Options.IsRectangularArray => DrawEdits.RectangularArray(selection, delta, Options.ArrayCount + 1,
                        Vec3.Cross(plane.Normal, delta).Normalized() * Options.ArrayRowSpacing, Options.ArrayRows + 1),
                    _ => DrawEdits.Array(selection, delta, Options.ArrayCount),
                };
                var changed = _session.History.Execute(edit);
                if (_i.Tool != ToolMode.Move && changed)
                    _i.Selection = Added(before, _session.Document);
                Message = _l.Format("tool.done." + _i.Tool.ToString().ToLowerInvariant(), selection.Count, Length(delta));
                Finish();
                return changed;

            case ToolMode.Mirror:
                if (Step == 0)
                    return Begin(p);
                var axis = p - _first!.Value;
                var normal = Vec3.Cross(axis, plane.Normal);
                if (axis.Length < 1e-9 || normal.Length < 1e-9)
                {
                    Message = _l["tool.mirror.badAxis"];
                    return false;
                }

                var doc0 = _session.Document;
                var sel = _i.Selection;
                var ok = _session.History.Execute(DrawEdits.Mirror(sel, _first.Value, normal));
                if (ok)
                    _i.Selection = Added(doc0, _session.Document);
                Message = _l.Format("tool.done.mirror", sel.Count);
                if (ok && DrawEdits.ConnectionsWithin(doc0, sel) is > 0 and var lost)
                    Message += " " + _l.Format("tool.mirror.noConnections", lost);
                Finish();
                return ok;

            case ToolMode.Measure:
                if (Step == 0)
                    return Begin(p);
                var d = p - _first!.Value;
                var c = _l.Culture;
                Message = _l.Format("tool.measure.result", Length(d), d.X.ToString("0.000", c), d.Y.ToString("0.000", c), d.Z.ToString("0.000", c));
                _i.Measured = (_first.Value, p);
                Step = 0;
                _first = null;
                _i.LastPoint = null;
                RefreshPrompt();
                return true;

            default:
                return false;
        }
    }

    /// <summary>Elementos clicados ou apanhados no retângulo, com uma ferramenta de clique (apoio e cargas).</summary>
    public void Pick(SelectionSet picked)
    {
        var tool = _i.Tool;
        picked = picked.Filter(PickKinds(tool));
        if (picked.IsEmpty)
            return;
        switch (tool)
        {
            case ToolMode.Support when Options.CustomSupport:
                var (fixes, springs) = Options.CustomRestraints;
                _session.History.Execute(DrawEdits.SetSupportsCustom(picked.Nodes, fixes, springs));
                Message = _l.Format("tool.support.done", _l["support.custom"], picked.Nodes.Count);
                break;
            case ToolMode.Support when Options.SupportType is { } t:
                _session.History.Execute(DrawEdits.SetSupports(picked.Nodes, t.Value));
                Message = _l.Format("tool.support.done", t.Label, picked.Nodes.Count);
                break;
            case ToolMode.ShellLoad when _activeCase() is { } key:
                var shells = PlateEdits.ShellsWithin(_session.Document, picked.Nodes.ToHashSet());
                var direction = Options.SurfaceDirection;
                if (picked.Plates.Count > 0)
                {
                    var edit = PlateEdits.AddPressure(key, shells, Options.SurfaceLoad, direction);
                    var plates = picked.Plates.ToList();
                    _session.History.Execute(edit with
                    {
                        Apply = d => plates.Aggregate(shells.Count > 0 ? edit.Apply(d) : d,
                            (doc, p) => PlateEdits.AddPlatePressure(p, key, Options.SurfaceLoad, direction).Apply(doc)),
                    });
                    Message = _l.Format("tool.shellLoad.plates", plates.Count);
                    break;
                }

                _session.History.Execute(PlateEdits.AddPressure(key, shells, Options.SurfaceLoad, direction));
                Message = shells.Count == 0 ? _l["tool.shellLoad.none"] : _l.Format("tool.shellLoad.done", shells.Count);
                break;
            case ToolMode.NodalLoad when _activeCase() is { } key && Options.Prescribed:
                var supported = picked.Nodes.Where(_session.Document.Supports.ContainsKey).ToList();
                _session.History.Execute(LoadEdits.AddSupportDisplacements(key, supported, Options.Ux / 1000, Options.Uy / 1000, Options.Uz / 1000,
                    Options.Rx, Options.Ry, Options.Rz));
                Message = supported.Count == picked.Nodes.Count
                    ? _l.Format("tool.prescribed.done", supported.Count)
                    : _l.Format("tool.prescribed.skipped", supported.Count, picked.Nodes.Count - supported.Count);
                break;
            case ToolMode.NodalLoad when _activeCase() is { } key:
                _session.History.Execute(LoadEdits.AddNodal(key, picked.Nodes, Options.NodalInBase.Fx, Options.NodalInBase.Fy,
                    Options.NodalInBase.Fz, Options.NodalInBase.Mx, Options.NodalInBase.My, Options.NodalInBase.Mz));
                Message = _l.Format("tool.load.done", picked.Nodes.Count);
                break;
            case ToolMode.MemberLoad when _activeCase() is { } key:
            {
                var members = Options.WholeBeam ? picked.Members.SelectMany(id => DrawEdits.Aligned(_session.Document, id)).Distinct().ToList() : [.. picked.Members];
                _session.History.Execute(DrawEdits.AddMemberLoads(key, members, Options.LoadSpec));
                Message = _l.Format("tool.load.done", members.Count);
                break;
            }
        }

        // Diz em que caso a carga entrou: no arquivo novo o ativo é o peso próprio, e a sobrecarga ia para ele calada.
        if (tool is ToolMode.NodalLoad or ToolMode.MemberLoad or ToolMode.ShellLoad && CaseName() is { } name)
            Message = Message.TrimEnd('.', ' ') + " " + _l.Format("tool.load.inCase", name);
    }

    private string? CaseName() => _activeCase() is { } key ? _session.Document.LoadCases.FirstOrDefault(c => c.Key == key)?.Name : null;

    /// <summary>Ferramenta Nó: cria o nó no ponto (com desfazer). Se já há um nó ali, só passa a usá-lo como base.</summary>
    public bool PlaceNode(Vec3 p)
    {
        _i.LastPoint = p;
        if (DrawEdits.NodeAt(_session.Document, p) is { } existing)
        {
            Message = _l.Format("tool.node.exists", existing.Id);
            return false;
        }

        var (x, y, z) = (DrawEdits.Round(p.X), DrawEdits.Round(p.Y), DrawEdits.Round(p.Z));
        _session.History.Execute(ModelEdits.AddNode(x, y, z));
        Message = _l.Format("tool.node.created", _session.Document.Nodes.Keys.Max(), FormatPoint(new Vec3(x, y, z)));
        return true;
    }

    private readonly List<Vec3> _outline = [];

    /// <summary>Cantos clicados da placa em andamento.</summary>
    public IReadOnlyList<Vec3> Outline => _outline;

    /// <summary>Fecha o contorno e gera a placa com as opções da ferramenta (uma edição, com desfazer).</summary>
    public bool FinishPlate()
    {
        if (Options.Material is null)
            return false;
        var spec = new PlateSpec(Options.PlateThickness, Options.PlateMaterial ?? Options.Material, Options.MeshSize);
        if (PlateEdits.Problem(_outline, spec) is { } problem)
        {
            Message = _l[problem];
            return false;
        }

        PlateReport? report = null;
        _session.History.Execute(PlateEdits.AddPlate([.. _outline], spec, r => report = r));
        if (report is { } r)
            Message = r.Connected ? _l.Format("tool.plate.object", r.Shells) : _l.Format("tool.plate.objectLoose", r.Shells);

        _outline.Clear();
        _i.Outline = [];
        _i.LastPoint = null;
        Step = 0;
        RefreshPrompt();
        return true;
    }

    private bool FinishOutline() => _i.Tool switch
    {
        ToolMode.Plate => FinishPlate(),
        ToolMode.LoadPanel => FinishPanel(),
        _ => FinishOpening(),
    };

    /// <summary>Fecha a abertura e vaza a laje que a contém (uma edição, com desfazer).</summary>
    public bool FinishOpening()
    {
        var (plate, problem) = PlateEdits.OpeningTarget(_session.Document, [.. _outline]);
        if (plate is not { } id)
        {
            Message = _l[problem!];
            return false;
        }

        _session.History.Execute(PlateEdits.AddOpening([.. _outline]));
        // A laje tem nome (L101…) desde que nasce; "L1" era o número interno (passeio do prédio, 02/01).
        Message = _l.Format("tool.opening.done", _session.Document.Plates.TryGetValue(id, out var slab) && slab.Name is { Length: > 0 } name ? name : $"L{id}");
        _outline.Clear();
        _i.Outline = [];
        _i.LastPoint = null;
        Step = 0;
        RefreshPrompt();
        return true;
    }

    /// <summary>Parede do ponto anterior até <paramref name="p"/>; a próxima começa em <paramref name="p"/> (Esc encerra).</summary>
    private bool PlaceWall(Vec3 p)
    {
        if (Options.Material is null || _first is not { } a)
            return false;
        var spec = new PlateSpec(Options.WallThickness, Options.PlateMaterial ?? Options.Material, Options.MeshSize);
        if (PlateEdits.WallProblem(a, p, Options.WallHeight, spec) is { } problem)
        {
            Message = _l[problem];
            return false;
        }

        PlateReport? report = null;
        _session.History.Execute(PlateEdits.AddWall(a, p, Options.WallHeight, spec, r => report = r));
        if (report is { } r)
            Message = _l.Format(r.Connected ? "tool.wall.created" : "tool.wall.createdLoose", _session.Document.Plates.Keys.Max(), r.Shells);
        // A base seguinte sai do fim desta, na mesma cota.
        _first = new Vec3(p.X, p.Y, a.Z);
        _i.LastPoint = _first;
        RefreshPrompt();
        return true;
    }

    private bool PlaceSlabLine(Vec3 p)
    {
        if (_first is not { } a || _activeCase() is not { } key)
            return false;
        Plate? slab = null;
        _session.History.Execute(PlateEdits.AddLineLoad(key, a, p, Options.SlabLineLoad, s => slab = s));
        if (slab is null)
        {
            Message = _l["tool.slabline.none"];
            return false;
        }

        var length = Math.Sqrt(Math.Pow(p.X - a.X, 2) + Math.Pow(p.Y - a.Y, 2));
        Message = _l.Format("tool.slabline.done", Options.SlabLineLoad.ToString("0.###", _l.Culture), length.ToString("0.00", _l.Culture), slab.Name ?? slab.Id.ToString(_l.Culture))
            + " " + _l.Format("tool.load.inCase", CaseName() ?? "");
        _first = p;
        _i.LastPoint = p;
        RefreshPrompt();
        return true;
    }

    /// <summary>Último ponto de uma nova vista: monta o plano e devolve a ferramenta de seleção.</summary>
    private bool FinishViewPlane(Vec3 p)
    {
        var tool = _i.Tool;
        // Corte como no Revit: dois pontos dão a linha; o terceiro, o lado para onde se olha e a profundidade.
        var plane = tool == ToolMode.ViewSection ? ViewPlanes.Vertical(_first!.Value, _second!.Value) : ViewPlanes.Through(_first!.Value, _second!.Value, p);
        if (plane is null)
        {
            Message = _l["tool.view.degenerate"];
            return false;
        }

        var (first, second) = (_first!.Value, _second);
        _first = _second = null;
        Step = 0;
        _i.LastPoint = null;
        _i.Outline = [];
        _i.Tool = ToolMode.Select;
        _i.Prompt = "";
        Vec3[] points = [first, second!.Value, p];
        ViewPlanePicked?.Invoke(tool, points);
        return true;
    }

    /// <summary>Fecha o contorno e cria o pano, com a carga no caso ativo (uma edição, com desfazer).</summary>
    public bool FinishPanel()
    {
        var oneWay = Options.PanelOneWay;
        Vec3? span = oneWay ? Options.PanelSpanAlongX ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0) : null;
        var distribution = oneWay ? Core.Model.PanelDistribution.OneWay : Core.Model.PanelDistribution.TwoWay;
        if (PanelEdits.Problems(_outline, distribution, span) is { Count: > 0 } problems)
        {
            Message = problems[0];
            return false;
        }

        var key = _activeCase();
        _session.History.Execute(PanelEdits.Add([.. _outline], distribution, span, key, Options.PanelLoad));
        var id = _session.Document.LoadPanels.Keys.Max();
        Message = key is null || Options.PanelLoad == 0
            ? _l.Format("tool.panel.doneNoLoad", id)
            : _l.Format("tool.panel.done", id, Options.PanelLoad.ToString("0.##", _l.Culture));
        _outline.Clear();
        _i.Outline = [];
        _i.LastPoint = null;
        Step = 0;
        Options.RefreshPanels(_session.Document, key, _l);
        RefreshPrompt();
        return true;
    }

    /// <summary>Apaga o pano da lista da ferramenta.</summary>
    public void DeletePanel(int id)
    {
        _session.History.Execute(PanelEdits.Delete(id));
        Options.RefreshPanels(_session.Document, _activeCase(), _l);
    }

    /// <summary>Soma a carga da ferramenta ao pano, no caso ativo.</summary>
    public void LoadPanel(int id)
    {
        if (_activeCase() is not { } key)
        {
            Message = _l["tool.needCase"];
            return;
        }

        _session.History.Execute(PanelEdits.AddLoad(id, key, Options.PanelLoad));
        Options.RefreshPanels(_session.Document, key, _l);
    }

    private bool Begin(Vec3 p)
    {
        _first = p;
        _i.LastPoint = p;
        Step = 1;
        RefreshPrompt();
        return true;
    }

    private void Finish()
    {
        Step = 0;
        _first = null;
        _i.LastPoint = null;
        _i.Tool = ToolMode.Select;
        _i.Prompt = "";
    }

    private string Length(Vec3 v) => v.Length.ToString("0.000", _l.Culture);

    private string FormatPoint(Vec3 p) =>
        string.Format(_l.Culture, "X {0:0.00}   Y {1:0.00}   Z {2:0.00} m", p.X + 0.0, p.Y + 0.0, p.Z + 0.0);

    /// <summary>Elementos que apareceram entre dois documentos (os criados por uma cópia).</summary>
    private static SelectionSet Added(ModelDocument before, ModelDocument after) => SelectionSet.Of(
        after.Nodes.Keys.Where(k => !before.Nodes.ContainsKey(k)),
        after.Members.Keys.Where(k => !before.Members.ContainsKey(k)));

    public void RefreshPrompt()
    {
        var t = _i.Tool;
        _i.Prompt = t == ToolMode.Select ? "" : t == ToolMode.Array && Options.IsPolarArray ? _l["tool.array.polar.prompt"]
            : _l[$"tool.{t.ToString().ToLowerInvariant()}.prompt{(IsPointTool(t) && t != ToolMode.Node ? Step.ToString(System.Globalization.CultureInfo.InvariantCulture) : "")}"];
    }
}
