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
            RevitPackage package;
            using (var transaction = new Transaction(doc, "Numerar barras para o Reação"))
            {
                transaction.Start();
                BarNumbers.AssignAll(doc);
                transaction.Commit();
                package = ModelReader.Read(doc);
            }

            File.WriteAllText(ModelPathUtils.ConvertModelPathToUserVisiblePath(dialog.GetSelectedModelPath()), package.ToJson());
            Messages.Show("Enviar ao Reação", $"{package.Bars.Count} barra(s), {package.Levels.Count} nível(is) e {package.Supports.Count} apoio(s) gravados.",
                "No Reação, abra com Arquivo > Importar do Revit.", package.Warnings);
            return Result.Succeeded;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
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
            var types = ModelReader.LoadedTypes(doc);
            var plan = RevitPlan.Compare(ModelReader.Read(doc), package, types.Select(t => t.Section).ToList());
            var notes = new List<string>(package.Warnings);
            if (plan.MissingSections.Count > 0)
                notes.Add($"Carregue estas famílias e receba de novo; as barras delas ficam de fora: {string.Join(", ", plan.MissingSections)}.");
            if (plan.OnlyInRevit.Count > 0)
                notes.Add($"Barras que só existem no Revit, mantidas: {string.Join(", ", plan.OnlyInRevit)}.");

            var summary = $"{plan.Create.Count} barra(s) a criar, {plan.Update.Count} a atualizar e {plan.Unchanged} sem mudança.";
            if (!Messages.Confirm("Receber do Reação", summary, "Nada é apagado. Aplicar no projeto?", notes))
                return Result.Cancelled;

            List<string> warnings;
            using (var transaction = new Transaction(doc, "Receber do Reação"))
            {
                transaction.Start();
                warnings = new ModelWriter(doc, package, types).Apply(plan);
                if (transaction.Commit() != TransactionStatus.Committed)
                {
                    message = "O Revit não aceitou as mudanças e desfez tudo.";
                    return Result.Failed;
                }
            }

            Messages.Show("Receber do Reação", "Barras recebidas.", summary, warnings);
            return Result.Succeeded;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException)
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
