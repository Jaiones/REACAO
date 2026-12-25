using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Reacao.Interop.Revit;
using static Reacao.Revit.RebarSheet;

namespace Reacao.Revit;

/// <summary>
/// Folhas de vigas e de pilares no padrão que o João mandou (ADR 0180, 10.1f): várias peças por folha, cada uma com um título só, cuja
/// linha pega todo o desenho dela; barras numeradas em sequência na folha; e a relação e o resumo do aço da folha à direita.
/// </summary>
internal static class PieceSheets
{
    /// <summary>Desenha uma peça no campo; a primeira vista posta é a que leva o título da peça.</summary>
    internal delegate void Drawing(ViewSheet sheet, RevitSheetArea area, ElementId assembly, int bar, Element host, List<Rebar> rebars, List<string> warnings);

    /// <param name="One">A peça com artigo, para as mensagens: "O pilar".</param>
    /// <param name="Many">Para o nome da folha: "dos pilares".</param>
    internal sealed record Kind(string Code, string One, string Of, string Many, Drawing Draw);

    /// <summary>Papel (mm) entre uma peça e outra, e coluna das tabelas à direita.</summary>
    private const double Gap = 14, Inset = 4, Tables = 85;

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
        Titles(doc, warnings);
        Try(warnings, "Tabelas do aço", () => CopyTables(doc));
        var (pieces, area, shelves) = (new List<int>(), default(RevitSheetArea), new RevitSheetShelves(0, 0, Gap));
        using var all = new TransactionGroup(doc, $"Folhas {kind.Many}");
        all.Start();

        void Open() => Do(doc, "Folha", () =>
        {
            var sheet = ViewSheet.Create(doc, block.Id);
            sheet.SheetNumber = sheets.Count == 0 && number.Length > 0 ? number : NextNumber(doc, sheet);
            doc.Regenerate();
            var free = AreaOf(sheet, lines);
            area = new(free.X + Inset, free.Y + Inset, free.Width - 2 * Inset - Tables - Gap, free.Height - 2 * Inset);
            shelves = new(area.Width, area.Height, Gap);
            sheets.Add(sheet);
            pieces.Clear();
        });

