using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha das lajes de um pavimento (ADR 0180, 10.1f), no arranjo das pranchas do João, em 1:50: uma planta com a armação positiva (de baixo)
/// e outra com a negativa (de cima), só com a barra do meio de cada conjunto, com as barras numeradas em sequência, a relação e o resumo do aço. As plantas são do Revit, com filtro pela
/// partição do vergalhão, e não montagem: assim a barra ou a laje que chega depois também aparece.
/// </summary>
public static class SlabSheet
{
    private const string TagFamily = "Reação Laje";

    /// <summary>A de menor número entre as lajes do mesmo nível, que vale pelo pavimento; nulo se o elemento não é laje do Reação.</summary>
    internal static int? NumberOf(Element element) => element is Floor floor && BarNumbers.Of(floor) is not null && !ModelReader.IsFoundation(floor)
        ? OnLevel(floor.Document, floor.LevelId).Min(f => BarNumbers.Of(f)) : null;

    /// <summary>Partição do vergalhão da laje: é por ela que as plantas e a tabela escolhem as barras.</summary>
    internal static string Partition(Floor host, bool top) => $"{NameOf(host)} {(top ? "superior" : "inferior")}";

    /// <summary>A barra que o Revit mostra de um conjunto na apresentação "meio".</summary>
    private static int Shown(int count) => (count - 1) / 2;

    /// <summary>A barra que aparece do conjunto na planta: a do meio, ou a escolhida pela folha.</summary>
    internal static int Shown(Rebar bar, View view)
    {
        var middle = Shown(bar.NumberOfBarPositions);
        return IsChosen(bar, view) ? Enumerable.Range(0, bar.NumberOfBarPositions).Where(i => !bar.IsBarHidden(view, i)).Append(middle).First() : middle;
    }

    private static bool IsChosen(Rebar bar, View view) => bar.CanApplyPresentationMode(view) && bar.GetPresentationMode(view) == RebarPresentationMode.Select;

    /// <summary>Mostra só a barra <paramref name="index"/> do conjunto na planta.</summary>
    private static void Show(Rebar bar, View view, int index)
    {
        if (!bar.CanApplyPresentationMode(view))
            return;
        if (index == Shown(bar.NumberOfBarPositions))
        {
            bar.SetPresentationMode(view, RebarPresentationMode.Middle);
            return;
        }

        bar.SetPresentationMode(view, RebarPresentationMode.Select);
        for (var i = 0; i < bar.NumberOfBarPositions; i++)
            bar.SetBarHiddenStatus(view, i, i != index);
    }

    /// <summary>
    /// Passa as etiquetas das plantas para a barra que aparece com <paramref name="count"/> barras no conjunto, antes e depois de ele mudar: a etiqueta fica presa a
    /// uma barra e some quando o meio do conjunto passa para outra. Precisa de transação aberta.
    /// </summary>
    internal static void Retag(Rebar bar, int count)
    {
        var doc = bar.Document;
        var bars = bar.GetSubelements().Select(s => s.GetReference().ConvertToStableRepresentation(doc)).ToList();
        using var filter = new ElementClassFilter(typeof(IndependentTag));
        foreach (var tag in bar.GetDependentElements(filter).Select(doc.GetElement).OfType<IndependentTag>().ToList())
        {
            if (doc.GetElement(tag.OwnerViewId) is not ViewPlan view || !bar.CanApplyPresentationMode(view) || bar.GetPresentationMode(view) is not (RebarPresentationMode.Middle or RebarPresentationMode.Select or RebarPresentationMode.All)
                || tag.GetTaggedReferences() is not [var old] || bars.IndexOf(old.ConvertToStableRepresentation(doc)) is not (>= 0 and var index))
                continue;
            // Quando a quantidade muda, também à mão, o Revit troca a barra escolhida pela folha por todas; a do meio ele mantém.
            if (count != bars.Count || bar.GetPresentationMode(view) == RebarPresentationMode.All)
                bar.SetPresentationMode(view, RebarPresentationMode.Middle);
            if (count > bars.Count)
                continue;
            var wanted = IsChosen(bar, view) ? Shown(bar, view) : Shown(count);
            if (wanted >= bars.Count)
                continue;
            // A etiqueta segue a barra: anda com ela o tanto que uma está da outra.
            var axis = Axis(bar, index);
            var move = Axis(bar, wanted)[0] - axis[0];
            var step = move;
            // Quando a barra dela deixa de existir, o Revit a prende a outra sem a mover: longe demais, volta para o lado da barra.
            var across = view.ViewDirection.CrossProduct((axis[^1] - axis[0]).Normalize());
            var away = (tag.TagHeadPosition - axis[0]).DotProduct(across);
            var (most, beside) = tag.HasLeader ? (Labels.Farthest + 5, 10) : (6, 3);
            var lost = Math.Abs(away) > Paper(most) * view.Scale;
            if (index == wanted && !lost)
                continue;
            if (lost)
                step += across * (Math.Sign(away) * Paper(beside) * view.Scale - away);
            var (head, end) = (tag.TagHeadPosition + step, tag.HasLeader && tag.LeaderEndCondition == LeaderEndCondition.Free ? tag.GetLeaderEnd(old) + move : null);
            var reference = bar.GetSubelements()[wanted].GetReference();
            var moved = IndependentTag.Create(doc, tag.GetTypeId(), view.Id, reference, tag.HasLeader, tag.TagOrientation, head);
            if (end is not null)
            {
                moved.LeaderEndCondition = LeaderEndCondition.Free;
                moved.SetLeaderEnd(reference, end);
            }

            moved.TagHeadPosition = head;
            doc.Delete(tag.Id);
        }
    }

