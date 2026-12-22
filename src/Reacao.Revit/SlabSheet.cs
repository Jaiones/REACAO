using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha das lajes de um pavimento (ADR 0180, 10.1f), no arranjo das pranchas do João, em 1:50: uma planta com a armadura inferior
/// e outra com a superior, só com a barra do meio de cada conjunto, e a tabela de ferros. As plantas são do Revit, com filtro pela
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
    internal static int Shown(int count) => (count - 1) / 2;

    /// <summary>
    /// Passa as etiquetas das plantas para a barra que aparece com <paramref name="count"/> barras no conjunto: a etiqueta fica presa a
    /// uma barra e some quando o meio do conjunto passa para outra. Precisa de transação aberta.
    /// </summary>
    internal static void Retag(Rebar bar, int count)
    {
        var doc = bar.Document;
        var bars = bar.GetSubelements().Select(s => s.GetReference().ConvertToStableRepresentation(doc)).ToList();
        var wanted = Shown(count);
        if (wanted >= bars.Count)
            return;
        using var filter = new ElementClassFilter(typeof(IndependentTag));
        foreach (var tag in bar.GetDependentElements(filter).Select(doc.GetElement).OfType<IndependentTag>().ToList())
        {
            if (doc.GetElement(tag.OwnerViewId) is not ViewPlan view || !bar.CanApplyPresentationMode(view) || bar.GetPresentationMode(view) != RebarPresentationMode.Middle
                || tag.GetTaggedReferences() is not [var old] || bars.IndexOf(old.ConvertToStableRepresentation(doc)) is not (>= 0 and var index))
                continue;
            // A etiqueta segue a barra: anda com ela o tanto que uma está da outra.
            var axis = Axis(bar, index);
            var move = Axis(bar, wanted)[0] - axis[0];
            var step = move;
            // Quando a barra dela deixa de existir, o Revit a prende a outra sem a mover: longe demais, volta para o lado da barra.
            var across = view.ViewDirection.CrossProduct((axis[^1] - axis[0]).Normalize());
            var away = (tag.TagHeadPosition - axis[0]).DotProduct(across);
            var (most, beside) = tag.HasLeader ? (Labels.Farthest, 10) : (6, 3);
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

    /// <summary>Tabela de ferros de uma folha de lajes.</summary>
    internal static bool IsTable(ViewSchedule table, IEnumerable<Floor> hosts) => hosts.Any(h => table.Name == TableName(NameOf(h)));

    /// <summary>Cria a folha do pavimento desta laje; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int slab, string number, string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var warnings = new List<string>();
        var chosen = ModelReader.Slabs(doc).Find(f => !ModelReader.IsFoundation(f) && BarNumbers.Of(f) == slab) ?? throw new InvalidOperationException($"A laje {slab} não está no projeto.");
        var floors = OnLevel(doc, chosen.LevelId);
        var rebars = RebarWriter.Existing(doc, floors.Select(f => f.Id).ToHashSet()).Select(doc.GetElement).Cast<Rebar>().ToList();
        if (rebars.Count == 0)
            throw new InvalidOperationException($"As lajes do nível da laje {slab} não têm armadura do Reação. Receba o pacote com armadura antes.");
        var name = NameOf(chosen);
        using (var tables = new FilteredElementCollector(doc))
        {
            if (tables.OfClass(typeof(ViewSchedule)).Any(t => t.Name == TableName(name)))
                throw new InvalidOperationException($"{name}: a folha já existe e acompanha o modelo. Para refazer, apague a folha, as plantas e a tabela dela.");
        }

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        using var all = new TransactionGroup(doc, $"Folha: {name}");
        all.Start();
        ViewSheet? sheet = null;
        var tableAt = XYZ.Zero;
        Do(doc, "Vistas", () =>
        {
            sheet = ViewSheet.Create(doc, block.Id);
            (sheet.SheetNumber, sheet.Name) = (number, $"Armação - {name}");
            doc.Regenerate();
            tableAt = Draw(doc, sheet, name, floors, rebars, warnings);
        });

        ViewSchedule? table = null;
        Do(doc, "Tabela de ferros", () => Try(warnings, "Tabela de ferros", () =>
        {
            table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Rebar));
            Fill(table, TableName(name), warnings);
            var partition = table.Definition.AddField(table.Definition.GetSchedulableFields().First(f => f.ParameterId == new ElementId(BuiltInParameter.NUMBER_PARTITION_PARAM)));
            partition.IsHidden = true;
            table.Definition.AddFilter(new ScheduleFilter(partition.FieldId, ScheduleFilterType.BeginsWith, name + " "));
        }));
        if (table is not null)
        {
            Do(doc, "Tabela na folha", () =>
            {
                table.RefreshData();
                ScheduleSheetInstance.Create(doc, sheet!.Id, table.Id, tableAt);
            });
        }

        all.Assimilate();
        return (sheet!, warnings);
    }

    /// <returns>O canto da tabela de ferros na folha.</returns>
    private static XYZ Draw(Document doc, ViewSheet sheet, string name, List<Floor> floors, List<Rebar> rebars, List<string> warnings)
    {
        const double Left = 50, Between = 45, Top = 56, Table = 125, Title = 31, TitleWidth = 105;
        var corners = floors.SelectMany(OutlineOf).ToList();
        var middle = Middle(corners);
        var (sheetWidth, sheetHeight) = (Millimeters(sheet.Outline.Max.U - sheet.Outline.Min.U), Millimeters(sheet.Outline.Max.V - sheet.Outline.Min.V));
        bool IsTop(Rebar r) => Height(r) > Middle(OutlineOf((Floor)doc.GetElement(r.GetHostId()))).Z;
        var faces = new[] { (Top: false, Title: "Armadura inferior"), (Top: true, Title: "Armadura superior") }
            .Select(f => (f.Top, f.Title, Bars: rebars.Where(r => IsTop(r) == f.Top).ToList())).Where(f => f.Bars.Count > 0).ToList();
        var (tag, slabTag) = (TagType(doc, "malha", warnings), SlabTag(doc, warnings));

        var views = new List<ViewPlan>();
        foreach (var (top, title, bars) in faces)
        {
            var view = Plan(doc, floors, $"{name} - {title}", title);
            views.Add(view);
            Only(doc, view, Partition(floors[0], top));
        }

        // Na maior escala que couber, lado a lado ou uma sobre a outra: em 1:50 o texto de uma laje pequena ocupa metade dela.
        int[] scales = [25, 50, 75, 100, 125, 200];
        doc.Regenerate();
        var (width, height) = (Extent(corners, views[0].RightDirection), Extent(corners, views[0].UpDirection));
        var (freeWidth, freeHeight) = (sheetWidth - Left - 25, sheetHeight - Top - 60);
        var row = Math.Max(ScaleFor(views.Count * width, freeWidth - Table - Between * views.Count, scales), ScaleFor(height, freeHeight, scales));
        var column = Math.Max(ScaleFor(width, freeWidth - Table - Between, scales), ScaleFor(views.Count * height, freeHeight - (Between + 10) * (views.Count - 1), scales));
        var (beside, scale) = (row <= column, Math.Min(row, column));
        var (w, h) = (Millimeters(width) / scale, Millimeters(height) / scale);
        var slot = Math.Max(w, TitleWidth);
        for (var i = 0; i < views.Count; i++)
        {
            var view = views[i];
            view.Scale = scale;
            Crop(view, corners, 12);
            Grids(doc, view, corners, warnings);
            foreach (var bar in faces[i].Bars)
                bar.SetUnobscuredInView(view, true);
            doc.Regenerate();
            // Primeiro o que ocupa a planta: as aberturas e a barra que aparece de cada conjunto. Depois as etiquetas, as das barras curtas antes.
            var labels = new Labels(view, middle, floors.Select(f => LoopsOf(f)[0]), floors.SelectMany(f => LoopsOf(f).Skip(1)));
            var shown = new List<(Rebar Bar, XYZ From, XYZ To)>();
            foreach (var bar in faces[i].Bars)
            {
                if (bar.CanApplyPresentationMode(view))
                    bar.SetPresentationMode(view, RebarPresentationMode.Middle);
                var axis = Axis(bar, Shown(bar.NumberOfBarPositions)).OrderBy(p => p.DotProduct(view.RightDirection + view.UpDirection)).ToList();
                shown.Add((bar, axis[0], axis[^1]));
                labels.Avoid(axis[0], axis[^1]);
            }

            var tags = shown.OrderBy(b => b.From.DistanceTo(b.To)).Select(b =>
            {
                var along = b.To - b.From;
                var vertical = Math.Abs(along.DotProduct(view.UpDirection)) > Math.Abs(along.DotProduct(view.RightDirection));
                return (b.From, b.To, Tag: Tag(doc, view, b.Bar, tag, InPlane(view, (b.From + b.To) / 2), vertical ? TagOrientation.Vertical : TagOrientation.Horizontal, warnings, index: Shown(b.Bar.NumberOfBarPositions)));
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
            foreach (var (from, to, label) in tags)
            {
                if (label is not null)
                    Try(warnings, "Lugar das etiquetas", () => labels.Beside(label, from, to));
            }

            foreach (var (floor, label) in names)
            {
                if (label is not null)
                    Try(warnings, "Lugar das etiquetas", () => labels.Inside(label, LoopsOf(floor)[0]));
            }

            Try(warnings, "Lugar das etiquetas", labels.Arrange);

            var (x, y) = beside ? (Left + w / 2 + i * (slot + Between), sheetHeight - Top - h / 2) : (Left + w / 2, sheetHeight - Top - h / 2 - i * (h + Between + 10));
            Place(doc, sheet, view, middle, x, y, $"{i + 1}", w / 2, -(h / 2 + Title));
        }

        var right = Left + (beside ? views.Count : 1) * (slot + Between);
        if (right + Table > sheetWidth || (beside ? h : views.Count * h + Between + 10) > freeHeight)
            warnings.Add("O desenho passa do tamanho da folha: use um carimbo maior.");
        return new XYZ(sheet.Outline.Min.U + Paper(right), sheet.Outline.Min.V + Paper(sheetHeight - Top), 0);
    }

    /// <summary>Planta estrutural do nível, cortada logo acima da laje: os pilares que seguem aparecem cortados e as vigas, tracejadas.</summary>
    private static ViewPlan Plan(Document doc, List<Floor> floors, string name, string title)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
        var type = types.Find(t => t.ViewFamily == ViewFamily.StructuralPlan) ?? types.Find(t => t.ViewFamily == ViewFamily.FloorPlan)
            ?? throw new InvalidOperationException("O projeto não tem tipo de vista de planta.");
        var level = (Level)doc.GetElement(floors[0].LevelId);
        var view = ViewPlan.Create(doc, type.Id, level.Id);
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline) = (name, ViewDetailLevel.Fine, ViewDiscipline.Structural);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title.ToUpperInvariant());
        view.get_Parameter(BuiltInParameter.VIEW_SHOW_HIDDEN_LINES)?.Set(2);
        // As marcas dos cortes das outras folhas não são daqui.
        var cuts = new ElementId(BuiltInCategory.OST_Sections);
        if (view.CanCategoryBeHidden(cuts))
            view.SetCategoryHidden(cuts, true);
        var heights = floors.SelectMany(OutlineOf).Select(p => p.Z).ToList();
        using var range = view.GetViewRange();
        foreach (var plane in new[] { PlanViewPlane.TopClipPlane, PlanViewPlane.CutPlane, PlanViewPlane.BottomClipPlane, PlanViewPlane.ViewDepthPlane })
        {
            range.SetLevelId(plane, level.Id);
            var at = plane is PlanViewPlane.TopClipPlane or PlanViewPlane.CutPlane ? heights.Max() + ModelReader.ToFeet(0.10) : heights.Min() - ModelReader.ToFeet(0.10);
            range.SetOffset(plane, at - level.ProjectElevation);
        }

        view.SetViewRange(range);
        using var blue = new Color(0, 0, 255);
        using var steel = new OverrideGraphicSettings();
        steel.SetProjectionLineColor(blue).SetCutLineColor(blue).SetProjectionLineWeight(2).SetCutLineWeight(2).SetDetailLevel(ViewDetailLevel.Coarse);
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Rebar), steel);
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

    private static ElementId? SlabTag(Document doc, List<string> warnings)
    {
        var types = TagTypes(doc, BuiltInCategory.OST_FloorTags, TagFamily);
        var type = types.Find(t => t.FamilyName == TagFamily) ?? types.Find(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_FloorTags))) ?? types.FirstOrDefault();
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
    private static List<List<XYZ>> LoopsOf(Floor floor) => ((Sketch)floor.Document.GetElement(floor.SketchId)).Profile.Cast<CurveArray>()
        .Select(l => l.Cast<Curve>().SelectMany(c => c.Tessellate()).ToList()).OrderByDescending(l => Extent(l, XYZ.BasisX) * Extent(l, XYZ.BasisY)).ToList();

    /// <summary>Cantos do contorno na face de baixo e na de cima.</summary>
    private static List<XYZ> OutlineOf(Floor floor)
    {
        var top = ((Level)floor.Document.GetElement(floor.LevelId)).ProjectElevation + floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM).AsDouble();
        var bottom = top - floor.get_Parameter(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM).AsDouble();
        return LoopsOf(floor)[0].SelectMany(p => new[] { new XYZ(p.X, p.Y, bottom), new XYZ(p.X, p.Y, top) }).ToList();
    }

    /// <summary>Encurta os eixos do projeto em volta do desenho, só nesta vista, e esconde os que não passam por ele.</summary>
    private static void Grids(Document doc, View view, List<XYZ> corners, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        var (middle, margin) = (Middle(corners), Paper(10) * view.Scale);
        var hidden = new List<ElementId>();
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
            });
        }

        if (hidden.Count > 0)
            view.HideElements(hidden);
    }

    /// <summary>O que já ocupa a planta, em milímetros de papel a partir do meio do desenho, e o melhor lugar para as etiquetas.</summary>
    private sealed class Labels(View view, XYZ middle, IEnumerable<List<XYZ>> slabs, IEnumerable<List<XYZ>> openings)
    {
        /// <summary>Do contorno da laje, que vai ao eixo da viga, até onde a etiqueta já não encosta nela.</summary>
        private const double Beam = 3;

        /// <summary>O mais longe que uma etiqueta fica da barra.</summary>
        internal const double Farthest = 30;

        private readonly List<Box> _slabs = slabs.Select(l => Around(view, middle, l)).ToList();
        private readonly List<Box> _openings = openings.Select(l => Around(view, middle, l)).ToList();
        private readonly List<Box> _bars = [];
        private readonly List<(IndependentTag Tag, Box Size, List<Place> Places)> _labels = [];

        private readonly record struct Box(double X, double Y, double Width, double Height)
        {
            public bool Touches(Box other, double gap) => Math.Abs(X - other.X) < (Width + other.Width) / 2 + gap && Math.Abs(Y - other.Y) < (Height + other.Height) / 2 + gap;

            public bool Holds(Box other, double gap) => Math.Abs(X - other.X) + other.Width / 2 + gap <= Width / 2 && Math.Abs(Y - other.Y) + other.Height / 2 + gap <= Height / 2;
        }

        /// <summary>Lugar possível: o que ele custa sozinho e os pontos da linha de chamada, que sai da ponta do texto.</summary>
        private sealed record Place(Box Box, List<Box> Leader, double Alone);

        public void Avoid(XYZ from, XYZ to) => _bars.Add(Around(view, middle, [from, to]));

        /// <summary>Ao lado da barra, sem sair da laje nem cobrir viga, abertura ou barra; longe dela, com linha de chamada.</summary>
        public void Beside(IndependentTag tag, XYZ from, XYZ to)
        {
            var (size, bar) = (SizeOf(tag), Around(view, middle, [from, to]));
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
                            places.Add(new(box, [], cost + Alone(box, [], _slabs)));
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
                            places.Add(new(box, line, cost + 15 + (on - start) * end / 2 + Alone(box, line, _slabs)));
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
                .Select(b => new Place(b, [], Alone(b, [], [slab]) + (Math.Abs(b.X - slab.X) + Math.Abs(b.Y - slab.Y)) / 10)).ToList()));
        }

        /// <summary>Escolhe o lugar de cada etiqueta e repassa todas, porque as primeiras não sabiam das seguintes.</summary>
        public void Arrange()
        {
            var chosen = new Place?[_labels.Count];
            for (var (round, changed) = (0, true); changed && round < 8; round++)
            {
                changed = false;
                for (var i = 0; i < chosen.Length; i++)
                {
                    var others = chosen.Where((c, k) => k != i && c is not null).ToList();
                    var best = _labels[i].Places.MinBy(p => p.Alone + others.Sum(o => Clash(p, o!)));
                    changed |= best != chosen[i];
                    chosen[i] = best;
                }
            }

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

        private double Alone(Box box, List<Box> leader, List<Box> rooms) => (rooms.Exists(r => r.Holds(box, Beam)) ? 0 : 400) + 400 * _openings.Count(o => o.Touches(box, 1))
            + 150 * _bars.Count(b => b.Touches(box, 0.5)) + 200 * _openings.Count(o => leader.Exists(p => o.Touches(p, 0))) + 10 * _bars.Count(b => leader.SkipLast(1).Any(p => b.Touches(p, 0.5)));

        private static double Clash(Place a, Place b) => (a.Box.Touches(b.Box, 1.5) ? 800 : 0) + (a.Leader.Exists(p => b.Box.Touches(p, 1)) ? 200 : 0)
            + (b.Leader.Exists(p => a.Box.Touches(p, 1)) ? 200 : 0) + (a.Leader.Exists(p => b.Leader.Exists(q => q.Touches(p, 1.5))) ? 100 : 0);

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

    private static List<Floor> OnLevel(Document doc, ElementId level) => ModelReader.Slabs(doc).Where(f => !ModelReader.IsFoundation(f) && f.LevelId == level).ToList();

    private static string NameOf(Floor floor) => $"Lajes {floor.Document.GetElement(floor.LevelId).Name}";

    private static string TableName(string name) => $"{name} - Ferros";
}
