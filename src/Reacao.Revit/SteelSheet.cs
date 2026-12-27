using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folhas da estrutura metálica (ADR 0180): locação dos pilares, planta de cobertura, elevações, uma elevação por treliça diferente, a vista
/// 3D e a lista de peças. São vistas, etiquetas, cotas e tabela do Revit; o Reação só dá a marca, igual nas peças iguais.
/// </summary>
public static partial class SteelSheet
{
    private const string Prefix = "Aço - ";

    /// <summary>Folga (mm) entre os desenhos e deles até a moldura.</summary>
    private const double Gap = 10, Inset = 5;

    /// <summary>Do desenho às linhas de cota (mm de papel).</summary>
    private const double FirstChain = 11, SecondChain = 19;

    private static readonly Guid Piece = new("0f6b7a58-3c1d-4f0e-9a57-6d2c84e1b390"), Profile = new("d7a4c1e2-85f9-4b36-b0d8-19e7f3a5c264"), Length = new("61e8f0b3-d24a-47c5-8f19-a3b05c7d9e12"),
        Linear = new("b93d5f27-0a68-4e41-9c7b-f48e12d6a705"), Weight = new("28c5e9a4-f713-4d80-a62e-5b9d07c3f148");

    private static readonly BuiltInCategory[] Categories = [BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming];

    [GeneratedRegex(@"^(P|V|BS|BI|M|D|TR|AG|MF|CV)\d+$")]
    private static partial Regex OwnMark();

    [GeneratedRegex(@"\d+([.,]\d+)?")]
    private static partial Regex Number();

    /// <summary>Peças de aço que o Reação numerou.</summary>
    /// <param name="Bars">Elemento de cada barra, pelo número do Reação.</param>
    private sealed record Structure(IReadOnlyDictionary<int, FamilyInstance> Bars, RevitSteelPieces Pieces)
    {
        public List<FamilyInstance> With(params RevitSteelRole[] roles) => [.. Bars.Where(b => roles.Contains(Pieces.Roles[b.Key])).Select(b => b.Value)];
    }

    /// <summary>Cria as folhas; abre as próprias transações e, se algo falhar, desfaz todas.</summary>
    /// <param name="number">Número da primeira folha; vazio = o seguinte ao maior do projeto.</param>
    /// <param name="titleBlock">Nome do tipo ou da família do carimbo; sem ele, o mais usado nas folhas do projeto.</param>
    public static (IReadOnlyList<ViewSheet> Sheets, IReadOnlyList<string> Warnings) Create(Document doc, string number = "", string titleBlock = "")
    {
        ArgumentNullException.ThrowIfNull(doc);
        var warnings = new List<string>();
        var steel = Read(doc);
        if (steel.Bars.Count == 0)
            throw new InvalidOperationException("O projeto não tem barra de aço que veio do Reação.");
        using (var views = new FilteredElementCollector(doc))
        {
            if (views.OfClass(typeof(View)).Any(v => v.Name.StartsWith(Prefix, StringComparison.Ordinal)))
                throw new InvalidOperationException($"As folhas da estrutura metálica já existem e acompanham o modelo. Para refazer, apague as folhas, as vistas e a tabela que começam por \"{Prefix}\".");
        }

        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, warnings);
        PieceSheets.Titles(doc, warnings);
        var sheets = new List<ViewSheet>();
        var (area, shelves) = (default(RevitSheetArea), new RevitSheetShelves(0, 0, Gap));
        using var all = new TransactionGroup(doc, "Folhas da estrutura metálica");
        all.Start();

        void Open() => Do(doc, "Folha", () =>
        {
            var sheet = ViewSheet.Create(doc, block.Id);
            PieceSheets.Collect(sheet, warnings);
            sheet.Name = $"Estrutura metálica {sheets.Count + 1}";
            sheet.SheetNumber = sheets.Count == 0 && number.Length > 0 ? number : PieceSheets.NextNumber(doc, sheet);
            doc.Regenerate();
            var free = RebarSheet.AreaOf(sheet, lines);
            area = new(free.X + Inset, free.Y + Inset, free.Width - 2 * Inset, free.Height - 2 * Inset);
            shelves = new(area.Width, area.Height, Gap);
            sheets.Add(sheet);
        });

        // Põe na folha e, se não couber no que resta dela, abre outra.
        void Put(string what, Func<ViewSheet, (Element Item, RevitSheetArea Box)> place, Action<Element, XYZ> move)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (attempt == 1 && shelves.Empty)
                    break;
                if (attempt == 1)
                    Open();
                Element? item = null;
                var box = default(RevitSheetArea);
                // Em transação própria: a tabela só tem tamanho depois de gravada.
                Do(doc, $"{what} na folha", () => (item, box) = place(sheets[^1]));
                if (item is ScheduleSheetInstance table)
                {
                    using var drawn = table.get_BoundingBox(sheets[^1]);
                    box = SheetArrange.On(new Outline(drawn.Min, drawn.Max));
                }

                if (shelves.Place(box.Width, box.Height) is var (x, down))
                {
                    Do(doc, $"Lugar de {what}", () => move(item!, new XYZ(Paper(area.X + x - box.X), Paper(area.Y + area.Height - down - box.Height - box.Y), 0)));
                    return;
                }

