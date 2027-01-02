using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>
/// Paredes divisórias sem posição definida em projeto (NBR 6120:2019, 6.2, Tabela 11): carga uniforme adicional nas lajes, pelo
/// peso da parede por metro e pela carga de uso do piso. Parede pesada demais para a tabela vai como carga em linha na posição dela
/// (a operação recusa e diz isso); com carga de uso alta a tabela dispensa a carga, e a operação também recusa.
/// </summary>
/// <param name="Lajes">Lajes que recebem a carga.</param>
/// <param name="PesoParede">Peso da parede acabada, kN/m.</param>
/// <param name="CargaDeUso">Carga de uso do piso, kN/m² (Tabela 10).</param>
/// <param name="Caso">Caso de carga; criado como permanente, se faltar (a favor da segurança nas combinações).</param>
public sealed record PartitionLoadOp(IReadOnlyList<int> Lajes, double PesoParede, double CargaDeUso, string Caso = "Divisórias") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var q = Check(d);
        return [.. Lajes.Distinct().Order().Select(id => new ProposalChange($"caso {Case()}, laje {id}", "—",
            $"{F(q)} kN/m² de divisórias sem posição definida (NBR 6120:2019, Tabela 11, parede de {F(PesoParede)} kN/m)"))];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var q = Check(d);
        var slabs = Lajes.Distinct().ToList();
        return new EditCommand("edit.partitionLoad", doc =>
        {
            var name = Case();
            var c = doc.LoadCases.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (c is null)
            {
                c = new LoadCaseEntry(doc.NextLoadCaseKey, name, false, 1.0, []) { Nature = LoadNature.Permanent };
                doc = doc with { LoadCases = doc.LoadCases.Add(c), NextLoadCaseKey = doc.NextLoadCaseKey + 1 };
            }

            return PlateEdits.AddPlatePressure(slabs, c.Key, -q, ShellLoadDirection.GlobalZ).Apply(doc);
        }, slabs.Count);
    }

    private string Case() => string.IsNullOrWhiteSpace(Caso) ? "Divisórias" : Caso.Trim();

    private double Check(ModelDocument d)
    {
        if (Lajes is not { Count: > 0 })
            throw new ProposalException("Informe as lajes que recebem as divisórias.");
        if (Lajes.Where(id => !d.Plates.TryGetValue(id, out var p) || p.Kind != PlateKind.Slab).ToList() is { Count: > 0 } wrong)
            throw new ProposalException($"Não são lajes do modelo: {string.Join(", ", wrong)}.");
        if (!double.IsFinite(PesoParede) || PesoParede <= 0 || !double.IsFinite(CargaDeUso) || CargaDeUso < 0)
            throw new ProposalException("Peso da parede em kN/m (maior que zero) e carga de uso do piso em kN/m².");
        var a = Nbr6120.Edition2019.Rules.PartitionAllowance(PesoParede, CargaDeUso);
        if (a.AsPermanentLineLoad)
            throw new ProposalException($"Parede de {F(PesoParede)} kN/m passa da Tabela 11: lance o peso dela como carga em linha permanente, na posição do projeto.");
        if (!a.Required)
            throw new ProposalException($"Com carga de uso de {F(CargaDeUso)} kN/m² a Tabela 11 dispensa a carga das divisórias. Confirme com o usuário antes de pôr mesmo assim (use então uma pressão comum na laje).");
        return a.Load!.Value;
    }
}
