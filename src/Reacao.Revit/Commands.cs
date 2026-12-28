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

/// <summary>Cria as folhas de armação do que está selecionado e já recebeu armadura do Reação: pilares, vigas e fundações juntos por categoria, e uma por pavimento de laje.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class ColumnSheetCommand : IExternalCommand
{
    private const string Title = "Folha de armação";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        var doc = ui.Document;
        (Func<Element, int?> NumberOf, PieceSheets.Kind Kind)[] together = [(ColumnSheet.NumberOf, ColumnSheet.Kind(doc)), (BeamSheet.NumberOf, BeamSheet.Kind(doc)), (FoundationSheet.NumberOf, FoundationSheet.Kind())];
        var selected = ui.Selection.GetElementIds().Select(doc.GetElement).ToList();
        var slabs = selected.Select(SlabSheet.NumberOf).OfType<int>().Distinct().Order().ToList();
        var groups = together.Select(k => (k.Kind, Pieces: selected.Select(k.NumberOf).OfType<int>().Distinct().Order().ToList())).Where(g => g.Pieces.Count > 0).ToList();
        if (slabs.Count + groups.Count == 0)
        {
            Messages.Show(Title, "Selecione um ou mais pilares, vigas, lajes ou fundações.", "Servem os que vieram do Reação com armadura.", []);
            return Result.Cancelled;
        }

        var (notes, last, created) = (new List<string>(), (ViewSheet?)null, 0);
        foreach (var (kind, pieces) in groups)
        {
            try
            {
                var (sheets, warnings) = PieceSheets.Create(doc, kind, pieces);
                (last, created) = (sheets[^1], created + sheets.Count);
                notes.AddRange(warnings.Where(w => !notes.Contains(w)));
            }
            catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
            {
                notes.Add(e.Message);
            }
        }

        foreach (var slab in slabs)
        {
            try
            {
                (last, var warnings) = SlabSheet.Create(doc, slab, "");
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
        Messages.Show(Title, $"{created} folha(s) criada(s).", $"{slabs.Count + groups.Sum(g => g.Pieces.Count)} peça(s) selecionada(s).", notes);
        return created > 0 ? Result.Succeeded : Result.Failed;
    }
}

/// <summary>Cria a planta de forma dos pavimentos do que está selecionado ou, sem seleção, de todos os que têm viga ou laje, e a planta de locação das fundações.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class FormSheetCommand : IExternalCommand
{
    private const string Title = "Planta de forma";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        var doc = ui.Document;
        var picked = ui.Selection.GetElementIds().Select(doc.GetElement).ToList();
        var location = picked.Count == 0 ? FoundationData.Find(doc).Count > 0 : picked.Exists(LocationSheet.Has);
        var selected = picked.Select(FormSheet.LevelOf).OfType<Level>().Select(l => l.Id).ToHashSet();
        var levels = FormSheet.Levels(doc).Where(l => picked.Count == 0 || selected.Contains(l.Id)).ToList();
        if (levels.Count == 0 && !location)
        {
            Messages.Show(Title, "Não há pavimento com viga ou laje.", "Selecione uma viga ou laje do pavimento, uma fundação para a planta de locação, ou nada para fazer tudo.", []);
            return Result.Cancelled;
        }

        var (notes, last, created) = (new List<string>(), (ViewSheet?)null, 0);
        List<Func<(ViewSheet Sheet, IReadOnlyList<string> Warnings)>> sheets = [.. location ? [() => LocationSheet.Create(doc)] : Array.Empty<Func<(ViewSheet, IReadOnlyList<string>)>>(), .. levels.Select(l => (Func<(ViewSheet, IReadOnlyList<string>)>)(() => FormSheet.Create(doc, l)))];
        foreach (var create in sheets)
        {
            try
            {
                (last, var warnings) = create();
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

/// <summary>Cria as folhas da estrutura metálica do projeto.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class SteelSheetCommand : IExternalCommand
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var ui = commandData.Application.ActiveUIDocument;
        try
        {
            var (sheets, warnings) = SteelSheet.Create(ui.Document);
            ui.RequestViewChange(sheets[0]);
            Messages.Show("Folhas de aço", $"{sheets.Count} folha(s) criada(s).", "O peso é pelo comprimento de eixo a eixo, sem perdas nem ligações.", warnings);
            return Result.Succeeded;
        }
        catch (Exception e) when (e is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            message = e.Message;
            return Result.Failed;
        }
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