                Do(doc, $"{what} fora da folha", () => doc.Delete(item!.Id));
                // O que não cabe numa folha vazia não abre outra.
                if (box.Width > area.Width || box.Height > area.Height)
                    break;
            }

            warnings.Add($"{what}: {TooBig}");
        }

        void Draw(string what, Func<View?> make)
        {
            View? view = null;
            // A vista que falha no meio se desfaz inteira.
            Try(warnings, what, () => Do(doc, what, () => view = make()));
            if (view is null)
                return;
            Put(what, sheet =>
            {
                var port = Viewport.Create(doc, sheet.Id, view.Id, At(area, area.Width / 2, area.Height / 2));
                PieceSheets.ChangeTitle(doc, port, "Peça", warnings);
                doc.Regenerate();
                var body = SheetArrange.On(port.GetBoxOutline());
                PieceSheets.TitleAt(doc, port, body.X, body.Y + body.Height + 3, body.Width);
                return (port, PieceSheets.Around([body, SheetArrange.On(port.GetLabelOutline())]));
            }, (port, by) => ((Viewport)port).SetBoxCenter(((Viewport)port).GetBoxCenter() + by));
        }

        Do(doc, "Marcas das peças de aço", () => Write(doc, steel), quiet: true);
        Open();
        // Duas plantas lado a lado; a treliça, na largura da folha.
        var half = (area.Width - Gap) / 2;
        Draw("Locação dos pilares", () => Plan(doc, steel, half, roof: false, warnings));
        Draw("Planta de cobertura", () => Plan(doc, steel, half, roof: true, warnings));
        foreach (var along in new[] { XYZ.BasisY, XYZ.BasisX })
            Draw($"Elevação {(along.IsAlmostEqualTo(XYZ.BasisX) ? "frontal" : "lateral")}", () => Elevation(doc, steel, along, area.Width, warnings));
        Draw("Vista 3D", () => Isometric(doc, steel, half));
        foreach (var truss in steel.Pieces.Trusses)
        {
            var close = false;
            Draw($"Treliça {truss.Mark}", () => Truss(doc, steel, truss, area.Width, warnings, ref close));
            // Painéis curtos demais para as marcas: o começo da treliça sai outra vez, ampliado.
            if (close)
                Draw($"Treliça {truss.Mark}, trecho", () => Truss(doc, steel, truss, half, warnings, ref close));
        }

        foreach (var braces in FlyBraces(steel))
            Draw($"Mãos-francesas {braces.Marks}", () => Braces(doc, steel, braces, half, warnings));
        List<(string Title, FamilyInstance Brace, XYZ Normal, List<XYZ> Corners, List<XYZ> Holes)> gussets = [];
        Try(warnings, "Cartelas das mãos-francesas", () => gussets = Gussets(doc, steel));
        foreach (var gusset in gussets)
            Draw(gusset.Title, () => Gusset(doc, steel, gusset, warnings));

        if (ConnectionWriter.Empty(doc) is { Count: > 0 } empty)
            warnings.Add($"{empty.Count} ligação(ões) que o Revit não montou, sem chapa nem parafuso, não aparecem nas folhas: {string.Join(", ", empty)}.");
        List<(string Title, FamilyInstance Column, FamilyInstance? Lug, double Half, double Down)> bases = [];
        Try(warnings, "Detalhe das bases", () => bases = Bases(doc, steel));
        foreach (var foot in bases)
        {
            Draw(foot.Title, () => Foot(doc, steel, foot, plan: true, warnings));
            Draw($"{foot.Title}, vista", () => Foot(doc, steel, foot, plan: false, warnings));
        }

        void List(string what, Func<ViewSchedule> make)
        {
            ViewSchedule? list = null;
            Try(warnings, what, () => Do(doc, what, () => list = make()));
            if (list is not null)
                Put(what, sheet => (ScheduleSheetInstance.Create(doc, sheet.Id, list.Id, At(area, 0, area.Height)), default), (table, by) => ((ScheduleSheetInstance)table).Point += by);
        }

        List("Lista de peças", () => Table(doc));
        var parts = Parts(doc);
        if (parts.Contains(BuiltInCategory.OST_StructConnectionPlates))
        {
            List("Chapas das ligações", () => PartTable(doc, BuiltInCategory.OST_StructConnectionPlates, "Chapas das ligações",
                [(BuiltInParameter.ALL_MODEL_MARK, "Ligação", 30, 0), (BuiltInParameter.STEEL_ELEM_PLATE_THICKNESS, "Espessura (mm)", 20, 0.1), (BuiltInParameter.STEEL_ELEM_PLATE_WIDTH, "Largura (mm)", 18, 1), (BuiltInParameter.STEEL_ELEM_PLATE_LENGTH, "Comprimento (mm)", 24, 1),
                    (BuiltInParameter.STRUCTURAL_MATERIAL_PARAM, "Aço", 34, 0)]));
        }

        if (parts.Contains(BuiltInCategory.OST_StructConnectionBolts))
        {
            List("Parafusos das ligações", () => PartTable(doc, BuiltInCategory.OST_StructConnectionBolts, "Parafusos das ligações",
                [(BuiltInParameter.ALL_MODEL_MARK, "Ligação e aço", 60, 0), (BuiltInParameter.STEEL_ELEM_BOLT_DIAMETER, "Diâmetro", 20, 0.1), (BuiltInParameter.STEEL_ELEM_BOLT_LENGTH, "Comprimento (mm)", 24, 1)],
                BuiltInParameter.STEEL_ELEM_PATTERN_NUMBER));
        }

        if (parts.Contains(BuiltInCategory.OST_StructConnectionAnchors))
        {
            List("Chumbadores", () => PartTable(doc, BuiltInCategory.OST_StructConnectionAnchors, "Chumbadores",
                [(BuiltInParameter.ALL_MODEL_MARK, "Chumbador", 34, 0), (BuiltInParameter.STEEL_ELEM_ANCHOR_LENGTH, "Comprimento (mm)", 24, 1),
                    (BuiltInParameter.STEEL_ELEM_PATTERN_INTERMEDIATE_DISTANCE_X, "Passo X (mm)", 18, 1), (BuiltInParameter.STEEL_ELEM_PATTERN_INTERMEDIATE_DISTANCE_Y, "Passo Y (mm)", 18, 1)],
                BuiltInParameter.STEEL_ELEM_PATTERN_NUMBER));
        }

        if (ShearLugs.All(doc) is { Count: > 0 } lugs)
        {
            List("Dentes de cisalhamento", () => PartTable(doc, lugs[0].Category.BuiltInCategory, "Dentes de cisalhamento",
                [(BuiltInParameter.ALL_MODEL_MARK, "Marca", 14, 0), (BuiltInParameter.ALL_MODEL_DESCRIPTION, "Chapa (largura x altura x espessura)", 40, 0), (BuiltInParameter.ALL_MODEL_MODEL, "Aço", 24, 0),
                    (BuiltInParameter.ALL_MODEL_TYPE_COMMENTS, "Solda na placa", 44, 0), (BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, "Bases", 40, 0)], only: "DC"));
        }

        all.Assimilate();
        return (sheets, warnings.Distinct().ToList());
    }

    /// <summary>Refaz as marcas e os pesos depois de receber o pacote, se as folhas já existem.</summary>
    internal static void Refresh(Document doc)
    {
        if (SharedParameterElement.Lookup(doc, Piece) is not null)
            Do(doc, "Marcas das peças de aço", () => Write(doc, Read(doc)), quiet: true);
    }

    private static Structure Read(Document doc)
    {
        var bars = ModelReader.Bars(doc).Where(b => b.StructuralMaterialType == StructuralMaterialType.Steel && ModelReader.EndsOf(b) is not null && BarNumbers.Of(b) is not null)
            .GroupBy(b => BarNumbers.Of(b)!.Value).ToDictionary(g => g.Key, g => g.First());
        var axes = bars.Select(b =>
        {
            var (start, end) = ModelReader.EndsOf(b.Value)!.Value;
            var name = b.Value.Symbol.Name;
            return new RevitSteelBar(b.Key, ModelReader.KindOf(b.Value), ModelReader.Meters(start), ModelReader.Meters(end), name, b.Value.StructuralUsage == StructuralInstanceUsage.Purlin,
                ModelReader.SectionOf(b.Value.Symbol).Shape == RevitShape.Round || name.StartsWith("Redondo", StringComparison.OrdinalIgnoreCase));
        }).ToList();
        return new(bars, RevitSteelPieces.Of(axes));
    }

    /// <summary>Marca da peça e o que a lista mostra. O comprimento e o peso são pelo eixo, sem as perdas nem as ligações.</summary>
    private static void Write(Document doc, Structure steel)
    {
        SharedParameter.Bind(doc, Piece, "Peça de aço", "Função da peça na estrutura metálica. Gravada pelo Reação.", SpecTypeId.String.Text, Categories);
        SharedParameter.Bind(doc, Profile, "Perfil de aço", "Perfil da peça. Gravado pelo Reação.", SpecTypeId.String.Text, Categories);
        SharedParameter.Bind(doc, Length, "Comprimento pelo eixo", "Comprimento da peça de eixo a eixo. Gravado pelo Reação.", SpecTypeId.Length, Categories);
        SharedParameter.Bind(doc, Linear, "Massa por metro", "Área da seção vezes a massa específica do aço. Gravada pelo Reação.", SpecTypeId.MassPerUnitLength, Categories);
        SharedParameter.Bind(doc, Weight, "Massa da peça", "Massa por metro vezes o comprimento pelo eixo. Gravada pelo Reação.", SpecTypeId.Mass, Categories);
        // A etiqueta de pilar mostra a marca e a seção; no pilar de aço, a seção é o perfil.
        SharedParameter.Bind(doc, FormData.Section, "Seção (cm)", "Largura x altura em centímetros. Gravada pelo Reação na planta de forma.", SpecTypeId.String.Text, Categories);
        const double Density = 7850;
        foreach (var same in steel.Bars.GroupBy(b => steel.Pieces.Marks[b.Key]))
        {
            // Um comprimento por marca, para a lista não separar em linhas o que só difere no arredondamento.
            var length = Math.Round(same.Max(b => ModelReader.EndsOf(b.Value) is var (a, z) ? ModelReader.ToMeters(a.DistanceTo(z)) : 0), 3);
            var linear = SectionArea(same.First().Value) * Density;
            foreach (var (id, bar) in same)
            {
                if (bar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK) is { IsReadOnly: false } mark && (string.IsNullOrWhiteSpace(mark.AsString()) || OwnMark().IsMatch(mark.AsString())))
                    mark.Set(same.Key);
                bar.get_Parameter(Piece)?.Set(RevitSteelPieces.NameOf(steel.Pieces.Roles[id]));
                bar.get_Parameter(Profile)?.Set(bar.Symbol.Name);
                if (steel.Pieces.Roles[id] == RevitSteelRole.Column)
                {
                    bar.get_Parameter(FormData.Section)?.Set(bar.Symbol.Name);
                    // A etiqueta lê a marca de tipo; a que o projetista já deu fica.
                    if (bar.Symbol.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK) is { IsReadOnly: false } type && string.IsNullOrWhiteSpace(type.AsString()))
                        type.Set(bar.Symbol.Name);
                }

                bar.get_Parameter(Length)?.Set(ModelReader.ToFeet(length));
                bar.get_Parameter(Linear)?.Set(UnitUtils.ConvertToInternalUnits(linear, UnitTypeId.KilogramsPerMeter));
                bar.get_Parameter(Weight)?.Set(UnitUtils.ConvertToInternalUnits(linear * length, UnitTypeId.Kilograms));
            }
        }
    }

    /// <summary>Área da seção em m²: a da família ou, na que não a traz, a do sólido inteiro pelo comprimento dele.</summary>
    private static double SectionArea(FamilyInstance bar)
    {
        if (ModelReader.SectionOf(bar.Symbol).Area is > 0 and var area)
            return area;
        using var options = new Options { DetailLevel = ViewDetailLevel.Fine };
        var solids = Solids(bar.GetOriginalGeometry(options), bar.GetTransform()).Where(s => s.Solid.Volume > 0).ToList();
        if (solids.Count == 0 || ModelReader.EndsOf(bar) is not var (from, to))
            return 0;
        var along = (to - from).Normalize();
        var length = Extent([.. solids.SelectMany(s => s.Solid.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).Select(s.At.OfPoint))], along);
        return UnitUtils.ConvertFromInternalUnits(solids.Sum(s => s.Solid.Volume) / length, UnitTypeId.SquareMeters);
    }

    private static View Plan(Document doc, Structure steel, double wide, bool roof, List<string> warnings)
    {
        var columns = steel.With(RevitSteelRole.Column);
        var shown = roof ? steel.With(RevitSteelRole.Purlin, RevitSteelRole.SagRod, RevitSteelRole.Bracing, RevitSteelRole.TopChord, RevitSteelRole.Beam) : columns;
        if (shown.Count == 0)
            throw new InvalidOperationException("a estrutura não tem peças para esta planta");
        var corners = shown.SelectMany(Corners).ToList();
        // Na locação, o plano passa logo acima das placas de base.
        var footings = roof ? [] : ModelReader.Slabs(doc).Where(ModelReader.IsFoundation).Concat<Element>(Pyramids(doc)).Select(Corners).Where(c => c.Count > 0).ToList();
        // Com pilarete, a sapata fica abaixo do pilar, e a vista tem de chegar a ela.
        var (low, high) = roof ? (corners.Min(p => p.Z), corners.Max(p => p.Z)) : (footings.Select(f => f.Max(p => p.Z)).Append(corners.Min(p => p.Z)).Min() - ModelReader.ToFeet(0.2), corners.Min(p => p.Z) + ModelReader.ToFeet(0.5));
        var level = ModelReader.Levels(doc).MinBy(l => Math.Abs(l.ProjectElevation - (roof ? high : low))) ?? throw new InvalidOperationException("o projeto não tem nível");
        var title = roof ? "Planta de cobertura" : "Locação dos pilares e bases";
        var view = SlabSheet.Plan(doc, level, low, high, Prefix + title, title);
        doc.Regenerate();
        view.Scale = ScaleFor(Extent(corners, view.RightDirection), wide - 50, 25, 50, 75, 100, 125, 150, 200, 250);
        if (!roof)
        {
            // As cotas passam por fora das sapatas.
            corners.AddRange(footings.SelectMany(f => f));
        }

        Frame(doc, view, steel, roof ? shown : [.. shown, .. ModelReader.Pedestals(doc)], corners, 30, warnings);
        if (!roof)
        {
            view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_StructuralFoundation), false);
            Tag(doc, view, columns, BuiltInCategory.OST_StructuralColumnTags, "Reação Pilar", false, 0.5, warnings, around: ModelReader.Pedestals(doc));
            Chain(doc, view, columns, corners, view.RightDirection, -view.UpDirection, warnings);
            Chain(doc, view, columns, corners, view.UpDirection, -view.RightDirection, warnings);
            return view;
        }

        var purlins = steel.With(RevitSteelRole.Purlin);
        // A um quarto do vão: no meio dele chegam as correntes.
        // Sempre para o lado de dentro: do outro, a da ponta cairia sobre a treliça da fachada.
        var middle = Middle(corners);
        bool Outer(FamilyInstance bar) => ModelReader.EndsOf(bar) is var (p, q) && (Math.Abs((q - p).DotProduct(view.RightDirection)) > Math.Abs((q - p).DotProduct(view.UpDirection))
            ? (p - middle).DotProduct(view.UpDirection) > 0 : (p - middle).DotProduct(view.RightDirection) < 0);
        foreach (var half in purlins.GroupBy(Outer))
            Tag(doc, view, [.. half], BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.25, warnings, below: half.Key);
        Tag(doc, view, steel.With(RevitSteelRole.SagRod), BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.5, warnings);
        Tag(doc, view, steel.With(RevitSteelRole.Bracing).Where(b => !Steep(b)).ToList(), BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.43, warnings);
        // Entre as terças, na direção que as cruza, e entre os pórticos.
        if (ModelReader.EndsOf(purlins.FirstOrDefault() ?? shown[0]) is var (a, z))
        {
            var runs = Math.Abs((z - a).DotProduct(view.RightDirection)) > Math.Abs((z - a).DotProduct(view.UpDirection));
            var (cross, side) = runs ? (view.UpDirection, -view.RightDirection) : (view.RightDirection, -view.UpDirection);
            Chain(doc, view, purlins, corners, cross, side, warnings);
            Chain(doc, view, [.. steel.With(RevitSteelRole.TopChord, RevitSteelRole.Beam).Where(b => Across(b, runs ? view.RightDirection : view.UpDirection))], corners,
                runs ? view.RightDirection : view.UpDirection, runs ? -view.UpDirection : -view.RightDirection, warnings);
        }

        SheetArrange.Labels(doc, view);
        return view;
    }

    private static List<FamilyInstance> Pyramids(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfCategory(BuiltInCategory.OST_StructuralFoundation).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(f => ModelReader.IsPyramid(f.Symbol) && BarNumbers.Of(f) is not null).ToList();
    }

    /// <summary>Elevação da estrutura toda, vista de fora.</summary>
    /// <param name="along">Direção que fica na horizontal da folha.</param>
    private static View? Elevation(Document doc, Structure steel, XYZ along, double wide, List<string> warnings)
    {
        var shown = steel.Bars.Values.ToList();
        var corners = shown.SelectMany(Corners).ToList();
        var look = XYZ.BasisZ.CrossProduct(along);
        if (Extent(corners, along) < ModelReader.ToFeet(1))
            return null;
        // Só a fachada: o que está atrás dela aparece nas outras vistas.
        var face = corners.Min(p => p.DotProduct(look));
        var near = shown.Where(b => Corners(b).Min(p => p.DotProduct(look)) < face + ModelReader.ToFeet(1)).ToList();
        var title = along.IsAlmostEqualTo(XYZ.BasisX) ? "Elevação frontal" : "Elevação lateral";
        var view = Section(doc, title, along, corners, face, ModelReader.ToFeet(1.2));
        view.Scale = ScaleFor(Math.Max(Extent(corners, XYZ.BasisX), Extent(corners, XYZ.BasisY)), wide - 80, 50, 75, 100, 125, 150, 200, 250);
        Frame(doc, view, steel, near, corners, 30, warnings, heightMarks: true);
        var columns = near.Where(b => b.StructuralType == StructuralType.Column).ToList();
        Tag(doc, view, columns, BuiltInCategory.OST_StructuralColumnTags, "Reação Pilar", false, 0.5, warnings);
        // O contraventamento da cobertura tem a marca na planta, e a viga vista de topo, na outra elevação. A viga sob uma treliça leva a marca por baixo.
        List<FamilyInstance> Near(params RevitSteelRole[] roles) => near.FindAll(b => roles.Contains(steel.Pieces.Roles[BarNumbers.Of(b)!.Value]));
        Tag(doc, view, Near(RevitSteelRole.Bracing).FindAll(Steep), BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.35, warnings);
        foreach (var beam in Near(RevitSteelRole.Beam).FindAll(b => !Across(b, along)))
        {
            // Na viga curta o texto encosta no pilar: vai para o lado livre dela.
            var (from, to) = ModelReader.EndsOf(beam)!.Value;
            double Gap(XYZ p) => columns.Select(c => Math.Abs((Middle(Corners(c)) - p).DotProduct(along))).DefaultIfEmpty(double.MaxValue).Min();
            var at = Millimeters(from.DistanceTo(to)) / view.Scale > 15 ? 0.5 : Gap(from) < Gap(to) ? 0.7 : 0.3;
            Tag(doc, view, [beam], BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, at, warnings, below: Near(RevitSteelRole.BottomChord).Count > 0);
        }

        Chain(doc, view, columns, corners, along, -XYZ.BasisZ, warnings);
        Heights(doc, view, corners, warnings);
        return view;
    }

    /// <param name="close">Entra verdadeiro para desenhar só o começo, em 1:20; sai verdadeiro quando os painéis não deixam lugar às marcas das almas, que ficam para esse trecho.</param>
    private static View Truss(Document doc, Structure steel, RevitSteelTruss truss, double wide, List<string> warnings, ref bool close)
    {
        var part = close;
        var shown = truss.Bars.Select(b => steel.Bars[b]).ToList();
        var corners = shown.SelectMany(Corners).ToList();
        var chord = truss.Bars.Where(b => steel.Pieces.Roles[b] is RevitSteelRole.TopChord or RevitSteelRole.BottomChord).Select(b => ModelReader.EndsOf(steel.Bars[b])!.Value).MaxBy(e => e.Start.DistanceTo(e.End));
        var along = new XYZ(chord.End.X - chord.Start.X, chord.End.Y - chord.Start.Y, 0).Normalize();
        // Da esquerda para a direita como na planta.
        if (along.X < -1e-6 || (Math.Abs(along.X) < 1e-6 && along.Y < 0))
            along = -along;
        var look = XYZ.BasisZ.CrossProduct(along);
        var chords = shown.FindAll(b => steel.Pieces.Roles[BarNumbers.Of(b)!.Value] is RevitSteelRole.TopChord or RevitSteelRole.BottomChord);
        var webs = shown.Except(chords).ToList();
        if (part)
        {
            // Até o último montante que cabe; os banzos passam do recorte e saem cortados.
            const int Detail = 20;
            var end = corners.Min(p => p.DotProduct(along)) + Paper(wide - 40) * Detail;
            webs = webs.FindAll(b => Corners(b).Max(p => p.DotProduct(along)) < end);
            shown = [.. chords, .. webs];
            corners = [.. webs.SelectMany(Corners)];
        }

        var title = $"Treliça {truss.Mark}{(part ? ", trecho" : truss.Equal.Count > 1 ? $" ({truss.Equal.Count}x)" : "")}";
        var view = Section(doc, title, along, corners, corners.Min(p => p.DotProduct(look)), Extent(corners, look) + ModelReader.ToFeet(0.1));
        view.Scale = part ? 20 : ScaleFor(Extent(corners, along), wide - 40, 10, 20, 25, 50, 75, 100, 125, 150);
        Frame(doc, view, steel, shown, corners, 26, warnings);
        var stops = webs.Where(b => steel.Pieces.Roles[BarNumbers.Of(b)!.Value] == RevitSteelRole.Vertical).Select(b => Middle(Corners(b)).DotProduct(along)).Order().ToList();
        close = !part && stops.Count > 2 && Millimeters((stops[^1] - stops[0]) / (stops.Count - 1)) / view.Scale < 15;
        if (close)
            shown = [.. shown.Except(webs)];
        // As dos banzos por fora da treliça e, no trecho, no meio do que aparece deles.
        var low = truss.Bars.Where(b => steel.Pieces.Roles[b] == RevitSteelRole.BottomChord).Select(b => steel.Bars[b]).ToList();
        Tag(doc, view, Sparse(steel, shown.Except(chords), along, ModelReader.ToFeet(0.024 * view.Scale)), BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.5, warnings);
        if (part)
        {
            foreach (var bar in chords)
            {
                var (from, to) = ModelReader.EndsOf(bar)!.Value;
                if ((Middle(corners) - from).DotProduct(along) / (to - from).DotProduct(along) is > 0 and < 1 and var at)
                    Tag(doc, view, [bar], BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, at, warnings, below: low.Contains(bar));
            }
        }
        else
        {
            // Fora do meio, onde passa o eixo do projeto.
            Tag(doc, view, [.. chords.Except(low)], BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.45, warnings);
            Tag(doc, view, low, BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.45, warnings, below: true);
        }

        var posts = webs.FindAll(b => steel.Pieces.Roles[BarNumbers.Of(b)!.Value] == RevitSteelRole.Vertical);
        Chain(doc, view, posts, corners, along, -XYZ.BasisZ, warnings);
        SheetArrange.Labels(doc, view);
        return view;
    }

    /// <summary>Das peças de mesma marca a menos de <paramref name="apart"/> uma da outra, só a primeira leva etiqueta.</summary>
    private static List<FamilyInstance> Sparse(Structure steel, IEnumerable<FamilyInstance> bars, XYZ along, double apart)
    {
        var last = new Dictionary<string, double>();
        return [.. bars.Select(b => (Bar: b, At: Middle(Corners(b)).DotProduct(along))).OrderBy(b => b.At).Where(b =>
        {
            var mark = steel.Pieces.Marks[BarNumbers.Of(b.Bar)!.Value];
            if (last.TryGetValue(mark, out var at) && b.At - at < apart)
                return false;
            last[mark] = b.At;
            return true;
        }).Select(b => b.Bar)];
    }

    /// <summary>Planos das mãos-francesas ao longo das terças, um para todos os que têm as mesmas marcas.</summary>
    private static List<(string Marks, List<FamilyInstance> Bars, XYZ Along)> FlyBraces(Structure steel)
    {
        var purlins = steel.With(RevitSteelRole.Purlin);
        if (purlins.Count == 0 || ModelReader.EndsOf(purlins[0]) is not var (a, z))
            return [];
        var along = new XYZ(z.X - a.X, z.Y - a.Y, 0).Normalize();
        if (along.X < -1e-6 || (Math.Abs(along.X) < 1e-6 && along.Y < 0))
            along = -along;
        var across = XYZ.BasisZ.CrossProduct(along);
        double Offset(FamilyInstance bar) => ModelReader.EndsOf(bar)!.Value.Start.DotProduct(across);
        var near = ModelReader.ToFeet(0.05);
        return steel.With(RevitSteelRole.FlyBrace).GroupBy(b => Math.Round(Offset(b) / near)).OrderBy(g => g.Key)
            .Select(g => (Marks: string.Join(", ", g.Select(b => steel.Pieces.Marks[BarNumbers.Of(b)!.Value]).Distinct().Order(StringComparer.Ordinal)),
                Bars: g.Concat(purlins.Where(p => Math.Abs(Offset(p) - Offset(g.First())) < near)).ToList(), Along: along))
            .DistinctBy(g => g.Marks).ToList();
    }

    /// <summary>Corte ao longo da terça, com as mãos-francesas dela e os banzos cortados.</summary>
    private static View Braces(Document doc, Structure steel, (string Marks, List<FamilyInstance> Bars, XYZ Along) braces, double wide, List<string> warnings)
    {
        var (marks, bars, along) = braces;
        // Um pórtico só: o que tem mais mãos-francesas, com um pedaço da terça de cada lado.
        var pieces = bars.Where(b => steel.Pieces.Roles[BarNumbers.Of(b)!.Value] == RevitSteelRole.FlyBrace).ToList();
        double At(FamilyInstance bar) => ModelReader.EndsOf(bar) is var (a, z) ? Math.Min(a.Z, z.Z) == a.Z ? a.DotProduct(along) : z.DotProduct(along) : 0;
        var one = pieces.GroupBy(b => Math.Round(At(b) / ModelReader.ToFeet(0.05))).MaxBy(g => g.Count())!.ToList();
        var corners = one.SelectMany(Corners).ToList();
        corners.AddRange([.. corners.SelectMany(p => new[] { p + along * ModelReader.ToFeet(0.3), p - along * ModelReader.ToFeet(0.3), p + XYZ.BasisZ * ModelReader.ToFeet(0.25) })]);
        var look = XYZ.BasisZ.CrossProduct(along);
        var view = Section(doc, $"Mãos-francesas {marks}", along, corners, corners.Min(p => p.DotProduct(look)), Extent(corners, look));
        view.Scale = ScaleFor(Extent(corners, along), wide - 50, 20, 25, 50, 75, 100);
        var chords = steel.With(RevitSteelRole.TopChord, RevitSteelRole.BottomChord).Where(b => Across(b, along)).ToList();
        Frame(doc, view, steel, [.. one, .. bars.Except(pieces), .. chords], corners, 26, warnings);
        Tag(doc, view, one, BuiltInCategory.OST_StructuralFramingTags, "Reação Viga", true, 0.5, warnings);
        Chain(doc, view, chords, corners, along, -XYZ.BasisZ, warnings);
        SheetArrange.Labels(doc, view);
        return view;
    }

    /// <summary>As cartelas soltas das mãos-francesas, uma de cada forma, com os cantos e os centros dos furos lidos da chapa que o Revit montou.</summary>
    private static List<(string Title, FamilyInstance Brace, XYZ Normal, List<XYZ> Corners, List<XYZ> Holes)> Gussets(Document doc, Structure steel)
    {
        var plates = GussetPieces.All(doc).Where(p => p.Category.BuiltInCategory == BuiltInCategory.OST_StructConnectionPlates && BarNumbers.Of(p) is { } n && steel.Bars.ContainsKey(n)).ToList();
        if (plates.Count == 0)
            return [];
        // A peça solta só tem geometria numa vista.
        using var views = new FilteredElementCollector(doc);
        var view = views.OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && Drawn(v))
            ?? throw new InvalidOperationException("nenhuma vista 3D do projeto mostra as chapas");
        bool Drawn(View3D v)
        {
            using var probe = new Options { View = v };
            return plates[0].get_Geometry(probe) is not null;
        }

        using var options = new Options { View = view };
        var made = new List<(string Mark, string Shape, FamilyInstance Brace, XYZ Normal, List<XYZ> Corners, List<XYZ> Holes)>();
        foreach (var plate in plates)
        {
            var number = BarNumbers.Of(plate)!.Value;
            var (face, at) = (plate.get_Geometry(options) is { } drawn ? Solids(drawn, Transform.Identity) : []).SelectMany(s => s.Solid.Faces.OfType<PlanarFace>().Select(f => (Face: f, s.At)))
                .OrderByDescending(f => f.Face.Area).FirstOrDefault();
            if (face is null)
                throw new InvalidOperationException("o Revit não deu a forma das chapas");
            var loops = face.GetEdgesAsCurveLoops().Select(l => l.SelectMany(c => c.Tessellate().SkipLast(1)).Select(at.OfPoint).ToList()).OrderByDescending(l => l.Max(p => p.DistanceTo(l[0]))).ToList();
            // Ponto no meio de uma borda reta não é canto.
            var corners = loops[0].Where((p, i) => (p - loops[0][(i + loops[0].Count - 1) % loops[0].Count]).Normalize().CrossProduct((loops[0][(i + 1) % loops[0].Count] - p).Normalize()).GetLength() > 0.01).ToList();
            var holes = loops.Skip(1).Select(l => l.Aggregate((a, b) => a + b) / l.Count).ToList();
            var center = Middle(corners);
            // A do outro lado é a mesma, virada.
            var shape = string.Join(" ", corners.Concat(holes).Select(p => Math.Round(Millimeters(p.DistanceTo(center)))).Order());
            made.Add((steel.Pieces.Marks[number], shape, steel.Bars[number], at.OfVector(face.FaceNormal).Normalize(), corners, holes));
        }

        return made.GroupBy(m => m.Mark).OrderBy(g => g.Key, StringComparer.Ordinal).SelectMany(mark =>
        {
            var shapes = mark.GroupBy(m => m.Shape).ToList();
            return shapes.Select((g, i) => ($"Cartela da {mark.Key}{(shapes.Count > 1 ? $", tipo {i + 1}" : "")} ({g.Count()}x)", g.First().Brace, g.First().Normal, g.First().Corners, g.First().Holes));
        }).ToList();
    }

    /// <summary>A cartela sozinha, de frente: os cantos cotados embaixo e à esquerda, e os furos, das bordas, em cima e à direita.</summary>
    private static View Gusset(Document doc, Structure steel, (string Title, FamilyInstance Brace, XYZ Normal, List<XYZ> Corners, List<XYZ> Holes) gusset, List<string> warnings)
    {
        var (title, brace, normal, corners, holes) = gusset;
        if (Math.Abs(normal.Z) > 0.01)
            throw new InvalidOperationException("a chapa não está em pé; cote na folha");
        var along = XYZ.BasisZ.CrossProduct(normal).Normalize();
        if (along.X < -1e-6 || (Math.Abs(along.X) < 1e-6 && along.Y < 0))
            along = -along;
        var look = XYZ.BasisZ.CrossProduct(along);
        var view = Section(doc, title, along, corners, corners.Min(p => p.DotProduct(look)), ModelReader.ToFeet(0.05));
        view.Scale = 5;
        Frame(doc, view, steel, [brace], corners, 14, warnings);
        view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Grids), true);
        foreach (var category in new[] { BuiltInCategory.OST_StructConnectionBolts, BuiltInCategory.OST_StructConnectionWelds, BuiltInCategory.OST_StructuralFraming }.Select(c => new ElementId(c)).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        var rows = new List<(XYZ Along, XYZ Side, List<double> Stops, bool Total)>();
        foreach (var (way, side) in new[] { (view.RightDirection, -view.UpDirection), (view.UpDirection, -view.RightDirection) })
        {
            var at = corners.ConvertAll(p => p.DotProduct(way));
            rows.Add((way, side, Apart(at), true));
            rows.Add((way, -side, Apart([at.Min(), .. holes.Select(p => p.DotProduct(way)), at.Max()]), false));
        }

        var stops = rows.ConvertAll(row => Planes(doc, view, Middle(corners), row.Along, row.Side, row.Stops));
        doc.Regenerate();
        foreach (var ((way, side, _, total), planes) in rows.Zip(stops))
        {
            var references = planes.ConvertAll(p => (p.At, ((ReferencePlane)doc.GetElement(p.Id)).GetReference()));
            bool Row(List<(double At, Reference Reference)> of, double away) =>
                FormSheet.Dimension(doc, view, of, way, side, Middle(corners) + side * (Extent(corners, side) / 2 + Paper(away - 3) * view.Scale), steel: true);
            if (!Row(references, FirstChain) || (total && references.Count > 2 && !Row([references[0], references[^1]], SecondChain)))
                warnings.Add($"{view.Name}: o Revit não aceitou todas as cotas da cartela.");
        }

        return view;
    }

    /// <summary>Em ordem, sem os que estão a menos de 2 mm do anterior.</summary>
    private static List<double> Apart(IEnumerable<double> stops) => stops.Order().Aggregate(new List<double>(), (kept, at) =>
    {
        if (kept.Count == 0 || at - kept[^1] > ModelReader.ToFeet(0.002))
            kept.Add(at);
        return kept;
    });

    /// <summary>Planos de referência, que não são impressos, para prender as cotas do que o Revit não cota; só servem depois de regenerar.</summary>
    private static List<(double At, ElementId Id)> Planes(Document doc, View view, XYZ middle, XYZ along, XYZ side, List<double> stops) => stops.ConvertAll(a =>
    {
        var on = InPlane(view, middle + along * (a - middle.DotProduct(along)));
        return (a, doc.Create.NewReferencePlane(on - side * ModelReader.ToFeet(0.05), on + side * ModelReader.ToFeet(0.05), view.ViewDirection, view).Id);
    });

    /// <summary>Uma base de cada, com metade do maior lado da placa e o comprimento do chumbador: pilares de mesmo perfil com a mesma placa, os mesmos chumbadores e o mesmo dente saem uma vez, com a quantidade.</summary>
    private static List<(string Title, FamilyInstance Column, FamilyInstance? Lug, double Half, double Down)> Bases(Document doc, Structure steel)
    {
        ElementId[] sizes = [.. new[] { BuiltInParameter.STEEL_ELEM_PLATE_THICKNESS, BuiltInParameter.STEEL_ELEM_PLATE_WIDTH, BuiltInParameter.STEEL_ELEM_PLATE_LENGTH, BuiltInParameter.STEEL_ELEM_ANCHOR_DIAMETER,
            BuiltInParameter.STEEL_ELEM_ANCHOR_LENGTH, BuiltInParameter.STEEL_ELEM_PATTERN_INTERMEDIATE_DISTANCE_X, BuiltInParameter.STEEL_ELEM_PATTERN_INTERMEDIATE_DISTANCE_Y }.Select(p => new ElementId(p))];
        var columns = steel.With(RevitSteelRole.Column).ToDictionary(c => c.Id);
        var lugs = ShearLugs.All(doc);
        using var collector = new FilteredElementCollector(doc);
        // Ligação de uma barra só, no pilar, é a placa de base.
        return collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
            .Where(h => h.GetConnectedElementIds() is { Count: 1 } one && columns.ContainsKey(one.First()))
            .Select(h => (Column: columns[h.GetConnectedElementIds().First()], Parts: h.GetSubelements())).Where(b => b.Parts.Count > 0)
            .Select(b => (b.Column, b.Parts, Lug: ShearLugs.Of(lugs, b.Column)))
            .GroupBy(b => $"{b.Column.Symbol.Name} {b.Lug?.Symbol.Id} {string.Join(" ", b.Parts.Select(p => string.Join("x", sizes.Where(p.HasParameter).Select(s => Math.Round(Of(p, s), 1)))).Order(StringComparer.Ordinal))}")
            .Select(g =>
            {
                var marks = string.Join(", ", g.Select(b => steel.Pieces.Marks[BarNumbers.Of(b.Column)!.Value]).Distinct().Order(StringComparer.Ordinal));
                double Largest(params BuiltInParameter[] of) => of.Select(p => new ElementId(p)).SelectMany(id => g.First().Parts.Where(p => p.HasParameter(id)).Select(p => Of(p, id))).DefaultIfEmpty().Max() / 1000;
                return ($"Base {marks}{(g.First().Lug is { } lug ? $" com dente {ShearLugs.MarkOf(lug)}" : "")}{(g.Count() > 1 ? $" ({g.Count()}x)" : "")}", g.First().Column, g.First().Lug, ModelReader.ToFeet(Largest(BuiltInParameter.STEEL_ELEM_PLATE_WIDTH, BuiltInParameter.STEEL_ELEM_PLATE_LENGTH) / 2),
                    ModelReader.ToFeet(Largest(BuiltInParameter.STEEL_ELEM_ANCHOR_LENGTH)));
            }).ToList();

        // Medida em mm; a dos chumbadores vem como texto ("460 mm").
        static double Of(Subelement part, ElementId size) => part.GetParameterValue(size) switch
        {
            DoubleParameterValue v => Millimeters(v.Value),
            StringParameterValue { Value: { } text } when Number().Match(text) is { Success: true } m => double.Parse(m.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture),
            _ => 0,
        };
    }

    /// <summary>A base em 1:10: planta logo acima da placa ou vista de frente para a alma do pilar.</summary>
    private static View Foot(Document doc, Structure steel, (string Title, FamilyInstance Column, FamilyInstance? Lug, double Half, double Down) foot, bool plan, List<string> warnings)
    {
        var (column, lug, half, down) = (foot.Column, foot.Lug, foot.Half, foot.Down);
        // Curto, para caber na largura do desenho.
        var title = plan ? foot.Title : $"{foot.Title.Split(" (")[0]}, vista";
        var (from, to) = ModelReader.EndsOf(column)!.Value;
        var bottom = Math.Min(from.Z, to.Z);
        // O gancho do chumbador passa da placa.
        half += ModelReader.ToFeet(0.06);
        List<XYZ> corners = [new(from.X - half, from.Y - half, bottom - down), new(from.X + half, from.Y + half, bottom), new(from.X - half, from.Y + half, bottom), new(from.X + half, from.Y - half, bottom)];
        View view;
        if (plan)
        {
            var level = ModelReader.Levels(doc).MinBy(l => Math.Abs(l.ProjectElevation - bottom)) ?? throw new InvalidOperationException("o projeto não tem nível");
            view = SlabSheet.Plan(doc, level, corners.Min(p => p.Z), bottom + ModelReader.ToFeet(0.05), Prefix + title, title);
        }
        else
        {
            // Um pedaço do pilar acima da placa.
            corners.Add(new XYZ(from.X, from.Y, bottom + ModelReader.ToFeet(0.35)));
            var along = ModelReader.UpOf(column, XYZ.BasisZ);
            view = Section(doc, title, along, corners, corners.Min(p => p.DotProduct(XYZ.BasisZ.CrossProduct(along))), Extent(corners, XYZ.BasisZ.CrossProduct(along)));
        }

        doc.Regenerate();
        view.Scale = 10;
        // De frente, o concreto em volta dos chumbadores: transparente, porque eles estão dentro dele.
        var concrete = plan ? null : ModelReader.Pedestals(doc).FirstOrDefault(p => Under(p, from));
        Frame(doc, view, steel, [column, .. new[] { lug, concrete }.OfType<FamilyInstance>()], corners, 14, warnings);
        if (concrete is not null)
        {
            using var clear = new OverrideGraphicSettings();
            view.SetElementOverrides(concrete.Id, clear.SetSurfaceTransparency(100));
        }

        // A mesma base serve a vários pilares: o eixo de um deles não é dela.
        view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Grids), true);
        if (!plan)
        {
            if (lug is not null)
                // Fora do pilarete, que é mais largo que a placa.
                LugSizes(doc, view, lug, [.. corners, .. (concrete is null ? [] : Corners(concrete)).Select(p => new XYZ(p.X, p.Y, Middle(corners).Z))], warnings);
            return view;
        }

        // De cima, a solda do pilar na placa é só uma cruz solta.
        view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_StructConnectionWelds), true);
        PlateSizes(doc, view, column, corners, warnings);
        return view;
    }

    /// <summary>Largura do dente embaixo do desenho e altura dele à direita; a espessura está na lista.</summary>
    private static void LugSizes(Document doc, View view, FamilyInstance lug, List<XYZ> corners, List<string> warnings)
    {
        // Família que não deu para pôr na categoria das ligações.
        if (lug.Category is { } category && view.GetCategoryHidden(category.Id))
            view.SetCategoryHidden(category.Id, false);
        doc.Regenerate();
        foreach (var (along, side) in new[] { (view.RightDirection, -XYZ.BasisZ), (XYZ.BasisZ, view.RightDirection) })
        {
            var stops = Faces(lug).Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).Select(f => (At: f.Origin.DotProduct(along), f.Reference)).OrderBy(f => f.At).ToList();
            if (stops.Count < 2 || !FormSheet.Dimension(doc, view, [stops[0], stops[^1]], along, side, Middle(corners) + side * (Extent(corners, side) / 2 + Paper(FirstChain - 3) * view.Scale), steel: true))
                warnings.Add($"{view.Name}: o Revit não aceitou as cotas do dente; as medidas estão na lista.");
        }
    }

    /// <summary>
    /// Cotas da placa e dos chumbadores. O Revit não cota as peças da ligação (sai zero), então as cotas se prendem a planos de referência nas bordas e nos
    /// eixos delas, que não são impressos.
    /// </summary>
    // shortcut: as cotas não acompanham a placa que mudar de tamanho depois; é refazer as folhas, até o Revit cotar peça de ligação.
    private static void PlateSizes(Document doc, View view, FamilyInstance column, List<XYZ> corners, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        var handler = collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>()
            .First(h => h.GetSubelements().Count > 0 && h.GetConnectedElementIds() is { Count: 1 } one && one.First() == column.Id);
        var plates = handler.GetSubelements().Where(p => p.Category?.BuiltInCategory == BuiltInCategory.OST_StructConnectionPlates).Select(p => p.GetBoundingBox(view)).OfType<BoundingBoxXYZ>()
            .Where(b => b.Max.DistanceTo(b.Min) < ModelReader.ToFeet(5)).ToList();
        if (plates.Count == 0)
        {
            warnings.Add($"{view.Name}: o Revit não deu o contorno da placa, e ela ficou sem cotas.");
            return;
        }

        List<XYZ> edges = [.. plates.SelectMany(b => new[] { b.Transform.OfPoint(b.Min), b.Transform.OfPoint(b.Max) })];
        using var options = new Options { View = view };
        // O fuste do chumbador e o furo da placa são cilindros em pé no eixo dele.
        IEnumerable<XYZ> Axes(GeometryElement geometry, Transform at) => geometry.SelectMany(g => g switch
        {
            GeometryInstance i => Axes(i.GetSymbolGeometry(), at.Multiply(i.Transform)),
            Solid solid => solid.Faces.OfType<CylindricalFace>().Where(f => Math.Abs(at.OfVector(f.Axis).Normalize().Z) > 0.999).Select(f => at.OfPoint(f.Origin)),
            _ => [],
        });
        var anchors = handler.get_Geometry(options) is { } drawn ? Axes(drawn, Transform.Identity).ToList() : [];
        var middle = Middle(corners);
        var rows = new[] { (Along: view.RightDirection, Side: view.UpDirection), (Along: view.UpDirection, Side: -view.RightDirection) }.Select(way =>
        {
            double At(XYZ p) => p.DotProduct(way.Along);
            var (low, high) = (edges.Min(At), edges.Max(At));
            var stops = anchors.Select(At).Where(a => a > low && a < high).Order().Aggregate(new List<double> { low }, (kept, a) =>
            {
                if (a - kept[^1] > ModelReader.ToFeet(0.005))
                    kept.Add(a);
                return kept;
            });
            stops.Add(high);
            return (way.Along, way.Side, Planes: Planes(doc, view, middle, way.Along, way.Side, stops));
        }).ToList();
        // O plano novo só serve de referência depois disso.
        doc.Regenerate();
        var used = 0;
        foreach (var (along, side, planes) in rows)
        {
            var stops = planes.ConvertAll(p => (p.At, ((ReferencePlane)doc.GetElement(p.Id)).GetReference()));
            XYZ From(double away) => middle + side * (Extent(corners, side) / 2 + Paper(away) * view.Scale);
            bool Row(List<(double At, Reference Reference)> of, double away) => FormSheet.Dimension(doc, view, of, along, side, From(away - 7), steel: true);
            var (chain, total) = (stops.Count == 2 || Row(stops, FirstChain), Row([stops[0], stops[^1]], stops.Count == 2 ? FirstChain : SecondChain));
            used += (chain && stops.Count > 2 ? 1 : 0) + (total ? 1 : 0);
            if (!chain || !total)
                warnings.Add($"{view.Name}: o Revit não aceitou todas as cotas da placa.");
            if (stops.Count == 2)
                warnings.Add($"{view.Name}: não achei os eixos dos chumbadores; confira os passos na lista.");
        }

        if (used == 0)
            doc.Delete(rows.SelectMany(r => r.Planes).Select(p => p.Id).ToList());
    }

    private static View3D Isometric(Document doc, Structure steel, double wide)
    {
        var view = View3D.CreateIsometric(doc, TypeOf(doc, ViewFamily.ThreeDimensional));
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline, view.DisplayStyle) = (Prefix + "Vista 3D", ViewDetailLevel.Fine, ViewDiscipline.Structural, DisplayStyle.HLR);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set("VISTA 3D");
        FormSheet.OnlyStructure(view);
        // Níveis, eixos e o que estiver longe da estrutura alargam a vista na folha.
        foreach (var category in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_SectionBox }.Select(c => new ElementId(c)).Where(view.CanCategoryBeHidden))
            view.SetCategoryHidden(category, true);
        doc.Regenerate();
        var shown = steel.Bars.Values.ToList();
        var points = shown.SelectMany(Corners).ToList();
        var slack = new XYZ(1, 1, 1);
        using (var box = new BoundingBoxXYZ { Min = new XYZ(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z)) - slack, Max = new XYZ(points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z)) + slack })
            view.SetSectionBox(box);
        view.Scale = ScaleFor(Extent(points, view.RightDirection), wide * 0.7, 25, 50, 75, 100, 125, 150, 200, 250);
        Only(view, shown);
        return view;
    }

    private static ElementId TypeOf(Document doc, ViewFamily family)
    {
        using var types = new FilteredElementCollector(doc);
        return types.OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == family)?.Id ?? throw new InvalidOperationException($"o projeto não tem tipo de vista {family}");
    }

    /// <summary>Corte nativo em pé na frente das peças, com <paramref name="along"/> da esquerda para a direita.</summary>
    /// <param name="face">Onde começam as peças na direção em que a vista olha.</param>
    private static ViewSection Section(Document doc, string title, XYZ along, List<XYZ> corners, double face, double depth)
    {
        var (look, middle, slack) = (XYZ.BasisZ.CrossProduct(along), Middle(corners), ModelReader.ToFeet(0.1));
        var frame = Transform.Identity;
        // A vista olha para o eixo Z do volume; o X dele sai para a esquerda da vista.
        (frame.BasisX, frame.BasisY, frame.BasisZ) = (-along, XYZ.BasisZ, look);
        frame.Origin = new XYZ(middle.X, middle.Y, 0) + look * (face - slack - middle.DotProduct(look));
        var half = Extent(corners, along) / 2 + ModelReader.ToFeet(1);
        using var volume = new BoundingBoxXYZ { Transform = frame, Min = new XYZ(-half, corners.Min(p => p.Z) - slack, 0), Max = new XYZ(half, corners.Max(p => p.Z) + slack, depth + slack) };
        var view = ViewSection.CreateSection(doc, TypeOf(doc, ViewFamily.Section), volume);
        view.ViewTemplateId = ElementId.InvalidElementId;
        (view.Name, view.DetailLevel, view.Discipline) = (Prefix + title, ViewDetailLevel.Fine, ViewDiscipline.Structural);
        view.get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(title.ToUpperInvariant());
        return view;
    }

    /// <summary>Recorte, peças que aparecem e, dos eixos e níveis do projeto, só os que passam pela estrutura.</summary>
    /// <param name="heightMarks">Mostra os níveis em que chega alguma peça.</param>
    private static void Frame(Document doc, View view, Structure steel, List<FamilyInstance> shown, List<XYZ> corners, double margin, List<string> warnings, bool heightMarks = false)
    {
        FormSheet.OnlyStructure(view);
        view.SetCategoryHidden(new ElementId(BuiltInCategory.OST_StructConnections), false);
        Crop(view, corners, margin);
        doc.Regenerate();
        Only(view, shown);
        var ends = steel.With(RevitSteelRole.Column).Select(c => ModelReader.EndsOf(c)!.Value).ToList();
        var near = ModelReader.ToFeet(0.05);
        var heights = steel.Bars.Values.Select(b => ModelReader.EndsOf(b)!.Value).SelectMany(e => new[] { e.Start.Z, e.End.Z }).ToList();
        // Dois níveis na mesma altura são um só na folha: fica o que os pilares usam.
        var used = steel.With(RevitSteelRole.Column).Select(c => c.LevelId).ToHashSet();
        var levels = heightMarks ? ModelReader.Levels(doc).Where(l => heights.Exists(z => Math.Abs(z - l.ProjectElevation) < near)).GroupBy(l => Math.Round(l.ProjectElevation / near))
            .Select(g => g.OrderByDescending(l => used.Contains(l.Id)).First().Id).ToHashSet() : [];
        using var collector = new FilteredElementCollector(doc, view.Id);
        var strange = collector.OfClass(typeof(DatumPlane)).Cast<DatumPlane>().Where(d => d switch
        {
            Grid { Curve: Line line } => !ends.Exists(e => (new XYZ(e.Start.X, e.Start.Y, 0) - new XYZ(line.Origin.X, line.Origin.Y, 0)).CrossProduct(new XYZ(line.Direction.X, line.Direction.Y, 0)).GetLength() < near),
            Level level => !levels.Contains(level.Id),
            _ => true,
        }).Where(d => d.CanBeHidden(view)).Select(d => d.Id).ToList();
        if (strange.Count > 0)
            view.HideElements(strange);
        SlabSheet.Grids(doc, view, corners, warnings, margin - 4);
        doc.Regenerate();
    }

    /// <summary>Esconde o que não é das peças pedidas; a ligação aparece se todas as peças dela aparecem. A que o Revit não montou sairia como um círculo vermelho.</summary>
    private static void Only(View view, List<FamilyInstance> shown)
    {
        var keep = shown.Select(b => b.Id).ToHashSet();
        var numbers = shown.Select(b => BarNumbers.Of(b)).OfType<int>().ToHashSet();
        using var seen = new FilteredElementCollector(view.Document, view.Id);
        ElementId[] categories = [.. Categories.Append(BuiltInCategory.OST_StructConnections).Append(BuiltInCategory.OST_Floors).Append(BuiltInCategory.OST_Walls).Append(BuiltInCategory.OST_Stairs).Select(c => new ElementId(c))];
        var strange = seen.WhereElementIsNotElementType().Where(e => e.Category is { } c && (GussetPieces.IsPiece(e) ? BarNumbers.Of(e) is { } n && !numbers.Contains(n) : categories.Contains(c.Id)
            && !(e is StructuralConnectionHandler handler ? handler.GetSubelements().Count > 0 && handler.GetConnectedElementIds().All(keep.Contains) : keep.Contains(e.Id))) && e.CanBeHidden(view)).Select(e => e.Id).ToList();
        if (strange.Count > 0)
            view.HideElements(strange);
    }

    private static void Tag(Document doc, View view, List<FamilyInstance> bars, BuiltInCategory category, string own, bool markOnly, double at, List<string> warnings, bool below = false, IReadOnlyList<FamilyInstance>? around = null)
    {
        if (bars.Count == 0)
            return;
        var type = FormSheet.TagOf(doc, view, category, own, bars[0], warnings, markOnly);
        foreach (var bar in bars)
        {
            var (from, to) = ModelReader.EndsOf(bar)!.Value;
            var run = InPlane(view, to) - InPlane(view, from);
            // O pilar visto em planta é o ponto do pé, e a etiqueta sai ao lado dele; na elevação, à direita. Na barra, acima da linha dela.
            // Com pilarete, acima do contorno dele, que cortaria o texto.
            var stub = around?.FirstOrDefault(p => Under(p, from));
            var clear = stub is null ? 0 : Corners(stub).Max(p => (p - from).DotProduct(view.UpDirection)) + Paper(5.5) * view.Scale;
            var beside = run.GetLength() < 0.1 * from.DistanceTo(to) ? view.RightDirection * Paper(6) * view.Scale + view.UpDirection * Math.Max(Paper(8) * view.Scale, clear)
                : category == BuiltInCategory.OST_StructuralColumnTags ? view.RightDirection * Paper(14) * view.Scale
                : Above(run.Normalize());
            XYZ Above(XYZ along)
            {
                var out_ = view.ViewDirection.CrossProduct(along);
                var (up, right) = (out_.DotProduct(view.UpDirection), out_.DotProduct(view.RightDirection));
                // Na barra em pé, o lado de cima do texto girado é a esquerda.
                out_ = up < -1e-3 || (Math.Abs(up) <= 1e-3 && right > 0) ? -out_ : out_;
                return out_ * ((below ? -1 : 1) * (Corners(bar).Max(p => (p - from).DotProduct(below ? -out_ : out_)) + Paper(1.8) * view.Scale));
            }

            FormSheet.Mark(doc, view, bar, type, from + (to - from) * at + beside, TagOrientation.Horizontal, warnings);
        }
    }

    /// <summary>O pilarete é deste pilar, que chega à planta em <paramref name="at"/>.</summary>
    private static bool Under(FamilyInstance pedestal, XYZ at) => Middle(Corners(pedestal)) is var c && new XYZ(c.X - at.X, c.Y - at.Y, 0).GetLength() < ModelReader.ToFeet(0.1);

    /// <summary>Contraventamento de fachada, e não de cobertura.</summary>
    private static bool Steep(FamilyInstance bar) => ModelReader.EndsOf(bar) is var (a, z) && Math.Abs((z - a).Normalize().Z) > 0.3;

    private static bool Across(FamilyInstance bar, XYZ along) => ModelReader.EndsOf(bar) is var (a, z) && Math.Abs((z - a).Normalize().DotProduct(along)) < 0.02;

    /// <summary>
    /// Cotas de eixo a eixo das peças que cruzam <paramref name="along"/>, em cadeia e o total, do lado <paramref name="side"/>. Vale a linha do eixo
    /// que a família desenha ou o plano central dela; na que não tem nenhum dos dois, faces ou arestas a uma mesma distância do eixo, que dão as mesmas
    /// medidas. Se elas não são as mesmas em todas (terças das duas águas), a cadeia sai em trechos. Os eixos do projeto em que não há peça entram na
    /// cadeia que passa pelo eixo das peças, e o total vai de um eixo da ponta ao outro.
    /// </summary>
    private static void Chain(Document doc, View view, List<FamilyInstance> bars, List<XYZ> corners, XYZ along, XYZ side, List<string> warnings)
    {
        var row = bars.Where(b => Across(b, along)).Select(b => (Bar: b, At: ModelReader.EndsOf(b)!.Value.Start.DotProduct(along))).OrderBy(b => b.At)
            .Aggregate(new List<(FamilyInstance Bar, double At)>(), (kept, b) =>
            {
                if (kept.Count == 0 || b.At - kept[^1].At > ModelReader.ToFeet(0.05))
                    kept.Add(b);
                return kept;
            });
        if (row.Count < 2)
            return;
        XYZ From(double away) => Middle(corners) + side * (Extent(corners, side) / 2 + Paper(away) * view.Scale);
        using var seen = new FilteredElementCollector(doc, view.Id);
        var grids = seen.OfClass(typeof(Grid)).Cast<Grid>().Where(g => g.Curve is Line line && Math.Abs(line.Direction.DotProduct(along)) < 1e-3)
            .Select(g => (At: ((Line)g.Curve).Origin.DotProduct(along), Reference: new Reference(g))).Where(g => !row.Exists(b => Math.Abs(b.At - g.At) < ModelReader.ToFeet(0.05))).ToList();
        var tried = new HashSet<string>();
        bool Try(IReadOnlyList<(FamilyInstance Bar, double At)> part, IEnumerable<Reference?> references, bool onAxis)
        {
            var stops = part.Zip(references).Where(s => s.Second is not null).Select(s => (s.First.At, Reference: s.Second!)).ToList();
            if (stops.Count < part.Count)
                return false;
            var all = stops.Concat(part.Count == row.Count ? grids : []).OrderBy(s => s.At).ToList();
            if (!(onAxis && all.Count > stops.Count && FormSheet.Dimension(doc, view, all, along, side, From(FirstChain), steel: true, tried))
                && !FormSheet.Dimension(doc, view, stops, along, side, From(FirstChain), steel: true, tried))
                return false;
            if (part.Count == row.Count && all.Count > 2
                && !FormSheet.Dimension(doc, view, [all[0], all[^1]], along, side, From(SecondChain), steel: true) && stops.Count > 2)
                FormSheet.Dimension(doc, view, [stops[0], stops[^1]], along, side, From(SecondChain), steel: true);
            return true;
        }

        FamilyInstanceReferenceType[] planes = [FamilyInstanceReferenceType.CenterLeftRight, FamilyInstanceReferenceType.CenterFrontBack, FamilyInstanceReferenceType.CenterElevation];
        if (new[] { ViewDetailLevel.Fine, ViewDetailLevel.Medium, ViewDetailLevel.Coarse }.Any(d => Try(row, row.Select(b => AxisLine(b.Bar, d)), true))
            || planes.Any(p => Try(row, row.Select(b => b.Bar.GetReferences(p).FirstOrDefault()), true)))
            return;

        var sides = row.ConvertAll(b => Beside(b.Bar, b.At, along));
        var (from, cut) = (0, 0);
        while (from < row.Count)
        {
            // O trecho mais comprido que tem faces ou arestas à mesma distância do eixo em todas as peças.
            var until = row.Count;
            for (; until - from > 1; until--)
            {
                var part = row.GetRange(from, until - from);
                var common = sides.GetRange(from, until - from);
                if (common[0].Keys.Where(k => common.TrueForAll(c => c.ContainsKey(k))).OrderBy(Math.Abs).Take(3).Any(k => Try(part, common.Select(c => c[k]), k == 0)))
                    break;
            }

            (from, cut) = (until, cut + 1);
        }

        if (cut > 1)
            warnings.Add($"{view.Name}: a cadeia de cotas de {row.Count} peças saiu em {cut} trechos, porque o Revit não aceitou uma só; confira os vãos sem cota. O Revit respondeu: {string.Join("; ", tried.Take(3))}.");
    }

    /// <summary>Linha do eixo que a família desenha para o nível de detalhe simples; nulo se ela não tem.</summary>
    private static Reference? AxisLine(FamilyInstance bar, ViewDetailLevel detail)
    {
        if (ModelReader.EndsOf(bar) is not var (from, to))
            return null;
        using var options = new Options { ComputeReferences = true, IncludeNonVisibleObjects = true, DetailLevel = detail };
        var direction = (to - from).Normalize();
        IEnumerable<(Line Line, Transform At)> In(GeometryElement geometry, Transform at) => geometry.SelectMany(g => g switch
        {
            GeometryInstance i => In(i.GetSymbolGeometry(), at.Multiply(i.Transform)),
            Line line => [(line, at)],
            _ => [],
        });
        return In(bar.get_Geometry(options), Transform.Identity).Where(l => l.Line.Reference is not null && l.At.OfVector(l.Line.Direction).CrossProduct(direction).GetLength() < 1e-3
            && (l.At.OfPoint(l.Line.GetEndPoint(0)) - from).CrossProduct(direction).GetLength() < ModelReader.ToFeet(0.0005)).Select(l => l.Line.Reference).FirstOrDefault();
    }

    /// <summary>Faces e arestas da peça que correm com ela, pela distância (décimos de milímetro) delas ao eixo na direção da cota.</summary>
    private static Dictionary<double, Reference> Beside(FamilyInstance bar, double axis, XYZ along)
    {
        var (from, to) = ModelReader.EndsOf(bar)!.Value;
        var direction = (to - from).Normalize();
        return Faces(bar).Where(f => Math.Abs(f.Normal.DotProduct(along)) > 0.9999).Select(f => (At: f.Origin, f.Reference))
            .Concat(Edges(bar).Where(e => Math.Abs(e.Direction.DotProduct(direction)) > 0.9999).Select(e => (e.At, e.Reference)))
            .GroupBy(r => Math.Round(Millimeters(r.At.DotProduct(along) - axis) * 2) / 2).ToDictionary(g => g.Key, g => g.First().Reference);
    }

    /// <summary>Cotas de altura entre os níveis que a vista mostra, à esquerda do desenho.</summary>
    private static void Heights(Document doc, View view, List<XYZ> corners, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc, view.Id);
        var levels = collector.OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
        var (middle, half) = (Middle(corners), Extent(corners, view.RightDirection) / 2);
        // O símbolo do nível perto demais do de baixo vai para o outro lado do desenho, para um nome não cobrir o outro.
        var (left, last) = (new HashSet<ElementId>(), double.MinValue);
        foreach (var level in levels)
        {
            if (Millimeters(level.ProjectElevation - last) / view.Scale < 12)
                left.Add(level.Id);
            else
                last = level.ProjectElevation;
        }

        foreach (var level in levels)
        {
            Try(warnings, $"Nível {level.Name}", () =>
            {
                level.SetDatumExtentType(DatumEnds.End0, view, DatumExtentType.ViewSpecific);
                level.SetDatumExtentType(DatumEnds.End1, view, DatumExtentType.ViewSpecific);
                var at = InPlane(view, new XYZ(middle.X, middle.Y, level.ProjectElevation));
                using var line = Line.CreateBound(at - view.RightDirection * (half + Paper(left.Contains(level.Id) ? 42 : 20) * view.Scale), at + view.RightDirection * (half + Paper(34) * view.Scale));
                level.SetCurveInView(DatumExtentType.ViewSpecific, view, line);
                foreach (var (end, x) in new[] { DatumEnds.End0, DatumEnds.End1 }.Zip(level.GetCurvesInView(DatumExtentType.ViewSpecific, view)[0] is var drawn
                    ? new[] { drawn.GetEndPoint(0), drawn.GetEndPoint(1) } : []))
                {
                    if ((x - at).DotProduct(view.RightDirection) < 0 == left.Contains(level.Id))
                        level.ShowBubbleInView(end, view);
                    else
                        level.HideBubbleInView(end, view);
                }
            });
        }

        if (levels.Count > 1)
            FormSheet.Dimension(doc, view, levels.ConvertAll(l => (l.ProjectElevation, l.GetPlaneReference())), XYZ.BasisZ, -view.RightDirection, middle - view.RightDirection * (half + Paper(FirstChain) * view.Scale), steel: true);
    }

    /// <summary>Categorias das peças das ligações que o projeto tem.</summary>
    private static HashSet<BuiltInCategory> Parts(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>().SelectMany(h => h.GetSubelements()).Select(s => s.Category?.BuiltInCategory ?? BuiltInCategory.INVALID)
            .Concat(GussetPieces.All(doc).Select(p => p.Category.BuiltInCategory)).ToHashSet();
    }

    /// <summary>Lista nativa das peças de uma categoria das ligações: uma linha por tamanho, com a unidade própria, sem o arredondamento do projeto.</summary>
    /// <param name="columns">Parâmetro, título, largura (mm) e precisão em mm; 0 no que não é medida.</param>
    /// <param name="number">Quantas peças há em cada item, que nos parafusos é o grupo; sem ele, a quantidade é a de itens.</param>
    private static ViewSchedule PartTable(Document doc, BuiltInCategory category, string title, (BuiltInParameter Parameter, string Heading, double Width, double Accuracy)[] columns,
        BuiltInParameter? number = null, string? only = null)
    {
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(category));
        table.Name = Prefix + title;
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        foreach (var (parameter, heading, width, accuracy) in columns)
        {
            var source = available.FirstOrDefault(f => f.ParameterId == new ElementId(parameter)) ?? throw new InvalidOperationException($"o Revit não tem o campo {heading}");
            var field = Set(definition.AddField(source), heading, width, accuracy > 0 ? UnitTypeId.Millimeters : null, accuracy);
            // Na categoria do dente também estão as ligações inteiras: valem só as peças com esta marca.
            if (only is not null && parameter == BuiltInParameter.ALL_MODEL_MARK)
                definition.AddFilter(new ScheduleFilter(field.FieldId, ScheduleFilterType.BeginsWith, only));
            // O Revit agrupa por até quatro campos.
            if (definition.GetSortGroupFieldCount() < 4)
                definition.AddSortGroupField(new ScheduleSortGroupField(field.FieldId));
        }

        if (number is { } each && available.FirstOrDefault(f => f.ParameterId == new ElementId(each)) is { } many && definition.AddField(many) is var total)
        {
            Set(total, total.CanTotal() ? "Qtd." : "Por grupo", 14);
            if (total.CanTotal())
                total.DisplayType = ScheduleFieldDisplayType.Totals;
            else
                Set(definition.AddField(ScheduleFieldType.Count), "Grupos", 14);
        }
        else
        {
            Set(definition.AddField(ScheduleFieldType.Count), "Qtd.", 12);
        }

        definition.IsItemized = false;
        Letter(table);
        return table;
    }

    /// <summary>Lista de peças do Revit: uma linha por marca, com o total da estrutura.</summary>
    private static ViewSchedule Table(Document doc)
    {
        // Sem categoria a tabela é de várias: pilares e barras na mesma lista.
        var table = ViewSchedule.CreateSchedule(doc, ElementId.InvalidElementId);
        table.Name = Prefix + "Lista de peças";
        var definition = table.Definition;
        definition.ClearFields();
        var available = definition.GetSchedulableFields();
        ScheduleField Column(ElementId parameter, string heading, double width, ForgeTypeId? unit = null, double accuracy = 1)
        {
            var source = available.FirstOrDefault(f => f.ParameterId == parameter) ?? throw new InvalidOperationException($"o Revit não tem o campo {heading}");
            return Set(definition.AddField(source), heading, width, unit, accuracy);
        }

        Column(new(BuiltInParameter.ALL_MODEL_MARK), "Marca", 13);
        var piece = Column(FormData.IdOf(doc, Piece), "Peça", 28);
        var profile = Column(FormData.IdOf(doc, Profile), "Perfil", 50);
        var count = Set(definition.AddField(ScheduleFieldType.Count), "Qtd.", 11);
        var length = Column(FormData.IdOf(doc, Length), "Eixo a eixo (mm)", 18, UnitTypeId.Millimeters);
        Column(FormData.IdOf(doc, Linear), "kg/m", 13, UnitTypeId.KilogramsPerMeter, 0.01);
        var weight = Column(FormData.IdOf(doc, Weight), "Peso (kg)", 16, UnitTypeId.Kilograms, 0.1);
        definition.AddFilter(new ScheduleFilter(piece.FieldId, ScheduleFilterType.HasValue));
        definition.IsItemized = false;
        // Na ordem em que as marcas foram dadas.
        foreach (var field in new[] { piece, profile, length })
            definition.AddSortGroupField(new ScheduleSortGroupField(field.FieldId));
        foreach (var total in new[] { count, weight }.Where(f => f.CanTotal()))
            total.DisplayType = ScheduleFieldDisplayType.Totals;
        (definition.ShowGrandTotal, definition.ShowGrandTotalTitle) = (true, true);
        Letter(table);
        return table;
    }

    private static ScheduleField Set(ScheduleField field, string heading, double width, ForgeTypeId? unit = null, double accuracy = 1)
    {
        (field.ColumnHeading, field.SheetColumnWidth, field.HorizontalAlignment) = (heading, Paper(width), ScheduleHorizontalAlignment.Center);
        // Diâmetro de parafuso e de chumbador é texto no Revit e não aceita unidade.
        if (unit is not null && UnitUtils.IsMeasurableSpec(field.GetSpecTypeId()) && UnitUtils.IsValidUnit(field.GetSpecTypeId(), unit))
        {
            using var format = new FormatOptions(unit) { Accuracy = accuracy };
            field.SetFormatOptions(format);
        }

        return field;
    }

    /// <summary>Uma transação; com <paramref name="quiet"/>, sem o aviso de marca repetida, que aqui é de propósito.</summary>
    private static void Do(Document doc, string name, Action action, bool quiet = false)
    {
        if (!quiet)
        {
            RebarSheet.Do(doc, name, action);
            return;
        }

        using var transaction = new Transaction(doc, name);
        using var options = transaction.GetFailureHandlingOptions();
        transaction.SetFailureHandlingOptions(options.SetFailuresPreprocessor(new SameMark()));
        transaction.Start();
        action();
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException($"{name}: o Revit não aceitou e desfez tudo.");
    }

    /// <summary>Peças iguais têm a mesma marca: tira o aviso do Revit sobre isso.</summary>
    private sealed class SameMark : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
        {
            foreach (var warning in failuresAccessor.GetFailureMessages().Where(f => f.GetFailureDefinitionId() == BuiltInFailures.GeneralFailures.DuplicateValue))
                failuresAccessor.DeleteWarning(warning);
            return FailureProcessingResult.Continue;
        }
    }
}
