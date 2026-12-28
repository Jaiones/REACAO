using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folha de uma viga já armada, com todos os trechos dela (ADR 0180, 10.1f), pela mesma regra da do pilar e no arranjo que o João escolheu, desenhada por <see cref="PieceSheets"/>: elevação
/// em 1:50 com as barras de cima destacadas acima dela e as de baixo, abaixo; faixas de estribo cotadas; à direita, em
/// 1:25, uma seção para cada seção e bitola de estribo da viga, com o estribo embaixo.
/// </summary>
public static class BeamSheet
{
    /// <summary>Papel (mm) entre uma barra destacada e a seguinte, com a etiqueta e os ganchos.</summary>
    private const double Row = 14;

    /// <summary>Número gravado na viga pelo Reação; nulo se o elemento não é viga ou não veio dele.</summary>
    internal static int? NumberOf(Element element) =>
        element is FamilyInstance { StructuralType: StructuralType.Beam } ? BarNumbers.Of(element) : null;

    /// <summary>Cria a folha da viga de número <paramref name="bar"/>; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    /// <returns>A folha e o que ficou para conferir.</returns>
    public static (ViewSheet Sheet, IReadOnlyList<string> Warnings) Create(Document doc, int bar, string number, string titleBlock = "") =>
        PieceSheets.CreateOne(doc, Kind(doc), bar, number, titleBlock);

    internal static PieceSheets.Kind Kind(Document doc) => new("V", "A viga", "da viga", "das vigas",
        (sheet, area, assembly, bar, beam, rebars, warnings) => Draw(doc, sheet, area, assembly, bar, beam, rebars, warnings));

    /// <summary>
    /// Os trechos da viga inteira, na ordem do eixo: os que têm a marca dela (V101) na mesma reta. O Revit tem um elemento por seção, e o
    /// modelo pode dividir a viga em cada apoio. Sem marca de viga, só o próprio elemento.
    /// </summary>
    internal static List<FamilyInstance> Pieces(Document doc, FamilyInstance beam)
    {
        static string MarkOf(Element b) => b.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "";
        var mark = MarkOf(beam);
        if (mark.Length < 2 || mark[0] != 'V' || !char.IsAsciiDigit(mark[1]) || beam.Location is not LocationCurve { Curve: Line line } || NumberOf(beam) is null)
            return [beam];
        var (along, from) = (line.Direction, line.GetEndPoint(0));
        if (along.X + along.Y < 0)
            along = -along;
        double At(FamilyInstance b) => (((LocationCurve)b.Location).Curve.GetEndPoint(0) + ((LocationCurve)b.Location).Curve.GetEndPoint(1)).DotProduct(along);
        bool Aligned(Line other)
        {
            var away = other.GetEndPoint(0) - from;
            return Math.Abs(other.Direction.DotProduct(along)) > 0.9999 && (away - along * away.DotProduct(along)).GetLength() < ModelReader.ToFeet(0.5);
        }

        return ModelReader.Bars(doc).Where(b => NumberOf(b) is not null && MarkOf(b) == mark && b.Location is LocationCurve { Curve: Line other } && Aligned(other)).OrderBy(At).ToList();
    }

    /// <summary>
    /// Barra com desvio curto, para não bater na vizinha no nó: os trechos do desvio têm poucos milímetros no papel, e as medidas deles saem umas
    /// sobre as outras. O comprimento está na etiqueta, e o desvio, no modelo.
    /// </summary>
    private static bool HasJog(Rebar rebar)
    {
        var axis = Axis(rebar);
        var steps = axis.Zip(axis.Skip(1), (a, b) => b - a).Where(d => d.GetLength() > 1e-6).ToList();
        return steps.Zip(steps.Skip(1), (a, b) => a.AngleTo(b)).Any(turn => turn is > 0.01 and < 0.6);
    }