        foreach (var bar in bars)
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
                        throw new InvalidOperationException($"{kind.One} {bar}: {TooBig}");
                }

                pieces.Add(bar);
            }
            catch (Exception e) when (bars.Count > 1 && e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                warnings.Add($"{kind.Code}{bar} ficou sem folha: {e.Message}");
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
    /// 39 na folha 12, e "12: forma" faz a planta de forma do pavimento da peça.
    /// </summary>
    internal static (ViewSheet Sheet, IReadOnlyList<string> Warnings) CreateOne(Document doc, Kind kind, int bar, string number, string titleBlock)
    {
        var parts = number.Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts is [var own, "forma"])
        {
            var level = ModelReader.Bars(doc).Find(b => BarNumbers.Of(b) == bar) is { } piece ? FormSheet.LevelOf(piece) : null;
            return FormSheet.Create(doc, level ?? throw new InvalidOperationException($"{kind.One} {bar} não está num pavimento."), own, titleBlock);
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

    /// <summary>Desenha a peça e a põe no lugar dela na folha; se não couber em nenhuma das escalas, desfaz.</summary>
    private static bool Add(Document doc, Kind kind, ViewSheet sheet, RevitSheetArea area, RevitSheetShelves shelves, int bar, List<string> warnings, double[] parts)
    {
        var host = ModelReader.Bars(doc).Find(b => BarNumbers.Of(b) == bar) ?? throw new InvalidOperationException($"{kind.One} {bar} não está no projeto.");
        foreach (var part in parts)
        {
            var own = new List<string>();
            using var one = new TransactionGroup(doc, $"{kind.One} {bar}");
            one.Start();
            var assembly = Assemble(doc, kind.One, host, bar, own);
            var ports = new List<Viewport>();
            Do(doc, "Vistas", () =>
            {
                var before = sheet.GetAllViewports().ToHashSet();
                var rebars = RebarWriter.Existing(doc, [host.Id]).Select(doc.GetElement).Cast<Rebar>().ToList();
                kind.Draw(sheet, SheetArrange.Part(area, part), assembly, bar, host, rebars, own);
                doc.Regenerate();
                ports = sheet.GetAllViewports().Where(p => !before.Contains(p)).OrderBy(p => p.Value).Select(doc.GetElement).Cast<Viewport>().ToList();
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

    private static RevitSheetArea Around(IEnumerable<RevitSheetArea> boxes)
    {
        var drawn = boxes.Where(b => b.Width > 0).ToList();
        var (x, y) = (drawn.Min(b => b.X), drawn.Min(b => b.Y));
        return new(x, y, drawn.Max(b => b.X + b.Width) - x, drawn.Max(b => b.Y + b.Height) - y);
    }

    /// <summary>Põe o título com a linha a partir de <paramref name="x"/> e o texto todo acima de <paramref name="y"/> (mm da folha).</summary>
    private static void TitleAt(Document doc, Viewport port, double x, double y, double length)
    {
        port.LabelLineLength = Paper(length);
        using (var box = port.GetBoxOutline())
            port.LabelOffset = new XYZ(Paper(x) - box.MinimumPoint.X, Paper(y) - box.MinimumPoint.Y, 0);
        doc.Regenerate();
        var label = SheetArrange.On(port.GetLabelOutline());
        if (label.Width > 0)
            port.LabelOffset += new XYZ(0, Paper(y - label.Y), 0);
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
        Do(doc, "Números das barras", () =>
        {
            Renumber(doc, sheet);
            sheet.Name = $"Armação {(pieces.Count == 1 ? $"{kind.Of} {pieces[0]}" : $"{kind.Many} {Names(kind.Code, pieces)}")}";
        });
        Do(doc, "Lugar das etiquetas", () =>
        {
            foreach (var view in sheet.GetAllViewports().Select(p => doc.GetElement(((Viewport)doc.GetElement(p)).ViewId)).OfType<View>())
                Try(warnings, $"Lugar das etiquetas em {view.Name}", () => SheetArrange.Labels(doc, view));
        });

        var tables = new List<ViewSchedule>();
        Do(doc, "Tabelas do aço", () => Try(warnings, "Tabelas do aço", () => tables.AddRange([ScheduleOf(doc, List, warnings), ScheduleOf(doc, Summary, warnings)])));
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

    private static string Names(string code, List<int> pieces) => pieces.Count > 2 && pieces[^1] - pieces[0] == pieces.Count - 1 ? $"{code}{pieces[0]} a {code}{pieces[^1]}"
        : string.Join(", ", pieces.Take(3).Select(p => $"{code}{p}")) + (pieces.Count > 3 ? $" e mais {pieces.Count - 3}" : "");

    /// <summary>O número seguinte ao maior das folhas do projeto que são só número.</summary>
    internal static string NextNumber(Document doc, ViewSheet but)
    {
        using var collector = new FilteredElementCollector(doc);
        var last = collector.OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => s.Id != but.Id).Select(s => int.TryParse(s.SheetNumber, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return $"{last + 1:00}";
    }

    /// <summary>Numera de novo as barras de todas as folhas de peças, depois de a armadura mudar.</summary>
    internal static void RenumberAll(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        foreach (var sheet in collector.OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>().Where(c => doc.GetElement(c.ScheduleId) is ViewSchedule t && IsSheetTable(t))
            .Select(c => c.OwnerViewId).Distinct().Select(doc.GetElement).OfType<ViewSheet>().ToList())
            Renumber(doc, sheet);
    }

    /// <summary>Tabela de vergalhões que mostra só os da folha em que está.</summary>
    internal static bool IsSheetTable(ViewSchedule table) => table.Definition.CategoryId == new ElementId(BuiltInCategory.OST_Rebar) && table.Definition.IsFilteredBySheet;

    private static void Renumber(Document doc, ViewSheet sheet)
    {
        var bars = sheet.GetAllViewports().OrderBy(p => p.Value).Select(p => (doc.GetElement(((Viewport)doc.GetElement(p)).ViewId) as View)?.AssociatedAssemblyInstanceId).OfType<ElementId>().Distinct()
            .Select(doc.GetElement).OfType<AssemblyInstance>().SelectMany(a => a.GetMemberIds().Select(doc.GetElement).OfType<Rebar>().OrderBy(MarkOf, StringComparer.Ordinal)).ToList();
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

    private static List<ViewSchedule> SheetTablesOf(Document doc)
    {
        using var collector = new FilteredElementCollector(doc);
        return collector.OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(t => !t.IsTemplate && IsSheetTable(t)).ToList();
    }

    /// <summary>
    /// Traz as tabelas do arquivo que fica ao lado do add-in. O peso + 10 % é um valor calculado, e a API não cria a fórmula: só a tabela
    /// feita no Revit a tem.
    /// </summary>
    private static void CopyTables(Document doc)
    {
        var file = Path.Combine(Path.GetDirectoryName(typeof(PieceSheets).Assembly.Location) ?? "", "Reação Tabelas.rvt");
        var here = SheetTablesOf(doc).Select(t => t.Name).ToHashSet();
        if ((here.Contains(List) && here.Contains(Summary)) || !File.Exists(file))
            return;
        var source = doc.Application.OpenDocumentFile(file);
        try
        {
            var tables = SheetTablesOf(source).Where(t => t.Name is List or Summary && !here.Contains(t.Name)).Select(t => t.Id).ToList();
            using var options = new CopyPasteOptions();
            options.SetDuplicateTypeNamesHandler(new KeepTypes());
            if (tables.Count > 0)
                Do(doc, "Tabelas do aço", () => ElementTransformUtils.CopyElements(source, tables, doc, Transform.Identity, options));
        }
        finally
        {
            source.Close(false);
        }
    }

    private sealed class KeepTypes : IDuplicateTypeNamesHandler
    {
        public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) => DuplicateTypeAction.UseDestinationTypes;
    }

    /// <summary>A tabela do projeto com esse nome que mostra só o que há na folha; criada na primeira vez e usada em todas as folhas.</summary>
    private static ViewSchedule ScheduleOf(Document doc, string name, List<string> warnings)
    {
        using var collector = new FilteredElementCollector(doc);
        var known = collector.OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(t => !t.IsTemplate).ToList();
        if (known.Find(t => t.Name == name && IsSheetTable(t)) is { } ready)
            return ready;
        var table = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Rebar));
        Fill(table, known.Exists(t => t.Name == name) ? $"{name} da folha" : name, warnings, summary: name == Summary, width: Tables);
        table.Definition.IsFilteredBySheet = true;
        if (name == Summary)
            warnings.Add("Resumo do aço sem o peso + 10 %: falta o arquivo \"Reação Tabelas.rvt\" ao lado do add-in.");
        return table;
    }
}
