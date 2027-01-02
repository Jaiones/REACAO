using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.App.ViewModels;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;
using Reacao.Solver;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Esforços no topo da fundação numa combinação (kN e kN·m); de serviço vão ao solo ou às estacas, últimos ao concreto.</summary>
public sealed partial class FootingLoadRow(string name, string n, string ma, string mb, bool ultimate, string ha = "0", string hb = "0") : ObservableObject
{
    [ObservableProperty]
    private string _name = name;

    [ObservableProperty]
    private string _n = n;

    /// <summary>Momento no plano de a (gira em torno do eixo paralelo a b).</summary>
    [ObservableProperty]
    private string _ma = ma;

    [ObservableProperty]
    private string _mb = mb;

    /// <summary>Força horizontal na direção de a, no topo.</summary>
    [ObservableProperty]
    private string _ha = ha;

    [ObservableProperty]
    private string _hb = hb;

    [ObservableProperty]
    private bool _ultimate = ultimate;
}

/// <summary>Uma verificação da fundação: título, combinação que governa, aproveitamento e a trilha do cálculo.</summary>
public sealed record FootingCheckRow(string Item, string Combination, string Utilization, bool Ok, string Trail);

/// <summary>
/// Armadura adotada numa posição da fundação (formato 24, FoundationBars): φ e espaçamento em mm na tela; a área adotada
/// é comparada com a necessária da última verificação.
/// </summary>
public sealed partial class FootingBarRow(string position, string diameter, string count, string spacing, string length = "") : ObservableObject
{
    /// <summary>Da divisa à ponta, em cm, só nas barras curtas da viga alavanca.</summary>
    [ObservableProperty] private string _length = length;


    [ObservableProperty] private string _position = position;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Adopted), nameof(Ok))] private string _diameter = diameter;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Adopted), nameof(Ok))] private string _count = count;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Adopted), nameof(Ok))] private string _spacing = spacing;

    /// <summary>As necessária (cm²) da última verificação; nula se ela não deu para esta posição.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(RequiredText), nameof(Ok))] private double? _required;

    public string RequiredText => Required is { } r && double.IsFinite(r) ? r.ToString("0.00", Localizer.Instance.Culture) : "—";

    /// <summary>As adotada, cm²: n·π·φ²/4; nos estribos da viga alavanca e da associada, por metro.</summary>
    public double? Area => FoundationsViewModel.ParseNumber(Diameter) is { } d && int.TryParse(Count.Trim(), out var n) && n > 0 && d > 0
        ? n * Math.PI * d * d / 4 / 100 / (Position is LeverPositions.EdgeStirrups or LeverPositions.SpanStirrups or CombinedPositions.Stirrups && FoundationsViewModel.ParseNumber(Spacing) is > 0 and var gap ? gap / 1000 : 1) : null;

    public string Adopted => Area?.ToString("0.00", Localizer.Instance.Culture) ?? "—";

    public bool Ok => Required is not { } r || !double.IsFinite(r) || Area >= r - 1e-9;
}

/// <summary>
/// Módulo auxiliar de Fundações (ADR 0131, molde da ADR 0100): sapata isolada rígida ou bloco sobre estacas num nó de
/// apoio, com os esforços trazidos das reações do último resultado ou digitados, verificados pela fachada
/// <see cref="FoundationDesigner"/> da frente Concreto (NBR 6118:2023, 22.6 e 22.7): solo ou estacas no serviço,
/// bielas e tirantes no ELU, com a trilha de cada verificação. "Gravar" põe a fundação no documento (formato 24,
/// <see cref="FoundationEdits"/>), ligada aos nós dos pilares; os esforços ficam só na janela.
/// </summary>
public sealed partial class FoundationsViewModel : ObservableObject
{
    private readonly Localizer _l;
    private readonly Func<ResultSet> _results;
    private readonly Action<EditCommand>? _run;
    private ModelDocument _document = ModelDocument.Empty();

    /// <param name="run">Executa as edições no documento (gravar e apagar); nulo = a janela não grava.</param>
    public FoundationsViewModel(Localizer l, Func<ResultSet>? results = null, Action<EditCommand>? run = null)
    {
        _l = l;
        _run = run;
        _results = results ?? (() => ResultSet.Empty);
        Kinds =
        [
            new(l["foundations.kind.footing"], FoundationKind.Footing), new(l["foundations.kind.pileCap"], FoundationKind.PileCap),
            new(l["foundations.kind.edge"], FoundationKind.EdgeFooting), new(l["foundations.kind.combined"], FoundationKind.CombinedFooting),
        ];
        _kind = Kinds[0];
        PileGroups = new PileGroupsViewModel(l, _results, run);
        Strips = new StripFootingsViewModel(l, _results, run);
        Cards = MakeCards(l);
        MarkCard();
    }

    /// <summary>Aba das estacas em grupo sob um radier (formato 44).</summary>
    public PileGroupsViewModel PileGroups { get; }

    public StripFootingsViewModel Strips { get; }

    public IReadOnlyList<Choice<FoundationKind>> Kinds { get; }

    public ObservableCollection<FootingLoadRow> Loads { get; } = [];

    public ObservableCollection<FootingCheckRow> Checks { get; } = [];