    /// <summary>Numera de novo as barras da folha <paramref name="key"/>, com as que chegaram depois ao nível; precisa de transação aberta.</summary>
    internal static void Renumber(Document doc, string key)
    {
        if (SheetKey.BarsOf(doc, key).Select(b => doc.GetElement(b.GetHostId())).OfType<Floor>().FirstOrDefault() is not { } floor)
            return;
        var bars = RebarsOf(doc, OnLevel(doc, floor.LevelId));
        SheetKey.Set(doc, key, bars);
        PieceSheets.Number(doc, bars);
    }

    private static List<Rebar> RebarsOf(Document doc, List<Floor> floors) => RebarWriter.Existing(doc, floors.Select(f => f.Id).ToHashSet()).Select(doc.GetElement).Cast<Rebar>()
        .OrderBy(r => BarNumbers.Of(doc.GetElement(r.GetHostId()))).ThenBy(MarkOf, StringComparer.Ordinal).ToList();

    /// <summary>Cria a folha do pavimento desta laje; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int slab, string number, string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var before = new List<string>();
        var chosen = ModelReader.Slabs(doc).Find(f => !ModelReader.IsFoundation(f) && BarNumbers.Of(f) == slab) ?? throw new InvalidOperationException($"A laje {slab} não está no projeto.");
        var floors = OnLevel(doc, chosen.LevelId);
        var rebars = RebarsOf(doc, floors);
        if (rebars.Count == 0)
            throw new InvalidOperationException($"As lajes do nível da laje {slab} não têm armadura do Reação. Receba o pacote com armadura antes.");
        var name = NameOf(chosen);
        if (floors.Select(f => PieceSheets.SheetOf(doc, f)).OfType<ViewSheet>().FirstOrDefault() is { } drawn)
            throw new InvalidOperationException($"{name}: a folha {drawn.SheetNumber} já existe e acompanha o modelo. Para refazer, apague a folha, as plantas e as tabelas dela.");

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, before);
        PieceSheets.Prepare(doc, before);
        return SheetArrange.Compose(doc, $"Folha: {name}", before, (part, warnings) =>
        {
            ViewSheet? sheet = null;
            var (area, free) = (default(RevitSheetArea), default(RevitSheetArea));
            Do(doc, "Vistas", () =>
            {
                sheet = ViewSheet.Create(doc, block.Id);
                PieceSheets.Collect(sheet, warnings);
                sheet.Name = PieceSheets.LevelSheet("Lajes", (Level)doc.GetElement(chosen.LevelId));
                sheet.SheetNumber = number.Length > 0 ? number : PieceSheets.NextNumber(doc, sheet);
                doc.Regenerate();
                area = AreaOf(sheet, lines);
                free = new(area.X + 6, area.Y + 6, area.Width - PieceSheets.Tables - 26, area.Height - 12);
                // Antes das etiquetas, que escolhem o lugar pelo tamanho do texto.
                PieceSheets.Claim(doc, name, rebars);
                PieceSheets.Number(doc, rebars);
                Draw(doc, sheet, SheetArrange.Part(free, part), name, floors, rebars, warnings);
            });

            PieceSheets.PutTables(doc, sheet!, free, name, warnings);
            return (sheet!, area);
        });
    }

    private static void Draw(Document doc, ViewSheet sheet, RevitSheetArea area, string name, List<Floor> floors, List<Rebar> rebars, List<string> warnings)
    {
        const double Left = 25, Between = 45, Top = 46, Title = 31, TitleWidth = 105;
        var corners = floors.SelectMany(OutlineOf).ToList();
        var middle = Middle(corners);
        bool IsTop(Rebar r) => Height(r) > Middle(OutlineOf((Floor)doc.GetElement(r.GetHostId()))).Z;
        var faces = new[] { (Top: false, Title: "Armação positiva"), (Top: true, Title: "Armação negativa") }
            .Select(f => (f.Top, f.Title, Bars: rebars.Where(r => IsTop(r) == f.Top).ToList())).Where(f => f.Bars.Count > 0).ToList();
        var (tag, slabTag, details) = (TagType(doc, "malha", warnings), SlabTag(doc, warnings), DetailType(doc, warnings));

        var level = (Level)doc.GetElement(floors[0].LevelId);
        // A estrutura metálica no meio da de concreto e a que não veio do Reação sairiam por cima da planta.
        var others = FormSheet.Structure(doc, level, []).Others;
        var views = new List<ViewPlan>();
        foreach (var (top, title, bars) in faces)
        {
            var heights = corners.ConvertAll(p => p.Z);
            var view = Plan(doc, level, heights.Min(), heights.Max(), $"{name} - {title}", title);
            views.Add(view);
            FormSheet.OnlyStructure(view);
            foreach (var category in new[] { BuiltInCategory.OST_Rebar, BuiltInCategory.OST_StructuralFoundation })
                view.SetCategoryHidden(new ElementId(category), false);
            Only(doc, view, Partition(floors[0], top));
            // Sem a hachura do concreto, que passa por baixo de cada número e etiqueta.
            using var bare = new OverrideGraphicSettings();
            bare.SetSurfaceForegroundPatternVisible(false).SetSurfaceBackgroundPatternVisible(false).SetCutForegroundPatternVisible(false).SetCutBackgroundPatternVisible(false);
            foreach (var category in new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFraming })
                view.SetCategoryOverrides(new ElementId(category), bare);
        }

        // Na maior escala que couber, lado a lado ou uma sobre a outra: em 1:50 o texto de uma laje pequena ocupa metade dela.
        int[] scales = [25, 50, 75, 100, 125, 200];
        doc.Regenerate();
        var (width, height) = (Extent(corners, views[0].RightDirection), Extent(corners, views[0].UpDirection));
        var (freeWidth, freeHeight) = (area.Width - Left - 15, area.Height - Top - 50);
        var row = Math.Max(ScaleFor(views.Count * width, freeWidth - Between * (views.Count - 1), scales), ScaleFor(height, freeHeight, scales));
        var column = Math.Max(ScaleFor(width, freeWidth, scales), ScaleFor(views.Count * height, freeHeight - (Between + 10) * (views.Count - 1), scales));
        var (beside, scale) = (row <= column, Math.Min(row, column));
        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        var slot = Math.Max(w, TitleWidth);
        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            view.Scale = scale;
            Crop(view, corners, 12);
            // Antes de regenerar, a vista nova não diz o que aparece nela.
            doc.Regenerate();
            FormSheet.Hide(view, others);
            Grids(doc, view, corners, warnings);
            foreach (var bar in faces[i].Bars)
                bar.SetUnobscuredInView(view, true);
            doc.Regenerate();
            // Primeiro o que ocupa a planta: as aberturas e a barra que aparece de cada conjunto. Depois as etiquetas, as das barras curtas antes.
            var labels = new Labels(view, middle, floors.Select(f => LoopsOf(f)[0]), floors.SelectMany(f => LoopsOf(f).Skip(1)));
            Try(warnings, "Eixos em volta das etiquetas", () => labels.Avoid(GridsOf(doc, view)));
            var shown = new List<(Rebar Bar, XYZ From, XYZ To)>();
            foreach (var (bar, index) in labels.Choose(faces[i].Bars))
            {
                Show(bar, view, index);
                var whole = Axis(bar, index);
                var axis = whole.OrderBy(p => p.DotProduct(view.RightDirection + view.UpDirection)).ToList();
                shown.Add((bar, axis[0], axis[^1]));
                labels.Avoid(axis[0], axis[^1]);
                labels.Avoid(Measures(view, whole, Height(bar)));
                Try(warnings, $"Dobra de {MarkOf(bar)}", () => Unfold(doc, view, bar, details, warnings));
            }

            var tags = shown.OrderBy(b => b.From.DistanceTo(b.To)).Select(b =>
            {
                var along = b.To - b.From;
                var vertical = Math.Abs(along.DotProduct(view.UpDirection)) > Math.Abs(along.DotProduct(view.RightDirection));
                return (b.From, b.To, Tag: Tag(doc, view, b.Bar, tag, InPlane(view, (b.From + b.To) / 2), vertical ? TagOrientation.Vertical : TagOrientation.Horizontal, warnings, index: Shown(b.Bar, view)), Host: (Floor)doc.GetElement(b.Bar.GetHostId()));
            }).ToList();
            var names = (slabTag is null ? [] : floors).Select(floor =>
            {
                IndependentTag? name = null;
                Try(warnings, $"Etiqueta da laje {BarNumbers.Of(floor)}", () =>
                {
                    using var reference = new Reference(floor);
                    name = IndependentTag.Create(doc, slabTag, view.Id, reference, false, TagOrientation.Horizontal, InPlane(view, Middle(OutlineOf(floor))));
                });
                return (Floor: floor, Tag: name);
            }).ToList();
            // O tamanho de cada etiqueta só existe depois de regenerar.
            doc.Regenerate();
            foreach (var (from, to, label, host) in tags)
            {
                if (label is not null)
                    Try(warnings, "Lugar das etiquetas", () => labels.Beside(label, from, to, LoopsOf(host)[0]));
            }

            foreach (var (floor, label) in names)
            {
                if (label is not null)
                    Try(warnings, "Lugar das etiquetas", () => labels.Inside(label, LoopsOf(floor)[0]));
            }

            Try(warnings, "Lugar das etiquetas", labels.Arrange);

            var (x, y) = beside ? (Left + w / 2 + i * (slot + Between), area.Height - Top - h / 2) : (Left + w / 2, area.Height - Top - h / 2 - i * (h + Between + 10));
            Place(doc, sheet, area, view, middle, x, y, $"{i + 1}", w / 2, -(h / 2 + Title));
            var port = sheet.GetAllViewports().Select(doc.GetElement).Cast<Viewport>().Single(p => p.ViewId == view.Id);
            PieceSheets.ChangeTitle(doc, port, "Peça", warnings);
            port.LabelLineLength = Paper(slot);
        }
    }

    /// <summary>
    /// A barra com perna ou gancho, desdobrada na planta em cima dela mesma: o que sobe na laje deita para cima ou para a esquerda, e o que desce, para
    /// o outro lado, com a medida de cada trecho. De topo, a planta só mostraria o trecho reto.
    /// </summary>
    internal static void Unfold(Document doc, View view, Rebar bar, RebarBendingDetailType type, List<string> warnings)
    {
        var (index, straight) = (Shown(bar, view), Height(bar));
        var axis = Axis(bar, index);
        if (Extent(axis, view.ViewDirection) < Bent)
            return;
        // Na direção em que a barra corre: virado ao contrário, o desenho poria a perna na outra ponta.
        var along = (InPlane(view, axis[^1]) - InPlane(view, axis[0])).Normalize();
        // O Revit centra o desenho com as pernas; o trecho reto fica em cima da barra.
        BendAlong(doc, view, bar, type, InPlane(view, Middle(axis)) + Rising(view, along) * (Middle(axis).Z - straight), along, warnings, index);
    }

    /// <summary>Desnível a partir do qual a barra é desenhada desdobrada, em pés.</summary>
    private static readonly double Bent = ModelReader.ToFeet(0.01);

    /// <summary>Para onde deita o que sobe na laje: o Revit desenha para o mesmo lado nos dois sentidos da barra.</summary>
    private static XYZ Rising(View view, XYZ along) => view.ViewDirection.CrossProduct(along) * (along.DotProduct(view.RightDirection + view.UpDirection) < 0 ? -1 : 1);

    /// <summary>Papel que as medidas do desenho da dobra ocupam, de canto a canto; vazio na barra reta.</summary>
    /// <param name="straight">Altura do trecho reto.</param>
    private static List<(XYZ From, XYZ To)> Measures(View view, List<XYZ> axis, double straight)
    {
        if (Extent(axis, view.ViewDirection) < Bent)
            return [];
        var along = (InPlane(view, axis[^1]) - InPlane(view, axis[0])).Normalize();
        var (rising, center, paper) = (Rising(view, along), InPlane(view, Middle(axis)), Paper(1) * view.Scale);
        // A do trecho reto fica no meio, do lado de fora da dobra; a de cada perna, além da ponta dela.
        var outer = rising * (Math.Sign(straight - Middle(axis).Z) * 5 * paper);
        var measures = new List<(XYZ From, XYZ To)> { (center - along * (4 * paper), center + along * (4 * paper) + outer) };
        foreach (var (end, way) in new[] { (axis[0], -along), (axis[^1], along) })
        {
            var leg = axis.Where(p => (p - end).DotProduct(way) > -Paper(2) * view.Scale).Select(p => p.Z - straight).MaxBy(Math.Abs);
            if (Math.Abs(leg) < Bent)
                continue;
            var tip = center + way * (Extent(axis, along) / 2) + rising * (leg / 2);
            measures.Add((tip - rising * (2.5 * paper), tip + way * (4 * paper) + rising * (2.5 * paper)));
        }

        return measures;
    }

    /// <summary>Planta estrutural do nível, cortada logo acima da laje: os pilares que seguem aparecem cortados e as vigas, tracejadas.</summary>
    internal static ViewPlan Plan(Document doc, Level level, double low, double high, string name, string title)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
        var type = types.Find(t => t.ViewFamily == ViewFamily.StructuralPlan) ?? types.Find(t => t.ViewFamily == ViewFamily.FloorPlan)
            ?? throw new InvalidOperationException("O projeto não tem tipo de vista de planta.");
        var view = ViewPlan.Create(doc, type.Id, level.Id);
        view.ViewTemplateId = ElementId.InvalidElementId;
        using var floors = new FilteredElementCollector(doc);
        if (floors.OfClass(typeof(Floor)).FirstOrDefault(f => BarNumbers.Of(f) is not null) is { } floor)
            PhaseOf(view, floor);
        (view.Name, view.DetailLevel, view.Discipline) = (name, ViewDetailLevel.Fine, ViewDiscipline.Structural);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title.ToUpperInvariant());
        view.get_Parameter(BuiltInParameter.VIEW_SHOW_HIDDEN_LINES)?.Set(2);
        // As marcas dos cortes das outras folhas não são daqui.
        var cuts = new ElementId(BuiltInCategory.OST_Sections);
        if (view.CanCategoryBeHidden(cuts))
            view.SetCategoryHidden(cuts, true);
        using var range = view.GetViewRange();
        foreach (var plane in new[] { PlanViewPlane.TopClipPlane, PlanViewPlane.CutPlane, PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
        {
            range.SetLevelId(plane, level.Id);
            var at = plane is PlanViewPlane.TopClipPlane or PlanViewPlane.CutPlane ? high + ModelReader.ToFeet(0.10) : low - ModelReader.ToFeet(0.10);
            range.SetOffset(plane, at - level.ProjectElevation);
        }

        view.SetViewRange(range);
        using var blue = new Color(0, 0, 255);
        using var steel = new OverrideGraphicSettings();
        steel.SetProjectionLineColor(blue).SetCutLineColor(blue).SetProjectionLineWeight(2).SetCutLineWeight(2).SetDetailLevel(ViewDetailLevel.Coarse);
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Rebar), steel);
        // O desenho da dobra cai em cima da barra: da mesma cor, os dois se leem como um só.
        var bends = new ElementId(BuiltInCategory.OST_RebarBendingDetails);
        if (view.IsCategoryOverridable(bends))
            view.SetCategoryOverrides(bends, steel);
        return view;
    }

    /// <summary>Filtro nativo que esconde o vergalhão de outra partição.</summary>
    private static void Only(Document doc, View view, string partition)
    {
        // Nome de filtro não aceita dois-pontos.
        var name = $"Reação - só {partition}";
        using var collector = new FilteredElementCollector(doc);
        var filter = collector.OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().FirstOrDefault(f => f.Name == name);
        if (filter is null)
        {
            using var other = new ElementParameterFilter(ParameterFilterRuleFactory.CreateNotEqualsRule(new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM), partition));
            filter = ParameterFilterElement.Create(doc, name, [new ElementId(BuiltInCategory.OST_Rebar)], other);
        }

        view.AddFilter(filter.Id);
        view.SetFilterVisibility(filter.Id, false);
    }

    /// <param name="family">Família de preferência, posta ao lado do add-in; sem ela, a das folhas de lajes.</param>
    internal static ElementId? SlabTag(Document doc, List<string> warnings, string family = TagFamily)
    {
        TagTypes(doc, BuiltInCategory.OST_FloorTags, family);
        var types = TagTypes(doc, BuiltInCategory.OST_FloorTags, TagFamily);
        var type = types.Find(t => t.FamilyName == family) ?? types.Find(t => t.FamilyName == TagFamily) ?? types.Find(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_FloorTags))) ?? types.FirstOrDefault();
        if (type is null)
        {
            warnings.Add("Não há etiqueta de piso carregada no projeto: as lajes saem sem o nome e a espessura.");
            return null;
        }

        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    /// <summary>Contorno e depois as aberturas, pelo esboço: na junção com as vigas o sólido da laje perde as bordas.</summary>
    internal static List<List<XYZ>> LoopsOf(Floor floor) => ((Sketch)floor.Document.GetElement(floor.SketchId)).Profile.Cast<CurveArray>()
        .Select(l => l.Cast<Curve>().SelectMany(c => c.Tessellate()).ToList()).OrderByDescending(l => Extent(l, XYZ.BasisX) * Extent(l, XYZ.BasisY)).ToList();

    /// <summary>Cantos do contorno na face de baixo e na de cima.</summary>
    internal static List<XYZ> OutlineOf(Floor floor)
    {
        var top = ((Level)floor.Document.GetElement(floor.LevelId)).ProjectElevation + floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).AsDouble();
        var bottom = top - floor.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM).AsDouble();
        return LoopsOf(floor)[0].SelectMany(p => new[] { new XYZ(p.X, p.Y, bottom), new XYZ(p.X, p.Y, top) }).ToList();
    }

    /// <summary>Afasta com o cotovelo do próprio eixo a bolha que encostaria na do eixo vizinho.</summary>
    private static void Apart(View view, List<(Grid Grid, Line Line)> grids, List<string> warnings)
    {
        const double Bubble = 11;
        foreach (var side in new[] { view.RightDirection, view.UpDirection })
        {
            var last = double.MinValue;
            foreach (var (grid, at) in grids.Where(g => Math.Abs(g.Line.Direction.DotProduct(side)) < 0.01).Select(g => (g.Grid, At: Millimeters(g.Line.GetEndPoint(0).DotProduct(side)) / view.Scale)).OrderBy(g => g.At))
            {
                var need = Math.Max(0, last + Bubble - at);
                last = at + need;
                if (need < 0.5)
                    continue;
                Try(warnings, $"Bolha do eixo {grid.Name}", () =>
                {
                    foreach (var end in new[] { DatumEnds.End0, DatumEnds.End1 }.Where(e => grid.IsBubbleVisibleInView(e, view) && grid.GetLeader(e, view) is null))
                    {
                        // O cotovelo do Revit já afasta a bolha; só se for pouco, ou para o outro lado, ele anda.
                        using var leader = grid.AddLeader(end, view);
                        var offset = Millimeters((leader.Anchor - leader.End).DotProduct(side)) / view.Scale;
                        if (offset < need - 0.5)
                        {
                            leader.Elbow += side * (Paper(need - offset) * view.Scale);
                            if (grid.IsLeaderValid(end, view, leader))
                            {
                                grid.SetLeader(end, view, leader);
                                offset = need;
                            }
                            else
                            {
                                warnings.Add($"A bolha do eixo {grid.Name} encosta na do vizinho em {view.Name}: arraste o cotovelo dela.");
                            }
                        }

                        last = Math.Max(last, at + offset);
                    }
                });
            }
        }
    }

    /// <summary>Encurta os eixos do projeto em volta do desenho, só nesta vista, e esconde os que não passam por ele.</summary>
    internal static void Grids(Document doc, View view, List<XYZ> corners, List<string> warnings, double beyond = 10)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        var (middle, margin) = (Middle(corners), Paper(beyond) * view.Scale);
        var hidden = new List<ElementId>();
        var drawn = new List<(Grid Grid, Line Line)>();
        foreach (var grid in collector.OfClass(typeof(Grid)).Cast<Grid>().ToList())
        {
            if (!grid.CanBeVisibleInView(view))
                continue;
            if (grid.GetCurvesInView(DatumExtentType.Model, view).OfType<Line>().FirstOrDefault() is not { } line)
            {
                hidden.Add(grid.Id);
                continue;
            }

            // Trecho da reta dentro do retângulo do desenho com a margem.
            var (from, to, origin, direction) = (double.MinValue, double.MaxValue, line.GetEndPoint(0), line.Direction);
            foreach (var axis in new[] { view.RightDirection, view.UpDirection })
            {
                var (offset, slope, half) = ((origin - middle).DotProduct(axis), direction.DotProduct(axis), Extent(corners, axis) / 2);
                if (Math.Abs(slope) < 1e-9)
                {
                    if (Math.Abs(offset) > half + 1e-3)
                        to = double.MinValue;
                    continue;
                }

                var (p, q) = ((-half - margin - offset) / slope, (half + margin - offset) / slope);
                (from, to) = (Math.Max(from, Math.Min(p, q)), Math.Min(to, Math.Max(p, q)));
            }

            if (to - from < margin)
            {
                hidden.Add(grid.Id);
                continue;
            }

            Try(warnings, $"Eixo {grid.Name}", () =>
            {
                grid.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                grid.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                using var part = Line.CreateBound(origin + direction * from, origin + direction * to);
                grid.SetCurveInView(DatumExtentType.ViewSpecific, view, part);
                drawn.Add((grid, line));
            });
        }

        Apart(view, drawn, warnings);

        if (hidden.Count > 0)
            view.HideElements(hidden);
    }

    /// <summary>Eixos que aparecem na vista, com as pontas que têm a bola do nome.</summary>
    private static List<(XYZ From, XYZ To, bool AtFrom, bool AtTo)> GridsOf(Document doc, View view)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        return collector.OfClass(typeof(Grid)).Cast<Grid>().Where(g => !g.IsHidden(view))
            .SelectMany(g => g.GetCurvesInView(DatumExtentType.ViewSpecific, view).OfType<Line>()
                .Select(l => (l.GetEndPoint(0), l.GetEndPoint(1), g.IsBubbleVisibleInView(DatumEnds.End0, view), g.IsBubbleVisibleInView(DatumEnds.End1, view)))).ToList();
    }

    /// <summary>O que já ocupa a planta, em milímetros de papel a partir do meio do desenho, e o melhor lugar para as etiquetas.</summary>
    private sealed class Labels(View view, XYZ middle, IEnumerable<List<XYZ>> slabs, IEnumerable<List<XYZ>> openings)
    {
        /// <summary>Do contorno da laje, que vai ao eixo da viga, até onde a etiqueta já não encosta nela.</summary>
        private const double Beam = 3;

        /// <summary>O mais longe que uma etiqueta fica da barra.</summary>
        internal const double Farthest = 45;

        /// <summary>O mais longe do contorno das lajes: mais abaixo está o título.</summary>
        private const double Outside = 24;

        private readonly List<Box> _slabs = slabs.Select(l => Around(view, middle, l)).ToList();
        private readonly List<Box> _openings = openings.Select(l => Around(view, middle, l)).ToList();
        private readonly List<Box> _bars = [];
        private readonly List<Box> _measures = [];
        private readonly List<Box> _grids = [];
        private readonly List<Box> _bubbles = [];
        private readonly List<(IndependentTag Tag, Box Size, List<Place> Places)> _labels = [];

        private readonly record struct Box(double X, double Y, double Width, double Height)
        {
            public bool Touches(Box other, double gap) => Math.Abs(X - other.X) < (Width + other.Width) / 2 + gap && Math.Abs(Y - other.Y) < (Height + other.Height) / 2 + gap;

            public bool Holds(Box other, double gap) => Math.Abs(X - other.X) + other.Width / 2 + gap <= Width / 2 && Math.Abs(Y - other.Y) + other.Height / 2 + gap <= Height / 2;
        }

        /// <summary>Lugar possível: o que ele custa sozinho e os pontos da linha de chamada, que sai da ponta do texto.</summary>
        private sealed record Place(Box Box, List<Box> Leader, double Alone);

        public void Avoid(XYZ from, XYZ to) => _bars.Add(Around(view, middle, [from, to]));

        public void Avoid(List<(XYZ From, XYZ To)> measures) => _measures.AddRange(measures.Select(m => Around(view, middle, [m.From, m.To])));

        /// <summary>A barra que aparece de cada conjunto: a do meio, se as medidas dela não caem sobre outra medida, barra, eixo ou abertura.</summary>
        public List<(Rebar Bar, int Index)> Choose(List<Rebar> bars)
        {
            var options = bars.ConvertAll(bar =>
            {
                var (count, straight) = (bar.NumberOfBarPositions, Height(bar));
                var indexes = !bar.CanApplyPresentationMode(view) ? [Shown(count)] : new[] { 4, 3, 5, 2, 6, 1, 7 }.Select(k => (count - 1) * k / 8).Distinct().ToList();
                return indexes.ConvertAll(index =>
                {
                    var axis = Axis(bar, index);
                    return (Index: index, Line: Around(view, middle, [axis[0], axis[^1]]), Measures: Measures(view, axis, straight).ConvertAll(m => Around(view, middle, [m.From, m.To])));
                });
            });
            var chosen = RevitBarChoice.Pick(options.ConvertAll(o => o.Count),
                (i, o) => o + options[i][o].Measures.Sum(m => 5 * _grids.Count(g => g.Touches(m, 0)) + 50 * _bubbles.Count(b => b.Touches(m, 0)) + 20 * _openings.Count(h => h.Touches(m, 0))),
                (i, o, j, p) =>
                {
                    var (a, b) = (options[i][o], options[j][p]);
                    return 100 * a.Measures.Sum(m => b.Measures.Count(n => n.Touches(m, 0.3))) + 20 * (a.Measures.Count(m => b.Line.Touches(m, 0)) + b.Measures.Count(m => a.Line.Touches(m, 0)))
                        // Duas barras lado a lado quase na mesma linha parecem uma.
                        + (a.Line.Width > a.Line.Height == b.Line.Width > b.Line.Height && a.Line.Touches(b.Line, 1.5) ? 20 : 0);
                });
            return bars.Select((bar, i) => (bar, options[i][chosen[i]].Index)).ToList();
        }

        public void Avoid(List<(XYZ From, XYZ To, bool AtFrom, bool AtTo)> grids)
        {
            const double Bubble = 10;
            foreach (var (from, to, atFrom, atTo) in grids)
            {
                _grids.Add(Around(view, middle, [from, to]));
                foreach (var (end, other, shown) in new[] { (from, to, atFrom), (to, from, atTo) })
                {
                    var center = Around(view, middle, [end + (end - other).Normalize() * (Paper(Bubble / 2) * view.Scale)]);
                    if (shown)
                        _bubbles.Add(center with { Width = Bubble, Height = Bubble });
                }
            }
        }

        /// <summary>Ao lado da barra, sem sair da laje nem cobrir viga, abertura ou barra; longe dela, com linha de chamada.</summary>
        public void Beside(IndependentTag tag, XYZ from, XYZ to, List<XYZ> outline)
        {
            var (size, bar, slab) = (SizeOf(tag), Around(view, middle, [from, to]), Around(view, middle, outline));
            var vertical = bar.Height > bar.Width;
            var (length, wide, thick) = vertical ? (bar.Height, size.Height, size.Width) : (bar.Width, size.Width, size.Height);
            Box At(double along, double away, double width, double height) => vertical ? new(bar.X - away, bar.Y + along, height, width) : new(bar.X + along, bar.Y + away, width, height);
            // A um quarto do comprimento, para as das duas direções não se cruzarem no meio da laje.
            var quarter = -length / 4;
            var reach = length / 2 + wide / 2 - 4;
            var places = new List<Place>();
            foreach (var along in Enumerable.Range(0, (int)reach + 1).Select(i => -reach + 2 * i).Append(quarter))
            {
                for (var away = thick / 2 + 1; away < Farthest; away += 3)
                {
                    foreach (var side in new[] { 1, -1 })
                    {
                        // Colada à barra em pelo menos um terço da etiqueta, ela se lê sem linha de chamada.
                        var far = away > thick / 2 + 2 || (length + wide) / 2 - Math.Abs(along) < Math.Min(wide, length) / 3;
                        var cost = away + Math.Abs(along - quarter) / 10 + (side < 0 ? 0.5 : 0);
                        var box = At(along, side * away, wide, thick);
                        if (!far)
                        {
                            places.Add(new(box, [], cost + Alone(box, [], slab)));
                            continue;
                        }

                        // A linha sai da ponta do texto e desce em 45 graus até a barra, se ela chega ali.
                        foreach (var end in new[] { 1, -1 })
                        {
                            var start = along + end * wide / 2;
                            // Longe da ponta da barra, que fica em cima da viga.
                            var last = length / 2 - Math.Min(8, length / 4);
                            var on = Math.Clamp(start + end * Math.Min(away, 6), -last, last);
                            if ((on - start) * end < 1)
                                continue;
                            var line = Enumerable.Range(0, 13).Select(i => At(start + (on - start) * i / 12, side * away * (1 - i / 12.0), 0, 0)).ToList();
                            places.Add(new(box, line, cost + 15 + (on - start) * end / 2 + Alone(box, line, slab)));
                        }
                    }
                }
            }

            _labels.Add((tag, size, places));
        }

        /// <summary>Dentro da laje, no canto livre mais perto do meio.</summary>
        public void Inside(IndependentTag tag, List<XYZ> outline)
        {
            var (size, slab) = (SizeOf(tag), Around(view, middle, outline));
            var steps = Enumerable.Range(-9, 19).Select(i => i / 20.0).ToList();
            _labels.Add((tag, size, steps.SelectMany(u => steps.Select(v => new Box(slab.X + u * slab.Width, slab.Y + v * slab.Height, size.Width, size.Height)))
                .Select(b => new Place(b, [], Alone(b, [], slab) + (Math.Abs(b.X - slab.X) + Math.Abs(b.Y - slab.Y)) / 10)).ToList()));
        }

        /// <summary>Escolhe o lugar das etiquetas pelo menor custo entre várias ordens: numa laje cheia, a que escolhe primeiro toma o lugar da que só tinha aquele.</summary>
        public void Arrange()
        {
            if (_labels.Count == 0)
                return;
            var places = _labels.ConvertAll(l => l.Places.OrderBy(p => p.Alone).ToList());
            var chosen = Enumerable.Range(0, Math.Min(20, places.Count)).Select(first => Choose(places, first)).MinBy(c => c.Cost).Chosen;

            foreach (var ((tag, size, _), place) in _labels.Zip(chosen))
            {
                if (place is null)
                    continue;
                // O ponto da etiqueta não é o meio do texto.
                var head = tag.TagHeadPosition + view.RightDirection * (Paper(place.Box.X - size.X) * view.Scale) + view.UpDirection * (Paper(place.Box.Y - size.Y) * view.Scale);
                if (place.Leader is [.., var on])
                {
                    tag.HasLeader = true;
                    tag.LeaderEndCondition = LeaderEndCondition.Free;
                    tag.SetLeaderEnd(tag.GetTaggedReferences()[0], InPlane(view, middle + view.RightDirection * (Paper(on.X) * view.Scale) + view.UpDirection * (Paper(on.Y) * view.Scale)));
                }

                tag.TagHeadPosition = head;
            }
        }

        /// <summary>No papel em volta das lajes, sem encostar em nenhuma: melhor que em cima do contorno, da abertura ou de outra barra.</summary>
        private bool OnPaper(Box box) => _slabs.TrueForAll(s => !s.Touches(box, Beam)) && box.X - box.Width / 2 >= _slabs.Min(s => s.X - s.Width / 2) - Outside && box.X + box.Width / 2 <= _slabs.Max(s => s.X + s.Width / 2) + Outside
            && box.Y - box.Height / 2 >= _slabs.Min(s => s.Y - s.Height / 2) - Outside && box.Y + box.Height / 2 <= _slabs.Max(s => s.Y + s.Height / 2) + Outside;

        /// <summary>Uma etiqueta de cada vez, a partir de <paramref name="first"/>, e repassa todas, porque as primeiras não sabiam das seguintes.</summary>
        private static (double Cost, Place?[] Chosen) Choose(List<List<Place>> places, int first)
        {
            var chosen = new Place?[places.Count];
            for (var (round, changed) = (0, true); changed && round < 8; round++)
            {
                changed = false;
                for (var k = 0; k < chosen.Length; k++)
                {
                    var i = (k + first) % chosen.Length;
                    var others = chosen.Where((c, n) => n != i && c is not null).ToList();
                    var (best, least) = ((Place?)null, double.MaxValue);
                    foreach (var place in places[i])
                    {
                        // Em ordem do custo sozinho: daqui em diante nenhum ganha.
                        if (place.Alone >= least)
                            break;
                        if (place.Alone + others.Sum(o => Clash(place, o!)) is var cost && cost < least)
                            (best, least) = (place, cost);
                    }

                    changed |= best != chosen[i];
                    chosen[i] = best;
                }
            }

            var all = chosen.OfType<Place>().ToList();
            return (all.Sum(p => p.Alone) + all.Select((p, n) => all.Take(n).Sum(o => Clash(p, o))).Sum(), chosen);
        }

        /// <param name="own">A laje da etiqueta: dentro de outra, a barra parece ser da outra.</param>
        private double Alone(Box box, List<Box> leader, Box own)
        {
            var room = own.Holds(box, Beam) ? 0 : _slabs.Exists(s => s.Holds(box, Beam)) ? 80 : leader.Count > 0 && OnPaper(box) ? 60 : 400;
            var crossed = 400 * _openings.Count(o => leader.Exists(p => o.Touches(p, 0))) + 10 * _bars.Count(b => leader.SkipLast(1).Any(p => b.Touches(p, 0.5))) + 100 * _measures.Count(m => leader.Exists(p => m.Touches(p, 0)));
            // Perto do cruzamento não se sabe qual das barras a linha aponta.
            var end = leader is [.., var on] ? 60 * Math.Max(0, _bars.Count(b => b.Touches(on, 2)) - 1) : 0;
            return room + crossed + end + 400 * _openings.Count(o => o.Touches(box, 1)) + 100 * _bars.Count(b => b.Touches(box, 0.5)) + 300 * _measures.Count(m => m.Touches(box, 0.3))
                + 60 * _grids.Count(g => g.Touches(box, 0.5)) + 300 * _bubbles.Count(b => b.Touches(box, 0.5));
        }

        private static double Clash(Place a, Place b) => (a.Box.Touches(b.Box, 1.5) ? 800 : 0) + (a.Leader.Exists(p => b.Box.Touches(p, 1)) ? 600 : 0)
            + (b.Leader.Exists(p => a.Box.Touches(p, 1)) ? 600 : 0) + (a.Leader.Exists(p => b.Leader.Exists(q => q.Touches(p, 1.5))) ? 100 : 0);

        private Box SizeOf(IndependentTag tag)
        {
            using var box = tag.get_BoundingBox(view) ?? throw new InvalidOperationException("a etiqueta não aparece na vista");
            return Around(view, middle, [box.Min, box.Max]);
        }

        private static Box Around(View view, XYZ middle, List<XYZ> points)
        {
            double At(XYZ along) => Millimeters((Middle(points) - middle).DotProduct(along)) / view.Scale;
            return new(At(view.RightDirection), At(view.UpDirection), Millimeters(Extent(points, view.RightDirection)) / view.Scale, Millimeters(Extent(points, view.UpDirection)) / view.Scale);
        }
    }

    internal static List<Floor> OnLevel(Document doc, ElementId level) => ModelReader.Slabs(doc).Where(f => !ModelReader.IsFoundation(f) && f.LevelId == level).ToList();

    private static string NameOf(Floor floor) => $"Lajes {floor.Document.GetElement(floor.LevelId).Name}";

}
