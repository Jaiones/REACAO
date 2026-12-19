using Reacao.Core.IO;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Importa um modelo em CSV (<see cref="ModelCsv"/>, roteiro 6.3): nós, barras, apoios e cargas entram num modelo sem
/// nós nem casos de carga, guardando as demais configurações do documento. Juntar a um modelo que já tem elementos é da
/// tela. Os números são os do CSV; a proposta não calcula nada.
/// </summary>
public sealed record ImportCsvOp(string Csv) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var m = Read(d);
        return
        [
            new("nós", "—", $"{m.Nodes.Count} nós"),
            new("barras", "—", $"{m.Members.Count} barras, seções {string.Join(", ", m.Members.Select(b => b.Section.Name).Distinct())}"),
            new("apoios", "—", $"{m.Supports.Count} apoios"),
            new("casos de carga", "—", m.LoadCases.Count == 0 ? "nenhum" : string.Join("; ", m.LoadCases.Select(c => c.Name))),
        ];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var m = Read(d);
        return new EditCommand("edit.importCsv", doc =>
        {
            var csv = ModelBridge.FromModel(m);
            return doc with
            {
                Nodes = csv.Nodes,
                Members = csv.Members,
                Supports = csv.Supports,
                LoadCases = csv.LoadCases,
                NextLoadCaseKey = csv.NextLoadCaseKey,
            };
        }, m.Members.Count);
    }

    private StructuralModel Read(ModelDocument d)
    {
        if (!d.Nodes.IsEmpty || !d.LoadCases.IsEmpty)
            throw new ProposalException(
                "O modelo aberto já tem nós ou casos de carga: o CSV entra só num modelo vazio. Juntar a um modelo com elementos é pela tela.");
        var read = ModelCsv.Read(Csv ?? "");
        return read.Model ?? throw new ProposalException("CSV com erro: " +
            string.Join(" ", read.Errors.Take(5).Select(e => $"linha {e.Line}: {e.Message}")) + (read.Errors.Count > 5 ? " (e outros)" : ""));
    }
}
