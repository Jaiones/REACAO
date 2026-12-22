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

/// <summary>Cria uma folha de armação para cada pilar selecionado que já recebeu armadura do Reação.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ColumnSheetCommand : IExternalCommand
{
    private const string Title = "Folha do pilar";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        var doc = ui.Document;
        var bars = ui.Selection.GetElementIds().Select(doc.GetElement).Select(ColumnSheet.NumberOf).OfType<int>().Distinct().OrderBy(n => n).ToList();
        if (bars.Count == 0)
        {
            Messages.Show(Title, "Selecione um ou mais pilares.", "Servem os pilares que vieram do Reação com armadura.", []);
            return Result.Cancelled;
        }

        using var collector = new FilteredElementCollector(doc);
        var numbers = collector.OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Select(s => s.SheetNumber).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (notes, last, created) = (new List<string>(), (ViewSheet?)null, 0);
        foreach (var bar in bars)
        {
            var number = $"ARM-P{bar}";
            for (var i = 2; !numbers.Add(number); i++)
                number = $"ARM-P{bar}-{i}";
            try
            {
                (last, var warnings) = ColumnSheet.Create(doc, bar, number);
                created++;
                notes.AddRange(warnings.Where(w => !notes.Contains(w)));
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                notes.Add($"Pilar {bar}: {e.Message}");
            }
        }

        if (last is not null)
            ui.RequestViewChange(last);
        Messages.Show(Title, $"{created} folha(s) criada(s).", $"{bars.Count} pilar(es) selecionado(s).", notes);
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