    /// <summary>Avisos e recusas da fachada (sapata flexível, ângulo da biela, falta de combinação).</summary>
    public ObservableCollection<string> Notes { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPileCap), nameof(IsFooting), nameof(IsEdge), nameof(IsCombined), nameof(IsCentered), nameof(UsesSoil), nameof(IsPair))]
    private Choice<FoundationKind> _kind;

    /// <summary>Sapata piramidal (formato 43): altura na borda h0 e folga do topo; vazio = altura constante.</summary>
    [ObservableProperty] private string _edgeHeight = "";
    [ObservableProperty] private string _topMargin = "";
    [ObservableProperty] private string _offsetX = "";
    [ObservableProperty] private string _offsetY = "";

    public bool IsPileCap => Kind.Value == FoundationKind.PileCap;

    public bool IsFooting => Kind.Value == FoundationKind.Footing;

    public bool IsEdge => Kind.Value == FoundationKind.EdgeFooting;

    public bool IsCombined => Kind.Value == FoundationKind.CombinedFooting;

    /// <summary>Sapata ou bloco com o pilar centrado, verificados pela fachada (altura, pilar, concreto).</summary>
    public bool IsCentered => IsFooting || IsPileCap;

    public bool UsesSoil => !IsPileCap;

    /// <summary>Divisa ou associada: dois pilares a uma distância, pré-dimensionadas no serviço.</summary>
    public bool IsPair => IsEdge || IsCombined;

    [ObservableProperty] private string _node = "";
    [ObservableProperty] private string _a = "2,0";
    [ObservableProperty] private string _b = "1,6";
    [ObservableProperty] private string _h = "0,6";
    [ObservableProperty] private string _ap = "0,4";
    [ObservableProperty] private string _bp = "0,2";
    [ObservableProperty] private string _cover = "0,05";
    [ObservableProperty] private string _fck = "25";
    [ObservableProperty] private string _soil = "300";

    /// <summary>Aterro sobre a fundação (formato 38) e atrito base–solo μ (formato 42); vazio = não informado.</summary>
    [ObservableProperty] private string _fillHeight = "";
    [ObservableProperty] private string _fillUnitWeight = "";
    [ObservableProperty] private string _soilFriction = "";
    [ObservableProperty] private string _piles = "4";
    [ObservableProperty] private string _spacing = "1,2";
    [ObservableProperty] private string _pileDiameter = "0,4";
    [ObservableProperty] private string _pileCapacity = "600";
    /// <summary>Distância entre os eixos dos dois pilares (vão da viga alavanca ou da associada), m.</summary>
    [ObservableProperty] private string _span = "4,0";
    /// <summary>Folga entre a face do pilar de divisa e a divisa, m.</summary>
    [ObservableProperty] private string _gap = "0";
    /// <summary>Segundo pilar da associada: nó (para trazer a reação) e carga de serviço, kN.</summary>
    [ObservableProperty] private string _node2 = "";
    [ObservableProperty] private string _n2 = "0";
    /// <summary>Seção da viga alavanca da divisa (bw × h, m): vai para o arquivo com Gravar; vazia = sem viga, e fica a pendência.</summary>
    [ObservableProperty] private string _leverBw = "0,25";
    [ObservableProperty] private string _leverH = "0,60";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _error = "";

    [ObservableProperty]
    private FootingCheckRow? _selectedCheck;

    /// <summary>Armaduras adotadas por posição; vão para o arquivo com "Gravar".</summary>
    public ObservableCollection<FootingBarRow> Bars { get; } = [];

    [RelayCommand]
    private void AddBar() => Bars.Add(new FootingBarRow(IsPileCap ? TiesOutOfGrid ? CapBars.Sides : "tirante" : "a", "12,5", "2", ""));

    [RelayCommand]
    private void RemoveBar(FootingBarRow? row)
    {
        if (row is not null)
            Bars.Remove(row);
    }

    /// <summary>
    /// Escolhe as barras de cada posição com As necessária (<c>BarChoice.ForArea</c>): as de "a" se distribuem na
    /// largura b, as de "b" em a, os tirantes do bloco numa faixa da largura da estaca; o espaçamento sai da largura útil.
    /// </summary>
    [RelayCommand]
    private void SuggestBars()
    {
        Error = "";
        if (Read(A, B, Cover, PileDiameter) is not { } v)
        {
            Error = _l["foundations.error.number"];
            return;
        }

        SuggestCapExtras(v[2], v[3]);
        var office = Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria);
        foreach (var row in Bars.Where(r => r.Required is > 0 && double.IsFinite(r.Required.Value) && (!IsPileCap || !IsCapExtra(r.Position)) && !IsBeam(r)))
        {
            var ring = row.Position == CapBars.Sides;
            var rows = FourPiles ? 2 : ring ? int.Parse(Piles, CultureInfo.InvariantCulture) : 1; // filas ou lados: a área e as barras de cada um na faixa da estaca
            var width = FourPiles ? Math.Max(v[3], 0.2) : row.Position is "a" or CapBars.TopA ? v[1] : row.Position is "b" or CapBars.TopB ? v[0] : Math.Max(v[3], 0.2);
            try
            {
                var mesh = !FourPiles && row.Position is ("a" or "b" or CapBars.TopA or CapBars.TopB);
                var area = row.Required!.Value / 1e4 / rows;
                // Os lados se cruzam um por cima do outro: o de cima tem menos altura útil e pede mais aço.
                var wrap = Bars.FirstOrDefault(r => r.Position == CapBars.Suspension) is { Required: > 0 } hanger ? (Parse(hanger.Diameter) ?? 0) / 1000 : 0;
                double Factor(ChosenBars x) => ring && Parse(H) is { } h ? CapBars.SideFactor(new(CapBars.Sides, x.Diameter, x.Count * rows), rows, h, v[2], v[3], wrap, office.Aggregate) : 1;
                ChosenBars? Choose(double more, IReadOnlyList<double> diameters)
                {
                    try
                    {
                        ChosenBars Fit(double k) => BarChoice.ForArea(area * more * k, width, v[2], stirrup: 0, office.Aggregate, diameters);
                        return mesh && FoundationDesigner.MeshBars(area * more, width - 2 * v[2], diameters) is { } spread ? spread : Fit(1) is var x && ring ? Fit(Factor(x)) : x;
                    }
                    catch (ArgumentException) when (more > 1) { return null; } // a bitola não cabe na faixa
                }

                // No bloco, a barra também ancora da face de dentro da estaca à ponta: quando a mais leve não chega, mais barras ou mais finas.
                double Share(double phi) => _checked is { } last ? FoundationDesigner.TieShare(last.Record, last.Result, row.Position, phi) : 1;
                var bars = Choose(1, office.FootingBarDiameters)!;
                if (Share(bars.Diameter) * bars.Area < area * Factor(bars) * (1 - 1e-9))
                    bars = office.FootingBarDiameters.Where(phi => Share(phi) > 0).Select(phi => Choose(Math.Max(1 / Share(phi), 1 + 1e-9), [phi])).OfType<ChosenBars>()
                        .OrderBy(x => x.Layers > 2).ThenBy(x => x.Area).FirstOrDefault() ?? bars;
                row.Diameter = Num(bars.Diameter * 1000);
                row.Count = (bars.Count * rows).ToString(CultureInfo.InvariantCulture);
                row.Spacing = mesh ? Num(Math.Floor((width - 2 * v[2]) / (bars.Count - 1) * 1000)) : "";
            }
            catch (ArgumentException e)
            {
                Error = e.Message;
            }
        }

        SuggestBeam();
    }

    private static bool IsBeam(FootingBarRow row) => new FoundationBars(row.Position, 0, 0) is var bar && (LeverPositions.IsLever(bar) || CombinedPositions.IsCombined(bar));

    /// <summary>Barras da viga alavanca, ou de cima e estribos da associada, pela última verificação; seção que não atende fica sem elas.</summary>
    private void SuggestBeam()
    {
        if (!IsPair || _checked is not { } last || (IsEdge && last.Record.LeverBeam is null))
            return;
        var office = Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria);
        // A altura útil da associada conta com as malhas que acabaram de ser sugeridas.
        var bars = IsEdge ? FoundationDesigner.LeverBars(last.Record, last.Result, office.Aggregate, office.FootingBarDiameters)
            : FoundationDesigner.CombinedBars(last.Record with { Bars = [.. Bars.Where(r => !IsBeam(r)).Select(r => new FoundationBars(r.Position, (Parse(r.Diameter) ?? 10) / 1000, 1))] }, last.Result, office.Aggregate, office.FootingBarDiameters);
        if (bars.Count == 0)
        {
            Error = _l[IsEdge ? "foundations.lever.noBars" : "foundations.combined.noBars"];
            return;
        }

        var required = Bars.Where(IsBeam).ToDictionary(r => r.Position, r => r.Required);
        if (required.Remove(LeverPositions.TopShort, out var part) && part is not null)
            required[LeverPositions.Top] = required.GetValueOrDefault(LeverPositions.Top) + part;
        foreach (var row in Bars.Where(IsBeam).ToList())
            Bars.Remove(row);
        foreach (var b in bars)
            Bars.Add(new FootingBarRow(b.Position, Num(b.Diameter * 1000), b.Count.ToString(CultureInfo.InvariantCulture), b.Spacing is { } sp ? Num(sp * 1000) : "", b.Length is { } cut ? Num(cut * 100) : "") { Required = required.GetValueOrDefault(b.Position) });
        ShareTop();
    }

    // A As de cima é a soma das inteiras com as curtas: as curtas cobrem a parte delas e as inteiras, o resto.
    private void ShareTop()
    {
        if (Bars.FirstOrDefault(r => r.Position == LeverPositions.Top) is { Required: { } total } whole && Bars.FirstOrDefault(r => r.Position == LeverPositions.TopShort) is { Area: { } area } cut)
            (cut.Required, whole.Required) = (Math.Min(total, area), Math.Max(total - area, 0));
    }

    private static bool IsCapExtra(string position) => position is CapBars.TopA or CapBars.TopB or CapBars.Suspension or CapBars.Hoops;

    /// <summary>Barras de cima, por fila de estacas, e estribos de suspensão, por lado do bloco: a menor bitola com 10 cm ou mais entre eles.</summary>
    private void SuggestCapExtras(double cover, double diameter)
    {
        if (!IsPileCap || !int.TryParse(Piles.Trim(), out var count))
            return;
        // Uma estaca: os horizontais na altura toda, a cada 15 cm no máximo e com 10 cm ou mais quando a bitola dá.
        if (count == 1 && Bars.FirstOrDefault(r => r.Position == CapBars.Hoops) is { Required: > 0 } rings && Parse(H) is { } height)
        {
            var run = height - 2 * cover;
            var all = new[] { 0.0063, 0.008, 0.010, 0.0125, 0.016 }.Select(phi => (Diameter: phi, Count: Math.Max((int)Math.Ceiling(run / 0.15 - 1e-9) + 1,
                (int)Math.Ceiling(rings.Required!.Value / 1e4 / (Math.PI * phi * phi / 2) - 1e-9)))).ToList();
            var pick = all.FirstOrDefault(o => run / (o.Count - 1) >= 0.10 - 1e-9, all[^1]);
            (rings.Diameter, rings.Count, rings.Spacing) = (Num(pick.Diameter * 1000), pick.Count.ToString(CultureInfo.InvariantCulture), "");
        }

        if (count < 2 || Parse(Spacing) is not { } spacing)
            return;
        var piles = Ring(count, spacing);
        foreach (var row in Bars.Where(r => IsCapExtra(r.Position) && r.Required is > 0 && double.IsFinite(r.Required.Value)))
        {
            var area = row.Required!.Value / 1e4;
            (double Diameter, int Count) bars;
            if (row.Position == CapBars.Suspension)
            {
                var sides = count == 2 ? 1 : count;
                var options = new[] { 0.0063, 0.008, 0.010, 0.0125, 0.016 }.Select(phi => (Diameter: phi, Count: (int)Math.Ceiling(area / (sides * Math.PI * phi * phi / 2) - 1e-9))).ToList();
                bars = options.FirstOrDefault(o => (spacing - diameter) / o.Count >= 0.10 - 1e-9, options[^1]);
                bars.Count *= sides;
            }
            else
            {
                var lines = piles.Select(p => Math.Round(row.Position == CapBars.TopA ? p.Y : p.X, 3)).Distinct().Count();
                try
                {
                    var chosen = BarChoice.ForArea(area / lines, Math.Max(diameter, 0.2), cover, stirrup: 0, Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria).Aggregate);
                    bars = (chosen.Diameter, chosen.Count * lines);
                }
                catch (ArgumentException e)
                {
                    Error = e.Message;
                    continue;
                }
            }

            (row.Diameter, row.Count, row.Spacing) = (Num(bars.Diameter * 1000), bars.Count.ToString(CultureInfo.InvariantCulture), "");
        }
    }

    private bool FourPiles => IsPileCap && Piles.Trim() == "4";

    /// <summary>Três estacas, ou cinco e mais em polígono: os tirantes seguem os lados, na posição "lado".</summary>
    private bool TiesOutOfGrid => IsPileCap && int.TryParse(Piles.Trim(), out var n) && (n == 3 || n > 4);

    /// <summary>As necessária por posição, a maior dos símbolos As das trilhas (cm²): "a", "b", "tirante" e as de <see cref="CapBars"/>.</summary>
    private void ShowRequired(MemberCheckResult result)
    {
        var required = new Dictionary<string, double>();
        foreach (var sym in result.Checks.SelectMany(c => c.Trail.All()).SelectMany(t => t.Symbols))
        {
            var position = sym.Name switch { "As,a" or "As,x" => "a", "As,b" or "As,y" => "b", "As" => "tirante",
                "As,sup,a" => CapBars.TopA, "As,sup,b" => CapBars.TopB, "As,susp" => CapBars.Suspension, "As,estribos" => CapBars.Hoops, _ => null };
            if (position is not null && double.IsFinite(sym.Value) && (!IsCapExtra(position) || ((IsPileCap || Topped(position)) && sym.Value > 1e-6)))
                required[position] = Math.Max(required.GetValueOrDefault(position), sym.Value);
        }

        // Sapata com o pilar tracionado: só onde o concreto simples não basta ou a posição já está na lista.
        bool Topped(string position) => result.Notes.Any(n => n.Id is "TIRANTE_DE_CIMA" or "SAPATA_FACE_SUPERIOR" && n.Message.Contains($"\"{position}\"", StringComparison.Ordinal)) || Bars.Any(b => b.Position == position);

        if (result.Checks.FirstOrDefault(c => c.Id == "VIGA_ALAVANCA_SECAO") is { } lever)
        {
            foreach (var (position, name) in new[] { (LeverPositions.Top, "As,viga"), (LeverPositions.Bottom, "As,inf"), (LeverPositions.Skin, "As,pele"),
                (LeverPositions.EdgeStirrups, "Asw/s,sapata"), (LeverPositions.SpanStirrups, "Asw/s,vão") })
                if (lever.Trail.Symbols.First(x => x.Name == name).Value is > 0 and var area && double.IsFinite(area))
                    required[position] = area;
        }

        if (result.Checks.FirstOrDefault(c => c.Id == "VIGA_ASSOCIADA") is { } combined)
            foreach (var (position, name) in new[] { (CombinedPositions.Top, "As,sup"), (CombinedPositions.Stirrups, "Asw/s") })
                if (combined.Trail.Symbols.First(x => x.Name == name).Value is > 0 and var area && double.IsFinite(area))
                    required[position] = area;

        // Quatro estacas: a As é de cada lado do quadrado, com duas filas em a e duas em b (como a "Malha gravada" confere).
        if (FourPiles && required.Remove("tirante", out var tie))
        {
            required[Bars.Any(b => b.Position == "tirante") ? "tirante" : "a"] = 2 * tie;
            required["b"] = 2 * tie;
        }

        // A barra gravada como "tirante" é a da direção a.
        if (IsPileCap && Bars.Any(b => b.Position == "tirante") && Bars.All(b => b.Position != "a") && required.Remove("a", out var alongA))
            required["tirante"] = alongA;

        // Em polígono: a As é de cada lado, e a quantidade gravada, a do bloco todo.
        if (TiesOutOfGrid && required.Remove("tirante", out var side))
            required[CapBars.Sides] = int.Parse(Piles, CultureInfo.InvariantCulture) * side;

        foreach (var row in Bars)
            row.Required = required.TryGetValue(row.Position, out var r) ? r : null;
        foreach (var (position, r) in required.Where(x => Bars.All(b => b.Position != x.Key)))
            Bars.Add(new FootingBarRow(position, "", "", "") { Required = r });
        ShareTop();
    }

    internal static double? ParseNumber(string s) => Parse(s);

    /// <summary>Fundações gravadas no documento.</summary>
    public ObservableCollection<Choice<Foundation>> Saved { get; } = [];

    [ObservableProperty]
    private Choice<Foundation>? _selectedSaved;

    // A fundação que os campos já mostram, para gravar e reler o documento não apagarem o que está digitado.
    private Foundation? _own;
    private bool _rebuilding;
    private int? _selectedNode;

    // De onde vieram as reações da aba Cargas; nulo quando as linhas são só digitadas.
    private (string Node, WeakReference<ResultSet> Results)? _loadsFrom;

    partial void OnSelectedSavedChanged(Choice<Foundation>? value)
    {
        if (value is not null && !_rebuilding && !Equals(value.Value, _own))
            Show(value.Value);
    }

    /// <summary>As reações são de um nó só: em outro nó elas não valem, nem a verificação feita com elas.</summary>
    partial void OnNodeChanged(string value)
    {
        ClearChecks();
        // O segundo pilar era do nó anterior: ficava, e a divisa seguinte saía com a alavanca na diagonal (casa pela tela, 02/01/2027).
        Node2 = "";
        if (IsPair && int.TryParse(value.Trim(), out var node) && _document.Supports.ContainsKey(node))
            StartPair(node);
        if (_loadsFrom is { } from && from.Node != value.Trim())
        {
            Loads.Clear();
            _loadsFrom = null;
        }
    }

    partial void OnKindChanged(Choice<FoundationKind> value)
    {
        ClearChecks();
        Bars.Clear(); // as posições mudam com o tipo (a e b na sapata, tirante no bloco)
        MarkCard();
    }

    // A última fundação verificada, de onde "Sugerir" tira as barras da viga alavanca.
    private (Foundation Record, MemberCheckResult Result, StructuralModel Model, Func<int, IReadOnlyList<FoundationLoad>> Loads)? _checked;

    private void ClearChecks()
    {
        _checked = null;
        Summary = "";
        Governing = "";
        Checks.Clear();
        Notes.Clear();
        Detail = null;
    }

    /// <summary>
    /// Relê o documento: a lista das gravadas, e um só nó com apoio selecionado vira o nó da fundação (abrindo a
    /// fundação gravada que tem pilar nele).
    /// </summary>
    public void Refresh(ModelDocument d, SelectionSet selection)
    {
        _document = d;
        PileGroups.Refresh(d, selection);
        Strips.Refresh(d, selection);
        RefreshStructure();
        var saved = d.Foundations.OrderBy(f => f.Id).ToList();
        if (!saved.SequenceEqual(Saved.Select(s => s.Value)))
        {
            // Esvaziar a lista tira a escolha da caixa; os campos só mudam se a fundação escolhida mudou de fato.
            var keep = SelectedSaved?.Value;
            _rebuilding = true;
            Saved.Clear();
            foreach (var f in saved)
                Saved.Add(new(_l.Format("foundations.saved.item", f.Id, KindName(f.Kind), string.Join(", ", f.Columns.Select(c => c.Node))), f));
            SelectedSaved = Saved.FirstOrDefault(s => s.Value.Id == keep?.Id);
            _rebuilding = false;
            if (SelectedSaved is { } now && !Equals(now.Value, keep) && !Equals(now.Value, _own))
                Show(now.Value);
        }

        // Só uma seleção nova leva a janela a outro nó: editar o modelo não troca o que está na tela.
        int? node = selection.Nodes.Count == 1 && d.Supports.ContainsKey(selection.Nodes.First()) ? selection.Nodes.First() : null;
        var moved = node != _selectedNode;
        _selectedNode = node;
        if (node is not { } n || !moved)
            return;
        if (Saved.FirstOrDefault(s => s.Value.Columns.Any(c => c.Node == n)) is { } there)
        {
            SelectedSaved = there;
            return;
        }

        SelectedSaved = null;
        var text = n.ToString(CultureInfo.InvariantCulture);
        if (Node != text)
        {
            Bars.Clear();
            // O pilar que chega ao nó dá ap e bp; sem barra com contorno, ficam os dos campos.
            if (ColumnAt(n) is { } sides)
                (Ap, Bp) = (Num(sides.Ap), Num(sides.Bp));
        }

        Node = text;
        AutoLoads();
    }

    private string KindName(FoundationKind k) => Kinds.First(c => c.Value == k).Label;

    /// <summary>Põe a fundação gravada nos campos da janela.</summary>
    private void Show(Foundation f)
    {
        Kind = Kinds.First(c => c.Value == f.Kind);
        f = AlongPair(f);
        var first = f.Columns[0];
        Node = first.Node.ToString(CultureInfo.InvariantCulture);
        A = Num(f.A);
        B = Num(f.B);
        H = Num(f.H);
        Ap = Num(first.Ap);
        Bp = Num(first.Bp);
        Cover = Num(f.Cover);
        Fck = Num(f.Fck / 1000);
        if (f.SoilPressure is { } soil)
            Soil = Num(soil);
        FillHeight = f.FillHeight is { } fh ? Num(fh) : "";
        FillUnitWeight = f.FillUnitWeight is { } fw ? Num(fw) : "";
        SoilFriction = f.SoilFriction is { } mu ? Num(mu) : "";
        EdgeHeight = f.EdgeHeight is { } h0 ? Num(h0) : "";
        TopMargin = f.TopMargin is { } tm ? Num(tm) : "";
        ShowSocket(f.Socket);
        (OffsetX, OffsetY) = f.Kind == FoundationKind.Footing && Reacao.Core.Preprocessing.AnalysisModel.IsOffCenter(f) ? (Num(f.OffsetX), Num(f.OffsetY)) : ("", "");
        if (f.Piles is { Count: > 0 } piles)
        {
            Piles = piles.Count.ToString(CultureInfo.InvariantCulture);
            if (piles.Count > 1)
                Spacing = Num(Math.Sqrt(Math.Pow(piles[1].X - piles[0].X, 2) + Math.Pow(piles[1].Y - piles[0].Y, 2)));
            PileDiameter = Num(f.PileDiameter ?? 0);
            PileCapacity = Num(f.PileCapacity ?? 0);
            ShowPile(f.Pile);
        }

        Bars.Clear();
        foreach (var b in f.Bars ?? [])
            Bars.Add(new FootingBarRow(b.Position, Num(b.Diameter * 1000), b.Count.ToString(CultureInfo.InvariantCulture), b.Spacing is { } sp ? Num(sp * 1000) : "", b.Length is { } cut ? Num(cut * 100) : ""));

        var other = f.Kind == FoundationKind.CombinedFooting ? f.Columns[1].Node : f.LeverNode;
        Node2 = other?.ToString(CultureInfo.InvariantCulture) ?? "";
        if (other is { } o && _document.Nodes.TryGetValue(first.Node, out var n1) && _document.Nodes.TryGetValue(o, out var n2))
            Span = Num(Math.Sqrt(Math.Pow(n2.X - n1.X, 2) + Math.Pow(n2.Y - n1.Y, 2)));
        if (f.Kind == FoundationKind.EdgeFooting)
            (LeverBw, LeverH) = f.LeverBeam is { } beam ? (Num(beam.Width), Num(beam.Height)) : ("", "");
        if (f.Kind == FoundationKind.EdgeFooting)
            Gap = Num(Math.Max(0, f.A / 2 - Math.Sqrt(f.OffsetX * f.OffsetX + f.OffsetY * f.OffsetY) - FoundationDesigner.OuterReach(f, Reacao.Editor.Results.FoundationChecks.Shaped(first, _document.Members.Values, f.Rotation))));
        AutoLoads();
        // Com as reações do cálculo na tabela, a fundação aberta já aparece verificada e desenhada.
        if (_loadsFrom is not null)
            Verify(resize: false);
    }

    // Divisa e associada: a janela põe o eixo a na linha dos dois pilares (Build). A gravada com eles ao longo de b troca os lados
    // e as malhas, para não girar ao gravar.
    private Foundation AlongPair(Foundation f)
    {
        if ((f.Kind == FoundationKind.CombinedFooting ? f.Columns.ElementAtOrDefault(1)?.Node : f.Kind == FoundationKind.EdgeFooting ? f.LeverNode : null) is not { } other
            || !_document.Nodes.TryGetValue(f.Columns[0].Node, out var n1) || !_document.Nodes.TryGetValue(other, out var n2))
            return f;
        var (dx, dy, cos, sin) = (n2.X - n1.X, n2.Y - n1.Y, Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        if (Math.Abs(dx * cos + dy * sin) >= Math.Abs(dy * cos - dx * sin))
            return f;
        return f with
        {
            A = f.B, B = f.A, Rotation = Math.Atan2(dy, dx), Columns = [.. f.Columns.Select(c => c with { Ap = c.Bp, Bp = c.Ap })],
            Bars = f.Bars is null ? null : [.. f.Bars.Select(b => b.Position.Trim().ToLowerInvariant() switch { "a" => b with { Position = "b" }, "b" => b with { Position = "a" }, _ => b })],
        };
    }

    /// <summary>
    /// Com cálculo feito e sem esforços na tela, o nó escolhido já traz as reações (antes era preciso apertar "Do modelo"
    /// a cada sapata, e Verificar pedia as reações).
    /// </summary>
    private void AutoLoads()
    {
        if (Loads.Count == 0 && _results().Model is { } m && int.TryParse(Node.Trim(), out var node) && m.Supports.Any(x => x.Node.Id == node))
            FromModel();
    }

    /// <summary>Grava a fundação dos campos no documento (troca a escolhida, ou cria uma nova), com desfazer.</summary>
    [RelayCommand]
    private void Save()
    {
        Error = "";
        if (_run is null)
            return;
        if (Build() is not { } f)
            return;
        if (ReadBars() is not { } bars)
            return;
        f = f with { Bars = bars.Count > 0 ? bars : null };
        _own = f;
        try
        {
            _run(FoundationEdits.Set(f));
            SelectedSaved = Saved.FirstOrDefault(s => s.Value.Id == f.Id);
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
        }
        finally
        {
            _own = null;
        }
    }

    /// <summary>As barras preenchidas da aba Detalhamento; nulo com o erro na tela.</summary>
    private List<FoundationBars>? ReadBars()
    {
        var bars = new List<FoundationBars>();
        foreach (var row in Bars.Where(r => !string.IsNullOrWhiteSpace(r.Diameter) || !string.IsNullOrWhiteSpace(r.Count)))
        {
            if (!(Parse(row.Diameter) is > 0 and var d && int.TryParse(row.Count.Trim(), out var n) && n > 0
                && (string.IsNullOrWhiteSpace(row.Spacing) || Parse(row.Spacing) > 0)))
            {
                Error = _l.Format("foundations.error.bars", row.Position);
                return null;
            }

            bars.Add(new FoundationBars(row.Position, d / 1000, n, Parse(row.Spacing) is { } sp ? sp / 1000 : null) { Length = Parse(row.Length) is { } cut ? cut / 100 : null });
        }

        return bars;
    }

    [RelayCommand]
    private void DeleteSaved()
    {
        if (_run is not null && SelectedSaved is { } s)
        {
            _run(FoundationEdits.Remove([s.Value.Id]));
            SelectedSaved = null;
        }
    }

    /// <summary>A fundação dos campos, no número da escolhida ou no próximo livre; nula com o erro na tela.</summary>
    /// <param name="requireSupport">Gravar pede um nó com apoio no documento; verificar aceita nó digitado ou vazio (0).</param>
    private Foundation? Build(bool requireSupport = true)
    {
        var node = 0;
        if (requireSupport || !string.IsNullOrWhiteSpace(Node) || IsPair)
        {
            if (!int.TryParse(Node.Trim(), out node) || (requireSupport && !_document.Supports.ContainsKey(node)))
                node = -1;
        }

        if (node < 0)
        {
            Error = _l["foundations.error.node"];
            return null;
        }

        if (Read(A, B, H, Ap, Bp, Cover, Fck, Soil) is not { } v)
        {
            Error = _l["foundations.error.number"];
            return null;
        }

        var id = SelectedSaved?.Value.Id ?? FoundationEdits.NextId(_document);
        var column = new FoundationColumn(node, v[3], v[4]);
        double? Optional(string s, out bool bad)
        {
            bad = s.Trim().Length > 0 && Parse(s) is null;
            return bad ? null : Parse(s);
        }

        var (fill, fillWeight, mu) = (Optional(FillHeight, out var b1), Optional(FillUnitWeight, out var b2), Optional(SoilFriction, out var b3));
        if (b1 || b2 || b3 || fill is < 0 || fillWeight is <= 0 || (UsesSoil && mu is not null and not (> 0 and <= 1)))
        {
            Error = _l["foundations.error.number"];
            return null;
        }

        var f = new Foundation(id, Kind.Value, [column], v[0], v[1], v[2], v[5], v[6] * 1000)
        {
            FillHeight = fill, FillUnitWeight = fill is > 0 ? fillWeight : null, SoilFriction = UsesSoil ? mu : null,
        };
        if (ReadSocket(out var badSocket) is var socket && !badSocket)
            f = f with { Socket = socket };
        else
        {
            Error = _l["foundations.error.number"];
            return null;
        }

        if (socket is not null && f with { SoilPressure = 100, Kind = FoundationKind.Footing } is var fits && fits.Validate() is { Count: > 0 } problems && (fits with { Socket = null }).Validate().Count < problems.Count)
        {
            Error = problems[^1];
            return null;
        }

        if (IsPileCap)
        {
            if (!(int.TryParse(Piles.Trim(), out var count) && count >= 1 && Read(Spacing, PileDiameter, PileCapacity) is { } p))
            {
                Error = _l["foundations.error.number"];
                return null;
            }

            if (ReadPile(out var pile) is { } wrong)
            {
                Error = wrong;
                return null;
            }

            return f with { Piles = Ring(count, p[0]), PileDiameter = p[1], PileCapacity = p[2], Pile = pile };
        }

        f = f with { SoilPressure = v[7] };
        if (!IsPair)
        {
            if (!IsFooting)
                return f;
            var (ex, ey) = (Optional(OffsetX, out var b6), Optional(OffsetY, out var b7));
            if (b6 || b7)
            {
                Error = _l["foundations.error.number"];
                return null;
            }

            f = f with { OffsetX = ex ?? 0, OffsetY = ey ?? 0 };
            var (h0, margin) = (Optional(EdgeHeight, out var b4), Optional(TopMargin, out var b5));
            if (b4 || b5 || (margin is not null && h0 is null))
            {
                Error = _l["foundations.error.sloped"];
                return null;
            }

            var sloped = f with { EdgeHeight = h0, TopMargin = margin };
            if (h0 is not null && sloped.Validate().Count > f.Validate().Count)
            {
                Error = _l["foundations.error.sloped"];
                return null;
            }

            return sloped;
        }

        // Divisa e associada: o eixo a vai do pilar 1 ao 2 em planta; o centro sai do pilar 1 ao longo dele.
        if (!(int.TryParse(Node2.Trim(), out var node2) && node2 != node && _document.Supports.ContainsKey(node2)
            && _document.Nodes.TryGetValue(node, out var n1) && _document.Nodes.TryGetValue(node2, out var n2)))
        {
            Error = _l["foundations.error.node2"];
            return null;
        }

        var dx = n2.X - n1.X;
        var dy = n2.Y - n1.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 0 || Parse(Gap) is not { } gap)
        {
            Error = _l["foundations.error.node2"];
            return null;
        }

        var (ux, uy) = (dx / length, dy / length);
        f = f with { Rotation = Math.Atan2(dy, dx) };
        if (IsEdge)
        {
            // O eixo a vai para o pilar interno: a face do lado da divisa é a de trás.
            var e = v[0] / 2 - gap + Reacao.Editor.Results.FoundationChecks.Shaped(column, _document.Members.Values, f.Rotation).Ends(true).From;
            var (bw, hv) = (Optional(LeverBw, out var b8), Optional(LeverH, out var b9));
            if (b8 || b9 || (bw is null) != (hv is null) || bw is <= 0 || hv <= v[5])
            {
                Error = _l["foundations.lever.error"];
                return null;
            }

            return f with { LeverNode = node2, OffsetX = e * ux, OffsetY = e * uy, LeverBeam = bw is { } w && hv is { } d ? new LeverSection(w, d) : null };
        }

        // Associada com o centro na resultante: a posição sai do pré-dimensionamento quando há linha de serviço.
        var service = Loads.Where(l => !l.Ultimate).Select(l => Parse(l.N)).OfType<double>().DefaultIfEmpty(0).Max();
        var center = Parse(N2) is { } nb && service + nb > 0 ? nb * length / (service + nb) : length / 2;
        return f with { Columns = [column, new FoundationColumn(node2, v[3], v[4])], OffsetX = center * ux, OffsetY = center * uy };
    }

    private string Num(double v) => v.ToString("0.###", _l.Culture);

    /// <summary>As reações do nó em cada combinação do último resultado, no lugar das linhas de antes.</summary>
    [RelayCommand]
    private void FromModel()
    {
        Error = "";
        var set = _results();
        if (set.Model is null)
        {
            Error = _l["foundations.error.noResults"];
            return;
        }

        if (!int.TryParse(Node.Trim(), out var node) || set.Model.Supports.All(s => s.Node.Id != node))
        {
            Error = _l["foundations.error.node"];
            return;
        }

        var forces = new ResultDesignForces(set);
        if (forces.Combinations.Count == 0)
        {
            Error = _l["foundations.error.noCombinations"];
            return;
        }

        Loads.Clear();
        ClearChecks();
        _loadsFrom = (Node.Trim(), new(set));
        foreach (var c in forces.Combinations)
        {
            if (set.States.FirstOrDefault(s => s.Name == c.Name)?.State is not { } state)
                continue;
            var r = Reacao.Editor.Results.FoundationChecks.Reaction(set, state, c.Name, node);
            // O pilar age na fundação com o oposto da reação: N = Fz (compressão), Ha = −Fx, Hb = −Fy, Ma = −My
            // (plano de a, x) e Mb = Mx (plano de b, y), para que Ma + Ha·h e Mb + Hb·h sejam os momentos na base.
            Loads.Add(new FootingLoadRow(c.Name, Text(r.Fz), Text(-r.My), Text(r.Mx), c.Ultimate, Text(-r.Fx), Text(-r.Fy)));
        }

        // Associada: o segundo pilar entra pela maior reação de serviço do nó 2.
        if (IsCombined && int.TryParse(Node2.Trim(), out var node2) && set.Model.Supports.Any(s => s.Node.Id == node2))
        {
            var service = forces.Combinations.Where(c => !c.Ultimate)
                .Select(c => set.States.FirstOrDefault(s => s.Name == c.Name)?.State).OfType<IResultState>()
                .Select(s => s.Reaction(node2).Fz).DefaultIfEmpty().Max();
            N2 = Text(service);
        }
    }

    [RelayCommand]
    private void AddLoad() => Loads.Add(new FootingLoadRow(_l.Format("foundations.load.typed", Loads.Count + 1), "0", "0", "0", false));

    [RelayCommand]
    private void RemoveLoad(FootingLoadRow? row)
    {
        if (row is not null)
            Loads.Remove(row);
    }

    /// <summary>Verifica a fundação com todas as linhas de esforços.</summary>
    [RelayCommand]
    private void Check() => Verify(resize: true);

    /// <param name="resize">
    /// Divisa e associada: a largura b sobe à do pré-dimensionamento quando está menor. Falso ao abrir uma gravada, que é
    /// verificada com a largura que tem.
    /// </param>
    /// <param name="draw">Falso nas tentativas de medida da troca de tipo: o desenho pede o cálculo das esperas do pilar.</param>
    private void Verify(bool resize, bool draw = true)
    {
        Error = "";
        ClearChecks();
        AutoLoads(); // sem esforços na tabela e com o nó de um apoio calculado, Verificar já traz as reações
        if (Loads.Count == 0)
        {
            Error = _l["foundations.error.noLoads"];
            return;
        }

        var loads = new List<FoundationLoad>();
        foreach (var row in Loads)
        {
            if (!(Parse(row.N) is { } n && Parse(row.Ma) is { } ma && Parse(row.Mb) is { } mb && Parse(row.Ha) is { } ha && Parse(row.Hb) is { } hb))
            {
                Error = _l.Format("foundations.error.load", row.Name);
                return;
            }

            loads.Add(new FoundationLoad(row.Name, row.Ultimate, n, ma, mb, ha, hb)
            {
                // Acréscimo do solo com vento principal (NBR 6122:2019, 6.3.2) pela combinação de mesmo nome do último cálculo.
                SoilFactor = row.Ultimate || _results().Model is not { } calc ? 1
                    : Reacao.Editor.Results.FoundationChecks.SoilFactor(calc, row.Name, Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria).WindSoilIncrease),
                QuasiPermanent = !row.Ultimate && _results().Model is { } solved && Reacao.Editor.Results.FoundationChecks.IsQuasiPermanent(solved, row.Name),
            });
        }

        if (_loadsFrom is { } from && !(from.Results.TryGetTarget(out var used) && ReferenceEquals(used, _results())))
            Notes.Add(_l["foundations.note.oldResults"]);

        // Divisa e associada: o pré-dimensionamento vem antes e já preenche a largura b que vai ao registro.
        if (IsPair && !CheckPair(loads, resize))
            return;
        if (IsPair && string.IsNullOrWhiteSpace(Node2))
        {
            // Sem o nó do outro pilar não há eixo em planta: fica só o pré-dimensionamento.
            SelectedCheck = Checks.FirstOrDefault();
            Summary = _l["foundations.pair.done"] + (IsEdge ? _leverHint : "");
            return;
        }

        // A fundação dos campos, como seria gravada, verificada por FoundationDesigner.Check (os quatro tipos).
        if (Build(requireSupport: false) is not { } record || ReadBars() is not { } bars)
            return;
        record = record with { Bars = bars.Count > 0 ? bars : null };
        if (ModelWith(record) is not { } model)
            return;
        var (cos, sin) = (Math.Cos(record.Rotation), Math.Sin(record.Rotation));
        // Esforços dos eixos X e Y do modelo para os eixos a e b da fundação.
        FoundationLoad ToAxes(FoundationLoad l) => l with
        {
            Ma = l.Ma * cos + l.Mb * sin, Mb = -l.Ma * sin + l.Mb * cos, Ha = l.Ha * cos + l.Hb * sin, Hb = -l.Ha * sin + l.Hb * cos,
        };
        // Sapata isolada fora do centro do pilar: a tabela tem os momentos no nó do apoio, e a verificação, os do centro dela.
        var support = record.Columns[0].Node;
        FoundationLoad Centered(FoundationLoad l) => Reacao.Editor.Results.FoundationChecks.AtCenter(record, support,
            _document.Nodes.TryGetValue(support, out var at) ? (at.X, at.Y) : (0, 0), _loadsFrom is null ? null : _results().Model, l.N, l.Ma, l.Mb) is var (ma, mb) ? l with { Ma = ma, Mb = mb } : l;
        // O pórtico da viga alavanca sai da mesma análise que trouxe a tabela, não da mais recente.
        var tableResults = _loadsFrom is { } source && source.Results.TryGetTarget(out var loaded) ? loaded : _results();
        // Com a tabela trazida do cálculo, a parcela da viga alavanca já está nos esforços.
        FoundationLoad Levered(FoundationLoad l) => _loadsFrom?.Node == support.ToString(CultureInfo.InvariantCulture) ? l with { LeverFrame = Reacao.Editor.Results.FoundationChecks.LeverFrame(tableResults, record, l.Combination) } : l;
        var first = Reacao.Editor.Results.FoundationChecks.WithLevers(model, record, support, [.. loads.Select(Centered).Select(ToAxes).Select(Levered)], SecondColumnLoads, tableResults);
        // Associada: o segundo pilar entra com N, momentos e cortantes de cada combinação do cálculo (antes só com N2 de
        // serviço, o que tirava os momentos dele do solo, contra a segurança). Sem resultado do nó 2, fica o N2 digitado, com nota.
        var fromModel = IsCombined ? SecondColumnLoads(record.Columns[1].Node) : [];
        var second = fromModel.Count > 0
            ? [.. Reacao.Editor.Results.FoundationChecks.WithLevers(model, record, record.Columns[1].Node, [.. fromModel.Select(ToAxes)], SecondColumnLoads, tableResults)]
            : loads.Where(l => !l.Ultimate).Select(l => new FoundationLoad(l.Combination, false, Parse(N2) ?? 0)).ToList();
        if (IsCombined && fromModel.Count == 0)
            Notes.Add(_l["foundations.note.secondOnlyN"]);
        var loadsAt = (int n) => (IReadOnlyList<FoundationLoad>)(n == record.Columns[0].Node ? first : second);
        var result = Reacao.Editor.Results.FoundationChecks.Check(model, record, loadsAt);
        if (_results() is { Model: not null } computed)
            result = Reacao.Editor.Results.FoundationChecks.WithStarters(model, record, result, new ResultDesignForces(computed));

        _checked = (record, result, model, loadsAt);
        ShowRequired(result);
        foreach (var c in result.Checks)
            Checks.Add(new FootingCheckRow(c.Title, c.Combination, double.IsFinite(c.Utilization) ? c.Utilization.ToString("0.00", _l.Culture) : "∞", c.Ok, c.Trail.ToText()));
        foreach (var n in result.Notes)
            // O texto do núcleo diz "informe a altura"; a janela diz em qual campo.
            Notes.Add(n.Id == "ATERRO_NAO_INFORMADO" ? _l["foundations.note.fill"] : n.Message);
        // A linha do cobrimento (Tabela 7.2) diz só que falta: a nota diz quanto pôr no campo.
        if (result.Checks.Any(c => c.Id == "COBRIMENTO" && !c.Ok))
        {
            var cc = Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria);
            var need = Nbr6118.NominalCover(ConcreteKind.Reinforced, CoverElement.SoilContact, cc.Exposure, cc.RigorousControl);
            Notes.Add(_l.Format("foundations.cover.fix", (int)cc.Exposure + 1, Num(need)));
        }
        SelectedCheck = Checks.FirstOrDefault(c => !c.Ok) ?? Checks.FirstOrDefault();
        ShowPileCapacity(record);
        var errors = result.Notes.Count(n => n.Kind == CriteriaIssueKind.Error);
        var fails = Checks.Count(c => !c.Ok);
        Summary = (errors + fails == 0 ? _l[IsPair ? "foundations.pair.done" : "foundations.ok"] : _l.Format("foundations.fail", errors + fails)) + (IsEdge ? _leverHint : "");
        ShowGoverning(result);
        if (draw)
            Detail = DetailOf(model, record);
    }

    /// <summary>
    /// Esforços do pilar 2 da associada, ou do pilar de divisa que se apoia nesta fundação, em cada combinação do último cálculo, na mesma convenção da aba Cargas (eixos do
    /// modelo); vazio sem resultado ou sem apoio no nó.
    /// </summary>
    private List<FoundationLoad> SecondColumnLoads(int node)
    {
        var set = _results();
        if (set.Model is null || set.Model.Supports.All(x => x.Node.Id != node))
            return [];
        var list = new List<FoundationLoad>();
        foreach (var c in new ResultDesignForces(set).Combinations)
        {
            if (set.States.FirstOrDefault(x => x.Name == c.Name)?.State is not { } state)
                continue;
            var r = Reacao.Editor.Results.FoundationChecks.Reaction(set, state, c.Name, node);
            list.Add(new FoundationLoad(c.Name, c.Ultimate, r.Fz, -r.My, r.Mx, -r.Fx, -r.Fy));
        }

        return list;
    }

    /// <summary>
    /// Divisa ou associada (22.6, pelo equilíbrio de AssociatedFootings): pré-dimensionamento com a maior carga de serviço
    /// do pilar 1 (linhas não marcadas como Última); a armadura da sapata e da viga sai das funções de sapata e de viga.
    /// </summary>
    private bool CheckPair(List<FoundationLoad> loads, bool resize)
    {
        var governing = loads.Where(l => !l.Ultimate).OrderByDescending(l => l.N).FirstOrDefault();
        if (governing is null)
        {
            Error = _l["foundations.error.noService"];
            return false;
        }

        if (Read(Span, A, Ap, Gap, Soil, N2) is not { } v)
        {
            Error = _l["foundations.error.number"];
            return false;
        }

        var c = governing.Combination;
        string F(double x, string unit) => x.ToString("0.00", _l.Culture) + " " + unit;
        void Row(string key, double x, string unit, string trail) => Checks.Add(new FootingCheckRow(_l[key], c, F(x, unit), true, trail));
        try
        {
            if (IsEdge)
            {
                var r = AssociatedFootings.Edge(governing.N, v[0], v[1], v[2], v[3], v[4]);
                var trail = _l.Format("foundations.edge.trail", F(v[1], "m"), F(v[3], "m"), F(v[2], "m"), F(r.Eccentricity, "m"),
                    F(governing.N, "kN"), F(v[0], "m"), F(r.EdgeReaction, "kN"), F(v[4], "kPa"), F(r.Width, "m"), F(r.Relief, "kN"), F(r.BeamMoment, "kN·m"));
                Row("foundations.edge.width", r.Width, "m", trail);
                if (resize)
                    WidenTo(r.Width);
                Row("foundations.edge.eccentricity", r.Eccentricity, "m", trail);
                Row("foundations.edge.reaction", r.EdgeReaction, "kN", trail);
                Row("foundations.edge.relief", r.Relief, "kN", trail);
                Row("foundations.edge.moment", r.BeamMoment, "kN·m", trail);
            }
            else
            {
                var r = AssociatedFootings.Combined(governing.N, 0, v[5], v[0], v[1], v[4]);
                var trail = _l.Format("foundations.combined.trail", F(governing.N, "kN"), F(v[5], "kN"), F(v[0], "m"), F(v[1], "m"),
                    F(r.Start, "m"), F(r.LineLoad, "kN/m"), F(v[4], "kPa"), F(r.Width, "m"));
                Row("foundations.combined.start", r.Start, "m", trail);
                Row("foundations.combined.width", r.Width, "m", trail);
                if (resize)
                    WidenTo(r.Width);
                Row("foundations.combined.lineLoad", r.LineLoad, "kN/m", trail);
                Row("foundations.combined.positive", r.MaxPositive, "kN·m", trail);
                Row("foundations.combined.negative", r.MaxNegative, "kN·m", trail);
                Row("foundations.combined.shear", r.MaxShear, "kN", trail);
            }
        }
        catch (ArgumentException e)
        {
            Error = e.Message;
            return false;
        }

        return true;
    }

    /// <summary>b do campo vai à largura do pré-dimensionamento, arredondada a 5 cm; uma maior, que já cobre o peso, fica.</summary>
    private void WidenTo(double width)
    {
        if (!(Parse(B) >= width))
            B = Num(Math.Ceiling(width * 20) / 20);
    }

    private string Text(double v) => (Math.Round(v, 1) + 0.0).ToString("0.0", _l.Culture);

    private static double? Parse(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

    private static double[]? Read(params string[] texts)
    {
        var values = texts.Select(Parse).ToList();
        return values.Any(v => v is null) ? null : values.Select(v => v!.Value).ToArray();
    }
}
