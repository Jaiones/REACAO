using System.IO;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>Numera as barras do projeto e grava o pacote para o Reação.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class SendCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument.Document;
        using var dialog = new FileSaveDialog($"Pacote do Reação (*.{RevitPackage.Extension})|*.{RevitPackage.Extension}")
        {
            Title = "Enviar ao Reação",
            InitialFileName = Path.GetFileNameWithoutExtension(doc.Title) + "." + RevitPackage.Extension,
        };
        if (dialog.Show() != ItemSelectionDialogResult.Confirmed)
            return Result.Cancelled;

        try
        {
            var package = ReacaoExchange.Send(doc);
            File.WriteAllText(ModelPathUtils.ConvertModelPathToUserVisiblePath(dialog.GetSelectedModelPath()), package.ToJson());
            Messages.Show("Enviar ao Reação", $"{package.Bars.Count} barra(s), {package.Levels.Count} nível(is) e {package.Supports.Count} apoio(s) gravados.",
                "No Reação, abra com Arquivo > Importar do Revit.", package.Warnings);
            return Result.Succeeded;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            message = e.Message;
            return Result.Failed;
        }
    }
}

/// <summary>Lê o pacote do Reação, mostra o que muda e, com a confirmação, cria e atualiza as barras.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ReceiveCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var doc = commandData.Application.ActiveUIDocument.Document;
        using var dialog = new FileOpenDialog($"Pacote do Reação (*.{RevitPackage.Extension})|*.{RevitPackage.Extension}") { Title = "Receber do Reação" };
        if (dialog.Show() != ItemSelectionDialogResult.Confirmed)
            return Result.Cancelled;

        try
        {
            var package = RevitPackage.FromJson(File.ReadAllText(ModelPathUtils.ConvertModelPathToUserVisiblePath(dialog.GetSelectedModelPath())));
            var incoming = ReacaoExchange.Prepare(doc, package);
            if (!Messages.Confirm("Receber do Reação", incoming.Summary, "Nada é apagado. Aplicar no projeto?", incoming.Notes))
                return Result.Cancelled;

            var warnings = ReacaoExchange.Apply(doc, incoming);
            Messages.Show("Receber do Reação", "Barras recebidas.", incoming.Summary, warnings);
            return Result.Succeeded;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            message = e.Message;
            return Result.Failed;
        }
    }
}

/// <summary>Cria as folhas de armação do que está selecionado e já recebeu armadura do Reação: pilares juntos, vigas juntas, uma por fundação e uma por pavimento de laje.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ColumnSheetCommand : IExternalCommand
{
    private const string Title = "Folha de armação";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        var doc = ui.Document;
        (Func<Element, int?> NumberOf, PieceSheets.Kind Kind)[] together = [(ColumnSheet.NumberOf, ColumnSheet.Kind(doc)), (BeamSheet.NumberOf, BeamSheet.Kind(doc))];
        (Func<Element, int?> NumberOf, string Code, Func<Document, int, string, (ViewSheet Sheet, IReadOnlyList<string> Warnings)> Create)[] kinds =
        [
            (FoundationSheet.NumberOf, "F", (d, n, s) => FoundationSheet.Create(d, n, s)),
            (SlabSheet.NumberOf, "L", (d, n, s) => SlabSheet.Create(d, n, s)),
        ];
        var selected = ui.Selection.GetElementIds().Select(doc.GetElement).ToList();
        var parts = kinds.SelectMany(k => selected.Select(k.NumberOf).OfType<int>().Distinct().Order().Select(n => (Number: n, k.Code, k.Create))).ToList();
        var groups = together.Select(k => (k.Kind, Pieces: selected.Select(k.NumberOf).OfType<int>().Distinct().Order().ToList())).Where(g => g.Pieces.Count > 0).ToList();
        if (parts.Count + groups.Count == 0)
        {
            Messages.Show(Title, "Selecione um ou mais pilares, vigas, lajes ou fundações.", "Servem os que vieram do Reação com armadura.", []);
            return Result.Cancelled;
        }

        using var collector = new FilteredElementCollector(doc);
        var numbers = collector.OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (notes, last, created) = (new List<string>(), (ViewSheet?)null, 0);
        foreach (var (kind, pieces) in groups)
        {
            try
            {
                var (sheets, warnings) = PieceSheets.Create(doc, kind, pieces);
                numbers.UnionWith(sheets.Select(s => s.SheetNumber));
                (last, created) = (sheets[^1], created + sheets.Count);
                notes.AddRange(warnings.Where(w => !notes.Contains(w)));
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                notes.Add(e.Message);
            }
        }

        foreach (var part in parts)
        {
            // Curto: o carimbo do projeto escreve o total de folhas logo depois de uns cinco caracteres.
            var number = $"{part.Code}{part.Number}";
            for (var i = 2; !numbers.Add(number); i++)
                number = $"{part.Code}{part.Number}-{i}";
            try
            {
                (last, var warnings) = part.Create(doc, part.Number, number);
                created++;
                notes.AddRange(warnings.Where(w => !notes.Contains(w)));
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                notes.Add(e.Message);
            }
        }

        if (last is not null)
            ui.RequestViewChange(last);
        Messages.Show(Title, $"{created} folha(s) criada(s).", $"{parts.Count + groups.Sum(g => g.Pieces.Count)} peça(s) selecionada(s).", notes);
        return created > 0 ? Result.Succeeded : Result.Failed;
    }
}

/// <summary>Cria a planta de forma dos pavimentos do que está selecionado ou, sem seleção, de todos os que têm viga ou laje.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class FormSheetCommand : IExternalCommand
{
    private const string Title = "Planta de forma";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        var doc = ui.Document;
        var selected = ui.Selection.GetElementIds().Select(doc.GetElement).Select(FormSheet.LevelOf).OfType<Level>().Select(l => l.Id).ToHashSet();
        var levels = FormSheet.Levels(doc).Where(l => selected.Count == 0 || selected.Contains(l.Id)).ToList();
        if (levels.Count == 0)
        {
            Messages.Show(Title, "Não há pavimento com viga ou laje.", "Selecione uma viga ou laje do pavimento, ou nada para fazer todos.", []);
            return Result.Cancelled;
        }

        var (notes, last, created) = (new List<string>(), (ViewSheet?)null, 0);
        foreach (var level in levels)
        {
            try
            {
                (last, var warnings) = FormSheet.Create(doc, level);
                created++;
                notes.AddRange(warnings.Where(w => !notes.Contains(w)));
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                notes.Add(e.Message);
            }
        }

        if (last is not null)
            ui.RequestViewChange(last);
        Messages.Show(Title, $"{created} folha(s) criada(s).", $"{levels.Count} pavimento(s).", notes);
        return created > 0 ? Result.Succeeded : Result.Failed;
    }
}

internal static class Messages
{
    public static void Show(string title, string instruction, string content, IReadOnlyList<string> notes)
    {
        using var dialog = Create(title, instruction, content, notes);
        dialog.Show();
    }

    public static bool Confirm(string title, string instruction, string content, IReadOnlyList<string> notes)
    {
        using var dialog = Create(title, instruction, content, notes);
        dialog.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
        dialog.DefaultButton = TaskDialogResult.No;
        return dialog.Show() == TaskDialogResult.Yes;
    }

    private static TaskDialog Create(string title, string instruction, string content, IReadOnlyList<string> notes) => new(title)
    {
        MainInstruction = instruction,
        MainContent = notes.Count > 0 ? $"{content}\n\n{notes.Count} aviso(s), veja os detalhes." : content,
        ExpandedContent = string.Join("\n", notes),
    };
}
