using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Uso de um piso para a redução da sobrecarga (NBR 6120:2019, 6.12): cota (m), nome do uso e se reduz.</summary>
public sealed record FloorUseSpec(double Cota, string Uso, bool Reduzivel);

/// <summary>
/// Usos dos pisos na redução da sobrecarga, como a tabela da tela Análise > Redução de sobrecarga: só os pisos
/// informados mudam. A redução é consulta: o cálculo segue com a carga cheia.
/// </summary>
public sealed record LoadReductionOp(IReadOnlyList<FloorUseSpec> Pisos) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d) =>
        [.. Checked().Select(p => new ProposalChange($"piso na cota {F(p.Cota)} m (redução da NBR 6120)",
            d.LoadReductionFloors.FirstOrDefault(f => Same(f.Elevation, p.Cota)) is { } old ? Text(old.Use, old.Reducible) : "—",
            Text(p.Uso.Trim(), p.Reduzivel)))];

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var given = Checked();
        return new EditCommand("edit.reductionFloors", doc => doc with
        {
            LoadReductionFloors = doc.LoadReductionFloors.RemoveAll(f => given.Any(p => Same(f.Elevation, p.Cota)))
                .AddRange(given.Select(p => new LoadReductionFloor(p.Cota, p.Uso.Trim(), p.Reduzivel))).Sort((a, b) => b.Elevation.CompareTo(a.Elevation)),
        });
    }

    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-6;

    private static string Text(string use, bool reducible) => $"{use}, {(reducible ? "redutível" : "não redutível")}";

    private IReadOnlyList<FloorUseSpec> Checked()
    {
        if (Pisos is null || Pisos.Count == 0)
            throw new ProposalException("Informe os pisos: cota (m), uso e se é redutível.");
        foreach (var p in Pisos)
        {
            Finite("Cota do piso", p.Cota);
            if (string.IsNullOrWhiteSpace(p.Uso))
                throw new ProposalException($"Piso na cota {F(p.Cota)} m sem o uso: pergunte ao usuário (por exemplo escritório, garagem, cobertura).");
        }

        return Pisos;
    }
}
