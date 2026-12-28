using System.Globalization;
using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folhas de vigas, de pilares e de fundações no padrão que o João mandou (ADR 0180, 10.1f): várias peças por folha, cada uma com um título só, cuja
/// linha pega todo o desenho dela; barras numeradas em sequência na folha; e a relação e o resumo do aço da folha à direita.
/// </summary>
internal static class PieceSheets
{
    /// <summary>Desenha uma peça no campo; a primeira vista posta é a que leva o título da peça.</summary>
    internal delegate void Drawing(ViewSheet sheet, RevitSheetArea area, ElementId assembly, int bar, Element host, List<Rebar> rebars, List<string> warnings);

    /// <param name="One">A peça com artigo, para as mensagens: "O pilar".</param>
    /// <param name="Many">Para o nome da folha: "dos pilares".</param>
    internal sealed record Kind(string Code, string One, string Of, string Many, Drawing Draw)
    {
        /// <summary>A peça do projeto com o número do Reação.</summary>
        public Func<Document, int, Element?> Find { get; init; } = (doc, bar) => ModelReader.Bars(doc).Find(b => BarNumbers.Of(b) == bar);

        /// <summary>Nome da peça na folha: V37.</summary>
        public Func<Document, int, string>? Named { get; init; }

        /// <summary>Outros elementos da montagem, como as estacas do bloco.</summary>
        public Func<Document, int, IEnumerable<ElementId>>? With { get; init; }

        /// <summary>Orientação da montagem e das vistas dela; nula = a que o Revit escolher.</summary>
        public Func<Document, Element, Transform>? Axes { get; init; }

        /// <summary>
        /// A marca da peça no Revit, se é a sigla e um número, com o nível quando outra peça tem a mesma (a V1 de cada pavimento); sem ela, a sigla e
        /// o número do Reação.
        /// </summary>
        public string NameOf(Document doc, int bar)
        {
            if (Named?.Invoke(doc, bar) is { } named)
                return named;
            var bars = ModelReader.Bars(doc);
            if (bars.Find(b => BarNumbers.Of(b) == bar) is not { } piece || MarkOf(piece) is not { } mark)
                return $"{Code}{bar}";
            var own = PiecesOf(doc, piece).Select(p => p.Id).ToHashSet();
            return bars.Exists(b => MarkOf(b) == mark && !own.Contains(b.Id)) && FormSheet.LevelOf(piece) is { } level ? $"{mark} {level.Name}" : mark;
        }

        /// <summary>Sem o nível, para o nome da folha: os lances do P1 são um pilar só, e o carimbo tem uma linha.</summary>
        public string ShortNameOf(Document doc, int bar) => Named?.Invoke(doc, bar)
            ?? (ModelReader.Bars(doc).Find(b => BarNumbers.Of(b) == bar) is { } piece ? MarkOf(piece) : null) ?? $"{Code}{bar}";

        private string? MarkOf(FamilyInstance bar) => bar.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { } mark
            && mark.StartsWith(Code, StringComparison.Ordinal) && mark.Length > Code.Length && char.IsAsciiDigit(mark[Code.Length]) ? mark : null;
    }

    /// <summary>Os elementos do Revit que são uma peça só na folha: os trechos da viga inteira, a fundação e o pilarete dela; nas outras, o próprio.</summary>
    private static List<Element> PiecesOf(Document doc, Element host)
    {
        if (host is FamilyInstance { StructuralType: StructuralType.Beam } beam)
            return [.. BeamSheet.Pieces(doc, beam)];
        if (ModelReader.IsPedestal(host))
            return ModelReader.Foundation(doc, -BarNumbers.Of(host)!.Value) is { } footing ? [footing, host] : [host];
        return ModelReader.IsFoundation(host) && BarNumbers.Of(host) is { } number && ModelReader.Pedestal(doc, number) is { } pedestal ? [host, pedestal] : [host];
    }

    /// <summary>Papel (mm) entre uma peça e outra, e coluna das tabelas à direita.</summary>
    private const double Gap = 14, Inset = 4;

    internal const double Tables = 85;

    private const string TitleFamily = "Reação Título ";

    private const string List = "Relação do aço", Summary = "Resumo do aço";

