using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Empuxo de terra ou de água em paredes do modelo, pelo mesmo cálculo da tela Cargas > Empuxo em parede.</summary>
/// <param name="Paredes">Números das placas de papel parede.</param>
/// <param name="K">Coeficiente de empuxo (repouso: 1 − sen φ); 1 na água.</param>
/// <param name="Gama">Peso específico, kN/m³.</param>
/// <param name="Sobrecarga">No terreno, kN/m².</param>
/// <param name="Nivel">Cota do nível, m; sem ela, o topo de cada parede.</param>
/// <param name="Lencol">Cota do lençol, m; sem ela, sem lençol.</param>
/// <param name="ParaFora">Empurra para fora (água dentro de um reservatório).</param>
/// <param name="Caso">Caso de carga; criado como permanente, se faltar.</param>
public sealed record WallPressureOp(IReadOnlyList<int> Paredes, double K, double Gama, double Sobrecarga = 0, double? Nivel = null, double? Lencol = null,
    bool ParaFora = false, string Caso = "Empuxo") : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d)
    {
        var name = Case();
        var old = d.LoadCases.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        return [.. Check(d).Loads(d, Paredes).GroupBy(l => l.Plate).Select(g =>
        {
            var foot = d.Plates[g.Key].Outline.Min(v => v.Z);
            return new ProposalChange($"caso {name}, parede {g.Key}", old?.Loads.Any(l => l is PlatePressure { Gradient: not null } p && p.Plate == g.Key) == true ? "empuxo: será refeito" : "—",
                $"empuxo do nível {F(g.First().Surface!.Value)} m até {F(Math.Abs(g.Sum(l => l.At(foot))))} kN/m² no pé (cota {F(foot)} m), para {(ParaFora ? "fora" : "dentro")} do prédio");
        })];
    }

    internal override EditCommand ToEdit(ModelDocument d)
    {
        var pressure = Check(d);
        return WallPressureEdits.Put([.. Paredes.Distinct()], Case(), pressure);
    }

    private string Case() => string.IsNullOrWhiteSpace(Caso) ? "Empuxo" : Caso.Trim();

    private WallPressure Check(ModelDocument d)
    {
        if (Paredes is not { Count: > 0 })
            throw new ProposalException("Informe as paredes que recebem o empuxo.");
        if (Paredes.Where(id => !d.Plates.TryGetValue(id, out var p) || p.Kind != PlateKind.Wall).ToList() is { Count: > 0 } wrong)
            throw new ProposalException($"Não são paredes do modelo: {string.Join(", ", wrong)}.");
        var pressure = new WallPressure(K, Gama, Sobrecarga, Nivel, Lencol, ParaFora);
        return pressure.Error() switch
        {
            null => pressure,
            "wallPressure.error.k" => throw new ProposalException("K entre 0 e 1,5: em repouso, 1 − sen φ; na água, 1. Pergunte ao usuário."),
            "wallPressure.error.weight" => throw new ProposalException("Peso específico entre 0 e 30 kN/m³, e acima de 10 quando há lençol."),
            "wallPressure.error.surcharge" => throw new ProposalException("Sobrecarga no terreno em kN/m², zero ou mais."),
            _ => throw new ProposalException("Cotas do nível e do lençol em metros."),
        };
    }
}
