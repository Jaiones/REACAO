using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Reacao.App.Localization;
using Reacao.Codes.Concrete;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Concrete.Foundations;
using Reacao.Codes.Design;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;
using Reacao.Editor.Results;

namespace Reacao.App.Modules.Fundacoes;

/// <summary>Um tipo de fundação na galeria de imagens; <see cref="Sample"/> é a fundação desenhada (pilares nos nós 1 e 2).</summary>
public sealed partial class FoundationCard(string label, FoundationKind kind, Foundation sample) : ObservableObject
{
    public string Label { get; } = label;

    public FoundationKind Kind { get; } = kind;

    public Foundation Sample { get; } = sample;

    /// <summary>Estacas do bloco; 0 nas sapatas.</summary>
    public int Piles => Sample.Piles?.Count ?? 0;

    /// <summary>É o tipo que está nos campos.</summary>
    [ObservableProperty] private bool _isSelected;
}

/// <summary>Armadura da fundação desenhada: as mesmas barras que vão para o Revit e para a lista de ferros do memorial.</summary>
/// <param name="Columns">Centro e lados de cada pilar nos eixos a e b, a partir do centro da fundação.</param>
/// <param name="Base">Centro da base, em coordenadas do modelo.</param>
/// <param name="Marks">Número da posição (N1, N2...) de cada marca das barras.</param>
public sealed record FoundationDetail(Foundation Foundation, IReadOnlyList<RebarPlacement> Bars, IReadOnlyList<(double A, double B, double Ap, double Bp)> Columns,
    Vector3 Base, double Pedestal, IReadOnlyDictionary<string, int> Marks, IReadOnlyList<string> Schedule)
{
    /// <summary>Viga alavanca da sapata de divisa; nula sem a seção gravada.</summary>
    public LeverDrawing? Lever { get; init; }

    /// <summary>Chamada de cada posição no desenho: número, quantidade, bitola, espaçamento e comprimento.</summary>
    public IReadOnlyDictionary<string, string> Labels { get; init; } = new Dictionary<string, string>();

    public string Label(string mark) => Labels.GetValueOrDefault(mark, $"N{Marks[mark]}");
}

/// <summary>Troca do tipo por imagens, resumo e detalhamento da fundação escolhida.</summary>
public sealed partial class FoundationsViewModel
{
    public IReadOnlyList<FoundationCard> Cards { get; }

    /// <summary>Verificação que governa e o aproveitamento dela.</summary>
    [ObservableProperty] private string _governing = "";

    /// <summary>Desenho do detalhamento, refeito a cada verificação; nulo sem verificação.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDetail))] private FoundationDetail? _detail;

    public bool HasDetail => Detail is not null;