    /// <summary>
    /// Pilares, vigas e lajes que entram no concreto da viga, num corte nativo da largura dela, na mesma escala. A vista da montagem só mostra a
    /// própria viga, e o trecho que o apoio ou a viga que chega nela recorta sairia vazio. Vai por baixo da elevação, para as barras continuarem à vista.
    /// </summary>
    /// <returns>Trechos que os apoios ocupam ao longo da vista, em pés.</returns>
    private static List<(double From, double To)> Supports(Document doc, ViewSheet sheet, RevitSheetArea area, View side, List<FamilyInstance> pieces, List<XYZ> corners, List<string> warnings)
    {
        const double Stub = 5, Widest = 1;
        var (along, look, slack) = (side.RightDirection, -side.ViewDirection, ModelReader.ToFeet(0.05));
        var (low, high) = FormSheet.Span(corners, along);
        var (bottom, top) = FormSheet.Span(corners, XYZ.BasisZ);
        var (front, back) = FormSheet.Span(corners, look);
        var own = pieces.Select(p => p.Id).ToHashSet();
        var around = corners;
        bool Close(Element bar)
        {
            using var box = bar.get_BoundingBox(null);
            return box is not null && Enumerable.Range(0, 3).All(i => box.Min[i] < around.Max(p => p[i]) + slack && box.Max[i] > around.Min(p => p[i]) - slack);
        }

        // A viga que para na face desta não a recorta.
        var bars = ModelReader.Bars(doc);
        // O que não veio do Reação, como a estrutura metálica do modelo de partida, não apoia a viga.
        var supports = bars.Where(b => !own.Contains(b.Id) && BarNumbers.Of(b) is not null && Close(b) && !(b.Location is LocationCurve { Curve: Line l } && Math.Abs(l.Direction.DotProduct(along)) > 0.9)).Select(b => (Bar: b, Points: Corners(b, hidden: true)))
            .Where(s => s.Points.Count > 0 && FormSheet.Span(s.Points, look) is var (near, far) && near < back - slack / 5 && far > front + slack / 5
                && FormSheet.Span(s.Points, XYZ.BasisZ) is var (from, to) && from < top + slack && to > bottom - slack
                && FormSheet.Span(s.Points, along) is var (left, right) && left < high + slack && right > low - slack).ToList();
        if (supports.Count == 0)
            return [];
        var name = side.Name + OfSupports;
        using (var views = new FilteredElementCollector(doc))
        {
            // A de uma folha apagada antes.
            if (views.OfClass(typeof(ViewSection)).FirstOrDefault(v => v.Name == name) is { } old)
                doc.Delete(old.Id);
        }

        var widest = ModelReader.ToFeet(Widest);
        var (start, end) = (Math.Max(low - widest, Math.Min(low, supports.Min(s => FormSheet.Span(s.Points, along).From))), Math.Min(high + widest, Math.Max(high, supports.Max(s => FormSheet.Span(s.Points, along).To))));
        var frame = Transform.Identity;
        // A vista olha para o eixo Z do volume; o X dele sai para a esquerda da vista.
        (frame.BasisX, frame.BasisY, frame.BasisZ) = (-along, XYZ.BasisZ, look);
        frame.Origin = Middle(corners) + along * ((start + end) / 2 - Middle(corners).DotProduct(along)) - look * ((back - front) / 2 - slack / 10);
        var (half, tall) = ((end - start) / 2 + slack / 5, (top - bottom) / 2 + Paper(Stub) * side.Scale);
        using var volume = new BoundingBoxXYZ { Transform = frame, Min = new XYZ(-half, -tall, 0), Max = new XYZ(half, tall, back - front - slack / 5) };
        var view = ViewSection.CreateSection(doc, SteelSheet.TypeOf(doc, ViewFamily.Section), volume);
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline, view.Scale) = (name, ViewDetailLevel.Fine, ViewDiscipline.Structural, side.Scale);
        PhaseOf(view, pieces[0]);
        view.CropBoxVisible = false;
        // A marca deste corte não interessa às plantas.
        view.get_Parameter(BuiltInParameter.SECTION_COARSER_SCALE_PULLDOWN_METRIC)?.Set(1);
        ElementId[] kept = [new(BuiltInCategory.OST_StructuralFraming), new(BuiltInCategory.OST_StructuralColumns), new(BuiltInCategory.OST_Floors)];
        foreach (var category in doc.Settings.Categories.Cast<Category>().Where(c => c.CategoryType is CategoryType.Model or CategoryType.Annotation && !kept.Contains(c.Id)).Select(c => c.Id).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        supports.ForEach(s => Paint(doc, view, s.Bar, ViewDetailLevel.Coarse));
        // A viga começa na face do pilar, e a laje pode parar dentro dele.
        around = [.. corners, .. corners.Select(p => p + along * (start - p.DotProduct(along))), .. corners.Select(p => p + along * (end - p.DotProduct(along)))];
        // A laje recorta o pilar: da mesma cor e sem contorno, ela completa o concreto dele.
        using (var floors = new FilteredElementCollector(doc))
        {
            foreach (var floor in floors.OfClass(typeof(Floor)).Where(Close).ToList())
            {
                Paint(doc, view, floor, ViewDetailLevel.Coarse);
                using var gray = new Color(192, 192, 192);
                using var plain = view.GetElementOverrides(floor.Id);
                view.SetElementOverrides(floor.Id, plain.SetProjectionLineColor(gray).SetCutLineColor(gray));
            }
        }

        doc.Regenerate();
        var shown = supports.Select(s => s.Bar.Id).ToHashSet();
        FormSheet.Hide(view, bars.Select(b => b.Id).Where(id => !shown.Contains(id)).ToHashSet());
        var port = Viewport.Create(doc, sheet.Id, view.Id, At(area, area.Width / 2, area.Height / 2));
        PieceSheets.ChangeTitle(doc, port, "Sem título", warnings);
        doc.GetElement(port.GetTypeId()).get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_LABEL)?.Set(0);
        return supports.ConvertAll(s => FormSheet.Span(s.Points, along));
    }

    /// <summary>Fim do nome da vista dos apoios, que acompanha a elevação.</summary>
    internal const string OfSupports = " - apoios";

    private static void Draw(Document doc, ViewSheet sheet, RevitSheetArea area, ElementId assembly, int bar, Element beam, List<Rebar> rebars, List<string> warnings)
    {
        if (beam.Location is not LocationCurve { Curve: Line line } || Math.Abs(line.Direction.Z) > 1e-3)
            throw new InvalidOperationException($"A viga {bar} não é reta e horizontal: a folha ainda não atende esse caso.");
        const double Left = 30, SectionMargin = 8, Label = 48;
        var pieces = beam is FamilyInstance one ? Pieces(doc, one) : [];
        var corners = pieces.SelectMany(p => WholeCorners(p, line.Direction)).ToList();
        var stirrups = rebars.Where(IsTransverse).ToList();
        var middle = Middle(corners);
        var bars = rebars.Except(stirrups).OrderBy(r => MarkOf(r).Length).ThenBy(MarkOf, StringComparer.Ordinal).ToList();
        var above = bars.Where(r => Height(r) > middle.Z).ToList();
        var below = bars.Except(above).ToList();
        var ends = bars.SelectMany(r => Axis(r)).ToList();
        var name = $"Viga {bar}";
        var along = line.Direction;
        // Um corte por seção e bitola de estribo, no meio da faixa mais comprida; o Revit só desdobra o estribo que aparece no corte.
        var cuts = stirrups.GroupBy(s => (doc.GetElement(s.GetHostId()).GetTypeId(), s.GetTypeId())).Select(g => (Bands: g.ToList(), Band: g.MaxBy(s => Range(s, along) is var (from, to) ? to - from : 0)!)).ToList();
        View Facing(string title, int scale, ViewDetailLevel level, IEnumerable<XYZ> crop, double margin, Func<View, bool> fits, params AssemblyDetailViewOrientation[] options)
        {
            var view = RebarSheet.Facing(doc, assembly, name, title, scale, level, beam, rebars, crop, margin, fits, options);
            pieces.ForEach(p => Paint(doc, view, p, level));
            return view;
        }

        // Na viga comprida os cortes ficam uns sobre os outros, se com isso ela sai em escala maior.
        int CutScale(double height) => ScaleFor(height, 100, 25, 50);
        int Fitting(int columns) => ScaleFor(Extent(corners, along), area.Width - Left - 70 - 55 * columns, 50, 75, 100, 125, 150);
        // Título, cotas, etiqueta e folga; mais a seção e o estribo, que cabe nela.
        var step = 65 + cuts.Select(c => Extent(WholeCorners((FamilyInstance)doc.GetElement(c.Band.GetHostId()), line.Direction), XYZ.BasisZ)).Select(h => 2 * Millimeters(h) / CutScale(h)).DefaultIfEmpty(0).Max();
        var most = Math.Max(1, (int)((area.Height - 60) / step));
        var scale = Fitting((cuts.Count + most - 1) / most);
        var columns = Enumerable.Range(1, Math.Max(1, cuts.Count)).Last(c => c * most >= cuts.Count && Fitting(c) == scale);
        var side = Facing("Elevação", scale, ViewDetailLevel.Coarse, [.. corners, .. ends], 1, v => Math.Abs(v.RightDirection.DotProduct(along)) > 0.99,
            AssemblyDetailViewOrientation.ElevationFront, AssemblyDetailViewOrientation.ElevationRight);
        side.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set($"V{bar}");
        along = side.RightDirection;
        // Na elevação, só o primeiro e o último estribo de cada faixa: a cota da faixa sai de um ao outro, e não de um em um.
        foreach (var set in stirrups.Where(r => r.CanApplyPresentationMode(side)))
            set.SetPresentationMode(side, RebarPresentationMode.FirstLast);
        doc.Regenerate();

        double PaperOf(double feet, View view) => Millimeters(feet) / view.Scale;
        var faces = pieces.SelectMany(Faces).ToList();
        var style = DimensionStyle(doc, "Reação cm", 0.1);
        var (details, plain) = (DetailType(doc, warnings), DetailType(doc, warnings, lengths: false));
        var tag = TagType(doc, "viga", warnings);
        var (length, height) = (PaperOf(Extent(corners, along), side), PaperOf(Extent(corners, XYZ.BasisZ), side));

        // Lugar da barra destacada na linha dela, ou o da etiqueta, se for mais comprida.
        (double From, double To) Span(Rebar rebar)
        {
            var at = Axis(rebar).Select(p => p.DotProduct(along)).ToList();
            var (center, half) = ((at.Min() + at.Max()) / 2, Math.Max(at.Max() - at.Min(), Paper(Label) * side.Scale) / 2);
            return (center - half, center + half);
        }

        // A barra mais comprida fica na linha mais longe da viga; as que não se cruzam dividem a mesma linha.
        List<List<Rebar>> Rows(List<Rebar> bars)
        {
            var (rows, gap) = (new List<List<Rebar>>(), Paper(12) * side.Scale);
            foreach (var rebar in bars.OrderByDescending(b => Span(b).To - Span(b).From))
            {
                var (from, to) = Span(rebar);
                if (rows.Find(w => w.TrueForAll(o => Span(o).To + gap < from || Span(o).From - gap > to)) is { } free)
                    free.Add(rebar);
                else
                    rows.Add([rebar]);
            }

            return rows;
        }

        // O detalhe é centrado com as pernas, e o Revit põe a medida do lado de fora da dobra: a etiqueta vai do outro lado da linha.
        (double Straight, bool Up, double Leg) Legs(Rebar rebar)
        {
            var axis = Axis(rebar);
            // A barra que dobra na horizontal sai deitada, com o lado de quem olha para cima.
            var flat = Extent(axis, XYZ.BasisZ) < ModelReader.ToFeet(0.001);
            var way = flat ? side.ViewDirection : XYZ.BasisZ;
            var (tall, longest) = (Extent(axis, way), Longest(rebar));
            var straight = (longest.GetEndPoint(0) + longest.GetEndPoint(1)).DotProduct(way) / 2 - Middle(axis).DotProduct(way);
            var up = straight < -ModelReader.ToFeet(0.02);
            // Se ela desvia para esse lado, as medidas ficam embaixo.
            if (flat && Math.Abs(straight) <= ModelReader.ToFeet(0.02))
                up = axis.Select(p => (p - axis[0]).DotProduct(side.ViewDirection)).FirstOrDefault(d => Math.Abs(d) > ModelReader.ToFeet(0.001)) > 0;
            // O U deitado tem medida dos dois lados.
            var steps = axis.Zip(axis.Skip(1), (a, b) => b - a).Where(d => d.GetLength() > 1e-6).Select(d => d.Normalize()).ToList();
            if (!HasJog(rebar) && steps.Exists(d => d.DotProduct(steps[0]) < -0.9))
                return (straight, up, PaperOf(tall, side) + 4);
            // Na barra mais curta que a etiqueta, as pernas e a medida delas ficam no caminho: a etiqueta vai além das pernas.
            return (straight, up, PaperOf(Extent(axis, along), side) < Label + 8 ? PaperOf(tall, side) : 0);
        }

        // Da primeira linha para baixo, com a folga que a etiqueta afastada pede do lado dela.
        List<double> Levels(List<List<Rebar>> rows)
        {
            double Room(List<Rebar> row, bool up) => row.Select(Legs).Where(l => l.Up == up).Select(l => l.Leg).DefaultIfEmpty(0).Max();
            // Do meio do desenho da barra até onde vão a medida e a etiqueta, para cima e para baixo.
            (double Top, double Bottom) Reach(Rebar rebar)
            {
                var (straight, up, leg) = Legs(rebar);
                var (run, half) = (PaperOf(straight, side), Math.Max(PaperOf(Extent(Axis(rebar), XYZ.BasisZ), side), PaperOf(Extent(Axis(rebar), side.ViewDirection), side)) / 2);
                var (tag, measure) = (3.5 + leg + 1.5, 4.5);
                return (Math.Max(half, up ? run + tag : run + measure), Math.Max(half, up ? measure - run : tag + 1 - run));
            }

            var levels = new List<double>();
            for (var i = 0; i < rows.Count; i++)
                levels.Add(i == 0 ? 0 : levels[i - 1] + Math.Max(Row + Room(rows[i - 1], false) + Room(rows[i], true), 1.5 + rows[i - 1].Max(b => Reach(b).Bottom) + rows[i].Max(b => Reach(b).Top)));
            return levels;
        }

        var (upper, lower) = (Rows(above), Rows(below));
        lower.Reverse();
        var (upperLevels, lowerLevels) = (Levels(upper), Levels(lower));
        // Acima do balão do corte: a caixa dele passa dos 16 mm que se veem, e a etiqueta que a toca sai de baixo da barra.
        var over = height / 2 + 34 + upperLevels.LastOrDefault();
        // Papel que barras e etiquetas passam da viga em cada ponta.
        var spans = bars.ConvertAll(Span);
        var (before, after) = spans.Count == 0 ? (0, 0) : (PaperOf(Math.Max(0, corners.Min(p => p.DotProduct(along)) - spans.Min(p => p.From)), side), PaperOf(Math.Max(0, spans.Max(p => p.To) - corners.Max(p => p.DotProduct(along))), side));
        var (x, y) = (Left + before + length / 2, area.Height - 50 - over);
        // Antes da elevação: na folha, a vista que entra depois fica por cima.
        var supports = new List<(double From, double To)>();
        Try(warnings, $"Apoios da viga {bar}", () => supports = Supports(doc, sheet, area, side, pieces, corners, warnings));
        var place = Place(doc, sheet, area, side, middle, x, y, $"V{bar}", length / 2, -(over + 12));
        void Lay(Rebar rebar, double up)
        {
            var (from, to) = Span(rebar);
            var at = InPlane(side, middle) + along * ((from + to) / 2 - middle.DotProduct(along)) + XYZ.BasisZ * (Paper(up) * side.Scale);
            Bend(doc, side, rebar, HasJog(rebar) ? plain : details, at, warnings);
            var (straight, legsUp, leg) = Legs(rebar);
            // Cada conjunto tem o desenho dele, com a quantidade dele; o total da posição está na tabela.
            Tag(doc, side, rebar, tag, at + XYZ.BasisZ * (straight + Paper(legsUp ? 3.5 + leg : -4.5 - leg) * side.Scale), TagOrientation.Horizontal, warnings);
        }

        for (var i = 0; i < upper.Count; i++)
            upper[i].ForEach(b => Lay(b, over - upperLevels[i]));
        // Abaixo da seta do corte.
        Dimension(doc, side, beam, corners, faces, along, -XYZ.BasisZ, 21, style, "comprimento", warnings, pieces);
        var labels = Zones(doc, side, corners, stirrups, along, -XYZ.BasisZ, 29, style, warnings, length: true);
        // A de baixo mais comprida fecha o desenho: as linhas descem da mais curta para ela.
        for (var i = 0; i < lower.Count; i++)
            lower[i].ForEach(b => Lay(b, -(height / 2 + 47 + labels + lowerLevels[i])));
        side.CropBoxActive = false;
        doc.Regenerate();
        place();

        // À direita, as seções com as cotas e, embaixo de cada uma, o estribo.
        var (first, across, placed) = (Left + before + length + after + 45, 0.0, 0);
        var sections = new List<(View View, XYZ At)>();
        var ordered = cuts.OrderBy(c => Range(c.Band, along) is var (f, t) ? f + t : 0).ToList();
        // Cada corte no meio da faixa dele; os vizinhos se afastam dentro das faixas até caber a letra entre os dois.
        var stations = ordered.ConvertAll(c => Range(c.Band, along) is var (f, t) ? (f + t) / 2 : 0);
        for (var i = 1; i < stations.Count; i++)
        {
            var room = Paper(18) * side.Scale;
            var back = Math.Clamp(room - (stations[i] - stations[i - 1]), 0, Math.Max(0, stations[i - 1] - Math.Max(Range(ordered[i - 1].Band, along).From, i > 1 ? stations[i - 2] + room : double.MinValue)));
            stations[i - 1] -= back;
            stations[i] += Math.Clamp(room - (stations[i] - stations[i - 1]), 0, Range(ordered[i].Band, along).To - stations[i]);
        }

        // A marca do corte fica no vão, fora do pilar e da viga que chega.
        for (var i = 0; i < stations.Count; i++)
        {
            var (at, (from, to)) = (stations[i], Range(ordered[i].Band, along));
            // Com a seta e a letra, que passam uns 14 mm da linha; no vão curto, só a linha.
            foreach (var clear in new[] { 14, 3 }.Select(mm => Paper(mm) * side.Scale))
            {
                if (!supports.Exists(s => at > s.From - clear && at < s.To + clear))
                    break;
                if (RevitFormPieces.Free(from, to, supports.Select(s => (s.From - clear, s.To + clear)), 0) is { Count: > 0 } free)
                {
                    stations[i] = free.Select(f => Math.Clamp(at, f.From, f.To)).MinBy(p => Math.Abs(p - at));
                    break;
                }
            }
        }

        foreach (var ((bands, band), center) in ordered.Zip(stations))
        {
            var piece = pieces.Find(p => p.Id == band.GetHostId())!;
            var (own, sides) = (WholeCorners(piece, line.Direction), Faces(piece));
            var station = Middle(own) + along * (center - Middle(own).DotProduct(along));
            var letter = CutLetter(doc, sheet);
            var section = Facing($"Seção {letter}-{letter}", CutScale(Extent(own, XYZ.BasisZ)), ViewDetailLevel.Fine, own, SectionMargin,
                v => Math.Abs(v.ViewDirection.DotProduct(along)) > 0.99, AssemblyDetailViewOrientation.DetailSectionA, AssemblyDetailViewOrientation.DetailSectionB);
            sections.Add((section, station));
            // O corte nasce no meio da montagem, mesmo com a origem dela em outro lugar; o que anda é a marca dele, que tem o nome da vista.
            doc.Regenerate();
            using (var viewers = new FilteredElementCollector(doc))
            {
                var axis = section.ViewDirection;
                if (viewers.OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().FirstOrDefault(e => e.Name == section.Name && e.Id != section.Id) is { } viewer)
                    ElementTransformUtils.MoveElement(doc, viewer.Id, axis * (station - section.Origin).DotProduct(axis));
            }

            var cut = new ElementId(BuiltInCategory.OST_Sections);
            if (section.CanCategoryBeHidden(cut))
                section.SetCategoryHidden(cut, true);
            // Só o que passa no corte e o estribo seguinte; sem isso a seção mostra as barras e os ganchos até a ponta da viga.
            section.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING)?.Set(1);
            section.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)?.Set(ModelReader.ToFeet(0.20));
            doc.Regenerate();
            var (wide, high) = (PaperOf(Extent(own, section.RightDirection), section), PaperOf(Extent(own, XYZ.BasisZ), section));
            if (placed % columns == 0)
                across = first;
            Place(doc, sheet, area, section, station, across + wide / 2, columns >= cuts.Count ? y : area.Height - 72 - high / 2 - placed / columns * step, letter, wide / 2, -(high / 2 + 12));
            placed++;
            Dimension(doc, section, piece, own, sides, section.RightDirection, -XYZ.BasisZ, 7, style, "largura", warnings);
            Dimension(doc, section, piece, own, sides, XYZ.BasisZ, -section.RightDirection, 7, style, "altura", warnings);
            var half = PaperOf(Extent(Axis(band), XYZ.BasisZ), section) / 2;
            var at = InPlane(section, station) - XYZ.BasisZ * (Paper(high / 2 + 18 + half) * section.Scale);
            Bend(doc, section, band, details, at, warnings);
            // Com mais de uma faixa, a quantidade da etiqueta seria só a da primeira; o total está na tabela.
            Tag(doc, section, band, bands.Count == 1 ? tag : TagType(doc, "chamada", warnings), at - XYZ.BasisZ * (Paper(half + 10) * section.Scale), TagOrientation.Horizontal, warnings);
            across += wide + 45;
        }

        foreach (var (view, at) in sections.Where(s => Math.Abs((s.View.Origin - s.At).DotProduct(along)) > ModelReader.ToFeet(0.02)))
            warnings.Add($"{view.Name}: o corte ficou a {Math.Abs(Millimeters((view.Origin - at).DotProduct(along))):0} mm do lugar dela na faixa de estribos. Confira.");
    }
}
