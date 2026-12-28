using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// Partes comuns das folhas de armação (ADR 0180, 10.1f), todas com elementos do Revit ligados ao modelo: montagem, vista,
/// detalhe de dobra, etiqueta, faixa de estribos, cota e tabela de ferros. Nada é linha ou texto solto (regra do João).
/// </summary>
internal static class RebarSheet
{
    internal const int SectionScale = 20;

    /// <summary>Largura de papel (mm) para o detalhe de dobra de um estribo com a etiqueta embaixo.</summary>
    internal const double ShapeColumn = 44;

    /// <summary>Família de etiqueta com quantidade, marca, bitola e comprimento; sem ela, vale a padrão do projeto.</summary>
    private const string TagFamily = "Reação Vergalhão";

    /// <summary>Monta a peça com os vergalhões dela, em transações próprias.</summary>
    /// <param name="with">Outros elementos da montagem, como as estacas do bloco.</param>
    internal static ElementId Assemble(Document doc, string the, IReadOnlyList<Element> pieces, int bar, List<string> warnings, IEnumerable<ElementId>? with = null)
    {
        var rebars = RebarWriter.Existing(doc, pieces.Select(p => p.Id).ToHashSet());
        if (rebars.Count == 0)
            throw new InvalidOperationException($"{the} {bar} não tem armadura do Reação. Receba o pacote com armadura antes.");
        if (pieces.Any(p => p.AssemblyInstanceId != ElementId.InvalidElementId))
            throw new InvalidOperationException($"{the} {bar} já está numa montagem. Desfaça a montagem antes de criar a folha.");
        if (pieces[0] is FamilyInstance { StructuralType: StructuralType.Beam })
            Do(doc, "Junção com a laje", () => pieces.ToList().ForEach(p => Whole(doc, p, warnings)));
        AssemblyInstance? assembly = null;
        Do(doc, "Montagem", () => assembly = AssemblyInstance.Create(doc, [.. pieces.Select(p => p.Id), .. rebars, .. with ?? []], pieces[0].Category.Id));
        if (Equal(doc, assembly!) is not null)
        {
            // Duas montagens iguais em tudo menos na categoria do nome são tipos diferentes.
            Do(doc, "Categoria do nome", () => assembly!.NamingCategoryId = new ElementId(BuiltInCategory.OST_Rebar));
            if (Equal(doc, assembly!) is { } twin)
                throw new InvalidOperationException($"{the} {bar} é igual à montagem {twin.AssemblyTypeName}, e o Revit daria as vistas de uma à outra. Apague a folha e a montagem dela e crie a folha com as duas juntas.");
        }

        // O Revit dá à montagem um nome de série; o da peça só vale se ela não divide o tipo com outra igual.
        Do(doc, "Nome da montagem", () =>
        {
            using var others = new FilteredElementCollector(doc);
            if (others.OfClass(typeof(AssemblyInstance)).Count(a => a.GetTypeId() == assembly!.GetTypeId()) == 1)
                Try(warnings, "Nome da montagem", () => assembly!.AssemblyTypeName = $"{char.ToUpperInvariant(the[2])}{the[3..]} {bar}");
        });
        return assembly!.Id;
    }

    /// <summary>Outra montagem do projeto que o Revit considera igual a esta.</summary>
    private static AssemblyInstance? Equal(Document doc, AssemblyInstance assembly)
    {
        using var others = new FilteredElementCollector(doc);
        return others.OfClass(typeof(AssemblyInstance)).Cast<AssemblyInstance>().FirstOrDefault(a => a.Id != assembly.Id && a.NamingCategoryId == assembly.NamingCategoryId
            && AssemblyInstance.CompareAssemblyInstances(a, assembly) is AssemblyDifferenceNone);
    }

    /// <summary>
    /// A laje unida tira o topo da viga, e o corte sairia com o estribo fora do concreto. Invertida a ordem da junção, a viga fica
    /// inteira e a laje perde o encontro. O pilar também passa à frente da laje: com ele atrás dela e à frente da viga, o nó ficaria com um vazio.
    /// A viga que termina nesta para na face dela.
    /// </summary>
    internal static void Whole(Document doc, Element host, List<string> warnings)
    {
        void Ahead(Element first, Element second)
        {
            if (JoinGeometryUtils.IsCuttingElementInJoin(doc, second, first))
                Try(warnings, "Ordem das junções", () => JoinGeometryUtils.SwitchJoinOrder(doc, second, first));
        }

        // A viga que chega na emenda de dois trechos também termina no meio desta: vale a linha inteira dela.
        var run = host is FamilyInstance beam ? BeamSheet.Pieces(doc, beam).Select(p => ((LocationCurve)p.Location).Curve).SelectMany(c => new[] { c.GetEndPoint(0), c.GetEndPoint(1) }).ToList() : [];
        List<Element> Joined(Element element) => JoinGeometryUtils.GetJoinedElements(doc, element).Select(doc.GetElement).ToList();
        foreach (var other in Joined(host))
        {
            if (other is Floor)
            {
                Ahead(host, other);
                Joined(other).OfType<FamilyInstance>().Where(c => c.StructuralType == StructuralType.Column).ToList().ForEach(c => Ahead(c, other));
            }
            else if (other is FamilyInstance { StructuralType: StructuralType.Beam, Location: LocationCurve { Curve: Line line } } && host.Location is LocationCurve { Curve: Line own }
                && Enumerable.Range(0, 2).Any(i => EndsInside(line.GetEndPoint(i), own.Direction)))
            {
                Ahead(host, other);
            }
        }

        bool EndsInside(XYZ end, XYZ along)
        {
            var (from, to) = FormSheet.Span(run, along);
            var (at, slack) = (end.DotProduct(along), ModelReader.ToFeet(0.3));
            var away = end - run[0] - along * (end - run[0]).DotProduct(along);
            return at > from + slack && at < to - slack && new XYZ(away.X, away.Y, 0).GetLength() < ModelReader.ToFeet(0.05);
        }
    }

