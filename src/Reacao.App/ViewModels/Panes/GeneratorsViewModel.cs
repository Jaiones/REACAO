using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Mvvm.Controls;
using Reacao.App.Localization;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Scene;

namespace Reacao.App.ViewModels.Panes;

/// <summary>Tipo de gerador na galeria: pórtico plano e galpão prontos; os outros com a versão prevista.</summary>
public sealed record GeneratorKind(string Label, string? Version, string Key = "")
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
        Kinds = [new(l["gen.kind.frame"], null, "frame"), new(l["gen.kind.shed"], null, "shed"), new(l["gen.kind.space"], null, "space"), new(l["gen.kind.truss"], null, "truss"), new(l["gen.kind.walkway"], null, "walkway"), new(l["gen.kind.spaceTruss"], null, "spacetruss"), new(l["gen.kind.tower"], null, "tower"), new(l["gen.kind.grid"], "0.5")];
        _kind = Kinds[0];
        Directions = [new(l["gen.dir.x"], false), new(l["gen.dir.y"], true)];
        Supports = [new(l["support.fixed"], SupportType.Fixed), new(l["support.pinned"], SupportType.Pinned)];
        Patterns = [new(l["gen.truss.howe"], TrussPattern.Howe), new(l["gen.truss.pratt"], TrussPattern.Pratt), new(l["gen.truss.warren"], TrussPattern.Warren)];
        _pattern = Patterns[0];
        Bracings = [new(l["gen.tower.x"], TowerBracing.X), new(l["gen.tower.single"], TowerBracing.Single), new(l["gen.tower.k"], TowerBracing.K)];
        _bracing = Bracings[2]; // K: o X sem nó no cruzamento deixa a diagonal comprimida inteira (esbeltez acima de 200)
        _direction = Directions[0];
        _support = Supports[0];
        Refresh();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsSteel))
                ApplySteelDefaults();
        };
    }

    public Localizer L { get; }
    public IReadOnlyList<GeneratorKind> Kinds { get; }
    public IReadOnlyList<GeneratorChoice> Directions { get; }
    public IReadOnlyList<GeneratorChoice> Supports { get; }
    public IReadOnlyList<GeneratorChoice> Patterns { get; }
    public IReadOnlyList<GeneratorChoice> Bracings { get; }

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
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(HasSpaceSlabs), nameof(Summary))] private Material? _material;

    /// <summary>Gerador escolhido na galeria.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShed), nameof(IsSpace), nameof(IsFrame), nameof(IsTruss), nameof(IsWalkway), nameof(IsPlainTruss), nameof(IsSpaceTruss), nameof(HidesFrameFields), nameof(IsTrussLike), nameof(IsTower), nameof(IsColumnLabel), nameof(HasColumns), nameof(HasDirection), nameof(IsFrameOrSpace), nameof(HasBrace), nameof(IsSteel), nameof(HasPurlin), nameof(Lines), nameof(Spans), nameof(Heights), nameof(Summary), nameof(CanGenerate), nameof(SketchAlongY), nameof(HasSpaceSlabs))]
    private GeneratorKind _kind;

    public bool IsShed => Kind.Key == "shed";

    /// <summary>Prédio: pórtico espacial (GeneratorEdits.SpaceFrame) com vãos em X e em Y.</summary>
    public bool IsSpace => Kind.Key == "space";

    public bool IsFrame => Kind.Key == "frame";

    /// <summary>Treliça plana (GeneratorEdits.Truss): banzos e diagonais rotulados, apoio fixo e móvel nas pontas.</summary>
    public bool IsTruss => Kind.Key is "truss" or "walkway";

    /// <summary>Passarela em treliça (GeneratorEdits.Walkway): as medidas da treliça (a altura é a do meio), a largura, o piso e a multidão.</summary>
    public bool IsWalkway => Kind.Key == "walkway";

    /// <summary>Treliça sozinha: altura nos apoios e direção, que a passarela não tem.</summary>
    public bool IsPlainTruss => Kind.Key == "truss";

    /// <summary>Torre treliçada (GeneratorEdits.Tower): montantes na seção dos pilares, horizontais na das vigas, diagonais na do contraventamento.</summary>
    public bool IsTower => Kind.Key == "tower";

    /// <summary>Treliça espacial de duas camadas (GeneratorEdits.SpaceTruss): módulos, altura, telhado, sobrecarga e apoios.</summary>
    public bool IsSpaceTruss => Kind.Key == "spacetruss";

    /// <summary>Esconde vãos e alturas de pórtico (torre e treliça espacial têm as medidas delas).</summary>
    public bool HidesFrameFields => IsTower || IsSpaceTruss;

    /// <summary>Banzo e diagonal nos rótulos das seções: treliça, passarela e treliça espacial.</summary>
    public bool IsTrussLike => IsTruss || IsSpaceTruss;

    public bool HasColumns => !IsTruss && !IsSpaceTruss;
    public bool IsColumnLabel => HasColumns && !IsTower;
    public bool IsFrameOrSpace => IsFrame || IsSpace;
    public bool HasBrace => IsShed || IsTruss || IsTower || IsSteel || IsSpaceTruss;

    /// <summary>Prédio de aço com laje mista (GeneratorEdits.SteelBuilding): secundárias, contraventamento e steel deck.</summary>
    public bool IsSteel => IsSpace && SteelDeck;

    public bool HasPurlin => IsShed || IsSteel || IsWalkway;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSteel), nameof(HasBrace), nameof(HasPurlin), nameof(Summary), nameof(CanGenerate), nameof(HasSpaceSlabs))]
    private bool _steelDeck;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _steelSecondariesText = "2";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _deckFormText = "75";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _deckTopText = "65";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _deckFckText = "25";

    /// <summary>Secundárias por vão e a laje (fôrma e concreto em mm, f_ck em MPa); nulo se algum campo não é número válido.</summary>
    private (int Secondaries, DeckSlab Deck)? SteelInput =>
        int.TryParse(SteelSecondariesText.Trim(), out var n) && n >= 0 && Num(DeckFormText) is > 0 and var form && Num(DeckTopText) is > 0 and var top
        && Num(DeckFckText) is >= 20 and <= 90 and var fck
            // shortcut: vibração para escritório com forro e sem divisórias (β = 0,01 estrutura + 0,01 forro + 0,01 ocupação, Tabela I.2;
            // a_p,lim = 0,05 m/s², Tabela I.3); pôr a escolha do uso na tela quando pedirem outro uso.
            ? (n, new DeckSlab(form / 1000, top / 1000, fck) { Damping = 0.03, PeakLimit = 0.05 }) : null;

    private EditCommand SteelBuilding() => GeneratorEdits.SteelBuilding(Origin!.Value, Spans, SpansY, Heights, ColumnSection!, BeamSection!,
        PurlinSection!, BraceSection!, Material!, (SupportType)Support.Value, SteelInput!.Value.Secondaries, deck: SteelInput.Value.Deck);
    public bool HasDirection => IsFrame || IsPlainTruss;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private GeneratorChoice _pattern;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _trussSpanText = "12";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _trussPanelsText = "6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _trussEndText = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _trussMidText = "2";

    private (double Span, int Panels, double End, double Mid)? TrussInput =>
        Num(TrussSpanText) is { } span && int.TryParse(TrussPanelsText.Trim(), out var n) && Num(TrussMidText) is { } mid
        && (IsWalkway ? mid : Num(TrussEndText)) is { } end ? (span, n, end, mid) : null;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _spaceTrussNxText = "6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _spaceTrussNyText = "6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _spaceTrussModuleText = "2";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _spaceTrussDepthText = "1,5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _spaceTrussRoofText = "0,15";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _spaceTrussLiveText = "0,25";

    /// <summary>Apoios só nos quatro cantos (cobertura de posto, por exemplo); desmarcado, em todos os nós de cima do contorno.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] private bool _spaceTrussCorners;

    private (int Nx, int Ny, double Module, double Depth, double Roof, double Live)? SpaceTrussInput =>
        Count(SpaceTrussNxText) is >= 1 and var nx && Count(SpaceTrussNyText) is >= 1 and var ny && Num(SpaceTrussModuleText) is > 0 and var a
        && Num(SpaceTrussDepthText) is > 0 and var h && Num(SpaceTrussRoofText) is >= 0 and var g && Num(SpaceTrussLiveText) is >= 0 and var q ? (nx, ny, a, h, g, q) : null;

    private EditCommand SpaceTrussCommand()
    {
        var i = SpaceTrussInput!.Value;
        return GeneratorEdits.SpaceTruss(Origin!.Value, i.Nx, i.Ny, i.Module, i.Depth, BeamSection ?? DefaultSection()!, BraceSection ?? DefaultBrace()!,
            Material!, i.Roof, i.Live, SpaceTrussCorners);
    }

    // Treliça espacial: banzos e diagonais de tubo que atendem com os valores da galeria (12 m × 12 m em módulos de 2 m, 1,5 m
    // de altura, apoiada no contorno, telhado 0,15 e sobrecarga 0,25 kN/m²), com os nós (SpaceTrussGalleryTests).
    private const string SpaceChord = "Tubo Ø 88,90 x 4,75", SpaceWeb = "Tubo Ø 60,30 x 3,00";

    /// <summary>Troca só os padrões (nunca a escolha do usuário) ao entrar na treliça espacial ou sair dela.</summary>
    private void ApplySpaceTrussDefaults()
    {
        Section? Catalog(string name) => ProfileCatalogs.FindAll(name).FirstOrDefault(p => p.Designation == name) is { } p ? Add(p.ToCoreSection()) : null;
        if (IsSpaceTruss)
        {
            if (BeamSection == DefaultSection() && Catalog(SpaceChord) is { } c)
                BeamSection = c;
            if (BraceSection == DefaultBrace() && Catalog(SpaceWeb) is { } w)
                BraceSection = w;
            return;
        }

        if (BeamSection?.Name == SpaceChord)
            BeamSection = DefaultSection();
        if (BraceSection?.Name == SpaceWeb)
            BraceSection = DefaultBrace();
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _walkwayWidthText = "2,5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _walkwayDeckText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _walkwayCrowdText = "5";

    /// <summary>Largura (m), piso e multidão (kN/m²) da passarela; nulo se algum campo não é número válido.</summary>
    private (double Width, double Deck, double Crowd)? WalkwayInput =>
        Num(WalkwayWidthText) is > 0 and var w && Num(WalkwayDeckText) is >= 0 and var deck && Num(WalkwayCrowdText) is >= 0 and var crowd ? (w, deck, crowd) : null;

    /// <summary>
    /// Treliça de tubos com diagonal chegando ao banzo a menos de 30°: o menor ângulo (graus), fora do domínio dos nós soldados
    /// (NBR 16239, tabela 7.2) e da verificação deles; nulo nos outros casos.
    /// </summary>
    private double? TubeAngle()
    {
        static bool Tube(Section? s) => s is not null && Reacao.Editor.Catalog.ProfileFamilies.Of(s)?.Current.Shape is ProfileShape.CircularTube or ProfileShape.RectangularTube;
        if (!Tube(BeamSection) || !Tube(BraceSection))
            return null;
        var lines = TrussLines();
        var low = lines.Where(w => w.Role != MemberRole.Beam).SelectMany(w => lines.Where(c => c.Role == MemberRole.Beam)
            .Where(c => c.Start == w.Start || c.Start == w.End || c.End == w.Start || c.End == w.End)
            .Select(c =>
            {
                var (a, b) = ((w.End - w.Start).Normalized(), (c.End - c.Start).Normalized());
                return Math.Acos(Math.Clamp(Math.Abs(Vec3.Dot(a, b)), 0, 1)) * 180 / Math.PI;
            })).DefaultIfEmpty(90).Min();
        return low < 30 - 1e-6 ? low : null;
    }

    private IReadOnlyList<GeneratorEdits.TrussLine> TrussLines()
    {
        var i = TrussInput!.Value;
        return GeneratorEdits.TrussLines(Origin!.Value, (TrussPattern)Pattern.Value, i.Span, i.Panels, i.End, i.Mid, !IsWalkway && (bool)Direction.Value);
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _spansYText = "2x5";

    private IReadOnlyList<double> SpansY => ReferenceGenerator.ParseSpacings(SpansYText).Spacings ?? [];

    // Galpão de duas águas (GeneratorEdits.Shed): vão, módulos, pilar, cumeeira e trechos entre terças por água.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShedNeedsRain), nameof(Lines), nameof(Spans), nameof(Summary), nameof(CanGenerate))] private string _shedSpanText = "20";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedBaysText = "5x6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShedNeedsRain), nameof(Lines), nameof(Heights), nameof(Summary), nameof(CanGenerate))] private string _shedEaveText = "6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShedNeedsRain), nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedRidgeText = "7,5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedPurlinsText = "4";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate), nameof(HasSagRods))] private string _shedSagRodsText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate), nameof(HasGirts))] private string _shedGirtsText = "3";

    // Terças a até 2,55 m e longarinas a até 2,2 m, como no galpão da galeria (20 m: 4 trechos por água; pé-direito de 6 m:
    // 3 trechos), enquanto o usuário não mexeu na contagem. Com o vão de 30 m e as 4 terças do padrão, elas ficavam a 3,8 m
    // e reprovavam a 147 %; com o pé-direito de 12 m e 3 longarinas, a 172 %.
    // Duas linhas de corrente nos módulos acima de 6,5 m (com uma, a terça do módulo de 8 m reprovava a 228 %, e nenhuma Ue
    // da troca passava).
    private string _autoPurlins = "4", _autoGirts = "3", _autoSagRods = "1";
    partial void OnShedSpanTextChanged(string value) => AutoSpacing();
    partial void OnShedBaysTextChanged(string value) => AutoSpacing();
    partial void OnShedEaveTextChanged(string value) => AutoSpacing();
    partial void OnShedRidgeTextChanged(string value) => AutoSpacing();

    private void AutoSpacing()
    {
        if (ReferenceGenerator.ParseSpacings(ShedBaysText).Spacings is { Count: > 0 } bays)
        {
            var rods = bays.Max() > 6.5 + 1e-9 ? "2" : "1";
            if (ShedSagRodsText.Trim() == _autoSagRods)
                ShedSagRodsText = rods;
            _autoSagRods = rods;
            if (IsShed)
                LongBayPurlins(bays.Max() > 7.5 + 1e-9);
        }
        if (Num(ShedSpanText) is not > 0 || Num(ShedEaveText) is not { } eave || eave <= 0 || Num(ShedRidgeText) is not { } ridge || ridge < eave)
            return;
        var run = ShedMonoSlope ? Num(ShedSpanText)!.Value : Num(ShedSpanText)!.Value / 2;
        var water = Math.Sqrt(run * run + (ridge - eave) * (ridge - eave));
        // Na uma água, os trechos "por água" cobrem metade do telhado (o gerador faz 2·n trechos de beiral a beiral).
        // Só para mais: abaixo das medidas da galeria fica a contagem dela (4 e 3), que os exemplos menores já usam.
        var purlins = Math.Max(4, (int)Math.Ceiling((ShedMonoSlope ? water / 2 : water) / 2.55 - 1e-9)).ToString(CultureInfo.InvariantCulture);
        var girts = Math.Max(3, (int)Math.Ceiling(eave / 2.2 - 1e-9)).ToString(CultureInfo.InvariantCulture);
        if (ShedPurlinsText.Trim() == _autoPurlins)
            ShedPurlinsText = purlins;
        if (ShedGirtsText.Trim() == _autoGirts)
            ShedGirtsText = girts;
        (_autoPurlins, _autoGirts) = (purlins, girts);
    }

    // Módulo acima de 7,5 m: nenhuma Ue do catálogo atende como terça (módulo de 8 m, vento de 30 m/s: a Ue 300 x 85 x 25 x 6,30
    // a 128 % na flecha; a 7,5 m a Ue 300 x 100 x 25 x 4,25 ainda atende). Terça e longarina laminadas, a W que a troca pelo
    // mais leve escolhe no módulo de 8 m; volta à Ue ao voltar o módulo, se o usuário não escolheu outra.
    private const string LongBayPurlin = "W 150 x 22,5";

    // Longarina laminada do módulo longo: com o peso do fechamento (#1840) a W 150 x 22,5 deitada vai a 101 % na flecha.
    private const string LongBayGirt = "W 150 x 29,8";

    private void LongBayPurlins(bool longBay)
    {
        var ue = Num(ShedNavesText) > 1 || ShedMonoSlope ? TwinPurlin : ShedPurlin;
        if (longBay && PurlinSection?.Name is ShedPurlin or TwinPurlin && Catalogued(LongBayPurlin) is { } w)
        {
            if (GirtSection?.Name is ShedGirt || GirtSection == PurlinSection)
                GirtSection = Catalogued(LongBayGirt) ?? w;
            PurlinSection = w;
        }
        else if (!longBay && PurlinSection?.Name == LongBayPurlin && Catalogued(ue) is { } p)
        {
            if (GirtSection?.Name is LongBayPurlin or LongBayGirt && Catalogued(ShedGirt) is { } g)
                GirtSection = g;
            PurlinSection = p;
        }
    }

    /// <summary>
    /// Medidas acima das do galpão da galeria (vão de 20 m, pé-direito de 6 m, módulos de 6 m) com os perfis padrão, que
    /// só foram conferidos nele: com vão de 30 m as terças, com pé-direito de 12 m o pórtico (206 %) e com módulos de 8 m as
    /// terças (226 %) reprovavam sem aviso.
    /// </summary>
    private bool ShedBeyondGallery() =>
        ShedInput is { } i && (i.Span > 20 + 1e-6 || i.Eave > 6 + 1e-6 || i.Bays.Max() > 6 + 1e-6)
        && new[] { ColumnSection?.Name, BeamSection?.Name, PurlinSection?.Name }.Any(n => n is ShedFrame or CraneColumn or MonoColumn or MonoRafter or ShedPurlin or TwinPurlin);
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(Summary))] private Section? _purlinSection;
    [ObservableProperty] private Section? _sagRodSection;
    [ObservableProperty] private Section? _girtSection;

    /// <summary>Pilaretes nos oitões (com longarinas de pilar a pilarete).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private bool _shedGableEnds;
    /// <summary>Galpão de uma água: a "cumeeira" é o topo do pilar da direita (o beiral alto).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShedNeedsRain), nameof(Lines), nameof(Summary), nameof(CanGenerate))] private bool _shedMonoSlope;

    /// <summary>
    /// Intensidade pluviométrica p do Anexo D da NBR 6120:2019 (mm/h, período de retorno de 100 anos e duração de 15 min), só
    /// para o telhado abaixo da inclinação que dispensa o empoçamento. Sem valor padrão: vazio fica só o aviso.
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary))] private string _shedRainText = "";

    /// <summary>
    /// Rigidez lateral que a telha dá às terças (kN/m por metro de terça, <see cref="AnalysisSettings.SheetingLateralStiffness"/>),
    /// gravada na análise ao gerar. Sem valor padrão: depende da telha e da fixação (fabricante ou ensaio); vazio, a telha não trava.
    /// </summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _shedSheetingStiffnessText = "";

    /// <summary>Rigidez lateral da telha digitada; nula com o campo vazio ou inválido.</summary>
    private double? ShedSheetingStiffness => Num(ShedSheetingStiffnessText) is { } k && k > 0 && double.IsFinite(k) ? k : null;

    /// <summary>O campo da chuva aparece só quando a inclinação pede a verificação de empoçamento.</summary>
    public bool ShedNeedsRain => IsShed && ShedFlatRoof() is not null;

    // Mesma inclinação do galpão padrão de duas águas (1,5 m em meio vão de 10 m): a cumeeira da uma água sobe para 9 m, enquanto
    // o usuário não mexeu nela. A Tabela 8 da NBR 6123 vale de 5° a 30°; 7,5 m dariam 4,3°.
    // Pórtico de uma água: o pilar alto leva mais momento e o I de mesa estreita reprova na FLT (W 460 x 52,0 a 109 % com vento
    // de 30 m/s); o X da parede alta passa da barra de 15,88. Perfis da troca pelo mais leve nesse galpão, só enquanto são os padrões.
    // Com as faixas da EG e da A1 nas barras da ponta (formato 65), a viga W 360 x 32,9 ia a 107 % e as terças Ue de 2,65 a 111 %.
    private const string MonoColumn = "W 360 x 51,0", MonoRafter = "W 360 x 39,0", MonoBrace = "Redondo 19,05";

    partial void OnShedMonoSlopeChanged(bool value)
    {
        if (value && ShedRidgeText == "7,5")
            ShedRidgeText = "9";
        else if (!value && ShedRidgeText == "9")
            ShedRidgeText = "7,5";
        // Tesoura de uma água com banzos paralelos: com 1,5 m a diagonal fica a menos de 30° do banzo (domínio do nó de tubo).
        if (value && ShedTrussDepthText == "1,5")
            ShedTrussDepthText = "2,5";
        else if (!value && ShedTrussDepthText == "2,5")
            ShedTrussDepthText = "1,5";
        void Swap(string from, string to, Func<Section?> get, Action<Section> set)
        {
            if (get()?.Name == (value ? from : to) && Catalogued(value ? to : from) is { } x)
                set(x);
        }

        if (GablePostSection?.Name == ColumnSection?.Name)
            Swap(ShedFrame, MonoColumn, () => GablePostSection, x => GablePostSection = x);
        Swap(ShedFrame, MonoColumn, () => ColumnSection, x => ColumnSection = x);
        Swap(ShedFrame, MonoRafter, () => BeamSection, x => BeamSection = x);
        Swap(ShedBrace, MonoBrace, () => BraceSection, x => BraceSection = x);
        if (Num(ShedNavesText) is not > 1)
            Swap(ShedPurlin, TwinPurlin, () => PurlinSection, x => PurlinSection = x);
        AutoSpacing();
    }
    [ObservableProperty] private Section? _gablePostSection;

    // Galpão geminado da galeria (2 naves, vento de 30 m/s): o X da fila do meio em Redondo 15,88 reprovava a 138 % na tração
    // rosqueada (achado dos Contraventamentos, 26/12), e em 19,05 ainda a 100 %; as terças do vale (Ue 300 x 100 x 25 x 2,65)
    // a 111 % na interação, e na de 3,00 a 100,2 % depois de geradas as ligações, com a rigidez delas.
    private const string TwinBrace = "Redondo 22,22", TwinPurlin = "Ue 300 x 100 x 25 x 3,35";

    partial void OnShedNavesTextChanged(string value)
    {
        var twin = Num(value) > 1;
        var heavy = twin || ShedMonoSlope;
        if (BraceSection?.Name == (twin ? ShedBrace : TwinBrace) && Catalogued(twin ? TwinBrace : ShedBrace) is { } b)
            BraceSection = b;
        if (PurlinSection?.Name == (heavy ? ShedPurlin : TwinPurlin) && Catalogued(heavy ? TwinPurlin : ShedPurlin) is { } p)
            PurlinSection = p;
    }

    /// <summary>Pilaretes por oitão: par (o do meio cairia sob a cumeeira); vazio ou 0 = o gerador escolhe.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedGablePostsText = "0";

    /// <summary>Naves lado a lado (galpão geminado), mezanino interno (largura e altura; vazio ou 0 = sem) e telha de aço parafusada
    /// (terças e longarinas pelo Anexo F da NBR 14762, sugestão do Catálogo: marcada).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedNavesText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedMezzanineWidthText = "0";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _shedMezzanineLiveText = "5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _shedMezzanineFloorText = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _shedMezzanineHeightText = "0";
    [ObservableProperty] private bool _shedSteelSheeting = true;

    /// <summary>Tesouras treliçadas de tubo no lugar das vigas de alma cheia (GeneratorEdits.TrussRafters), com a altura no apoio (m).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private bool _shedTruss;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Summary), nameof(CanGenerate))] private string _shedTrussDepthText = "1,5";

    /// <summary>Seção dos montantes, diagonais e escoras da tesoura treliçada.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Section? _webSection;

    /// <summary>Terças e longarinas biapoiadas em cada módulo: padrão, porque as contínuas não passam com a mesa
    /// inferior destravada sobre os pórticos (galpão 20 × 30 m da frente Catálogo, 22/12).</summary>
    [ObservableProperty] private bool _shedSimplePurlins = true;

    /// <summary>Longarinas de fechamento pedidas (girtSpaces ≥ 2): mostra a seção da longarina.</summary>
    public bool HasGirts => ShedInput is { Girts: > 1 };

    /// <summary>Linhas de corrente pedidas (GeneratorEdits.ShedLines, sagRods): mostra a seção da corrente.</summary>
    public bool HasSagRods => ShedInput is { SagRods: > 0 };
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanGenerate))] private Section? _braceSection;

    /// <summary>Panos de carga do galpão ou do prédio (paredes/fachadas, pisos e cobertura): sem eles o vento não tem onde agir.</summary>
    [ObservableProperty] private bool _shedPanels = true;

    /// <summary>
    /// Prédio de concreto: laje maciça em cada piso (contorno do piso, como a ferramenta Laje desenharia), no lugar dos panos
    /// de piso. Antes era um contorno de 5 cliques por pavimento (prédio de concreto pela tela, 25/12).
    /// </summary>
    [ObservableProperty] private bool _spaceSlabs = true;

    /// <summary>Espessura da laje gerada nos pisos (m), a mesma padrão da ferramenta Laje.</summary>
    [ObservableProperty] private string _spaceSlabText = "0,12";

    public bool HasSpaceSlabs => IsSpace && !SteelDeck && Material?.Kind is MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete;

    /// <summary>O esboço do galpão é o pórtico transversal, sempre ao longo de X.</summary>
    public bool SketchAlongY => IsFrame && (bool)Direction.Value;

    private (double Span, IReadOnlyList<double> Bays, double Eave, double Ridge, int Purlins, int SagRods, int Girts, int Posts, int Naves, double MezzW, double MezzH, double MezzQ, double MezzG)? ShedInput =>
        Num(ShedSpanText) is { } span && ReferenceGenerator.ParseSpacings(ShedBaysText).Spacings is { Count: > 0 } bays
        && Num(ShedEaveText) is { } eave && Num(ShedRidgeText) is { } ridge && int.TryParse(ShedPurlinsText.Trim(), out var n)
        && Count(ShedSagRodsText) is var rods and >= 0 && Count(ShedGirtsText) is var girts and >= 0 && Count(ShedGablePostsText) is var posts and >= 0
        && Count(ShedNavesText) is var naves and >= 0 && Optional(ShedMezzanineWidthText) is { } mw && Optional(ShedMezzanineHeightText) is { } mh
        && Optional(ShedMezzanineLiveText) is { } mq && Optional(ShedMezzanineFloorText) is { } mg
            ? (span, bays, eave, ridge, n, rods, girts, posts, Math.Max(naves, 1), mw, mh, mq, mg) : null;

    /// <summary>Medida opcional: vazio vale 0; inválida ou negativa, nulo.</summary>
    private double? Optional(string text) => string.IsNullOrWhiteSpace(text) ? 0 : Num(text) is >= 0 and var v ? v : null;

    /// <summary>Contagem opcional: vazio vale 0; texto inválido, −1.</summary>
    private static int Count(string text) => string.IsNullOrWhiteSpace(text) ? 0 : int.TryParse(text.Trim(), out var v) ? v : -1;

    private IReadOnlyList<GeneratorEdits.ShedLine> ShedLines
    {
        get
        {
            if (ShedInput is not { } i || Origin is not { } o)
                return [];
            try
            {
                return GeneratorEdits.ShedLines(o, i.Span, i.Bays, i.Eave, i.Ridge, i.Purlins, i.SagRods, i.Girts, ShedGableEnds, i.Posts, i.Naves, i.MezzW, i.MezzH, CraneHeight, monoSlope: ShedMonoSlope);
            }
            catch (ArgumentException)
            {
                return [];
            }
        }
    }

    /// <summary>Resultado do último "Gerar" (pronto ou o motivo do erro).</summary>
    [ObservableProperty] private string _message = "";

    [ObservableProperty] private bool _messageIsError;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Spans), nameof(Summary), nameof(CanGenerate))] private string _towerSidesText = "4";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Spans), nameof(Summary), nameof(CanGenerate))] private string _towerBaseText = "3";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _towerTopText = "1,5";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Heights), nameof(Summary), nameof(CanGenerate))] private string _towerHeightText = "15";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private string _towerPanelsText = "6";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Lines), nameof(Summary), nameof(CanGenerate))] private GeneratorChoice _bracing;

    private (int Sides, double Base, double Top, double Height, int Panels)? TowerInput =>
        int.TryParse(TowerSidesText.Trim(), out var n) && Num(TowerBaseText) is { } b && Num(TowerTopText) is { } t && Num(TowerHeightText) is { } h
        && int.TryParse(TowerPanelsText.Trim(), out var p) ? (n, b, t, h, p) : null;

    // Torre: montantes, horizontais e diagonais de cantoneira, que atendem com os valores da galeria (quadrada de 15 m, faces de
    // 3 e 1,5 m, 6 painéis em K, vento V0 30 m/s na torre reticulada) com as ligações e as bases (TowerGalleryTests). O padrão
    // de pórtico (perna W 310 e diagonal L 50,8 em X) reprovava as diagonais a 192 % na esbeltez.
    private const string TowerLeg = "L 101,60 x 9,53", TowerBrace = "L 76,20 x 6,35";

    /// <summary>Troca só os padrões (nunca a escolha do usuário) ao entrar na torre ou sair dela.</summary>
    private void ApplyTowerDefaults()
    {
        Section? Catalog(string name) => ProfileCatalogs.FindAll(name).FirstOrDefault() is { } p ? Add(p.ToCoreSection()) : null;
        if (IsTower)
        {
            if (ColumnSection == DefaultSection() && Catalog(TowerLeg) is { } leg)
                ColumnSection = leg;
            if (BeamSection == DefaultSection() && Catalog(TowerBrace) is { } h)
                BeamSection = h;
            if (BraceSection == DefaultBrace() && Catalog(TowerBrace) is { } b)
                BraceSection = b;
            return;
        }

        if (ColumnSection?.Name == TowerLeg)
            ColumnSection = DefaultSection();
        if (BeamSection?.Name == TowerBrace)
            BeamSection = DefaultSection();
        if (BraceSection?.Name == TowerBrace)
            BraceSection = DefaultBrace();
    }

    // Pórtico plano e espacial da galeria: o pilar de 4,5 m em W 310 x 32,7 (r_y 1,9 cm) passava do L/r 200 no eixo fraco
    // (105 %), que no modelo não tem travamento; o W 200 x 26,6 (r_y 3,3 cm) atende e é mais leve (GalleryOtherDefaultsTests).
    // A viga de 8 m também comprime um pouco (pórtico com vento), e o limite de 200 vale para ela (decisão do João, 26/12):
    // em W 310 x 32,7 dava 187 %; o W 200 x 35,9 (r_y 4,1 cm) é o mais leve do catálogo que atende (98 %, sondados W 250/310 até 52 kg/m).
    private const string FrameColumn = "W 200 x 26,6";
    private const string FrameBeam = "W 200 x 35,9";

    /// <summary>Troca só os padrões de pilar e viga (nunca a escolha do usuário) ao entrar no pórtico ou sair dele.</summary>
    private void ApplyFrameDefaults()
    {
        var frame = IsFrame || IsSpace && !IsSteel;
        if (frame && ColumnSection == DefaultSection() && Catalogued(FrameColumn) is { } c)
            ColumnSection = c;
        else if (!frame && ColumnSection?.Name == FrameColumn)
            ColumnSection = DefaultSection();
        if (frame && BeamSection == DefaultSection() && Catalogued(FrameBeam) is { } b)
            BeamSection = b;
        else if (!frame && BeamSection?.Name == FrameBeam)
            BeamSection = DefaultSection();
    }

    private IReadOnlyList<GeneratorEdits.TrussLine> TowerLines()
    {
        var i = TowerInput!.Value;
        return GeneratorEdits.TowerLines(Origin!.Value, i.Sides, i.Base, i.Top, i.Height, i.Panels, (TowerBracing)Bracing.Value);
    }

    // Esboço da torre: vista ao longo de Y, com a largura da base em X.
    private IReadOnlyList<double> TowerSpan()
    {
        var feet = Lines.Where(l => l.IsColumn).Select(l => l.Start.Z <= l.End.Z ? l.Start : l.End).Where(v => Math.Abs(v.Z - Origin!.Value.Z) < 1e-9).ToList();
        return feet.Count == 0 ? [] : [feet.Max(v => v.X) - feet.Min(v => v.X)];
    }

    public IReadOnlyList<double> Spans => IsTower ? TowerSpan() : IsShed ? Num(ShedSpanText) is { } s ? [s] : [] : ReferenceGenerator.ParseSpacings(SpansText).Spacings ?? [];
    public IReadOnlyList<double> Heights => IsTower ? TowerInput is { } ti ? [ti.Height] : [] : IsShed ? Num(ShedEaveText) is { } h ? [h] : [] : ReferenceGenerator.ParseSpacings(HeightsText).Spacings ?? [];

    /// <summary>Barras do pórtico com as medidas atuais (vazio quando alguma medida não vale).</summary>
    public IReadOnlyList<GeneratorEdits.Line> Lines
    {
        get
        {
            if (Problem() is not null)
                return [];
            if (IsTower) // montantes no traço dos pilares; horizontais e diagonais no das vigas
                return TowerLines().Select(l => new GeneratorEdits.Line(l.Start, l.End, l.Role == MemberRole.Column)).ToList();
            if (IsSpaceTruss) // banzos em azul; diagonais no traço dos pilares
            {
                try
                {
                    return SpaceTrussCommand().Apply(Reacao.Editor.Document.ModelDocument.Empty()).Members.Values
                        .Select(m => new GeneratorEdits.Line(new Vec3(m.Start.X, m.Start.Y, m.Start.Z), new Vec3(m.End.X, m.End.Y, m.End.Z), m.Design?.Role == MemberRole.Brace)).ToList();
                }
                catch (ArgumentException)
                {
                    return [];
                }
            }
            if (IsTruss) // banzos em azul (como vigas); diagonais e montantes no traço dos pilares
                return TrussLines().Select(l => new GeneratorEdits.Line(l.Start, l.End, l.Role != MemberRole.Beam)).ToList();
            if (IsShed) // esboço: o primeiro pórtico (pilares e as duas águas)
            {
                var y0 = Origin!.Value.Y;
                return ShedLines.Where(l => l.Start.Y == y0 && l.End.Y == y0 && l.Role is MemberRole.Column or MemberRole.Beam)
                    .Select(l => new GeneratorEdits.Line(l.Start, l.End, l.Role == MemberRole.Column)).ToList();
            }

            try
            {
                // Prédio: o esboço é o pórtico do primeiro eixo ao longo de X.
                return GeneratorEdits.PlaneFrameLines(Origin!.Value, Spans, Heights, !IsSpace && (bool)Direction.Value);
            }
            catch (ArgumentException)
            {
                return [];
            }
        }
    }

    public string Summary => Problem() ?? (Lines.Count == 0 ? L["gen.invalid"]
        : IsTower ? L.Format("gen.tower.summary", Lines.Count, Lines.Count(l => l.IsColumn), TowerLines().Count(l => l.Role == MemberRole.Beam),
            TowerLines().Count(l => l.Role == MemberRole.Brace), TowerInput!.Value.Sides)
        : IsSpaceTruss ? L.Format("gen.spaceTruss.summary", Lines.Count, Lines.SelectMany(l => new[] { l.Start, l.End }).Distinct().Count(),
            SpaceTrussCorners ? 4 : 2 * (SpaceTrussInput!.Value.Nx + SpaceTrussInput.Value.Ny))
        : IsWalkway ? (WalkwayInput is { } wi ? L.Format("gen.walkway.summary", WalkwayCommand().Apply(Reacao.Editor.Document.ModelDocument.Empty()).Members.Count,
                wi.Width.ToString("0.##", L.Culture), wi.Crowd.ToString("0.##", L.Culture)) : L["gen.walkway.invalid"])
            + (TubeAngle() is { } lowW ? " " + L.Format("gen.truss.warn.tubeAngle", lowW.ToString("0", L.Culture)) : "")
        : IsTruss ? L.Format("gen.truss.summary", Lines.Count, Lines.SelectMany(l => new[] { l.Start, l.End }).Distinct().Count())
            + (TubeAngle() is { } low ? " " + L.Format("gen.truss.warn.tubeAngle", low.ToString("0", L.Culture)) : "")
        : IsShed ? L.Format("gen.shed.summary", ShedInput!.Value.Bays.Count + 1, ShedLines.Count,
            ShedLines.Count(l => l.Role == MemberRole.Purlin && !l.Girt), ShedLines.Count(l => l.Role == MemberRole.Tie && !l.SagRod))
            + (HasGirts ? " " + L.Format("gen.shed.summary.girts", ShedLines.Count(l => l.Girt)) : "")
            + (ShedGableEnds ? " " + L.Format("gen.shed.summary.posts", ShedLines.Count(l => l.Post)) : "")
            + (HasSagRods ? " " + L.Format("gen.shed.summary.sagRods", ShedLines.Count(l => l.SagRod)) : "")
            + (ShedBeyondGallery() ? " " + L["gen.shed.warn.defaults"] : "")
            + (ShedSheetingStiffness is { } spring ? " " + L.Format("gen.shed.sheetingSpring", spring.ToString("0.##", L.Culture))
                : ShedLongBay() is { } bay ? " " + L.Format("gen.shed.warn.longBay", bay.ToString("0.##", L.Culture)) : "")
            + (ShedPonding() is { } pond ? " " + L.Format(pond.Passes ? "gen.shed.ponding.ok" : "gen.shed.ponding.fails", Num(ShedRainText)!.Value.ToString("0.#", L.Culture),
                    pond.EffectiveSlopeDead.ToString("0.##", L.Culture), Nbr6120.Edition2019.Rules.Annexes.PondingMinimumSlope.ToString("0.##", L.Culture),
                    pond.EffectiveSlopeDeadAndRain.ToString("0.##", L.Culture))
                : ShedFlatRoof() is { } slope ? " " + L.Format("gen.shed.warn.flatRoof", slope.ToString("0.##", L.Culture), Nbr6120.Edition2019.Rules.PondingCheckExemptSlope.ToString("0.##", L.Culture)) : "")
        : IsSteel ? L.Format("gen.steel.summary", Spans.Count, SpansY.Count, Heights.Count, SteelCount(), SteelInput!.Value.Secondaries,
            ((SteelInput.Value.Deck.FormHeight + SteelInput.Value.Deck.TopThickness) * 100).ToString("0.#", L.Culture))
            + (BuildingBeyondGallery() ? " " + L["gen.warn.defaults"] : "")
        : IsSpace ? L.Format("gen.space.summary", Spans.Count, SpansY.Count, Heights.Count,
            GeneratorEdits.SpaceFrameLines(Origin!.Value, Spans, SpansY, Heights).Count, (Spans.Count + 1) * (SpansY.Count + 1))
            + (BuildingBeyondGallery() ? " " + L["gen.warn.defaults"] : "")
        : L.Format("gen.summary", Spans.Count, Heights.Count, Lines.Count, (Spans.Count + 1) * (Heights.Count + 1), Spans.Count + 1)
            + (BuildingBeyondGallery() ? " " + L["gen.warn.defaults"] : ""));

    /// <summary>
    /// Pórtico plano, espacial e prédio de aço com medidas acima das da galeria (vãos de até 8 m, 5 m no outro sentido,
    /// pavimentos de 4,5 e 3,5 m) e os perfis padrão: no pórtico espacial com vãos de 9 m a viga W 200 x 35,9 passava do
    /// L/r 200 (110 %) sem aviso.
    /// </summary>
    private bool BuildingBeyondGallery() =>
        (IsFrame || IsSpace || IsSteel) && Spans.Count > 0 && Heights.Count > 0
        && (Spans.Max() > 8 + 1e-6 || (IsSpace || IsSteel) && SpansY.Count > 0 && SpansY.Max() > 5 + 1e-6 || Heights.Count > 2 || Heights.Max() > 4.5 + 1e-6)
        && new[] { ColumnSection?.Name, BeamSection?.Name, PurlinSection?.Name }.Any(n => n is FrameColumn or FrameBeam or SteelColumn or SteelGirder or SteelSecondary);

    /// <summary>
    /// Módulo longo com terça leve: a telha não entra no modelo como travamento lateral, as correntes (só tração) afrouxam
    /// na P-Delta e a terça comprimida flamba de lado no módulo inteiro. Na bateria de galpões (25/12), 30 m × 7,5 m com
    /// Ue 200 × 75 × 20 × 2,00 perdeu de 22 a 32 das 96 combinações e com Ue 300 × 100 × 25 × 3,00 fechou todas; com
    /// módulos de 6 m fecharam de 12 a 30 m. Correntes rígidas (cantoneira à compressão) não resolveram: a linha toda se
    /// desloca junto.
    /// </summary>
    // shortcut: limite de 25 kN para π²·E·I_min/L² calibrado só por essa bateria; trocar pela mola da telha quando existir.
    private double? ShedLongBay() =>
        ShedInput is { } i && i.Bays.Max() is var bay && bay > 6.5 && PurlinSection is { } p && Material is { ElasticModulus: > 0 } m
        && Math.PI * Math.PI * m.ElasticModulus * Math.Min(p.InertiaY, p.InertiaZ) / (bay * bay) < 25 ? bay : null;

    /// <summary>
    /// Inclinação do telhado (%) quando ela não dispensa a verificação de empoçamento (NBR 6120:2019, 6.4 e Anexo D); a
    /// água acumulada na deformada pesa e deforma mais. Nula no telhado inclinado o bastante.
    /// </summary>
    private double? ShedFlatRoof() =>
        ShedInput is { } i && 100 * (i.Ridge - i.Eave) / (ShedMonoSlope ? i.Span : i.Span / 2) is var slope
        && slope < Nbr6120.Edition2019.Rules.PondingCheckExemptSlope - 1e-9 ? slope : null;

    /// <summary>
    /// Empoçamento da cobertura (NBR 6120:2019, Anexo D) com a intensidade de chuva digitada: a viga do pórtico é o elemento
    /// perpendicular à borda (vão horizontal do beiral à cumeeira, inércia forte pela largura do maior módulo) e a terça, o
    /// secundário paralelo a ela (equação 3: flecha biapoiada no módulo sob a permanente da faixa, à distância de um espaço de
    /// terça da borda). Permanente: telhas (<see cref="GeneratorEdits.SheetingWeight"/>) mais o aço de terças e vigas por m².
    /// Nula sem chuva, acima da inclinação de dispensa e na tesoura (a inércia da treliça fica para a conta à parte).
    /// </summary>
    // shortcut: viga tomada biapoiada do beiral à cumeeira, como na equação da norma; o pórtico contínuo gira menos no apoio.
    private Reacao.Codes.Nbr.PondingCheck? ShedPonding()
    {
        if (ShedFlatRoof() is not { } slope || Num(ShedRainText) is not { } rain || !(rain > 0) || ShedTruss || ShedInput is not { } i
            || BeamSection is not { } beam || PurlinSection is not { } purlin || Material is not { ElasticModulus: > 0 } m || i.Purlins <= 0)
            return null;
        var run = ShedMonoSlope ? i.Span : i.Span / 2;
        var spacing = run / (ShedMonoSlope ? 2 * i.Purlins : i.Purlins);
        var bay = i.Bays.Max();
        var dead = GeneratorEdits.SheetingWeight + m.UnitWeight * (purlin.Area / spacing + beam.Area / bay);
        var purlinDeflection = 5 * dead * spacing * Math.Pow(bay, 4) / (384 * m.ElasticModulus * Math.Max(purlin.InertiaY, purlin.InertiaZ));
        return Nbr6120.Edition2019.Rules.Annexes.PondingCheck(slope, 0, run, dead, rain, m.ElasticModulus, Math.Max(beam.InertiaY, beam.InertiaZ) / bay,
            secondaryDeflection: purlinDeflection, secondaryDistance: spacing);
    }

    public bool CanGenerate => Lines.Count > 0 && (IsTruss || IsSpaceTruss || ColumnSection is not null) && BeamSection is not null && Material is not null
        && (!IsShed || (PurlinSection is not null && BraceSection is not null && (!ShedCrane || CraneInput is not null)
            && (string.IsNullOrWhiteSpace(ShedSheetingStiffnessText) || ShedSheetingStiffness is not null))) && (!(IsTruss || IsTower || IsSpaceTruss) || BraceSection is not null)
        && (!IsSteel || (PurlinSection is not null && BraceSection is not null)) && (!IsWalkway || (PurlinSection is not null && WalkwayInput is not null));

    /// <summary>Barras do prédio de aço, aplicando o gerador num documento vazio (não há lista de linhas dele).</summary>
    private int SteelCount()
    {
        if (ColumnSection is null || BeamSection is null || PurlinSection is null || BraceSection is null || Material is null)
            return 0;
        try
        {
            return SteelBuilding().Apply(Reacao.Editor.Document.ModelDocument.Empty()).Members.Count;
        }
        catch (ArgumentException)
        {
            return 0;
        }
    }

    private Vec3? Origin => Num(OriginX) is { } x && Num(OriginY) is { } y && Num(OriginZ) is { } z ? new Vec3(x, y, z) : null;

    /// <summary>Primeiro problema das medidas, na língua da tela; nulo quando estão boas.</summary>
    private string? Problem()
    {
        if (IsShed)
            return ShedInput is null ? L["gen.shed.invalid"] : Origin is null ? L["gen.origin.invalid"] : ShedProblem();
        if (IsSpaceTruss)
            return SpaceTrussInput is null ? L["gen.spaceTruss.invalid"] : Origin is null ? L["gen.origin.invalid"] : null;
        if (IsTower)
        {
            if (TowerInput is null)
                return L["gen.tower.invalid"];
            if (Origin is null)
                return L["gen.origin.invalid"];
            try
            {
                TowerLines();
                return null;
            }
            catch (ArgumentException e)
            {
                return e.Message;
            }
        }

        if (IsTruss)
        {
            if (TrussInput is null)
                return L["gen.truss.invalid"];
            if (Origin is null)
                return L["gen.origin.invalid"];
            try
            {
                TrussLines();
                return null;
            }
            catch (ArgumentException e)
            {
                return e.Message;
            }
        }
        var (spans, e1) = ReferenceGenerator.ParseSpacings(SpansText);
        if (e1 is not null || spans!.Count == 0)
            return L["gen.spans"] + ": " + (e1 ?? L["gen.invalid"]);
        var (heights, e2) = ReferenceGenerator.ParseSpacings(HeightsText);
        if (e2 is not null || heights!.Count == 0)
            return L["gen.heights"] + ": " + (e2 ?? L["gen.invalid"]);
        if (IsSpace && ReferenceGenerator.ParseSpacings(SpansYText) is var (spansY, e3) && (e3 is not null || spansY!.Count == 0))
            return L["gen.spansY"] + ": " + (e3 ?? L["gen.invalid"]);
        if (IsSteel && SteelInput is null)
            return L["gen.steel.invalid"];
        return Origin is null ? L["gen.origin.invalid"] : null;
    }

    private string? ShedProblem()
    {
        var i = ShedInput!.Value;
        try
        {
            GeneratorEdits.ShedLines(Origin!.Value, i.Span, i.Bays, i.Eave, i.Ridge, i.Purlins, i.SagRods, i.Girts, ShedGableEnds, i.Posts, i.Naves, i.MezzW, i.MezzH,
                CraneHeight, monoSlope: ShedMonoSlope);
            if (ShedTruss && (i.Naves > 2 || i.MezzW > 0 || ShedCrane || Num(ShedTrussDepthText) is not (> 0 and var depth) || depth >= i.Eave))
                return L["gen.shed.truss.invalid"];
            return ShedCrane && CraneInput is null ? L["gen.crane.invalid"] : null;
        }
        catch (ArgumentException e)
        {
            return e.Message;
        }
    }

    // A lista da ferramenta Barra é esvaziada e refeita a cada mudança do modelo, e a caixa de escolha perde o item: a
    // última escolha de cada campo fica guardada aqui e volta pelo nome.
    private readonly Dictionary<string, Section> _chosen = [];
    private Material? _chosenMaterial;

    partial void OnColumnSectionChanged(Section? value) => Remember(nameof(ColumnSection), value);
    partial void OnBeamSectionChanged(Section? value) => Remember(nameof(BeamSection), value);
    partial void OnPurlinSectionChanged(Section? value) => Remember(nameof(PurlinSection), value);
    partial void OnBraceSectionChanged(Section? value) => Remember(nameof(BraceSection), value);
    partial void OnSagRodSectionChanged(Section? value) => Remember(nameof(SagRodSection), value);
    partial void OnGirtSectionChanged(Section? value) => Remember(nameof(GirtSection), value);
    partial void OnGablePostSectionChanged(Section? value) => Remember(nameof(GablePostSection), value);

    private void Remember(string field, Section? value)
    {
        if (value is not null)
            _chosen[field] = value;
    }

    /// <summary>
    /// Material de outra família troca as seções pelo padrão dele: concreto (pilar 20×40, viga 20×50), madeira (banzo/viga
    /// 6x16, diagonal, terça e tirante 6x12, pilar 15x15) ou os perfis de aço; o usuário ajusta depois. Teste de usuário novo
    /// (22/12): a tesoura de madeira saía com W 310 e cantoneira.
    /// </summary>
    partial void OnMaterialChanged(Material? value)
    {
        if (value is null || value.Name == _chosenMaterial?.Name)
            return;
        _chosenMaterial = value;
        ColumnSection = Suited(ColumnSection, value.Kind, "Ret 20×40", "Mad 15x15", DefaultSection);
        BeamSection = Suited(BeamSection, value.Kind, "Ret 20×50", "Mad 6x16", DefaultSection);
        PurlinSection = Suited(PurlinSection, value.Kind, null, "Mad 6x12", DefaultPurlin);
        BraceSection = Suited(BraceSection, value.Kind, null, "Mad 6x12", DefaultBrace);
    }

    private Section? Suited(Section? section, MaterialKind kind, string? concrete, string timber, Func<Section?> steel)
    {
        Section? Make(string designation) => ConcreteSections.TryParse(designation, out var p) ? Add(p!.ToCoreSection()) : section;
        var isTimber = section?.Name.StartsWith("Mad ", StringComparison.Ordinal) == true;
        if (kind == MaterialKind.Timber)
            return isTimber ? section : Make(timber);
        if (section is null)
            return null;
        var isConcrete = !isTimber && ConcreteSections.TryParse(section.Name, out _);
        if (kind is not (MaterialKind.CastInPlaceConcrete or MaterialKind.PrecastConcrete))
            return isTimber || isConcrete ? steel() : section;
        // Seção digitada pelo usuário fica; só o perfil de catálogo é trocado.
        return concrete is null || isConcrete || !(isTimber || ProfileCatalogs.FindAll(section.Name).Any()) ? section : Make(concrete);
    }

    private Section? DefaultSection() => Sections.LastOrDefault(s => s.Name.StartsWith('W')) ?? Sections.FirstOrDefault();
    private Section? DefaultPurlin() => Sections.FirstOrDefault(s => s.Name.StartsWith('U')) ?? BeamSection;
    private Section? DefaultBrace() => Sections.FirstOrDefault(s => s.Name.StartsWith('L')) ?? BeamSection;

    // Galpão: perfis que atendem com os valores da galeria (20 × 30 m, 1 linha de correntes, 3 longarinas, vento V0 30 m/s),
    // achados pela troca pelo mais leve (GalleryDefaultsTests). Terça e longarina com b_w/b_f entre 2,8 e 4,5, dentro do Anexo F
    // da NBR 14762 (a Ue 200 x 75 ficava fora e a mesa livre ia à FLT com a terça inteira); X e correntes de barra redonda
    // montada apertada (a cantoneira de 50 reprovava na esbeltez 300).
    private const string ShedFrame = "W 460 x 52,0", ShedPurlin = "Ue 300 x 100 x 25 x 2,65", ShedGirt = "Ue 250 x 85 x 25 x 3,00",
        ShedBrace = "Redondo 15,88";

    // Viga de rolamento da ponte da galeria (100 kN pendente, rodas de 60/20 kN a 2,5 m, módulo de 6 m, L/750): com o perfil do
    // pórtico reprovava a 829 %; W 410 x 53,0 a 158 % (FLT), W 360 x 79,0 a 124 % e W 410 x 75,0 a 102 % (flecha); o
    // W 460 x 74,0 atendia (96 %, flecha). Com a força transversal só na mesa superior (viga de rolamento), o W 460 x 74,0
    // passou a 103 % na interação. Os consolos atendem com o perfil do pórtico.
    private const string ShedRunway = "W 460 x 82,0";

    /// <summary>Troca só os padrões (nunca a escolha do usuário) ao entrar no galpão ou sair dele.</summary>
    /// <summary>
    /// Perfil do catálogo posto na lista sem mudar os padrões dos outros geradores: o W entra no começo (o padrão é o último W),
    /// os demais no fim (os padrões são o primeiro U, L e redondo).
    /// </summary>
    private Section? Catalogued(string name)
    {
        if (Sections.FirstOrDefault(s => s.Name == name) is { } known)
            return known;
        if (ProfileCatalogs.FindAll(name).FirstOrDefault() is not { } p)
            return null;
        var s = p.ToCoreSection();
        if (name.StartsWith('W'))
            Sections.Insert(0, s);
        else
            Sections.Add(s);
        return s;
    }

    private void ApplyKindDefaults()
    {
        Section? Shed(string name) => Catalogued(name);
        Section? Rod() => Sections.FirstOrDefault(s => s.Name.StartsWith("Redondo", StringComparison.OrdinalIgnoreCase));
        if (IsShed)
        {
            var (frame, purlin, brace, rod) = (DefaultSection(), DefaultPurlin(), DefaultBrace(), Rod());
            if (ColumnSection == frame && Shed(ShedFrame) is { } f)
            {
                if (GablePostSection == ColumnSection)
                    GablePostSection = f;
                ColumnSection = f;
            }
            if (BeamSection == frame && Shed(ShedFrame) is { } fb)
                BeamSection = fb;
            if ((CraneSection is null || CraneSection == frame) && Shed(ShedRunway) is { } r)
                CraneSection = r;
            if (PurlinSection == purlin && Shed(ShedPurlin) is { } p)
            {
                if (GirtSection == PurlinSection && Shed(ShedGirt) is { } g)
                    GirtSection = g;
                PurlinSection = p;
            }

            if (Shed(ShedBrace) is { } b)
            {
                if (SagRodSection is null || SagRodSection == rod || SagRodSection == BraceSection)
                    SagRodSection = b;
                if (BraceSection == brace)
                    BraceSection = b;
            }

            if (ShedMonoSlope)
                OnShedMonoSlopeChanged(true);
            if (ShedCrane)
                OnShedCraneChanged(true);
            return;
        }

        if (ColumnSection?.Name is ShedFrame or CraneColumn or MonoColumn)
        {
            if (GablePostSection?.Name is ShedFrame or CraneColumn or MonoColumn)
                GablePostSection = DefaultSection();
            ColumnSection = DefaultSection();
        }
        if (BeamSection?.Name is ShedFrame or MonoRafter)
            BeamSection = DefaultSection();
        if (PurlinSection?.Name == ShedPurlin && DefaultPurlin() is { } u)
        {
            if (GirtSection?.Name is ShedGirt or ShedPurlin)
                GirtSection = u;
            PurlinSection = u;
        }

        if (BraceSection?.Name is ShedBrace or MonoBrace)
            BraceSection = DefaultBrace();
    }

    private EditCommand WalkwayCommand()
    {
        var (t, w) = (TrussInput!.Value, WalkwayInput!.Value);
        return GeneratorEdits.Walkway(Origin!.Value, (TrussPattern)Pattern.Value, t.Span, t.Panels, t.Mid, w.Width,
            BeamSection ?? DefaultSection()!, BraceSection ?? DefaultBrace()!, PurlinSection ?? DefaultSection()!, Material!, w.Deck, w.Crowd);
    }

    // Passarela: banzos e diagonais de tubo e transversina I, que atendem com os valores da galeria (12 m em 6 painéis, 2 m de
    // altura, 2,5 m de largura, piso 1 e multidão 5 kN/m², vento V0 35 m/s nos reticulados) com a vibração (WalkwayGalleryTests).
    private const string WalkwayChord = "Tubo Ø 168,30 x 6,35", WalkwayWeb = "Tubo Ø 76,10 x 3,75", WalkwayFloor = "Tubo Ø 114,30 x 6,35";

    /// <summary>Troca só os padrões (nunca a escolha do usuário) ao entrar na passarela ou sair dela.</summary>
    private void ApplyWalkwayDefaults()
    {
        Section? Catalog(string name) => ProfileCatalogs.FindAll(name).FirstOrDefault(p => p.Designation == name) is { } p ? Add(p.ToCoreSection()) : null;
        if (IsWalkway)
        {
            // Pratt: diagonais tracionadas sob o piso, montantes curtos comprimidos.
            if (Pattern == Patterns[0])
                Pattern = Patterns[1];
            if (BeamSection == DefaultSection() && Catalog(WalkwayChord) is { } c)
                BeamSection = c;
            if (BraceSection == DefaultBrace() && Catalog(WalkwayWeb) is { } w)
                BraceSection = w;
            if (PurlinSection == DefaultPurlin() && Catalog(WalkwayFloor) is { } f)
                PurlinSection = f;
            return;
        }

        if (BeamSection?.Name == WalkwayChord)
            BeamSection = DefaultSection();
        if (BraceSection?.Name == WalkwayWeb)
            BraceSection = DefaultBrace();
        if (PurlinSection?.Name == WalkwayFloor)
            PurlinSection = DefaultPurlin();
    }

    // Tesoura de tubo: banzos e montantes/diagonais que atendem com os valores da galeria do galpão (20 m, módulos de 6 m,
    // beiral 6 m e cumeeira 7,5 m, tesoura de 1,5 m no apoio, vento V0 30 m/s), com os nós soldados (RoofTrussGalleryTests).
    private const string RoofChord = "Tubo Ø 139,70 x 6,35", RoofWeb = "Tubo Ø 76,10 x 3,75";

    partial void OnShedTrussChanged(bool value)
    {
        Section? Catalog(string name) => ProfileCatalogs.FindAll(name).FirstOrDefault(p => p.Designation == name) is { } p ? Add(p.ToCoreSection()) : null;
        if (value)
        {
            if (BeamSection?.Name != RoofChord && Catalog(RoofChord) is { } c)
                BeamSection = c;
            if (WebSection is null && Catalog(RoofWeb) is { } w)
                WebSection = w;
        }
        else if (BeamSection?.Name == RoofChord)
            ApplyKindDefaults();
    }

    [RelayCommand]
    private async Task PickWebSection()
    {
        if (_pickSection is not null && await _pickSection(WebSection?.Name) is { } s)
            WebSection = Add(s);
    }

    partial void OnKindChanged(GeneratorKind value)
    {
        ApplyFrameDefaults(); // volta o pilar do pórtico antes, para os outros padrões o reconhecerem como padrão
        ApplyKindDefaults();
        ApplyTowerDefaults();
        ApplyFrameDefaults();
        ApplyWalkwayDefaults();
        ApplySpaceTrussDefaults();
        OnPropertyChanged(nameof(ShedNeedsRain));
    }

    // Prédio de aço com laje mista: perfis que atendem com os valores da galeria (vãos 3×6 8 por 2×5, pavimentos 4,5 e 3,5,
    // sobrecarga de escritório e vento V0 30 m/s), achados pela troca pelo mais leve (GalleryBuildingDefaultsTests). A
    // secundária é I (a viga mista pede I; o U laminado reprovava a 424 %) e o X é de barra redonda só de tração.
    private const string SteelColumn = "W 360 x 64,0", SteelGirder = "W 360 x 44,6", SteelSecondary = "W 200 x 15,0", SteelBrace = "Redondo 25,40";
    private bool _steelDefaults;

    /// <summary>Troca só os padrões (nunca a escolha do usuário) ao entrar no prédio de aço ou sair dele.</summary>
    private void ApplySteelDefaults()
    {
        if (IsSteel == _steelDefaults)
            return;
        _steelDefaults = IsSteel;
        if (IsSteel)
        {
            var (frame, purlin, brace) = (DefaultSection(), DefaultPurlin(), DefaultBrace());
            if ((ColumnSection == frame || ColumnSection?.Name == FrameColumn) && Listed(SteelColumn) is { } c)
                ColumnSection = c;
            if ((BeamSection == frame || BeamSection?.Name == FrameBeam) && Listed(SteelGirder) is { } g)
                BeamSection = g;
            if (PurlinSection == purlin && Listed(SteelSecondary) is { } p)
                PurlinSection = p;
            if (BraceSection == brace && Listed(SteelBrace) is { } b)
                BraceSection = b;
            return;
        }

        if (ColumnSection?.Name == SteelColumn)
            ColumnSection = DefaultSection();
        if (BeamSection?.Name == SteelGirder)
            BeamSection = DefaultSection();
        if (PurlinSection?.Name == SteelSecondary)
            PurlinSection = DefaultPurlin();
        if (BraceSection?.Name == SteelBrace)
            BraceSection = DefaultBrace();
        ApplyFrameDefaults();
    }

    /// <summary>
    /// Perfil do catálogo na lista sem mudar os padrões dos outros geradores: o W entra no começo (o padrão é o último W),
    /// os demais no fim (os padrões são o primeiro U, L e redondo).
    /// </summary>
    private Section? Listed(string name)
    {
        if (Sections.FirstOrDefault(s => s.Name == name) is { } known)
            return known;
        if (ProfileCatalogs.FindAll(name).FirstOrDefault() is not { } profile)
            return null;
        var section = profile.ToCoreSection();
        if (name.StartsWith('W'))
            Sections.Insert(0, section);
        else
            Sections.Add(section);
        return section;
    }

    /// <summary>
    /// Sobrecarga de cobertura nos panos novos do telhado (ABNT NBR 6120:2019, 6.4, acesso só para manutenção): 0,5 kN/m² até 2 %
    /// de inclinação, 0,25 kN/m² de 3 % em diante e linear entre eles (<see cref="Nbr6120Rules.RoofLiveLoad"/>; abaixo do mínimo de
    /// 1 % da norma vale o 0,5). Vai no primeiro caso variável ainda vazio que não é de vento; sem caso assim, nada muda. Antes
    /// eram 0,25 kN/m² fixos (mínimo da NBR 8800, Anexo B), metade da carga num telhado quase plano. <paramref name="applied"/>
    /// lista os valores postos, em kN/m².
    /// </summary>
    private static Reacao.Editor.Document.ModelDocument RoofLiveLoad(Reacao.Editor.Document.ModelDocument before,
        Reacao.Editor.Document.ModelDocument after, out IReadOnlyList<double> applied)
    {
        applied = [];
        // O piso do mezanino já vem com o uso dele: fica fora da sobrecarga de cobertura.
        var used = after.LoadCases.Where(c => c.Nature == LoadNature.Variable).SelectMany(c => c.Loads.OfType<PanelLoad>()).Select(l => l.Panel).ToHashSet();
        var roof = after.LoadPanels.Values.Where(p => !before.LoadPanels.ContainsKey(p.Id) && !Vertical(p.Outline) && !used.Contains(p.Id)).ToList();
        if (roof.Count == 0
            || after.LoadCases.FirstOrDefault(c => c.Nature == LoadNature.Variable && c.WindOrigin is null && c.Loads.IsEmpty) is not { } live)
            return after;
        var rules = Nbr6120.Edition2019.Rules;
        var byLoad = roof.GroupBy(p => rules.RoofLiveLoad(Math.Max(Slope(p.Outline), 1.0)).Distributed).OrderByDescending(g => g.Key).ToList();
        applied = [.. byLoad.Select(g => g.Key)];
        foreach (var g in byLoad)
            after = Reacao.Editor.Editing.PanelEdits.SetLoad(g.Select(p => p.Id).ToList(), live.Key, -g.Key).Apply(after);
        return after;

        static bool Vertical(IReadOnlyList<Vector3> o) =>
            o.Count < 3 || Math.Abs(Vector3.Cross(o[1] - o[0], o[2] - o[0]).Normalized().Z) < 1e-6;

        // Inclinação do pano em %: 100·tan do ângulo da normal com a vertical.
        static double Slope(IReadOnlyList<Vector3> o)
        {
            var n = Vector3.Cross(o[1] - o[0], o[2] - o[0]).Normalized();
            var z = Math.Abs(n.Z);
            return 100 * Math.Sqrt(Math.Max(0, 1 - z * z)) / z;
        }
    }

    /// <summary>
    /// Sobrecarga dos pisos novos do prédio de aço, no primeiro caso variável ainda vazio que não é de vento (sem caso assim,
    /// nada muda): 2,5 kN/m² nos pavimentos (salas de uso geral de escritórios) e 1,0 kN/m² na cobertura (acesso só para
    /// manutenção, estrutura mista), ABNT NBR 6120:2019, Tabela 10. Percurso de primeiro uso (26/12): os pisos saíam sem
    /// carga e a verificação rodava só com o peso próprio e o vento.
    /// </summary>
    private static Reacao.Editor.Document.ModelDocument FloorLiveLoad(Reacao.Editor.Document.ModelDocument before,
        Reacao.Editor.Document.ModelDocument after, out bool applied)
    {
        applied = false;
        var floors = after.LoadPanels.Values.Where(p => !before.LoadPanels.ContainsKey(p.Id) && p.Outline.Count >= 3
            && p.Outline.All(v => Math.Abs(v.Z - p.Outline[0].Z) < 1e-6)).ToList();
        // Laje de steel deck lançada como placa (no lugar dos panos de piso): a sobrecarga vai na laje.
        var slabs = after.Plates.Values.Where(p => !before.Plates.ContainsKey(p.Id) && p.Kind == PlateKind.Slab
            && p.Outline.All(v => Math.Abs(v.Z - p.Outline[0].Z) < 1e-6)).ToList();
        if (floors.Count + slabs.Count == 0
            || after.LoadCases.FirstOrDefault(c => c.Nature == LoadNature.Variable && c.WindOrigin is null && c.Loads.IsEmpty) is not { } live)
            return after;
        applied = true;
        if (slabs.Count > 0)
        {
            var roofZ = slabs.Max(p => p.Outline[0].Z);
            var roofSlabs = slabs.Where(p => Math.Abs(p.Outline[0].Z - roofZ) < 1e-6).Select(p => p.Id).ToList();
            var others = slabs.Select(p => p.Id).Except(roofSlabs).ToList();
            if (others.Count > 0)
                after = Reacao.Editor.Editing.PlateEdits.AddPlatePressure(others, live.Key, -2.5).Apply(after);
            after = Reacao.Editor.Editing.PlateEdits.AddPlatePressure(roofSlabs, live.Key, -1.0).Apply(after);
            if (floors.Count == 0)
                return after;
        }

        var top = floors.Max(p => p.Outline[0].Z);
        var roof = floors.Where(p => Math.Abs(p.Outline[0].Z - top) < 1e-6).Select(p => p.Id).ToList();
        after = Reacao.Editor.Editing.PanelEdits.SetLoad(floors.Select(p => p.Id).Except(roof).ToList(), live.Key, -2.5).Apply(after);
        return Reacao.Editor.Editing.PanelEdits.SetLoad(roof, live.Key, -1.0).Apply(after);
    }

    /// <summary>Galpão: apagar a estrutura que já existe antes de gerar (desmarcado, o galpão novo soma ao modelo).</summary>
    [ObservableProperty] private bool _replaceExisting = true;

    // Tudo o que o gerador de galpão cria sai: nós (com barras, apoios e o que pende deles), panos, lajes e escadas.
    // Ligações e fundações saem já aqui: o galpão novo reusa os números de nós e barras, e elas grudariam nele.
    private static ModelDocument Cleared(ModelDocument d) => ModelEdits.DropDangling(ModelEdits.DeleteSelection(SelectionSet.Of(nodes: d.Nodes.Keys, panels: d.LoadPanels.Keys,
        plates: d.Plates.Keys, stairs: d.Stairs.Select(x => x.Id))).Apply(d));

    /// <summary>Repõe as escolhas nas listas; sem escolha, os padrões: pilar e viga do maior perfil W, o primeiro material.</summary>
    public void Refresh()
    {
        ColumnSection = Kept(nameof(ColumnSection)) ?? DefaultSection();
        BeamSection = Kept(nameof(BeamSection)) ?? DefaultSection();
        PurlinSection = Kept(nameof(PurlinSection)) ?? DefaultPurlin();
        BraceSection = Kept(nameof(BraceSection)) ?? DefaultBrace();
        SagRodSection = Kept(nameof(SagRodSection))
            ?? Sections.FirstOrDefault(s => s.Name.StartsWith("Redondo", StringComparison.OrdinalIgnoreCase)) ?? BraceSection;
        GirtSection = Kept(nameof(GirtSection)) ?? PurlinSection;
        GablePostSection = Kept(nameof(GablePostSection)) ?? ColumnSection;
        CraneSection = Kept(nameof(CraneSection)) ?? BeamSection;
        CraneMode ??= CraneOperations[0];
        CraneDuty ??= CraneDuties[0];
        Material = Materials.FirstOrDefault(m => m.Name == _chosenMaterial?.Name) ?? Materials.FirstOrDefault();
        ApplyFrameDefaults(); // volta o pilar do pórtico antes, para os outros padrões o reconhecerem como padrão
        ApplyKindDefaults();
        ApplyTowerDefaults();
        ApplyFrameDefaults();
        ApplyWalkwayDefaults();
        ApplySpaceTrussDefaults();
    }

    private Section? Kept(string field) => _chosen.TryGetValue(field, out var s) ? Add(s) : null;

    /// <summary>Pergunta de sim ou não da tela (verdadeiro = seguir); sem ela, gera sem perguntar.</summary>
    public Func<string, Task<bool>>? Confirm { get; set; }

    /// <summary>Modelo aberto, para dizer antes da troca o que vai sair.</summary>
    public Func<ModelDocument>? CurrentDocument { get; set; }

    /// <summary>Gera o pórtico no modelo: um passo do desfazer ("gerar pórtico (N barras)").</summary>
    [RelayCommand]
    private async Task GenerateFrame()
    {
        // A troca apaga também o que foi feito à mão (barra acrescentada, ligação editada): diz antes o que sai (coordenador, 02/01).
        if (IsShed && ReplaceExisting && Confirm is { } ask && CurrentDocument?.Invoke() is { Members.Count: > 0 } d && !await ask(ReplaceWarning(d)))
        {
            (Message, MessageIsError) = (L["gen.shed.replace.kept"], false);
            return;
        }

        Generate();
    }

    /// <summary>O que a troca do galpão apaga, contado no modelo aberto.</summary>
    internal string ReplaceWarning(ModelDocument d)
    {
        var parts = new List<string> { L.Format("gen.shed.replace.members", d.Members.Count) };
        if (d.Connections.Count > 0)
            parts.Add(L.Format("gen.shed.replace.connections", d.Connections.Count));
        if (d.Foundations.Count + d.PileGroups.Count + d.StripFootings.Count is var f and > 0)
            parts.Add(L.Format("gen.shed.replace.foundations", f));
        if (d.LoadPanels.Count + d.Plates.Count is var p and > 0)
            parts.Add(L.Format("gen.shed.replace.panels", p));
        return L.Format("gen.shed.replace.ask", string.Join(", ", parts));
    }

    /// <summary>
    /// Galpão da tela, sem a sobrecarga de cobertura (posta ao gerar); <paramref name="bays"/> e <paramref name="sagRods"/>
    /// trocam os da tela (estudo do galpão).
    /// </summary>
    private EditCommand ShedCommand(IReadOnlyList<double>? bays = null, int? sagRods = null)
    {
        var i = ShedInput!.Value;
        bays ??= i.Bays;
        var shed = GeneratorEdits.Shed(Origin!.Value, i.Span, bays, i.Eave, i.Ridge, i.Purlins, ColumnSection!, BeamSection!,
            PurlinSection!, BraceSection!, Material!, (SupportType)Support.Value, ShedPanels, sagRods ?? i.SagRods, SagRodSection, i.Girts, GirtSection,
            ShedGableEnds, GablePostSection, ShedSimplePurlins, i.Posts, i.Naves, i.MezzW, i.MezzH, steelSheeting: ShedSteelSheeting, crane: CraneInput, monoSlope: ShedMonoSlope,
            mezzanineLive: i.MezzQ, mezzanineFloor: i.MezzG);
        if (ShedSheetingStiffness is { } spring)
        {
            var plain = shed;
            shed = plain with
            {
                Apply = d =>
                {
                    var g = plain.Apply(d);
                    return g with { Analysis = g.Analysis with { SheetingLateralStiffness = spring } };
                },
            };
        }

        if (ShedTruss)
            shed = GeneratorEdits.TrussRafters(shed, Origin!.Value, i.Span, bays, i.Eave, Num(ShedTrussDepthText)!.Value, TrussPattern.Pratt,
                BeamSection!, WebSection ?? BraceSection!, Material!, i.Naves, GablePostSection ?? ColumnSection);
        return shed;
    }

    public bool Generate()
    {
        if (!CanGenerate)
        {
            (Message, MessageIsError) = (Summary, true);
            return false;
        }

        try
        {
            if (IsShed)
            {
                var (n, gone) = (0, 0);
                var shed = ShedCommand();
                IReadOnlyList<double> roofLoad = [];
                var done = _execute(shed with { Apply = d =>
                {
                    // Gerar de novo com outro vão somava um 2º galpão por cima do primeiro, sem aviso (passeio do galpão, 02/01).
                    var start = ReplaceExisting && d.Members.Count > 0 ? Cleared(d) : d;
                    gone = d.Members.Count - start.Members.Count;
                    var after = shed.Apply(start);
                    // Conta as barras criadas, não as linhas: o pilarete do oitão divide a viga da ponta (Catálogo, 25/12).
                    n = after.Members.Count - start.Members.Count;
                    return RoofLiveLoad(start, after, out roofLoad);
                } });
                (Message, MessageIsError) = done ? (L.Format("gen.shed.done", n) + (roofLoad.Count > 0 ? " " + L.Format("gen.shed.roofLive", string.Join(" e ", roofLoad.Select(q => q.ToString("0.##", L.Culture)))) : "")
                    + (gone > 0 ? " " + L.Format("gen.shed.replaced", gone) : ""), false) : ("", false);
                return done;
            }

            if (IsTower)
            {
                var t = TowerInput!.Value;
                var bars = Lines.Count;
                var made = _execute(GeneratorEdits.Tower(Origin!.Value, t.Sides, t.Base, t.Top, t.Height, t.Panels, (TowerBracing)Bracing.Value,
                    ColumnSection!, BraceSection!, BeamSection!, Material!, (SupportType)Support.Value));
                (Message, MessageIsError) = made ? (L.Format("gen.tower.done", bars), false) : ("", false);
                return made;
            }

            if (IsSpaceTruss)
            {
                var bars = Lines.Count;
                var made = _execute(SpaceTrussCommand());
                (Message, MessageIsError) = made ? (L.Format("gen.spaceTruss.done", bars), false) : ("", false);
                return made;
            }

            if (IsWalkway)
            {
                var walkway = WalkwayCommand();
                var bars = walkway.Apply(Reacao.Editor.Document.ModelDocument.Empty()).Members.Count;
                var made = _execute(walkway);
                (Message, MessageIsError) = made ? (L.Format("gen.walkway.done", bars), false) : ("", false);
                return made;
            }

            if (IsTruss)
            {
                var t = TrussInput!.Value;
                var bars = Lines.Count;
                var made = _execute(GeneratorEdits.Truss(Origin!.Value, (TrussPattern)Pattern.Value, t.Span, t.Panels, t.End, t.Mid, (bool)Direction.Value,
                    BeamSection!, BraceSection!, Material!));
                (Message, MessageIsError) = made ? (L.Format("gen.truss.done", bars), false) : ("", false);
                return made;
            }

            if (IsSteel)
            {
                var bars = SteelCount();
                var building = SteelBuilding();
                var floorLoad = false;
                var steel = _execute(building with { Apply = d => GeneratorEdits.NotionalCases(FloorLiveLoad(d, building.Apply(d), out floorLoad)) });
                (Message, MessageIsError) = steel ? (L.Format("gen.space.done", bars) + (floorLoad ? " " + L["gen.steel.floorLive"] : ""), false) : ("", false);
                return steel;
            }

            if (IsSpace)
            {
                var m = GeneratorEdits.SpaceFrameLines(Origin!.Value, Spans, SpansY, Heights).Count;
                var frame = GeneratorEdits.SpaceFrame(Origin!.Value, Spans, SpansY, Heights, ColumnSection!, BeamSection!, Material!,
                    (SupportType)Support.Value, ShedPanels);
                var slabs = 0;
                if (HasSpaceSlabs && SpaceSlabs)
                {
                    if (Num(SpaceSlabText) is not ({ } h and > 0 and < 1))
                    {
                        (Message, MessageIsError) = (L["gen.space.slabInvalid"], true);
                        return false;
                    }

                    var bare = frame.Apply;
                    frame = frame with { Apply = d => FloorSlabs(bare(d), h, out slabs) };
                }

                var built = _execute(frame);
                (Message, MessageIsError) = built ? (L.Format("gen.space.done", m) + (slabs > 0 ? " " + L.Format("gen.space.slabs", slabs) : ""), false) : ("", false);
                return built;
            }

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

    /// <summary>Uma laje por piso no contorno do prédio; os panos de piso saem (a carga vai na laje), os de fachada ficam para o vento.</summary>
    private ModelDocument FloorSlabs(ModelDocument d, double thickness, out int count)
    {
        var o = Origin!.Value;
        var (lx, ly) = (Spans.Sum(), SpansY.Sum());
        var spec = new PlateSpec(thickness, Material!, 0.5);
        var z = o.Z;
        count = 0;
        foreach (var h in Heights)
        {
            z += h;
            var floor = z;
            d = PlateEdits.AddPlate([new(o.X, o.Y, floor), new(o.X + lx, o.Y, floor), new(o.X + lx, o.Y + ly, floor), new(o.X, o.Y + ly, floor)], spec).Apply(d);
            foreach (var panel in d.LoadPanels.Values.Where(p => p.Outline.All(v => Math.Abs(v.Z - floor) < 1e-6)).Select(p => p.Id).ToList())
                d = PanelEdits.Delete(panel).Apply(d);
            count++;
        }

        return d.Wind is { Panels: { } wp } wind ? d with { Wind = wind with { Panels = wp.Where(d.LoadPanels.ContainsKey).ToList() } } : d;
    }

    [RelayCommand]
    private async Task PickColumnSection()
    {
        if (_pickSection is not null && await _pickSection(ColumnSection?.Name) is { } s)
            ColumnSection = Add(s);
    }

    [RelayCommand]
    private async Task PickPurlinSection()
    {
        if (_pickSection is not null && await _pickSection(PurlinSection?.Name) is { } s)
            PurlinSection = Add(s);
    }

    [RelayCommand]
    private async Task PickBraceSection()
    {
        if (_pickSection is not null && await _pickSection(BraceSection?.Name) is { } s)
            BraceSection = Add(s);
    }

    [RelayCommand]
    private async Task PickSagRodSection()
    {
        if (_pickSection is not null && await _pickSection(SagRodSection?.Name) is { } s)
            SagRodSection = Add(s);
    }

    [RelayCommand]
    private async Task PickGirtSection()
    {
        if (_pickSection is not null && await _pickSection(GirtSection?.Name) is { } s)
            GirtSection = Add(s);
    }

    [RelayCommand]
    private async Task PickGablePostSection()
    {
        if (_pickSection is not null && await _pickSection(GablePostSection?.Name) is { } s)
            GablePostSection = Add(s);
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