    /// <summary>Cria as folhas das peças de uma categoria, na ordem dada, com quantas couberem em cada uma.</summary>
    /// <param name="number">Número da primeira folha; vazio = o seguinte ao maior do projeto.</param>
    public static (IReadOnlyList<ViewSheet> Sheets, IReadOnlyList<string> Warnings) Create(Document doc, Kind kind, IReadOnlyList<int> bars, string number = "", string titleBlock = "")
    {
        var warnings = new List<string>();
        var block = TitleBlock(doc, titleBlock) ?? throw new InvalidOperationException("Não há carimbo carregado no projeto.");
        var lines = LinesOf(doc, block, warnings);
        var sheets = new List<ViewSheet>();
        // Os trechos de uma viga inteira valem uma peça, a do primeiro deles.
        bars = bars.Select(b => kind.Find(doc, b) is { } piece ? BarNumbers.Of(PiecesOf(doc, piece)[0]) ?? b : b).Distinct().ToList();
        Prepare(doc, warnings);
        var (pieces, area, shelves) = (new List<int>(), default(RevitSheetArea), new RevitSheetShelves(0, 0, Gap));
        using var all = new TransactionGroup(doc, $"Folhas {kind.Many}");
        all.Start();

        void Open() => Do(doc, "Folha", () =>
        {
            var sheet = ViewSheet.Create(doc, block.Id);
            Collect(sheet, warnings);
            sheet.SheetNumber = sheets.Count == 0 && number.Length > 0 ? number : NextNumber(doc, sheet);
            doc.Regenerate();
            var free = AreaOf(sheet, lines);
            area = new(free.X + Inset, free.Y + Inset, free.Width - 2 * Inset - Tables - Gap, free.Height - 2 * Inset);
            shelves = new(area.Width, area.Height, Gap);
            sheets.Add(sheet);
            pieces.Clear();
        });

        foreach (var bar in Twins(doc, kind, bars))
        {
            try
            {
                if (sheets.Count == 0)
                    Open();
                if (!Add(doc, kind, sheets[^1], area, shelves, bar, warnings, [1]))
                {
                    if (!shelves.Empty)
                    {
                        Close(doc, kind, sheets[^1], area, pieces, warnings);
                        Open();
                    }

                    // Sozinha na folha, a que não cabe sai em escala menor.
                    if (!Add(doc, kind, sheets[^1], area, shelves, bar, warnings, [1, 0.8, 0.6]))
                        throw new InvalidOperationException($"{kind.One} {bar[0]}: {TooBig}");
                }

                pieces.AddRange(bar);
            }
            catch (Exception e) when (bars.Count > 1 && e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                warnings.Add($"{Title(doc, kind, bar)} ficou sem folha: {e.Message}");
            }
        }

        if (pieces.Count == 0)
        {
            if (sheets.Count < 2)
                throw new InvalidOperationException(string.Join("\n", warnings));
            Do(doc, "Folha vazia", () => doc.Delete(sheets[^1].Id));
            sheets.RemoveAt(sheets.Count - 1);
        }
        else
        {
            Close(doc, kind, sheets[^1], area, pieces, warnings);
        }

        all.Assimilate();
        return (sheets, warnings.Distinct().ToList());
    }

    /// <summary>
    /// Para quem chama sem seleção, com uma peça e o número da folha, como a ponte do SardoAddin: "12: 38, 39" põe também as peças 38 e
    /// 39 na folha 12, "12: forma" faz a planta de forma do pavimento da peça, "12: locação", a de locação das fundações, e "12: aço", as folhas da estrutura metálica.
    /// </summary>
    internal static (ViewSheet Sheet, IReadOnlyList<string> Warnings) CreateOne(Document doc, Kind kind, int bar, string number, string titleBlock)
    {
        var parts = number.Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts is [var own, "forma"])
        {
            var level = kind.Find(doc, bar) is { } piece ? FormSheet.LevelOf(piece) : null;
            return FormSheet.Create(doc, level ?? throw new InvalidOperationException($"{kind.One} {bar} não está num pavimento."), own, titleBlock);
        }

        if (parts is [var place, "locação"])
            return LocationSheet.Create(doc, place, titleBlock);

        if (parts is [var first, "aço"])
        {
            var (steel, notes) = SteelSheet.Create(doc, first, titleBlock);
            return (steel[0], notes);
        }

        List<int> pieces = [bar];
        if (parts.Length == 2)
        {
            pieces.AddRange(parts[1].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(p => int.TryParse(p, out var n) ? n : throw new InvalidOperationException($"Peça {p}: o número da folha com peças é como \"12: 38, 39\".")));
        }

