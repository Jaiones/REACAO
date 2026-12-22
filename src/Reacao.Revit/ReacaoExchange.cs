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
        if (types.ToCreate(plan.Create.Concat(plan.Update)) is { Count: > 0 } created)
            notes.Add($"Tipos que serão criados no projeto: {string.Join(", ", created)}.");
        if (plan.OnlyInRevit.Count > 0)
            notes.Add($"Barras que só existem no Revit, mantidas: {string.Join(", ", plan.OnlyInRevit)}.");
        var rebuilt = RebarWriter.Existing(doc, RebarHost.Of(doc, package)).Count;
        if (rebuilt > 0)
            notes.Add($"{rebuilt} conjunto(s) de armadura que o Reação já tinha criado serão atualizados. Armadura lançada por você no Revit não muda.");
        var known = ModelReader.Slabs(doc).Select(f => (ModelReader.IsFoundation(f), BarNumbers.Of(f)!.Value)).ToHashSet();
        if (package.Slabs.Where(s => known.Contains((s.Foundation, s.Number))).Select(s => $"{(s.Foundation ? "F" : "L")}{s.Number}").ToList() is { Count: > 0 } again)
            notes.Add($"Lajes e fundações que já estão no projeto e serão postas de acordo com o pacote: {string.Join(", ", again)}.");
        if (package.Connections.Count > 0 && ConnectionWriter.Empty(doc) is { Count: > 0 } empty)
            notes.Add($"Ligações no projeto sem chapas nem parafusos: {string.Join(", ", empty)}. O Revit monta as peças alguns segundos depois de receber: se acabou de receber, espere e compare de novo. Se continuar, as barras não servem para esse tipo.");
        return new IncomingPackage(package, plan, notes);
    }

    /// <summary>Cria e atualiza as barras, com um desfazer só; devolve os avisos.</summary>
    public static IReadOnlyList<string> Apply(Document doc, IncomingPackage incoming)
    {
        using var all = new TransactionGroup(doc, "Receber do Reação");
        all.Start();
        List<string> warnings = [];
        void Step(string name, Action action)
        {
            using var transaction = new Transaction(doc, name);
            transaction.Start();
            action();
            Commit(transaction);
        }

        var model = new ModelWriter(doc, incoming.Package);
        Step("Barras do Reação", () => warnings.AddRange(model.Apply(incoming.Plan)));
        warnings.AddRange(model.Reshape());
        Step("Sapatas piramidais do Reação", () => warnings.AddRange(model.Slope()));

        // Noutra transação: o Revit só recua as pontas das vigas que se encontram ao gravar, e levaria junto a armadura presa a elas.
        if (RebarHost.Of(doc, incoming.Package) is { Count: > 0 } hosts)
        {
            var writer = new RebarWriter(doc);
            Step("Armaduras do Reação", () => writer.Apply(hosts));
            Step("Detalhes de dobra do Reação", writer.RestoreDetails);
            warnings.AddRange(writer.Check());
        }

        if (incoming.Package.Connections.Count > 0)
            Step("Ligações do Reação", () => warnings.AddRange(new ConnectionWriter(doc).Apply(incoming.Package.Connections)));

        all.Assimilate();
        return warnings;
    }

    private static void Commit(Transaction transaction)
    {
        if (transaction.Commit() != TransactionStatus.Committed)
            throw new InvalidOperationException("O Revit não aceitou as mudanças e desfez tudo.");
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
