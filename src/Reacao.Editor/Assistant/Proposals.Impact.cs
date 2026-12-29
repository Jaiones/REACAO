using Reacao.Codes.Nbr;
using Reacao.Core.Model;
using Reacao.Editor.Document;
using Reacao.Editor.Editing;

namespace Reacao.Editor.Assistant;

/// <summary>Choque de veículo em pilares (NBR 6120:2019, 6.6.1), pelo mesmo cálculo da tela Cargas > Choque de veículo.</summary>
/// <param name="Barras">Pilares sujeitos ao choque (o lance do piso dos veículos).</param>
/// <param name="Categoria">Garagem: I a V (Tabela 13). Ao lado de via: sem-protecao, guia-ate-15 ou guia-15-a-50 (Tabela 14).</param>
/// <param name="Fluxo">Direção do fluxo dos veículos: x ou y globais.</param>
/// <param name="Rampa">Pilar junto à descida de rampa: forças em dobro (só garagem).</param>
/// <param name="Distancia">Distância à via (m), só na Tabela 14.</param>
/// <param name="Piso">Cota do piso dos veículos (m); sem ela, o pé de cada pilar.</param>
public sealed record VehicleImpactOp(IReadOnlyList<int> Barras, string Categoria, string Fluxo, bool Rampa = false, double Distancia = 0, double? Piso = null) : ProposalOperation
{
    public override IReadOnlyList<ProposalChange> Describe(ModelDocument d) =>
        [.. Run(d).Select(c => new ProposalChange($"caso {c.Name}", d.LoadCases.Any(x => x.Name == c.Name) ? "existe: as cargas serão refeitas" : "não existe",
            $"{F(Math.Abs(c.PointLoads[0].Value))} kN a {F(c.PointLoads[0].Position)} m do início da barra, ação excepcional; {c.Description}"))];

    internal override EditCommand ToEdit(ModelDocument d) => SeismicEdits.PutForceCases(Run(d), "edit.vehicleImpact");

    private IReadOnlyList<LoadCase> Run(ModelDocument d)
    {
        if (Barras is null || Barras.Count == 0)
            throw new ProposalException("Informe os pilares sujeitos ao choque.");
        if (Barras.Where(id => !d.Members.ContainsKey(id)).ToList() is { Count: > 0 } missing)
            throw new ProposalException($"Barras inexistentes: {string.Join(", ", missing)}.");
        if (Fluxo?.Trim().ToLowerInvariant() is not ("x" or "y"))
            throw new ProposalException("Fluxo dos veículos: x ou y (eixos globais). Pergunte ao usuário.");
        if (!double.IsFinite(Distancia) || Piso is { } z && !double.IsFinite(z))
            throw new ProposalException("Distância e cota do piso em metros.");
        var ids = Barras.ToHashSet();
        try
        {
            return VehicleImpact.Of(Categoria?.Trim() ?? "", Rampa, Distancia)
                .Cases(ModelBridge.ToModel(d).Members.Where(m => ids.Contains(m.Id)).ToList(), Fluxo.Trim().ToLowerInvariant() == "y", Piso);
        }
        catch (ArgumentException e)
        {
            throw new ProposalException("Choque de veículo: " + e.Message);
        }
    }
}
