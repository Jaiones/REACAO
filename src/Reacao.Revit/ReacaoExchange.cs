using System.IO;
using Autodesk.Revit.DB;
using Reacao.Interop.Revit;

namespace Reacao.Revit;

/// <summary>
/// A troca sem janelas, para os comandos e para outro add-in chamar (ADR 0180). Precisa do contexto da API do Revit e
/// abre as próprias transações.
/// </summary>
public static class ReacaoExchange
{
    /// <summary>Numera as barras do projeto e devolve o pacote para o Reação.</summary>
    public static RevitPackage Send(Document doc)
    {
        using var transaction = new Transaction(doc, "Numerar barras para o Reação");
        transaction.Start();
        BarNumbers.AssignAll(doc);
        Commit(transaction);
        return ModelReader.Read(doc);
    }

    /// <summary>Compara o pacote com o projeto, sem mudar nada.</summary>
    public static IncomingPackage Prepare(Document doc, RevitPackage package)
    {
        var types = new FamilyTypes(doc, package);
        var plan = RevitPlan.Compare(ModelReader.Read(doc), package, types.Has);
        var notes = new List<string>(package.Warnings);
        if (plan.MissingSections.Count > 0)
            notes.Add($"Carregue estas famílias e receba de novo; as barras delas ficam de fora: {string.Join(", ", plan.MissingSections)}.");
        var pedestals = package.Slabs.Select(s => s.Pedestal).OfType<RevitBar>().ToList();
        if (types.ToCreate(plan.Create.Concat(plan.Update).Concat(pedestals)) is { Count: > 0 } created)
            notes.Add($"Tipos que serão criados no projeto: {string.Join(", ", created)}.");
        if (types.ToMake(plan.Create.Concat(plan.Update)) is { Count: > 0 } made)
            notes.Add($"Famílias que serão criadas no projeto pelo contorno do perfil: {string.Join(", ", made.Select(s => s.Name))}.");
        if (types.ToLoad(plan.Create.Concat(plan.Update).Concat(pedestals)) is { } file)
            notes.Add($"Família que será carregada da biblioteca do Revit: {Path.GetFileNameWithoutExtension(file)}.");
        if (plan.OnlyInRevit.Count > 0)
            notes.Add($"Barras que só existem no Revit, mantidas: {string.Join(", ", plan.OnlyInRevit)}.");
        var rebuilt = RebarWriter.Existing(doc, RebarHost.Of(doc, package)).Count;
        if (rebuilt > 0)
            notes.Add($"{rebuilt} conjunto(s) de armadura que o Reação já tinha criado serão atualizados. Armadura lançada por você no Revit não muda.");
        var known = ModelReader.Slabs(doc).Select(f => (ModelReader.IsFoundation(f), BarNumbers.Of(f)!.Value)).ToHashSet();
        known.UnionWith(package.Slabs.Where(s => s.Foundation && ModelReader.Foundation(doc, s.Number) is not null).Select(s => (true, s.Number)));
        if (package.Slabs.Where(s => known.Contains((s.Foundation, s.Number))).Select(s => $"{(s.Foundation ? "F" : "L")}{s.Number}").ToList() is { Count: > 0 } again)
            notes.Add($"Lajes e fundações que já estão no projeto e serão postas de acordo com o pacote: {string.Join(", ", again)}.");
        if (package.Connections.Count > 0 && ConnectionWriter.Empty(doc) is { Count: > 0 } empty)
            notes.Add($"Ligações no projeto sem chapas nem parafusos: {string.Join(", ", empty)}. O Revit monta as peças alguns segundos depois de receber: se acabou de receber, espere e compare de novo. Se continuar, as barras não servem para esse tipo.");
        notes.AddRange(ConnectionSizer.Report(doc));
        return new IncomingPackage(package, plan, notes);
    }