    /// <summary>Vista da montagem com concreto e armadura pintados, recortada em volta dos pontos.</summary>
    internal static View Detail(Document doc, ElementId assembly, AssemblyDetailViewOrientation from, string name, string title, int scale, ViewDetailLevel rebar,
        Element host, List<Rebar> rebars, IEnumerable<XYZ> crop, double margin = 1)
    {
        var view = AssemblyViewUtils.CreateDetailSection(doc, assembly, from);
        PhaseOf(view, host);
        (view.Name, view.Scale, view.DetailLevel) = ($"{name} - {title}", scale, ViewDetailLevel.Fine);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title.ToUpperInvariant());
        Paint(doc, view, host, rebar);
        foreach (var r in rebars)
            r.SetUnobscuredInView(view, true);
        Crop(view, crop, margin);
        return view;
    }

    /// <summary>A vista nova nem sempre nasce na fase da estrutura, e aí sai só com os eixos.</summary>
    internal static void PhaseOf(View view, Element host) => view.get_Parameter(BuiltInParameter.VIEW_PHASE)?.Set(host.CreatedPhaseId);

    /// <summary>
    /// Como <see cref="Detail"/>, na primeira das orientações que olha para o lado certo: a da montagem depende da família e do
    /// giro da peça.
    /// </summary>
    internal static View Facing(Document doc, ElementId assembly, string name, string title, int scale, ViewDetailLevel rebar, Element host, List<Rebar> rebars, IEnumerable<XYZ> crop,
        double margin, Func<View, bool> fits, params AssemblyDetailViewOrientation[] options)
    {
        foreach (var option in options)
        {
            var probe = AssemblyViewUtils.CreateDetailSection(doc, assembly, option);
            doc.Regenerate();
            var good = fits(probe);
            doc.Delete(probe.Id);
            if (good)
                return Detail(doc, assembly, option, name, title, scale, rebar, host, rebars, crop, margin);
        }

        throw new InvalidOperationException($"{name}: o Revit não criou a vista {title}.");
    }

    /// <summary>Detalhe de dobra nativo da barra, em escala, centrado no ponto.</summary>
    internal static void Bend(Document doc, View view, Rebar rebar, RebarBendingDetailType type, XYZ at, List<string> warnings) => Bend(doc, view, [rebar], type, at, warnings);

    /// <summary>
    /// O mesmo, da primeira barra da posição que o Revit aceitar: no corte ele recusa o conjunto que fica inteiro de um
    /// dos lados do plano, conforme o lado.
    /// </summary>
    /// <returns>A barra aceita e o lugar dela no conjunto, para a etiqueta; a primeira, se nenhuma foi aceita.</returns>
    internal static (Rebar Bar, int Index) Bend(Document doc, View view, IEnumerable<Rebar> mark, RebarBendingDetailType type, XYZ at, List<string> warnings)
    {
        var bars = mark.SelectMany(r => new[] { 0, r.NumberOfBarPositions - 1 }.Distinct().Select(i => (Bar: r, Index: i))).ToList();
        var refused = "";
        foreach (var (bar, index) in bars)
        {
            try
            {
                RebarBendingDetail.Create(doc, view.Id, bar.Id, index, type, at, 0);
                return (bar, index);
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                refused = e.Message;
            }
        }

        warnings.Add($"Detalhe de dobra de {MarkOf(bars[0].Bar)} em {view.Name}: {refused}");
        return bars[0];
    }

    /// <summary>
    /// Desdobra na planta uma barra de pé. O Revit a deita na direção em que ela corre, com o que sobe à esquerda; aqui essa direção
    /// vira <paramref name="along"/>.
    /// </summary>
    /// <param name="index">Barra do conjunto: o Revit só desdobra a que aparece na vista.</param>
    internal static void BendAlong(Document doc, View view, Rebar rebar, RebarBendingDetailType type, XYZ at, XYZ along, List<string> warnings, int index = 0) =>
        Try(warnings, $"Detalhe de dobra de {MarkOf(rebar)}", () =>
        {
            var axis = Axis(rebar);
            var runs = axis[^1] - axis[0];
            runs = (runs - view.ViewDirection * runs.DotProduct(view.ViewDirection)).Normalize();
            var angle = Math.Atan2(view.ViewDirection.DotProduct(runs.CrossProduct(along)), runs.DotProduct(along));
            RebarBendingDetail.Create(doc, view.Id, rebar.Id, index, type, at, Math.Abs(angle) < 1e-6 ? 0 : angle);
        });

    /// <summary>Etiqueta da posição numa barra só, sem linha de chamada se não for pedida: em várias o Revit não soma e mostra "varia" por décimos de milímetro. O total está na tabela.</summary>
    /// <returns>Nulo se o Revit não a criou; o motivo fica nos avisos.</returns>
    internal static IndependentTag? Tag(Document doc, View view, Rebar rebar, ElementId type, XYZ at, TagOrientation orientation, List<string> warnings, bool leader = false, int index = 0)
    {
        IndependentTag? tag = null;
        Try(warnings, $"Etiqueta de {MarkOf(rebar)}", () =>
        {
            // Desde o Revit 2023 a etiqueta marca o subelemento, não o conjunto, e some se ele não aparece na vista.
            tag = IndependentTag.Create(doc, type, view.Id, rebar.GetSubelements()[index].GetReference(), leader, orientation, at);
            tag.TagHeadPosition = at;
        });
        return tag;
    }

    /// <summary>As colunas e a soma por posição de uma tabela de vergalhões; no resumo, por bitola.</summary>
    /// <param name="width">Largura da tabela no papel, em mm.</param>
    internal static void Fill(ViewSchedule table, string name, List<string> warnings, bool summary = false, double width = 100)
    {
        table.Name = name;
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField? Column(BuiltInParameter parameter, string heading, double millimeters, ForgeTypeId? unit = null, double accuracy = 1, bool total = false)
        {
            if (available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) is not { } source)
            {
                warnings.Add($"Tabela de ferros: o Revit não tem o campo {heading}.");
                return null;
            }

            var field = definition.AddField(source);
            (field.ColumnHeading, field.SheetColumnWidth, field.HorizontalAlignment) = (heading, Paper(millimeters * width / 100), ScheduleHorizontalAlignment.Center);
            if (total && field.CanTotal())
                field.DisplayType = ScheduleFieldDisplayType.Totals;
            if (unit is not null)
            {
                using var format = new FormatOptions(unit) { Accuracy = accuracy };
                field.SetFormatOptions(format);
            }

            return field;
        }

        var mark = summary ? null : Column(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK, "N", 11);
        var type = Column(BuiltInParameter.ELEM_TYPE_PARAM, "Bitola e aço", summary ? 60 : 29);
        if (!summary)
        {
            Column(BuiltInParameter.REBAR_ELEM_QUANTITY_OF_BARS, "Quant.", 18, total: true);
            // As barras de uma posição variam milímetros, e o Revit escreveria "varia".
            if (Column(BuiltInParameter.REBAR_ELEM_LENGTH, "Comp. (cm)", 22, UnitTypeId.Centimeters) is { } each && each.CanDisplayMinMax())
                each.DisplayType = ScheduleFieldDisplayType.Max;
        }

        Column(BuiltInParameter.REBAR_ELEM_TOTAL_LENGTH, "Total (m)", summary ? 40 : 20, UnitTypeId.Meters, 0.01, total: true);
        foreach (var field in new[] { mark, type }.OfType<ScheduleField>())
            definition.AddSortGroupField(new ScheduleSortGroupField(field.FieldId));
        definition.IsItemized = false;
        Letter(table);
    }

    /// <summary>Letra das tabelas, como nas pranchas do João: a padrão do projeto é grande para as colunas.</summary>
    internal static void Letter(ViewSchedule table)
    {
        var doc = table.Document;
        ElementId Type(double size)
        {
            var name = $"Reação {size:0.0} mm";
            using var collector = new FilteredElementCollector(doc);
            var types = collector.OfClass(typeof(TextNoteType)).Cast<TextNoteType>().ToList();
            if (types.Find(t => t.Name == name) is { } ready)
                return ready.Id;
            var type = types[0].Duplicate(name);
            type.get_Parameter(BuiltInParameter.TEXT_FONT)?.Set(Font);
            type.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Paper(size));
            foreach (var plain in new[] { BuiltInParameter.TEXT_STYLE_BOLD, BuiltInParameter.TEXT_STYLE_ITALIC, BuiltInParameter.TEXT_STYLE_UNDERLINE })
                type.get_Parameter(plain)?.Set(0);
            type.get_Parameter(BuiltInParameter.TEXT_WIDTH_SCALE)?.Set(1.0);
            return type.Id;
        }

        (table.TitleTextTypeId, table.HeaderTextTypeId, table.BodyTextTypeId) = (Type(3), Type(2), Type(2));
    }

    internal const string Font = "Arial";

    /// <summary>Concreto cinza e armadura azul.</summary>
    internal static void Paint(Document doc, View view, Element host, ViewDetailLevel rebar)
    {
        using var collector = new FilteredElementCollector(doc);
        var solid = collector.OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill)?.Id ?? ElementId.InvalidElementId;
        using Color gray = new(192, 192, 192), black = new(0, 0, 0), blue = new(0, 0, 255);
        using var concrete = new OverrideGraphicSettings();
        concrete.SetSurfaceForegroundPatternId(solid).SetSurfaceForegroundPatternColor(gray).SetCutForegroundPatternId(solid).SetCutForegroundPatternColor(gray)
            .SetProjectionLineColor(black).SetCutLineColor(black).SetProjectionLineWeight(1).SetCutLineWeight(1);
        view.SetElementOverrides(host.Id, concrete);
        using var steel = new OverrideGraphicSettings();
        steel.SetProjectionLineColor(blue).SetCutLineColor(blue).SetProjectionLineWeight(1).SetCutLineWeight(1).SetDetailLevel(rebar);
        view.SetCategoryOverrides(new ElementId(BuiltInCategory.OST_Rebar), steel);
    }

    /// <summary>Anotação nativa de várias armaduras, uma por conjunto de estribos distribuídos em <paramref name="along"/>, a <paramref name="away"/> mm da peça do lado pedido.</summary>
    /// <returns>Papel (mm) a mais que as etiquetas descem, em faixas curtas em que elas não cabem lado a lado.</returns>
    internal static double Zones(Document doc, View view, List<XYZ> corners, List<Rebar> stirrups, XYZ along, XYZ side, double away, DimensionType style, List<string> warnings, bool length = false)
    {
        var tag = TagType(doc, "faixa", warnings);
        MultiReferenceAnnotationType TypeOf(bool cota)
        {
            var name = cota ? "Reação faixa cotada" : "Reação faixa";
            using var collector = new FilteredElementCollector(doc);
            var types = collector.OfClass(typeof(MultiReferenceAnnotationType)).Cast<MultiReferenceAnnotationType>().ToList();
            if (types.FirstOrDefault(t => t.Name == name) is not { } type)
            {
                type = (MultiReferenceAnnotationType)(types.FirstOrDefault(t => t.ReferenceCategoryId == new ElementId(BuiltInCategory.OST_Rebar)) ?? MultiReferenceAnnotationType.CreateDefault(doc)).Duplicate(name);
                (type.DimensionStyleId, type.ShowDimensionText, type.GroupTagHeads) = (style.Id, cota, true);
            }

            if (type.IsAllowedTagType(tag))
                type.TagTypeId = tag;
            return type;
        }

        // O texto de vãos iguais sai da fórmula de igualdade do estilo, que ignora a unidade dele e escrevia em mm.
        if (length)
        {
            Try(warnings, "Comprimento das faixas em cm", () =>
            {
                using var centimeters = new FormatOptions(UnitTypeId.Centimeters) { Accuracy = 0.1, SuppressTrailingZeros = true };
                using var total = new DimensionEqualityLabelFormatting(0, "", LabelType.TotalLength, "", centimeters);
                style.SetEqualityFormula([total]);
            });
        }

        // "12 N11 c/12.5" em letra de 2 mm, com a folga; o número da posição ainda muda quando a folha fecha.
        double WidthOf(Rebar set) => 1.65 * $"{set.NumberOfBarPositions} N11 c/{Math.Round(Millimeters(set.MaxSpacing) / 10, 1)}".Length + 2;
        var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(away) * view.Scale);
        var sets = stirrups.OrderBy(s => Range(s, along).From).ToList();
        // Só a viga tem as faixas em fila, com etiquetas que podem se encostar.
        var middles = sets.ConvertAll(s => Range(s, along) is var (f, t) ? (f + t) / 2 : 0);
        var labels = length ? RevitZoneLabels.Place(middles.ConvertAll(m => Millimeters(m) / view.Scale), sets.ConvertAll(WidthOf)) : middles.ConvertAll(m => (At: Millimeters(m) / view.Scale, Row: 0));
        foreach (var (set, label) in sets.Zip(labels))
        {
            var (from, to) = Range(set, along);
            // Na faixa curta a cota encostaria na vizinha, e a quantidade e o espaçamento da etiqueta já a dão.
            var type = TypeOf(length && to - from > Paper(8) * view.Scale);
            Try(warnings, $"Faixa de {MarkOf(set)}", () =>
            {
                using var options = new MultiReferenceAnnotationOptions(type)
                {
                    DimensionLineDirection = along,
                    DimensionPlaneNormal = view.ViewDirection,
                    DimensionLineOrigin = origin,
                    TagHeadPosition = origin + along * (Paper(label.At) * view.Scale - origin.DotProduct(along)) + side * (Paper(RevitZoneLabels.First + label.Row * RevitZoneLabels.Line) * view.Scale),
                };
                options.SetElementsToDimension([set.Id]);
                var annotation = MultiReferenceAnnotation.Create(doc, view.Id, options);
                if (doc.GetElement(annotation.TagId) is IndependentTag head)
                    head.TagOrientation = Math.Abs(along.Z) > 0.7 ? TagOrientation.Vertical : TagOrientation.Horizontal;
            });
        }

        return labels.Select(l => l.Row).DefaultIfEmpty(0).Max() * RevitZoneLabels.Line;
    }

    /// <summary>Tipos de etiqueta da categoria no projeto, com os da família do Reação.</summary>
    internal static List<FamilySymbol> TagTypes(Document doc, BuiltInCategory category, string family)
    {
        List<FamilySymbol> Loaded()
        {
            using var collector = new FilteredElementCollector(doc);
            return collector.OfCategory(category).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        }

        var types = Loaded();
        // A família fica ao lado da biblioteca, no add-in: assim cada projeto a recebe na primeira folha.
        var file = Path.Combine(Path.GetDirectoryName(typeof(RebarSheet).Assembly.Location) ?? "", family + ".rfa");
        return !types.Exists(t => t.FamilyName == family) && File.Exists(file) && doc.LoadFamily(file) ? Loaded() : types;
    }

    /// <summary>Tipo de etiqueta da família do Reação, com o nome pedido ou o primeiro; sem ela, a padrão do projeto.</summary>
    internal static ElementId TagType(Document doc, string name, List<string> warnings)
    {
        var types = TagTypes(doc, BuiltInCategory.OST_RebarTags, TagFamily);
        var own = types.Where(t => t.FamilyName == TagFamily).ToList();
        // A da malha é a da viga mais o espaçamento: sem ela, a da viga ainda mostra a quantidade.
        var type = new[] { name, name == "malha" ? "viga" : name, "chamada" }.Select(n => own.Find(t => t.Name.Contains(n, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(t => t is not null) ?? types.FirstOrDefault(t => t.Id == doc.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_RebarTags)))
            ?? types.FirstOrDefault() ?? throw new InvalidOperationException("Não há etiqueta de vergalhão carregada no projeto.");
        var missing = $"A etiqueta \"{TagFamily}\" não está no projeto: as chamadas saem com a etiqueta padrão.";
        if (own.Count == 0 && !warnings.Contains(missing))
            warnings.Add(missing);
        if (!type.IsActive)
            type.Activate();
        return type.Id;
    }

    /// <summary>Tipo de detalhe de dobra em escala, com as medidas em cm inteiros e sem etiqueta própria: ela marcaria uma barra só.</summary>
    /// <param name="lengths">Com a medida de cada trecho.</param>
    internal static RebarBendingDetailType DetailType(Document doc, List<string> warnings, bool lengths = true)
    {
        var name = lengths ? "Reação dobra" : "Reação dobra sem medidas";
        using var collector = new FilteredElementCollector(doc);
        if (collector.OfClass(typeof(RebarBendingDetailType)).Cast<RebarBendingDetailType>().FirstOrDefault(t => t.Name == name) is { } ready)
            return ready;
        var type = RebarBendingDetailType.CreateRealistic(doc);
        type.Name = name;
        type.SegmentLengthDimensionTypeId = DimensionStyle(doc, "Reação dobra cm", 1).Id;
        (type.SegmentLengthDimensionsEnabled, type.SegmentLengthDimensionsForHooksEnabled, type.OrthogonalAndOverallDimesionsEnabled) = (lengths, false, false);
        (type.BendDiameterDimensionsEnabled, type.AngularDimensionsEnabled) = (false, false);
        (type.SegmentLengthsDisplayOption, type.DetailLevel) = (BendingDetailSegmentLengthsDisplayOptions.Text, BendingDetailLevelOfDetail.Coarse);
        Try(warnings, "Etiqueta própria do detalhe de dobra", () => type.TagTypeId = ElementId.InvalidElementId);
        return type;
    }

    internal static void Try(List<string> warnings, string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"{what}: {e.Message}");
        }
    }

    /// <summary>
    /// Cota da peça de ponta a ponta na direção, a <paramref name="away"/> mm dela no papel, do lado pedido. Com <paramref name="pieces"/>, a de todas elas juntas. A laje e o pilar unidos
    /// recortam a viga, e a face de recorte não aceita cota: aí ela se prende aos planos da família. Só fica a que dá a medida dos cantos.
    /// </summary>
    internal static void Dimension(Document doc, View view, Element host, List<XYZ> corners, List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, XYZ along, XYZ side,
        double away, DimensionType style, string name, List<string> warnings, IReadOnlyList<Element>? pieces = null)
    {
        var (low, high) = (corners.Min(p => p.DotProduct(along)), corners.Max(p => p.DotProduct(along)));
        // A face de recorte não tem referência, mas a aresta dela com uma face da peça pode ter.
        var edges = pieces?.SelectMany(Edges).ToList() ?? Edges(host);
        List<Reference> At(double end) => ReferencesAt(faces, edges, along, end);
        List<Reference> Planes(params FamilyInstanceReferenceType[] types) => host is FamilyInstance f ? types.SelectMany(f.GetReferences).ToList() : [];
        IEnumerable<(Reference From, Reference To)> Pairs(List<Reference> from, List<Reference> to) => from.SelectMany(a => to.Select(b => (a, b)));

        var (start, end) = (At(low), At(high));
        var origin = InPlane(view, Middle(corners)) + side * (Extent(corners, side) / 2 + Paper(away) * view.Scale);
        using var line = Line.CreateBound(origin - along, origin + along);
        // Na altura, os planos da família primeiro: a face some da cota quando outra peça se une a ela depois.
        var pairs = (Math.Abs(along.Z) > 0.99 ? Pairs(Planes(FamilyInstanceReferenceType.Bottom), Planes(FamilyInstanceReferenceType.Top)) : [])
            .Concat(Pairs(start, end))
            .Concat(Pairs(Planes(FamilyInstanceReferenceType.Bottom), Planes(FamilyInstanceReferenceType.Top)))
            .Concat(Pairs(Planes(FamilyInstanceReferenceType.Left), Planes(FamilyInstanceReferenceType.Right)))
            .Concat(Pairs(Planes(FamilyInstanceReferenceType.Front), Planes(FamilyInstanceReferenceType.Back)))
            .Concat(Pairs([.. start, .. end], Planes(FamilyInstanceReferenceType.StrongReference, FamilyInstanceReferenceType.WeakReference)));
        var tried = new HashSet<string>();
        if (pairs.Any(p => Measures(doc, view, line, p.From, p.To, style, high - low, tried)))
            return;
        // A laje e as vigas unidas à peça podem levar as faces das pontas.
        var guides = Guides(doc, view, Middle(corners), along, side, [low, high]);
        doc.Regenerate();
        if (Measures(doc, view, line, Of(guides[0]), Of(guides[1]), style, high - low, tried))
            return;
        doc.Delete(guides.ConvertAll(g => g.Id));
        warnings.Add($"Cota de {name} em {view.Name}: nenhuma referência da peça dá os {Millimeters(high - low):0} mm dela. Ponha essa cota à mão. O Revit respondeu: {string.Join("; ", tried.Take(3))}.");
        Reference Of((double At, ElementId Id) guide) => GuideReference(doc, guide.Id);
    }

    /// <summary>
    /// Planos de referência, que não são impressos, para prender as cotas do que o Revit não cota; só servem depois de regenerar. A vista de montagem
    /// esconde o plano e a cota presa a ele: nela é uma linha invisível da própria vista.
    /// </summary>
    // shortcut: a cota presa a eles não acompanha a peça que mudar depois; é refazer a folha, até o Revit dar referência da peça.
    internal static List<(double At, ElementId Id)> Guides(Document doc, View view, XYZ middle, XYZ along, XYZ side, List<double> stops) => stops.ConvertAll(a =>
    {
        var on = InPlane(view, middle + along * (a - middle.DotProduct(along)));
        if (!view.IsAssemblyView)
            return (a, doc.Create.NewReferencePlane(on - side * ModelReader.ToFeet(0.05), on + side * ModelReader.ToFeet(0.05), view.ViewDirection, view).Id);
        // O PDF ainda mostra a linha invisível, e escondê-la leva a cota junto: com 2 mm no modelo, ela some no papel.
        using var line = Line.CreateBound(on - side * ModelReader.ToFeet(0.001), on + side * ModelReader.ToFeet(0.001));
        var guide = doc.Create.NewDetailCurve(view, line);
        using var styles = new FilteredElementCollector(doc);
        if (styles.OfClass(typeof(GraphicsStyle)).Cast<GraphicsStyle>().FirstOrDefault(g => g.GraphicsStyleCategory?.Id == new ElementId(BuiltInCategory.OST_InvisibleLines)) is { } invisible)
            guide.LineStyle = invisible;
        return (a, guide.Id);
    });

    internal static Reference GuideReference(Document doc, ElementId guide) =>
        doc.GetElement(guide) is ReferencePlane plane ? plane.GetReference() : ((DetailCurve)doc.GetElement(guide)).GeometryCurve.Reference;

    /// <summary>Face da peça em <paramref name="at"/> ao longo da direção e, se for de recorte, as arestas dela.</summary>
    internal static List<Reference> ReferencesAt(List<(XYZ Normal, XYZ Origin, Reference Reference)> faces, List<(XYZ Direction, XYZ At, Reference Reference)> edges, XYZ along, double at) =>
        faces.Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999 && Math.Abs(f.Origin.DotProduct(along) - at) < ModelReader.ToFeet(0.001)).Select(f => f.Reference).Take(1)
            .Concat(edges.Where(e => Math.Abs(e.Direction.DotProduct(along)) < 1e-4 && Math.Abs(e.At.DotProduct(along) - at) < ModelReader.ToFeet(0.001)).Select(e => e.Reference).Take(4)).ToList();

    /// <summary>Cria a cota entre as duas referências, só se ela der a medida pedida.</summary>
    internal static bool Measures(Document doc, View view, Line line, Reference from, Reference to, DimensionType style, double wanted, HashSet<string>? tried = null)
    {
        using var attempt = new SubTransaction(doc);
        attempt.Start();
        try
        {
            var references = new ReferenceArray();
            references.Append(from);
            references.Append(to);
            var dimension = doc.Create.NewDimension(view, line, references, style);
            doc.Regenerate();
            if (dimension.Value is { } value && Math.Abs(value - wanted) < ModelReader.ToFeet(0.001))
            {
                attempt.Commit();
                return true;
            }

            tried?.Add($"{Millimeters(dimension.Value ?? 0):0} mm");
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            // Referência que não se cota nesta direção: tenta a próxima.
            tried?.Add(e.Message.TrimEnd('.'));
        }

        attempt.RollBack();
        return false;
    }

    /// <summary>Estilo de cota em cm, copiado do padrão do projeto na primeira vez.</summary>
    /// <param name="color">Cor das linhas, como o Revit guarda (azul, verde e vermelho); cinza se não vier.</param>
    internal static DimensionType DimensionStyle(Document doc, string name, double accuracy, int color = 0x808080, bool millimeters = false)
    {
        using var collector = new FilteredElementCollector(doc);
        var types = collector.OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(t => t.StyleType == DimensionStyleType.Linear).ToList();
        if (types.FirstOrDefault(t => t.Name == name) is { } ready)
            return ready;
        var source = doc.GetElement(doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType)) as DimensionType ?? types.First(t => t.FamilyName.Length > 0);
        var style = (DimensionType)source.Duplicate(name);
        using var format = new FormatOptions(millimeters ? UnitTypeId.Millimeters : UnitTypeId.Centimeters) { Accuracy = accuracy, SuppressTrailingZeros = accuracy < 1 };
        style.SetUnitsFormatOptions(format);
        style.get_Parameter(BuiltInParameter.LINE_COLOR)?.Set(color);
        style.get_Parameter(BuiltInParameter.TEXT_SIZE)?.Set(Paper(2.5));
        return style;
    }

    /// <summary>A maior escala da lista em que a medida cabe no espaço do papel.</summary>
    internal static int ScaleFor(double feet, double millimeters, params int[] scales) => scales.FirstOrDefault(s => feet / s <= Paper(millimeters), scales[^1]);

    /// <summary>Recorta a vista em volta dos pontos; as cotas ficam fora do recorte, visíveis.</summary>
    internal static void Crop(View view, IEnumerable<XYZ> points, double millimeters)
    {
        var crop = view.CropBox;
        using var toView = crop.Transform.Inverse;
        var inside = points.Select(toView.OfPoint).ToList();
        var margin = Paper(millimeters) * view.Scale;
        crop.Min = new XYZ(inside.Min(c => c.X) - margin, inside.Min(c => c.Y) - margin, crop.Min.Z);
        crop.Max = new XYZ(inside.Max(c => c.X) + margin, inside.Max(c => c.Y) + margin, crop.Max.Z);
        view.CropBox = crop;
        (view.CropBoxActive, view.CropBoxVisible) = (true, false);
        view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(0);
    }

    /// <summary>
    /// Põe a vista na folha com o ponto do modelo no ponto do campo livre (mm) e o título à esquerda e abaixo dele (mm); a marca vai
    /// no título e na seta da vista na seção.
    /// </summary>
    /// <returns>O que repõe vista e título no lugar quando o contorno da vista muda.</returns>
    internal static Action Place(Document doc, ViewSheet sheet, RevitSheetArea area, View view, XYZ model, double x, double y, string mark, double titleLeft, double titleBelow)
    {
        var target = At(area, x, y);
        var viewport = Viewport.Create(doc, sheet.Id, view.Id, target);
        viewport.LabelLineLength = Paper(24);
        viewport.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.Set(mark);
        doc.Regenerate();
        Settle();
        return Settle;

        void Settle()
        {
            var now = viewport.GetProjectionToSheetTransform().OfPoint(view.GetModelToProjectionTransforms()[0].GetModelToProjectionTransform().OfPoint(model));
            viewport.SetBoxCenter(viewport.GetBoxCenter() + new XYZ(target.X - now.X, target.Y - now.Y, 0));
            using var box = viewport.GetBoxOutline();
            viewport.LabelOffset = new XYZ(target.X - Paper(titleLeft) - box.MinimumPoint.X, target.Y - Paper(titleBelow) - box.MinimumPoint.Y, 0);
        }
    }

    /// <summary>Primeira letra livre para o corte: o Revit não repete número de detalhe na folha.</summary>
    internal static string CutLetter(Document doc, ViewSheet sheet)
    {
        var used = sheet.GetAllViewports().Select(p => doc.GetElement(p).get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER)?.AsString()).ToHashSet();
        return Enumerable.Range(0, 26 * 27).Select(i => (i < 26 ? "" : $"{(char)('A' + i / 26 - 1)}") + (char)('A' + i % 26)).First(l => !used.Contains(l));
    }

    /// <summary>
    /// Linhas do carimbo em milímetros da folha, que são as da família: o Revit põe o carimbo na origem. A folha não as entrega, e a
    /// família só abre fora de transação.
    /// </summary>
    internal static List<RevitSheetArea.Edge> LinesOf(Document doc, FamilySymbol block, List<string> warnings)
    {
        Document? family = null;
        try
        {
            family = doc.EditFamily(block.Family);
            // As medidas podem mudar de um tipo para outro, e a família abre no último usado.
            if (family.FamilyManager.Types.Cast<FamilyType>().FirstOrDefault(t => t.Name == block.Name) is { } type && family.FamilyManager.CurrentType?.Name != type.Name)
                Do(family, "Tipo", () => family.FamilyManager.CurrentType = type);

            using var collector = new FilteredElementCollector(family);
            return collector.OfClass(typeof(CurveElement)).Cast<CurveElement>()
                .Where(c => (c.LineStyle as GraphicsStyle)?.GraphicsStyleCategory.Id != new ElementId(BuiltInCategory.OST_InvisibleLines))
                .Select(c => c.GeometryCurve.Tessellate()).SelectMany(p => p.Zip(p.Skip(1), (a, b) => new RevitSheetArea.Edge(Millimeters(a.X), Millimeters(a.Y), Millimeters(b.X), Millimeters(b.Y)))).ToList();
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"Carimbo {block.FamilyName}: não deu para ler as linhas dele, e a folha saiu com as margens da ABNT. {e.Message}");
            return [];
        }
        finally
        {
            family?.Close(false);
        }
    }

    /// <summary>
    /// Campo de desenho da folha, sem a moldura nem os quadros do carimbo. Só vale antes de pôr as vistas: uma que passe do papel
    /// aumenta o contorno que o Revit dá à folha.
    /// </summary>
    internal static RevitSheetArea AreaOf(ViewSheet sheet, List<RevitSheetArea.Edge> lines)
    {
        var outline = sheet.Outline;
        return RevitSheetArea.Free(new(Millimeters(outline.Min.U), Millimeters(outline.Min.V), Millimeters(outline.Max.U - outline.Min.U), Millimeters(outline.Max.V - outline.Min.V)), lines);
    }

    internal const string TooBig = "O desenho passa do campo livre da folha: use um carimbo maior.";

    /// <summary>Ponto da folha, pelos milímetros a partir do canto de baixo do campo livre.</summary>
    internal static XYZ At(RevitSheetArea area, double x, double y) => new(Paper(area.X + x), Paper(area.Y + y), 0);

    /// <summary>Sólidos da peça; <paramref name="options"/> precisa continuar vivo enquanto as faces e arestas são lidas.</summary>
    internal static List<(Solid Solid, Transform At)> Solids(Element host, Options options) => Solids(host.get_Geometry(options), Transform.Identity);

    internal static List<(Solid Solid, Transform At)> Solids(GeometryElement drawn, Transform placed)
    {
        IEnumerable<(Solid, Transform)> In(GeometryElement geometry, Transform at) => geometry.SelectMany(g => g switch
        {
            GeometryInstance i => In(i.GetSymbolGeometry(), at.Multiply(i.Transform)),
            Solid s => [(s, at)],
            _ => [],
        });
        return In(drawn, placed).ToList();
    }

    /// <summary>
    /// Faces planas da peça no modelo, com a referência da família, que é a que a cota aceita. As famílias de pilar do
    /// projeto não têm planos de referência esquerda, direita, base e topo.
    /// </summary>
    internal static List<(XYZ Normal, XYZ Origin, Reference Reference)> Faces(Element host)
    {
        using var options = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        return Solids(host, options).SelectMany(s => s.Solid.Faces.OfType<PlanarFace>().Where(f => f.Reference is not null)
            .Select(f => (s.At.OfVector(f.FaceNormal).Normalize(), s.At.OfPoint(f.Origin), f.Reference))).ToList();
    }

    /// <summary>Arestas retas da peça no modelo que aceitam cota.</summary>
    internal static List<(XYZ Direction, XYZ At, Reference Reference)> Edges(Element host)
    {
        using var options = new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        return Solids(host, options).SelectMany(s => s.Solid.Edges.Cast<Edge>().Where(e => e.Reference is not null && e.AsCurve() is Line)
            .Select(e => (s.At.OfVector(((Line)e.AsCurve()).Direction).Normalize(), s.At.OfPoint(e.Evaluate(0)), e.Reference))).ToList();
    }

    /// <summary>Pontos das arestas da peça no modelo. O Revit esconde as do piso unido às vigas, todas elas na laje cercada de vigas.</summary>
    internal static List<XYZ> Corners(Element host) => Corners(host, host is Floor);

    /// <param name="hidden">Com as partes que o Revit esconde nas junções.</param>
    internal static List<XYZ> Corners(Element host, bool hidden)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = hidden };
        return Solids(host, options).SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint)).ToList();
    }

    /// <summary>
    /// Pontos das arestas da viga com a seção inteira, sem o recorte da laje unida a ela; o comprimento é o que sobra entre os apoios.
    /// </summary>
    internal static List<XYZ> WholeCorners(FamilyInstance beam, XYZ along)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        var cut = Corners(beam);
        var (from, to) = (cut.Min(p => p.DotProduct(along)), cut.Max(p => p.DotProduct(along)));
        return [.. cut, .. Solids(beam.GetOriginalGeometry(options), beam.GetTransform()).SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint))
            .Select(p => p + along * (Math.Clamp(p.DotProduct(along), from, to) - p.DotProduct(along)))];
    }

    /// <summary>Pontos das arestas do pilar com a altura inteira, sem o recorte da laje e das vigas unidas a ele.</summary>
    internal static List<XYZ> WholeCorners(Element column)
    {
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        return column is FamilyInstance f ? [.. Corners(f), .. Solids(f.GetOriginalGeometry(options), f.GetTransform()).SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint))] : Corners(column);
    }

    internal static XYZ Middle(List<XYZ> points) => (new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z))
        + new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z))) / 2;

    internal static double Extent(List<XYZ> points, XYZ along) => points.Max(p => p.DotProduct(along)) - points.Min(p => p.DotProduct(along));

    internal static XYZ InPlane(View view, XYZ point) => point - view.ViewDirection * (point - view.Origin).DotProduct(view.ViewDirection);

    /// <summary>Vértices do eixo de uma barra do conjunto, sem os ganchos e o raio das dobras.</summary>
    internal static List<XYZ> Axis(Rebar rebar, int index = 0) =>
        rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, index).SelectMany(c => c.Tessellate()).ToList();

    internal static Curve Longest(Rebar rebar) =>
        rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).MaxBy(c => c.Length)!;

    /// <summary>Altura do trecho mais comprido da barra, sem contar as pernas dos ganchos.</summary>
    internal static double Height(Rebar rebar)
    {
        var longest = Longest(rebar);
        return (longest.GetEndPoint(0).Z + longest.GetEndPoint(1).Z) / 2;
    }

    internal static bool IsTransverse(Rebar rebar) => rebar.Document.GetElement(rebar.GetShapeId()) is RebarShape { RebarStyle: RebarStyle.StirrupTie };

    /// <summary>Grampo: um trecho reto só, fora os ganchos.</summary>
    internal static bool IsTie(Rebar rebar) => rebar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).Count == 1;

    /// <summary>Marca da barra no Reação, mesmo que uma folha já a tenha numerado.</summary>
    internal static string MarkOf(Rebar rebar) => RebarMarks.Of(rebar);

    /// <summary>Posições do primeiro e do último estribo do conjunto na direção, em pés; arredondadas para comparar conjuntos.</summary>
    internal static (double From, double To) Range(Rebar rebar, XYZ along)
    {
        var (a, b) = (Axis(rebar)[0].DotProduct(along), Axis(rebar, rebar.NumberOfBarPositions - 1)[0].DotProduct(along));
        return (Math.Round(Math.Min(a, b), 3), Math.Round(Math.Max(a, b), 3));
    }

    internal static FamilySymbol? TitleBlock(Document doc, string name)
    {
        using var collector = new FilteredElementCollector(doc);
        var blocks = collector.OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
        if (name.Length == 0)
        {
            using var used = new FilteredElementCollector(doc);
            var most = used.OfCategory(BuiltInCategory.OST_TitleBlocks).OfClass(typeof(FamilyInstance)).GroupBy(t => t.GetTypeId()).MaxBy(g => g.Count())?.Key;
            return blocks.FirstOrDefault(b => b.Id == most) ?? blocks.FirstOrDefault();
        }

        return blocks.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? blocks.FirstOrDefault(b => string.Equals(b.FamilyName, name, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"O carimbo {name} não está no projeto. Há: {string.Join(", ", blocks.Select(b => $"{b.FamilyName}: {b.Name}"))}.");
    }

    internal static void Do(Document doc, string name, Action action)
    {
        using var transaction = new Transaction(doc, name);
        transaction.Start();
        action();
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException($"{name}: o Revit não aceitou e desfez tudo.");
    }

    internal static double Millimeters(double feet) => ModelReader.ToMeters(feet) * 1000;

    /// <summary>Milímetros no papel para pés.</summary>
    internal static double Paper(double millimeters) => ModelReader.ToFeet(millimeters / 1000);
}