    /// <summary>Nó, tipo e medidas dos campos, no alto da janela.</summary>
    public string Headline => string.IsNullOrWhiteSpace(Node) ? _l["foundations.headline.none"]
        : SelectedSaved is null && Checks.Count == 0 ? _l.Format("foundations.hover.none", Node.Trim())
        : _l.Format("foundations.headline", Node.Trim(), Kind.Label, $"{A} × {B} × {H} m");

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Node) or nameof(Kind) or nameof(A) or nameof(B) or nameof(H) or nameof(SelectedSaved) or nameof(Governing))
            OnPropertyChanged(nameof(Headline));
        if (e.PropertyName is nameof(Piles) or nameof(EdgeHeight))
            MarkCard();
    }

    private static List<FoundationCard> MakeCards(Localizer l)
    {
        static Foundation Of(FoundationKind kind, double a, double b, double h, params FoundationColumn[] columns) => new(1, kind, columns, a, b, h, 0.05, 25_000) { SoilPressure = 300 };
        var column = new FoundationColumn(1, 0.35, 0.35);
        Foundation Cap(int n)
        {
            var piles = Ring(n, 1.1);
            var (a, b) = CapSides(piles, 0.35);
            return Of(FoundationKind.PileCap, a, b, 0.6, column) with { SoilPressure = null, Piles = piles, PileDiameter = 0.35, PileCapacity = 600 };
        }

        return
        [
            new(l["foundations.card.footing"], FoundationKind.Footing, Of(FoundationKind.Footing, 1.8, 1.8, 0.5, column)),
            new(l["foundations.card.sloped"], FoundationKind.Footing, Of(FoundationKind.Footing, 1.8, 1.8, 0.6, column) with { EdgeHeight = 0.25, TopMargin = 0.05 }),
            new(l["foundations.card.edge"], FoundationKind.EdgeFooting, Of(FoundationKind.EdgeFooting, 1.2, 1.8, 0.5, column) with { LeverNode = 2, OffsetX = 0.425 }),
            new(l["foundations.card.combined"], FoundationKind.CombinedFooting, Of(FoundationKind.CombinedFooting, 3.6, 1.5, 0.5, column, new(2, 0.35, 0.35)) with { OffsetX = 1.2 }),
            new(l["foundations.card.cap2"], FoundationKind.PileCap, Cap(2)),
            new(l["foundations.card.cap3"], FoundationKind.PileCap, Cap(3)),
            new(l["foundations.card.cap4"], FoundationKind.PileCap, Cap(4)),
        ];
    }

    private void MarkCard()
    {
        var sloped = EdgeHeight.Trim().Length > 0;
        foreach (var c in Cards)
            c.IsSelected = c.Kind == Kind.Value && (c.Kind != FoundationKind.Footing || c.Sample.IsSloped == sloped)
                && (c.Kind != FoundationKind.PileCap || c.Piles.ToString(CultureInfo.InvariantCulture) == Piles.Trim());
    }

    /// <summary>Estacas em polígono regular com o espaçamento dado entre vizinhas; quatro ficam com os lados paralelos a a e b.</summary>
    private static List<FoundationPile> Ring(int count, double spacing)
    {
        var radius = count >= 2 ? spacing / (2 * Math.Sin(Math.PI / count)) : 0;
        var start = count == 4 ? Math.PI / 4 : 0;
        return [.. Enumerable.Range(0, count).Select(i => new FoundationPile(radius * Math.Cos(start + 2 * Math.PI * i / count), radius * Math.Sin(start + 2 * Math.PI * i / count)))];
    }

    /// <summary>Lados do bloco que cobrem as estacas com <paramref name="edge"/> da face delas à do bloco (prática, ou a das configurações do concreto), de 5 em 5 cm.</summary>
    private static (double A, double B) CapSides(IReadOnlyList<FoundationPile> piles, double diameter, double edge = 0.15) =>
        (Up(2 * piles.Max(p => Math.Abs(p.X)) + diameter + 2 * edge), Up(2 * piles.Max(p => Math.Abs(p.Y)) + diameter + 2 * edge));

    private static double Up(double v) => Math.Round(Math.Ceiling(Math.Round(v / 0.05, 6)) * 0.05, 2);

    /// <summary>Lados do pilar que chega ao nó (a barra mais em pé), nos eixos X e Y; nulo sem contorno da seção.</summary>
    private (double Ap, double Bp)? ColumnAt(int node) =>
        _document.Members.Values.Where(m => m.Start.Id == node || m.End.Id == node)
            .MaxBy(m => Math.Abs(m.End.Z - m.Start.Z) / Math.Max(m.Length, 1e-9)) is { } column ? PropertyEdits.ColumnSides(column) : null;

    /// <summary>
    /// Troca o tipo pela imagem: preenche as medidas de partida do tipo novo, sugere as barras e verifica. O modelo só muda
    /// com "Gravar".
    /// </summary>
    [RelayCommand]
    private void ChooseCard(FoundationCard? card)
    {
        if (card is null || card.IsSelected)
            return;
        Error = "";
        if (!int.TryParse(Node.Trim(), out var node) || !_document.Supports.ContainsKey(node))
        {
            Error = _l["foundations.card.pickNode"];
            return;
        }

        var before = Kind.Value;
        // As medidas de um bloco ou de uma sapata com dois pilares não servem de partida para a isolada: sai do cálculo.
        if (card.Kind == FoundationKind.Footing && before != FoundationKind.Footing)
            SizeFooting(node);
        Kind = Kinds.First(k => k.Value == card.Kind);
        if (card.Sample.IsSloped)
        {
            // h0 de partida: um terço da altura e pelo menos 20 cm (prática); com altura menor que isso, a sapata sobe.
            var h = Math.Max(Parse(H) ?? 0.4, 0.30);
            (H, EdgeHeight, TopMargin) = (Num(h), Num(Math.Max(Up(h / 3), 0.20)), Num(0.05));
        }
        else
            (EdgeHeight, TopMargin) = ("", "");
        if (card.Kind == FoundationKind.PileCap)
            StartCap(card.Piles);
        else if (IsPair && !StartPair(node))
            return;

        if (_results().Model is not null && (_loadsFrom is not null || Loads.Count == 0))
            FromModel();
        if (IsPair && Loads.Where(l => !l.Ultimate).Select(l => Parse(l.N)).Max() is { } n1)
        {
            StartLength(n1);
            B = "0"; // sai do pré-dimensionamento
        }

        // Viga alavanca de partida: largura do pilar mais 5 cm e a altura da sapata, como em "Otimizar as sapatas".
        if (IsEdge && Read(Bp, H) is { } sides)
            (LeverBw, LeverH) = (Num(Up(sides[0] + 0.05)), Num(Math.Max(sides[1], 0.40)));
        if (Loads.Count == 0)
            return; // sem cálculo nem esforços digitados: ficam só as medidas de partida
        Bars.Clear();
        Verify(resize: true, draw: false);
        if (Error.Length == 0)
        {
            // Divisa e associada: a mesma conta de "Otimizar as sapatas", que não conta com as medidas de partida.
            if (IsPair && _checked is { } start)
            {
                var forces = _results() is { Model: not null } set ? new ResultDesignForces(set) : null;
                var g = FoundationChecks.ResizePair(start.Model, start.Record, start.Loads, forces is null ? 0 : ConcreteMemberDesigner.StarterHeight(start.Model, start.Record, forces)).After;
                (A, B, H, Cover) = (Num(g.A), Num(g.B), Num(g.H), Num(g.Cover));
                if (g.LeverBeam is { } beam)
                    (LeverBw, LeverH) = (Num(beam.Width), Num(beam.Height));
            }
            else
                Grow(() => H, v => H = v, 12);
            Verify(resize: true, draw: false); // a As necessária das medidas que ficaram, não da última tentativa
            SuggestBars();
            Verify(resize: false);
        }

        if (IsCombined && _document.Foundations.FirstOrDefault(f => f.Id != SelectedSaved?.Value.Id && f.Columns.Any(c => c.Node.ToString(CultureInfo.InvariantCulture) == Node2)) is { } left)
            Notes.Insert(0, _l.Format("foundations.card.otherLeft", Node2, left.Id));

        Notes.Insert(0, _l["foundations.card.notSaved"]);
    }

    private void SizeFooting(int node)
    {
        var set = _results();
        if (set.Model is null || StartFootings([(SelectedSaved?.Value.Id ?? FoundationEdits.NextId(_document), node, ColumnAt(node) ?? (Parse(Ap) ?? 0.2, Parse(Bp) ?? 0.2))]) is not { } made)
            return;
        var f = Sized(made, set, sloped: false).Final[0];
        (A, B, H, Ap, Bp, Cover) = (Num(f.A), Num(f.B), Num(f.H), Num(f.Columns[0].Ap), Num(f.Columns[0].Bp), Num(f.Cover));
    }

    private void StartCap(int count)
    {
        Piles = count.ToString(CultureInfo.InvariantCulture);
        if (Read(Spacing, PileDiameter, Ap, Bp) is not { } v)
            return;
        var cap = Reacao.Editor.Results.FoundationChecks.Criteria(_document.DesignCriteria).PileCap;
        if (v[0] < cap.MinSpacing * v[1] - 1e-9)
            Spacing = Num(v[0] = Up(cap.MinSpacing * v[1]));
        var piles = Ring(count, v[0]);
        var (a, b) = CapSides(piles, v[1], cap.EdgeDistance);
        // Bloco rígido (NBR 6118:2023, 22.7.1): h ≥ (a − ap)/3 nas duas direções; 40 cm de partida nos pequenos.
        var h = Math.Max(0.40, Up(Math.Max(a - v[2], b - v[3]) / 3));
        // Com ângulo mínimo do projeto, a altura parte dele: a biela sai a um quarto do pilar do centro (Blévot).
        if (cap.MinAngle > 0 && count > 1)
        {
            var offset = count == 2 ? v[2] / 4 : Math.Min(v[2], v[3]) * Math.Sqrt(2) / 4;
            h = Math.Max(h, Up(Math.Tan(cap.MinAngle * Math.PI / 180) * (Math.Sqrt(piles[0].X * piles[0].X + piles[0].Y * piles[0].Y) - offset) + (Parse(Cover) ?? 0.05) + 0.01));
        }
        (A, B, H) = (Num(a), Num(b), Num(h));
    }

    /// <summary>Segundo pilar = o apoio mais perto em planta; falso, com o erro na tela, quando não há outro.</summary>
    private bool StartPair(int node)
    {
        var at = _document.Nodes[node];
        double Far(int n) => Math.Sqrt(Math.Pow(_document.Nodes[n].X - at.X, 2) + Math.Pow(_document.Nodes[n].Y - at.Y, 2));
        var others = _document.Supports.Keys.Where(n => Far(n) > 1e-3).ToList();
        if (others.Count == 0)
        {
            Error = _l["foundations.error.node2"];
            return false;
        }

        _leverHint = "";
        if (!int.TryParse(Node2.Trim(), out var other) || !others.Contains(other))
            other = IsEdge && LeverTarget(node, others) is { } inward ? inward : others.MinBy(Far);
        _aimingLever = true;
        (Node2, Span) = (other.ToString(CultureInfo.InvariantCulture), Num(Far(other)));
        _aimingLever = false;
        return true;
    }

    /// <summary>
    /// Pilar da viga alavanca da sapata de divisa: para dentro da planta, perpendicular à borda dos apoios em que o pilar está
    /// (pilar no x mínimo: divisa a −x, alavanca para +x). Casa lançada pela tela (02/01/2027): o mais perto ficava ao longo da
    /// divisa, e a sapata saía excêntrica na direção errada, ainda passando da divisa. No canto, o lado que outra sapata de
    /// divisa da mesma borda já usa, senão o mais perto dos dois; nulo fora da borda (fica o mais perto).
    /// </summary>
    private int? LeverTarget(int node, IReadOnlyList<int> others)
    {
        const double tol = 1e-3;
        var nodes = _document.Supports.Keys.Select(n => _document.Nodes[n]).ToList();
        var at = _document.Nodes[node];
        var (x0, x1, y0, y1) = (nodes.Min(n => n.X), nodes.Max(n => n.X), nodes.Min(n => n.Y), nodes.Max(n => n.Y));
        var inward = new List<(double Dx, double Dy)>();
        if (at.X < x0 + tol) inward.Add((1, 0));
        if (at.X > x1 - tol) inward.Add((-1, 0));
        if (at.Y < y0 + tol) inward.Add((0, 1));
        if (at.Y > y1 - tol) inward.Add((0, -1));
        // O alvo fica no eixo da direção: desvio lateral até um quarto da distância.
        int? Along((double Dx, double Dy) u) => others.Select(n => _document.Nodes[n])
            .Select(n => (n.Id, Ahead: (n.X - at.X) * u.Dx + (n.Y - at.Y) * u.Dy, Side: Math.Abs((n.X - at.X) * u.Dy - (n.Y - at.Y) * u.Dx)))
            .Where(c => c.Ahead > tol && c.Side <= 0.25 * c.Ahead).OrderBy(c => c.Ahead).Select(c => (int?)c.Id).FirstOrDefault();
        var found = inward.Select(u => (U: u, Node: Along(u))).Where(c => c.Node is not null).ToList();
        if (found.Count <= 1)
            return found.FirstOrDefault().Node;
        var chosen = Corner();
        var alternative = found.First(c => c.Node != chosen).Node!.Value;
        _leverHint = " " + _l.Format("foundations.edge.corner", chosen, alternative);
        return chosen;

        int Corner()
        {
        // Canto: a direção das sapatas de divisa já gravadas na mesma borda.
        foreach (var f in _document.Foundations.Where(f => f.Kind == FoundationKind.EdgeFooting && f.LeverNode is { } && f.Columns.Count > 0))
        {
            var (c, l) = (_document.Nodes[f.Columns[0].Node], _document.Nodes[f.LeverNode!.Value]);
            var (dx, dy) = (Math.Sign(Math.Round(l.X - c.X, 3)), Math.Sign(Math.Round(l.Y - c.Y, 3)));
            var sameEdge = (dx != 0 && Math.Abs(c.X - at.X) < tol) || (dy != 0 && Math.Abs(c.Y - at.Y) < tol);
            if (sameEdge && found.FirstOrDefault(x => x.U == (dx, dy)) is { Node: { } same })
                return same;
        }

        return found.MinBy(c => { var n = _document.Nodes[c.Node!.Value]; return Math.Abs(n.X - at.X) + Math.Abs(n.Y - at.Y); }).Node!.Value;
        }
    }

    // Aviso do canto (as duas faces podem ser a divisa): vai no resumo até o nó do segundo pilar mudar.
    private string _leverHint = "";

    partial void OnNode2Changed(string value)
    {
        if (!_aimingLever)
            _leverHint = "";
    }

    private bool _aimingLever;

    /// <summary>
    /// Comprimento de partida pela carga de serviço do pilar 1. Associada, com o centro na resultante: cobre os dois pilares
    /// com 10 cm de folga em cada ponta. Divisa: b ≈ 2·a para a área N/σ com 20% a mais (alavanca, peso e aterro).
    /// </summary>
    private void StartLength(double n1)
    {
        if (Read(Span, Ap, Soil) is not { } v || !(n1 > 0) || !(v[2] > 0))
            return;
        if (IsEdge)
            A = Num(Up(Math.Max(Math.Sqrt(1.2 * n1 / v[2] / 2), v[1] + 0.20)));
        else if (Parse(N2) is { } n2 && n1 + n2 > 0)
        {
            var center = n2 * v[0] / (n1 + n2);
            A = Num(Up(2 * (Math.Max(center, v[0] - center) + v[1] / 2 + 0.10)));
        }
    }

    /// <summary>Aumenta a medida de 5 em 5 cm, no máximo <paramref name="steps"/> vezes, e fica com a primeira em que menos verificações reprovam.</summary>
    private void Grow(Func<string> get, Action<string> set, int steps)
    {
        if (Parse(get()) is not { } start)
            return;
        var (best, fewest) = (start, int.MaxValue);
        for (var i = 0; i <= steps && fewest > 0; i++)
        {
            set(Num(start + 0.05 * i));
            Verify(resize: true, draw: false);
            if (Error.Length > 0)
                break;
            var fails = Checks.Count(c => !c.Ok);
            if (fails < fewest)
                (best, fewest) = (start + 0.05 * i, fails);
        }

        set(Num(best));
    }

    /// <summary>O modelo do documento com a fundação dos campos no lugar da gravada; nulo com o erro na tela.</summary>
    private StructuralModel? ModelWith(Foundation f)
    {
        try
        {
            return ModelBridge.ToModel(_document with { Foundations = _document.Foundations.RemoveAll(x => x.Id == f.Id).Add(f) });
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Error = e.Message;
            return null;
        }
    }

    private void ShowGoverning(MemberCheckResult result) =>
        Governing = result.Governing is { } g ? _l.Format("foundations.governing", Ratio(g.Utilization), g.Title, g.Combination) : "";

    private FoundationDetail? DetailOf(StructuralModel model, Foundation f)
    {
        if (model.FindNode(f.Columns[0].Node) is not { } first)
            return null; // esforços digitados sem nó: não há onde pôr as barras
        var set = _results();
        if (ConcreteMemberDesigner.FoundationRebars(model, f.Id, set.Model is null ? null : new ResultDesignForces(set)) is not { } rebars)
            return null;
        var (cos, sin) = (Math.Cos(f.Rotation), Math.Sin(f.Rotation));
        var pedestal = f.Pedestal(model).Height;
        var center = new Vector3(first.X + f.OffsetX, first.Y + f.OffsetY, first.Z - pedestal - f.H);
        var columns = f.Columns.Select(c =>
        {
            var n = model.GetNode(c.Node);
            var (dx, dy) = (n.X - center.X, n.Y - center.Y);
            var outline = f.Outline(c);
            return (dx * cos + dy * sin, -dx * sin + dy * cos, outline.Ap, outline.Bp);
        }).ToList();
        var marks = rebars.Bars.Select(b => b.Mark).Concat(rebars.Listed.Select(b => b.Mark)).Distinct().Select((m, i) => (m, i)).ToDictionary(x => x.m, x => x.i + 1);
        var spacing = rebars.Bars.Where(b => b.Count > 1 && (f.Kind != FoundationKind.PileCap || b.Kind == RebarKind.Stirrup) && (b.Kind == RebarKind.Stirrup || !ConcreteMemberDesigner.IsLeverMark(b.Mark))).GroupBy(b => b.Mark).ToDictionary(g => g.Key, g => g.First().Spacing);
        var lines = ConcreteMemberDesigner.ScheduleOf(rebars).Select(m => (m.Mark, m.Quantity, m.Diameter, m.Length, Text: string.Format(_l.Culture, "N{0}   {1} φ {2:0.#}{3}   C = {4:0} cm",
            marks[m.Mark], m.Quantity, m.Diameter * 1000,
            spacing.TryGetValue(m.Mark, out var s) ? string.Format(_l.Culture, " c/ {0:0.#}", s * 100) : "", m.Length * 100))).ToList();
        var schedule = lines.Select(x => x.Text + "   " + Purpose(x.Mark)).ToList();
        return new FoundationDetail(f, rebars.Bars, columns, center, pedestal, marks, schedule)
        {
            Labels = lines.GroupBy(x => x.Mark).ToDictionary(g => g.Key, g => g.Count() > 2 && g.All(x => x.Diameter == g.First().Diameter)
                // Malha de cima da piramidal: cada par tem um comprimento, e a chamada traz a faixa; a lista traz todos.
                ? string.Format(_l.Culture, "N{0} {1} φ {2:0.#} C = {3:0}–{4:0} cm", marks[g.Key], g.Sum(x => x.Quantity), g.First().Diameter * 1000, g.Min(x => x.Length) * 100, g.Max(x => x.Length) * 100)
                : string.Join("; ", g.Select((x, i) => i == 0 ? x.Text.Replace("   ", " ") : x.Text[(x.Text.IndexOf("   ", StringComparison.Ordinal) + 3)..].Replace("   ", " ")))),
            Lever = ConcreteMemberDesigner.DrawLever(model, f, rebars.Bars, center.Z) ?? ConcreteMemberDesigner.DrawCombined(model, f, rebars.Bars, center.Z),
        };
    }

    // As marcas de FoundationRebars: "F3.1" é a primeira posição gravada; as demais têm letra.
    private string Purpose(string mark) => mark[(mark.IndexOf('.') + 1)..] switch
    {
        "L" => _l["foundations.bars.side"], "S" => _l["foundations.bars.top"], "V" or "U" => _l["foundations.bars.vertical"],
        "P" => _l["foundations.bars.pedestal"], "PE" => _l["foundations.bars.pedestalTies"], "E" => _l["foundations.bars.starters"],
        "AS" => _l["foundations.bars.leverTop"], "AC" => _l["foundations.bars.leverTopShort"], "AI" => _l["foundations.bars.leverBottom"], "AP" => _l["foundations.bars.leverSkin"],
        "AE1" => _l["foundations.bars.leverEdge"], "AE2" => _l["foundations.bars.leverSpan"],
        "C1" or "C2" => _l["foundations.bars.socketTop"], "C3" or "C4" => _l["foundations.bars.socketRings"],
        "C5" => _l["foundations.bars.socketCorner"], "C6" => _l["foundations.bars.socketWall"],
        "T" or "T1" or "T2" => _l["foundations.bars.starterTies"],
        var n => int.TryParse(n, out var i) && i <= (Bars.Count) ? Bars[i - 1].Position switch
        {
            CapBars.TopA or CapBars.TopB or CombinedPositions.Top => _l["foundations.bars.top"],
            CombinedPositions.Stirrups => _l["foundations.bars.ties"],
            CapBars.Sides => _l["foundations.bars.ring"],
            CapBars.Suspension => _l["foundations.bars.hangers"],
            CapBars.Hoops => _l["foundations.bars.side"],
            var position => _l.Format("foundations.bars.bottom", position),
        } : "",
    };
}