    /// <summary>Cria e atualiza as barras, com um desfazer só; devolve os avisos.</summary>
    public static IReadOnlyList<string> Apply(Document doc, IncomingPackage incoming)
    {
        var connections = new ConnectionWriter(doc);
        using var all = new TransactionGroup(doc, "Receber do Reação");
        all.Start();
        List<string> warnings = [];
        var outside = new HashSet<ElementId>();
        void Step(string name, Action action)
        {
            using var transaction = new Transaction(doc, name);
            var refused = new Refused();
            using var options = transaction.GetFailureHandlingOptions();
            transaction.SetFailureHandlingOptions(options.SetFailuresPreprocessor(refused).SetClearAfterRollback(true));
            transaction.Start();
            action();
            if (transaction.Commit() != TransactionStatus.Committed)
                throw new InvalidOperationException($"{name}: o Revit não aceitou e desfez tudo. {string.Join(" ", refused.Errors)}");
            outside.UnionWith(refused.Outside);
        }

        var (types, bars) = (new FamilyTypes(doc, incoming.Package), incoming.Plan.Create.Concat(incoming.Plan.Update).ToList());
        if (types.ToLoad(bars.Concat(incoming.Package.Slabs.Select(s => s.Pedestal).OfType<RevitBar>())) is { } file)
            FamilyMaker.Load(doc, file);
        foreach (var section in types.ToMake(bars))
            FamilyMaker.Load(doc, section);
        var model = new ModelWriter(doc, incoming.Package);
        var writer = new RebarWriter(doc);
        writer.Remember(RebarHost.Of(doc, incoming.Package));
        Step("Barras do Reação", () => warnings.AddRange(model.Apply(incoming.Plan)));
        warnings.AddRange(model.Reshape());

        // Noutra transação: o Revit só recua as pontas das vigas que se encontram ao gravar, e levaria junto a armadura presa a elas.
        if (incoming.Package.Rebars.Count > 0 || incoming.Package.Slabs.Any(s => s.EdgeThickness > 0 || s.Rebars.Count > 0))
        {
            Step("Armaduras do Reação", () =>
            {
                warnings.AddRange(model.Pyramids());
                writer.Apply(RebarHost.Of(doc, incoming.Package));
            });
            if (writer.Moved)
            {
                warnings.AddRange(writer.Warnings);
                writer = new RebarWriter(doc, writer);
                Step("Posição das armaduras do Reação", () => writer.Apply(RebarHost.Of(doc, incoming.Package)));
            }

            Step("Detalhes de dobra do Reação", writer.RestoreDetails);
            Step("Números das barras nas folhas", () => PieceSheets.RenumberAll(doc, warnings));
            warnings.AddRange(writer.Check());
            warnings.AddRange(RebarWriter.Outside(doc, RebarHost.Of(doc, incoming.Package), outside));
        }

        Step("Plantas de forma do Reação", () => FormSheet.Refresh(doc, warnings));
        Step("Planta de locação do Reação", () =>
        {
            FoundationData.WriteLoads(doc, incoming.Package);
            LocationSheet.Refresh(doc);
        });
        SteelSheet.Refresh(doc);
        if (incoming.Package.Connections.Count > 0)
            Step("Ligações do Reação", () => warnings.AddRange(connections.Apply(incoming.Package.Connections)));
        // O dente que falhar não pode desfazer o resto da entrega.
        try
        {
            ShearLugs.Apply(doc, incoming.Package.Connections, warnings);
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or Autodesk.Revit.Exceptions.ApplicationException)
        {
            warnings.Add($"Os dentes de cisalhamento das bases não foram criados: detalhe à mão. {e.Message}");
        }

        all.Assimilate();
        ConnectionSizer.Watch(doc, connections.Created, connections.Gussets, GussetPieces.Missing(doc, incoming.Package.Plates), incoming.Plan.Create.Where(b => b.FaceAtStart > 0 || b.FaceAtEnd > 0).ToList());
        return warnings.Distinct().ToList();
    }

    private static void Commit(Transaction transaction)
    {
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("O Revit não aceitou as mudanças e desfez tudo.");
    }
}

/// <summary>Erro que o Revit resolveria numa janela, em geral apagando peças: aqui desfaz, e o motivo vai para quem recebeu.</summary>
internal sealed class Refused : IFailuresPreprocessor
{
    public List<string> Errors { get; } = [];

    /// <summary>Vergalhões que o Revit acusou fora da peça: quem recebeu confere no fim e diz a peça e a marca.</summary>
    public HashSet<ElementId> Outside { get; } = [];

    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        var errors = failuresAccessor.GetFailureMessages().Where(f => f.GetSeverity() == FailureSeverity.Error)
            .Select(f => $"{f.GetDescriptionText()} (elementos {string.Join(", ", f.GetFailingElementIds())})").ToList();
        Errors.AddRange(errors);
        foreach (var warning in failuresAccessor.GetFailureMessages().Where(f => f.GetFailureDefinitionId() == BuiltInFailures.RebarFailures.OutSideOfHost && f.GetSeverity() == FailureSeverity.Warning))
        {
            Outside.UnionWith(warning.GetFailingElementIds());
            failuresAccessor.DeleteWarning(warning);
        }

        // Peças iguais de propósito com a mesma marca, como a V1 de cada pavimento.
        foreach (var same in failuresAccessor.GetFailureMessages().Where(f => f.GetFailureDefinitionId() == BuiltInFailures.GeneralFailures.DuplicateValue))
            failuresAccessor.DeleteWarning(same);

        return errors.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
}

/// <summary>Pacote comparado com o projeto aberto: o que muda e o que o usuário precisa saber antes de aplicar.</summary>
public sealed record IncomingPackage(RevitPackage Package, RevitPlan Plan, IReadOnlyList<string> Notes)
{
    public string Summary => $"{Plan.Create.Count} barra(s) a criar, {Plan.Update.Count} a atualizar e {Plan.Unchanged} sem mudança." +
        (Package.Slabs.Count > 0 ? $" {Package.Slabs.Count} laje(s) e fundação(ões)." : "") +
        (Package.Rebars.Count + Package.Slabs.Sum(s => s.Rebars.Count) is > 0 and var sets ? $" {sets} conjunto(s) de armadura." : "") +
        (Package.Connections.Count > 0 ? $" {Package.Connections.Count} ligação(ões)." : "");
}