        var (sheets, warnings) = Create(doc, kind, pieces.Distinct().ToList(), parts[0], titleBlock);
        return (sheets[0], warnings);
    }

    /// <summary>
    /// Junta as peças iguais, na ordem dada: elas saem num desenho só, "V37 = V45". O Revit também não dá vistas próprias a montagens iguais.
    /// </summary>
    private static List<List<int>> Twins(Document doc, Kind kind, IReadOnlyList<int> bars)
    {
        var groups = new List<(RevitPieceShape? Shape, List<int> Bars)>();
        foreach (var bar in bars)
        {
            // A que já tem montagem ou folha fica sozinha, para o aviso ser só dela.
            var host = kind.Find(doc, bar);
            var shape = host is null || host.AssemblyInstanceId != ElementId.InvalidElementId || SheetOf(doc, host) is not null ? null : ShapeOf(doc, PiecesOf(doc, host));
            if (shape is not null && groups.Find(g => g.Shape?.SameAs(shape) == true) is { Bars: { } equal })
                equal.Add(bar);
            else
                groups.Add((shape, [bar]));
        }

        return groups.ConvertAll(g => g.Bars);
    }

    private static ICollection<ElementId> SpotsIn(Document doc, ElementId view)
    {
        using var collector = new FilteredElementCollector(doc, view);
        return collector.OfClass(typeof(SpotDimension)).ToElementIds();
    }

    private static string Title(Document doc, Kind kind, IEnumerable<int> bars) => RevitSheetNames.Title([.. bars.Select(b => kind.NameOf(doc, b))]);

    private static List<Rebar> RebarsOf(Document doc, IEnumerable<ElementId> hosts) => RebarWriter.Existing(doc, hosts.ToHashSet()).Select(doc.GetElement).Cast<Rebar>().ToList();

    /// <summary>A peça e as barras dela no eixo da própria peça, para comparar com as outras.</summary>
    private static RevitPieceShape ShapeOf(Document doc, List<Element> pieces)
    {
        var host = pieces[0];
        var foundation = ModelReader.IsFoundation(host);
        using var own = foundation ? FoundationSheet.AxesOf(doc, host).Inverse : ((FamilyInstance)host).GetTransform().Inverse;
        var corners = pieces.SelectMany(p => p is FamilyInstance { StructuralType: StructuralType.Beam, Location: LocationCurve { Curve: Line line } } beam ? WholeCorners(beam, line.Direction) : Corners(p)).Select(own.OfPoint).ToList();
        var middle = Middle(corners);
        double[] Values(XYZ p) => [Millimeters(p.X), Millimeters(p.Y), Millimeters(p.Z)];
        // Todos os vértices: barras de mesmo centro e comprimento podem ter a dobra em outra altura.
        IEnumerable<double> At(Rebar bar, int index) => Axis(bar, index).SelectMany(p => Values(own.OfPoint(p) - middle));
        var size = new[] { XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ }.Select(a => Millimeters(Extent(corners, a)));
        var number = BarNumbers.Of(host);
        var piles = foundation && number is { } id ? ModelReader.Piles(doc, id) : [];
        // A marca da fundação leva o número dela ("F3.1"), e as iguais têm números diferentes.
        string Mark(Rebar bar) => MarkOf(bar) is var mark && foundation && mark.StartsWith($"F{number}.", StringComparison.Ordinal) ? mark[(mark.IndexOf('.', StringComparison.Ordinal) + 1)..] : mark;
        return new(string.Join("/", pieces.Select(p => p.GetTypeId())), size.ToList(), [.. piles.Select(p => new RevitPieceBars($"estaca/{p.GetTypeId()}", Values(own.OfPoint(((LocationPoint)p.Location).Point) - middle))),
            .. RebarsOf(doc, pieces.Select(p => p.Id)).Select(b => new RevitPieceBars($"{Mark(b)}/{b.GetTypeId()}/{b.NumberOfBarPositions}",
            [.. At(b, 0), .. At(b, b.NumberOfBarPositions - 1), Millimeters(b.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0)]))]);
    }

    /// <summary>Folha que já conta as barras desta peça; nula se não há.</summary>
    internal static ViewSheet? SheetOf(Document doc, Element host)
    {
        var key = RebarsOf(doc, [host.Id]).Select(SheetKey.Of).FirstOrDefault(k => k.Length > 0);
        if (key is null)
            return null;
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(c => doc.GetElement(c.ScheduleId) is ViewSchedule t && IsSheetTable(t) && t.Name.EndsWith($" - {key}", StringComparison.Ordinal))
            .Select(c => doc.GetElement(c.OwnerViewId)).OfType<ViewSheet>().FirstOrDefault();
    }

    /// <summary>Desenha a peça e a põe no lugar dela na folha; se não couber em nenhuma das escalas, desfaz.</summary>
    /// <param name="twins">A peça e as iguais a ela, que vão só no título e nas tabelas.</param>
    private static bool Add(Document doc, Kind kind, ViewSheet sheet, RevitSheetArea area, RevitSheetShelves shelves, List<int> twins, List<string> warnings, double[] parts)
    {
        var bar = twins[0];
        var host = kind.Find(doc, bar) ?? throw new InvalidOperationException($"{kind.One} {bar} não está no projeto.");
        if (SheetOf(doc, host) is { } drawn)
            throw new InvalidOperationException($"{kind.One} {bar} já está na folha {drawn.SheetNumber}. Para refazer, apague a folha, as tabelas e as montagens dela.");
        foreach (var part in parts)
        {
            var own = new List<string>();
            using var one = new TransactionGroup(doc, $"{kind.One} {bar}");
            one.Start();
            var pieces = PiecesOf(doc, host);
            var assembly = Assemble(doc, kind.One, pieces, bar, own, kind.With?.Invoke(doc, bar));
            if (kind.Axes is { } axes)
                Do(doc, "Orientação da montagem", () => ((AssemblyInstance)doc.GetElement(assembly)).SetTransform(axes(doc, host)));
            var ports = new List<Viewport>();
            Viewport? under = null;
            Do(doc, "Vistas", () =>
            {
                var before = sheet.GetAllViewports().ToHashSet();
                var rebars = RebarsOf(doc, pieces.Select(p => p.Id));
                kind.Draw(sheet, SheetArrange.Part(area, part), assembly, bar, host, rebars, own);
                doc.Regenerate();
                ports = sheet.GetAllViewports().Where(p => !before.Contains(p)).OrderBy(p => p.Value).Select(doc.GetElement).Cast<Viewport>().ToList();
                // A vista dos apoios da viga não conta no arranjo: vai para baixo da elevação no fim.
                under = ports.Find(p => doc.GetElement(p.ViewId).Name.EndsWith(BeamSheet.OfSupports, StringComparison.Ordinal));
                ports.RemoveAll(p => p == under);
                doc.GetElement(ports[0].ViewId).get_Parameter(BuiltInParameter.VIEW_DESCRIPTION)?.Set(Title(doc, kind, twins));
                // Lances iguais em alturas diferentes: a cota de nível só valeria para o primeiro.
                if (twins.Select(t => kind.Find(doc, t)).OfType<Element>().Select(e => Math.Round(Millimeters(Corners(e).Min(p => p.Z)) / 10)).Distinct().Count() > 1)
                    doc.Delete(ports.SelectMany(p => SpotsIn(doc, ((Viewport)doc.GetElement(p.Id)).ViewId)).ToList());
            });

            var fits = false;
            Do(doc, "Lugar da peça", () =>
            {
                var piece = Gather(doc, ports, own);
                if (shelves.Place(piece.Width, piece.Height) is not var (x, down))
                    return;
                var step = new XYZ(Paper(area.X + x - piece.X), Paper(area.Y + area.Height - down - piece.Height - piece.Y), 0);
                ports.ForEach(p => p.SetBoxCenter(p.GetBoxCenter() + step));
                fits = true;
                if (under is not null)
                    Over(doc, under, ports[0]);
            });
            if (!fits)
            {
                one.RollBack();
                continue;
            }

            one.Assimilate();
            warnings.AddRange(own);
            return true;
        }

        return false;
    }

    /// <summary>Põe uma vista no lugar da outra na folha, ponto do modelo com ponto do modelo, e as fixa para um arrasto não separar as duas.</summary>
    private static void Over(Document doc, Viewport moved, Viewport still)
    {
        doc.Regenerate();
        var (from, to) = ((View)doc.GetElement(moved.ViewId), (View)doc.GetElement(still.ViewId));
        XYZ On(Viewport port, View view) => port.GetProjectionToSheetTransform().OfPoint(view.GetModelToProjectionTransforms()[0].GetModelToProjectionTransform().OfPoint(from.Origin));
        var (wanted, now) = (On(still, to), On(moved, from));
        moved.SetBoxCenter(moved.GetBoxCenter() + new XYZ(wanted.X - now.X, wanted.Y - now.Y, 0));
        (moved.Pinned, still.Pinned) = (true, true);
    }

    /// <summary>
    /// Afasta as vistas da peça que se encostam, centra o título pequeno em cima de cada uma e estende a linha do título da peça por
    /// cima de todas.
    /// </summary>
    /// <returns>O contorno da peça inteira na folha.</returns>
    private static RevitSheetArea Gather(Document doc, List<Viewport> ports, List<string> warnings)
    {
        const double Above = 3, Small = 24;
        var (first, others) = (ports[0], ports.Skip(1).ToList());
        ChangeTitle(doc, first, "Peça", warnings);
        others.ForEach(p => ChangeTitle(doc, p, "Vista", warnings));
        doc.Regenerate();
        foreach (var port in others)
        {
            var body = SheetArrange.On(port.GetBoxOutline());
            TitleAt(doc, port, body.X + body.Width / 2 - Small / 2, body.Y + body.Height + Above, Small);
        }

        var blocks = ports.ConvertAll(p => (IReadOnlyList<RevitSheetArea>)(p == first ? [SheetArrange.On(p.GetBoxOutline())] : [SheetArrange.On(p.GetBoxOutline()), SheetArrange.On(p.GetLabelOutline())]));
        var all = Around(blocks.SelectMany(b => b));
        var shifts = RevitSheetLayout.Arrange(new(all.X, all.Y - 200, all.Width + 400, all.Height + 200), blocks, Inset);
        foreach (var (port, shift) in ports.Zip(shifts))
        {
            if (shift is var (x, y) && (x, y) != (0, 0))
                port.SetBoxCenter(port.GetBoxCenter() + new XYZ(Paper(x), Paper(y), 0));
        }

        doc.Regenerate();
        var drawn = Around(ports.SelectMany(p => p == first ? new[] { SheetArrange.On(p.GetBoxOutline()) } : [SheetArrange.On(p.GetBoxOutline()), SheetArrange.On(p.GetLabelOutline())]));
        TitleAt(doc, first, drawn.X, drawn.Y + drawn.Height + Above, drawn.Width);
        return Around([drawn, SheetArrange.On(first.GetLabelOutline())]);
    }

    internal static RevitSheetArea Around(IEnumerable<RevitSheetArea> boxes)
    {
        var drawn = boxes.Where(b => b.Width > 0).ToList();
        var (x, y) = (drawn.Min(b => b.X), drawn.Min(b => b.Y));
        return new(x, y, drawn.Max(b => b.X + b.Width) - x, drawn.Max(b => b.Y + b.Height) - y);
    }

    /// <summary>Põe o título com a linha a partir de <paramref name="x"/> e o texto todo acima de <paramref name="y"/> (mm da folha).</summary>
    internal static void TitleAt(Document doc, Viewport port, double x, double y, double length)
    {
        port.LabelLineLength = Paper(length);
        using (var box = port.GetBoxOutline())
            port.LabelOffset = new XYZ(Paper(x) - box.MinimumPoint.X, Paper(y) - box.MinimumPoint.Y, 0);
        doc.Regenerate();
        var label = SheetArrange.On(port.GetLabelOutline());
        if (label.Width > 0)
            port.LabelOffset += new XYZ(0, Paper(y - label.Y), 0);
        // A linha acompanha o nome mais comprido que o desenho.
        if (label.Width > length)
            port.LabelLineLength = Paper(label.Width);
        doc.Regenerate();
    }

    private static List<FamilySymbol> TitleSymbols(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfCategory(BuiltInCategory.OST_ViewportLabel).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();
    }

    /// <summary>
    /// Carrega os dois títulos, o grande e o pequeno, feitos de uma família de título do próprio projeto que só tenha nome e escala, com a
    /// letra das pranchas do João. A família só abre fora de transação.
    /// </summary>
    internal static void Titles(Document doc, List<string> warnings)
    {
        (string Name, double Size, double Scale)[] titles = [("Peça", 6, 3), ("Vista", 3, 2.5)];
        var missing = titles.Where(t => !TitleSymbols(doc).Exists(s => s.FamilyName == TitleFamily + t.Name)).ToList();
        if (missing.Count == 0)
            return;
        foreach (var source in TitleSymbols(doc).Where(s => !s.FamilyName.StartsWith(TitleFamily, StringComparison.Ordinal)).Select(s => s.Family).DistinctBy(f => f.Id).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            var family = doc.EditFamily(source);
            var folder = Directory.CreateTempSubdirectory("reacao");
            try
            {
                using var texts = new FilteredElementCollector(family);
                using var curves = new FilteredElementCollector(family);
                var types = texts.OfClass(typeof(TextElement)).Select(t => family.GetElement(t.GetTypeId())).DistinctBy(t => t.Id)
                    .OrderByDescending(t => t.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 0).ToList();
                // O balão é um círculo, e o título com texto fixo tem um tamanho de letra só.
                if (types.Count != 2 || curves.OfClass(typeof(CurveElement)).Cast<CurveElement>().Any(c => c.GeometryCurve is Arc))
                    continue;
                foreach (var (name, size, scale) in missing)
                {
                    Do(family, "Tamanho do título", () =>
                    {
                        types[0].get_Parameter(BuiltInParameter.TEXT_SIZE).Set(Paper(size));
                        types[1].get_Parameter(BuiltInParameter.TEXT_SIZE).Set(Paper(scale));
                        types.ForEach(t => t.get_Parameter(BuiltInParameter.TEXT_FONT)?.Set(Font));
                    });
                    var file = Path.Combine(folder.FullName, $"{TitleFamily}{name}.rfa");
                    using var options = new SaveAsOptions { OverwriteExistingFile = true };
                    family.SaveAs(file, options);
                    Do(doc, "Título das vistas", () => doc.LoadFamily(file));
                }

                return;
            }
            catch (Exception e) when (e is InvalidOperationException or IOException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                warnings.Add($"Título de vista feito de {source.Name}: {e.Message}");
            }
            finally
            {
                // O arquivo fica preso enquanto a família está aberta.
                family.Close(false);
                Try(warnings, "Pasta temporária do título", () => folder.Delete(recursive: true));
            }
        }

        warnings.Add("Não há no projeto uma família de título de vista só com nome e escala: os títulos saem com o padrão do projeto, que tem balão.");
    }

    /// <summary>Tipo de título de vista: o da peça, grande, ou o de uma vista dela, pequeno; os dois sem balão, com a família do Reação.</summary>
    internal static void ChangeTitle(Document doc, Viewport port, string name, List<string> warnings) => Try(warnings, "Título da vista", () =>
    {
        var full = $"Reação {name.ToLowerInvariant()}";
        var type = port.GetValidTypes().Select(doc.GetElement).OfType<ElementType>().FirstOrDefault(t => t.Name == full);
        if (type is null)
        {
            type = ((ElementType)doc.GetElement(port.GetTypeId())).Duplicate(full);
            if (TitleSymbols(doc).Find(t => t.FamilyName == TitleFamily + name) is { } title)
                type.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_LABEL_TAG)?.Set(title.Id);
            type.get_Parameter(BuiltInParameter.VIEWPORT_ATTR_SHOW_EXTENSION_LINE)?.Set(1);
        }

        port.ChangeTypeId(type.Id);
    });

    /// <summary>Numera as barras, afasta as etiquetas, põe as tabelas e dá nome à folha.</summary>
    private static void Close(Document doc, Kind kind, ViewSheet sheet, RevitSheetArea area, List<int> pieces, List<string> warnings)
    {
        var key = kind.NameOf(doc, pieces[0]);
        Do(doc, "Números das barras", () =>
        {
            Claim(doc, key, RebarsOf(doc, pieces.Select(p => kind.Find(doc, p)).OfType<Element>().SelectMany(e => PiecesOf(doc, e)).Select(e => e.Id)));
            Renumber(doc, sheet, warnings);
            pieces.Sort();
            var names = pieces.Select(p => kind.ShortNameOf(doc, p)).Distinct().ToList();
            sheet.Name = names.Count == 1 ? $"Armação {kind.Of} {names[0][(kind.Named is null ? kind.Code.Length : 0)..]}" : $"{char.ToUpperInvariant(kind.Many[4])}{kind.Many[5..]} {RevitSheetNames.Of(names)}";
        });
        Do(doc, "Lugar das etiquetas", () =>
        {
            foreach (var view in sheet.GetAllViewports().Select(p => doc.GetElement(((Viewport)doc.GetElement(p)).ViewId)).OfType<View>())
                Try(warnings, $"Lugar das etiquetas em {view.Name}", () => SheetArrange.Labels(doc, view));
        });

        PutTables(doc, sheet, area, key, warnings);
    }

    /// <summary>Títulos e tabelas-modelo no projeto, antes da folha: eles abrem as próprias transações.</summary>
    internal static void Prepare(Document doc, List<string> warnings)
    {
        Titles(doc, warnings);
    }

    /// <summary>Põe as barras na folha <paramref name="key"/>. De uma folha apagada antes, outra ainda pode ter o mesmo nome.</summary>
    internal static void Claim(Document doc, string key, IEnumerable<Rebar> bars)
    {
        SheetKey.Set(doc, "", SheetKey.BarsOf(doc, key));
        SheetKey.Set(doc, key, bars);
    }

    /// <summary>A relação e o resumo do aço da folha, na coluna à direita do campo dos desenhos.</summary>
    internal static void PutTables(Document doc, ViewSheet sheet, RevitSheetArea area, string key, List<string> warnings)
    {
        var tables = new List<ViewSchedule>();
        Do(doc, "Tabelas do aço", () => Try(warnings, "Tabelas do aço", () => tables.AddRange([ScheduleOf(doc, List, key, warnings), ScheduleOf(doc, Summary, key, warnings)])));
        var top = area.Y + area.Height;
        foreach (var table in tables)
        {
            ScheduleSheetInstance? copy = null;
            // Em transação própria: a cópia só tem tamanho depois de gravada.
            Do(doc, $"{table.Name} na folha", () => copy = ScheduleSheetInstance.Create(doc, sheet.Id, table.Id, new XYZ(Paper(area.X + area.Width + Gap), Paper(top), 0)));
            using var box = copy!.get_BoundingBox(sheet);
            if (box is not null)
                top = Millimeters(box.Min.Y) - 8;
        }

        if (top < area.Y)
            warnings.Add($"Folha {sheet.SheetNumber}: as tabelas do aço passam do campo livre. Crie as folhas com menos peças de cada vez.");
    }

    /// <summary>"Lajes Térreo" ou, com nome de nível comprido, "Lajes nível 3,00": no carimbo do projeto cabem uns 25 caracteres numa linha.</summary>
    internal static string LevelSheet(string what, Level level) => $"{what} {level.Name}" is { Length: <= 25 } name ? name
        : string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"{what} nível {ModelReader.ToMeters(level.ProjectElevation):0.00}");

    /// <summary>
    /// Põe a folha na coleção de folhas da estrutura, que o carimbo do João mostra em letra grande: a do projeto com ESTRUTURA no nome e mais
    /// folhas ou, sem nenhuma, uma nova.
    /// </summary>
    internal static void Collect(ViewSheet sheet, List<string> warnings) => Try(warnings, "Coleção da folha", () =>
    {
        var doc = sheet.Document;
        using FilteredElementCollector sheets = new(doc), collections = new(doc);
        var used = sheets.OfClass(typeof(ViewSheet)).Cast<ViewSheet>().ToLookup(s => s.SheetCollectionId);
        var ours = collections.OfClass(typeof(SheetCollection)).Cast<SheetCollection>().Where(c => c.Name.Contains("ESTRUTURA", StringComparison.OrdinalIgnoreCase)).MaxBy(c => used[c.Id].Count());
        sheet.SheetCollectionId = (ours ?? SheetCollection.Create(doc, "PROJETO ESTRUTURAL")).Id;
    });

    /// <summary>O número seguinte ao maior das folhas do projeto que são só número.</summary>
    internal static string NextNumber(Document doc, ViewSheet but)
    {
        using var collector = new FilteredElementCollector(doc);
        var last = collector.OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => s.Id != but.Id).Select(s => int.TryParse(s.SheetNumber, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return $"{last + 1:00}";
    }

    /// <summary>Numera de novo as barras de todas as folhas de peças, depois de a armadura mudar.</summary>
    internal static void RenumberAll(Document doc, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        foreach (var sheet in collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(c => doc.GetElement(c.ScheduleId) is ViewSchedule t && IsSheetTable(t))
            .Select(c => c.OwnerViewId).Distinct().Select(doc.GetElement).OfType<ViewSheet>().ToList())
            Renumber(doc, sheet, warnings);
    }

    /// <summary>Tabela de vergalhões que conta os de uma folha de peças.</summary>
    internal static bool IsSheetTable(ViewSchedule table) => SheetKey.Parameter(table.Document) is { } key
        && table.Definition.GetFieldOrder().Any(f => table.Definition.GetField(f).ParameterId == key);

    private static void Renumber(Document doc, ViewSheet sheet, List<string> warnings)
    {
        var drawn = sheet.GetAllViewports().OrderBy(p => p.Value).Select(p => (doc.GetElement(((Viewport)doc.GetElement(p)).ViewId) as View)?.AssociatedAssemblyInstanceId).OfType<ElementId>().Distinct()
            .Select(doc.GetElement).OfType<AssemblyInstance>().SelectMany(a => a.GetMemberIds().Select(doc.GetElement).OfType<Rebar>().OrderBy(b => MarkOf(b).Length).ThenBy(MarkOf, StringComparer.Ordinal)).ToList();
        if (drawn.Count == 0)
        {
            // A folha das lajes não tem montagem: vale o nível das barras dela.
            SlabSheet.Renumber(doc, KeyOn(doc, sheet));
            return;
        }

        // As iguais às desenhadas entram depois delas, e a barra que chegou por último ainda não tem a folha gravada.
        var key = drawn.Select(SheetKey.Of).FirstOrDefault(k => k.Length > 0) ?? "";
        var hosts = SheetKey.BarsOf(doc, key).Select(b => b.GetHostId()).Concat(drawn.Select(b => b.GetHostId())).ToHashSet();
        var others = hosts.Except(drawn.Select(b => b.GetHostId())).Select(doc.GetElement).OfType<Element>().ToList();
        List<Rebar> bars = [.. drawn, .. RebarsOf(doc, others.Select(o => o.Id)).OrderBy(b => MarkOf(b).Length).ThenBy(MarkOf, StringComparer.Ordinal)];
        SheetKey.Set(doc, key, bars);
        if (others.Count > 0)
        {
            List<List<Element>> Whole(IEnumerable<Element> of) => of.Select(e => PiecesOf(doc, e)).DistinctBy(p => p[0].Id).ToList();
            var shapes = Whole(drawn.Select(b => b.GetHostId()).Distinct().Select(doc.GetElement).OfType<Element>()).ConvertAll(p => ShapeOf(doc, p));
            warnings.AddRange(Whole(others).Where(o => ShapeOf(doc, o) is var shape && !shapes.Exists(shape.SameAs)).Select(o => o[0])
                .Select(o => $"{(ModelReader.IsFoundation(o) ? "A fundação" : o is FamilyInstance { StructuralType: StructuralType.Beam } ? "A viga" : "O pilar")} {BarNumbers.Of(o)} deixou de ser igual ao desenho da folha {sheet.SheetNumber}. As tabelas estão certas; refaça a folha para o desenho."));
        }

        Number(doc, bars);
    }

    /// <summary>A folha, como está gravada nas barras, pelo nome das tabelas dela.</summary>
    private static string KeyOn(Document doc, ViewSheet sheet)
    {
        using var collector = new FilteredElementCollector(doc, sheet.Id);
        var name = collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Select(c => doc.GetElement(c.ScheduleId)).OfType<ViewSchedule>().FirstOrDefault(IsSheetTable)?.Name ?? "";
        return name.Split(" - ", 2) is [_, var key] ? key : "";
    }

    /// <summary>Numera em sequência as barras de uma folha, na ordem dada.</summary>
    internal static void Number(Document doc, List<Rebar> bars)
    {
        var numbers = RevitBarNumbering.Assign(bars.ConvertAll(b => Describe(doc, b)));
        foreach (var (bar, number) in bars.Zip(numbers))
            RebarMarks.Show(bar, $"N{number}");
    }

    private static RevitSheetBar Describe(Document doc, Rebar bar)
    {
        var type = (RebarBarType)doc.GetElement(bar.GetTypeId());
        var sides = bar.GetTransformedCenterlineCurves(false, true, true, MultiplanarOption.IncludeOnlyPlanarCurves, 0).OfType<Line>().Select(l => Millimeters(l.Length) / 10).ToList();
        var length = Millimeters(bar.get_Parameter(BuiltInParameter.REBAR_ELEM_LENGTH)?.AsDouble() ?? 0) / 10;
        return new($"{bar.GetHostId().Value}/{MarkOf(bar)}", type.Name.Contains("60", StringComparison.Ordinal) ? 60 : 50, Math.Round(Millimeters(type.BarNominalDiameter), 1), length, sides, IsTransverse(bar));
    }

    /// <summary>As duas tabelas-modelo, de que saem as de cada folha.</summary>
    private static List<ViewSchedule> ModelTablesOf(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
            .Where(t => !t.IsTemplate && t.Name is List or Summary && t.Definition.CategoryId == new ElementId(BuiltInCategory.OST_Rebar) && t.Definition.IsFilteredBySheet).ToList();
    }

    /// <summary>A tabela desta folha, tirada da tabela-modelo do projeto; sem ela, criada aqui.</summary>
    private static ViewSchedule ScheduleOf(Document doc, string name, string key, List<string> warnings)
    {
        var full = $"{name} - {key}";
        using (var collector = new FilteredElementCollector(doc))
        {
            // Sobra de uma folha apagada.
            if (collector.OfClass(typeof(ViewSchedule)).FirstOrDefault(t => t.Name == full) is { } old)
                doc.Delete(old.Id);
        }

        ViewSchedule table;
        if (ModelTablesOf(doc).Find(t => t.Name == name) is { } model)
        {
            table = (ViewSchedule)doc.GetElement(model.Duplicate(ViewDuplicateOption.Duplicate));
            table.Name = full;
        }
        else
        {
            table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Rebar));
            Fill(table, full, warnings, summary: name == Summary, width: Tables);
        }

        var definition = table.Definition;
        definition.IsFilteredBySheet = false;
        var field = definition.AddField(definition.GetSchedulableFields().First(f => f.ParameterId == SheetKey.Parameter(doc)));
        field.IsHidden = true;
        definition.AddFilter(new ScheduleFilter(field.FieldId, ScheduleFilterType.Equal, key));
        // O nome da tabela leva a folha; o título que se lê, não.
        Try(warnings, "Título da tabela", () =>
        {
            var header = table.GetTableData().GetSectionData(SectionType.Header);
            header.SetCellText(header.FirstRowNumber, header.FirstColumnNumber, name);
        });
        return table;
    }
}
