using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Chaves dos campos de critério próprios do concreto. Guardá-los no arquivo é da frente Formato.</summary>
public static class ConcreteCriteriaKeys
{
    /// <summary>Classe de agressividade ambiental, de 1 (I) a 4 (IV); ver <see cref="ExposureClass"/>.</summary>
    public const string Exposure = "concrete.exposure";

    /// <summary>Cobrimento nominal em m; vazio = Tabela 7.2 pelo tipo de barra e pela agressividade.</summary>
    public const string Cover = "concrete.cover";

    /// <summary>Controle rigoroso de execução (Δc = 5 mm).</summary>
    public const string RigorousControl = "concrete.rigorousControl";
}

/// <summary>
/// Campos do critério de concreto armado (NBR 6118:2023) por tipo de barra, no mesmo contrato do
/// <see cref="CriteriaFields"/> de aço (roteiro 4.2b; etapa C1, parte 2). Pilar e viga têm campos próprios; os outros
/// tipos ficam com o conjunto genérico.
/// </summary>
public static class ConcreteCriteriaFields
{
    private const string Code = "ABNT NBR 6118";
    private const string Edition = "2023";

    /// <summary>Campos do critério para o tipo de barra, na ordem da tela.</summary>
    public static IReadOnlyList<CriteriaField> For(MemberRole role)
    {
        var exposure = new CriteriaField(
            ConcreteCriteriaKeys.Exposure,
            new("Classe de agressividade (1 a 4)", "Exposure class (1 to 4)", null),
            CriteriaFieldKind.Number,
            string.Empty,
            2.0,
            new("Classe de agressividade ambiental: 1 rural ou submersa, 2 urbana, 3 marinha ou industrial, 4 industrial agressiva ou respingos de maré. Define a classe mínima do concreto e o cobrimento.",
                "Environmental exposure class: 1 rural or submerged, 2 urban, 3 marine or industrial, 4 aggressive industrial or tidal splash. Sets the minimum concrete class and the cover.",
                new(Code, Edition, "6.4.2", "Tabela 6.1")));
        var cover = new CriteriaField(
            ConcreteCriteriaKeys.Cover,
            new("Cobrimento nominal", "Nominal cover", null),
            CriteriaFieldKind.Number,
            "m",
            null,
            new("Vazio: o da Tabela 7.2 para o tipo de barra e a agressividade, nunca menor que o diâmetro da barra.",
                "Empty: Table 7.2 value for the member type and exposure, never less than the bar diameter.",
                new(Code, Edition, "7.4.7.2", "Tabela 7.2")));
        var rigorous = new CriteriaField(
            ConcreteCriteriaKeys.RigorousControl,
            new("Controle rigoroso de execução", "Strict execution control", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Só para estruturas projetadas pela ABNT NBR 9062 (pré-moldadas), com controle rigoroso das medidas explicitado nos desenhos: a tolerância Δc cai de 10 mm para 5 mm.",
                "Only for structures designed to ABNT NBR 9062 (precast), with strict dimensional control stated on the drawings: the tolerance Δc drops from 10 mm to 5 mm.",
                new(Code, Edition, "7.4.7.4")));
        CriteriaField Length(string key, string axis) => new(
            key,
            new($"Comprimento equivalente em {axis}: fator sobre L", $"Effective length about {axis}: factor on L", null),
            CriteriaFieldKind.Number,
            string.Empty,
            1.0,
            new($"Fator sobre o comprimento da barra para o comprimento equivalente ℓe em {axis}, usado na esbeltez e nos efeitos locais de 2ª ordem.",
                $"Factor on the member length giving the effective length ℓe about {axis}, used for slenderness and local second-order effects.",
                new(Code, Edition, "15.6")));
        CriteriaField Deflection(string key, double? ratio, bool active) => new(
            key,
            active ? new("Flecha após a construção da parede: L/", "Deflection after the wall is built: L/", null)
                   : new("Flecha total: L/", "Total deflection: L/", null),
            CriteriaFieldKind.Number,
            string.Empty,
            ratio,
            new(active
                    ? "Denominador do limite da parcela que ocorre depois da construção da parede ou divisória. Vazio: não verifica."
                    : "Denominador do limite de aceitabilidade sensorial (visual) da flecha total. Vazio: não verifica.",
                active
                    ? "Denominator of the limit for the deflection after the wall or partition is built. Empty: not checked."
                    : "Denominator of the visual acceptability limit for the total deflection. Empty: not checked.",
                new(Code, Edition, "13.3", "Tabela 13.3")));
        var checkOnly = new CriteriaField(
            CriteriaKeys.CheckOnly,
            new("Só verificar", "Check only", null),
            CriteriaFieldKind.Boolean,
            string.Empty,
            false,
            new("Verifica a seção sem trocá-la por outra no dimensionamento.",
                "Checks the section without replacing it during design.", null));

        var common = new[] { exposure, cover, rigorous };
        return role switch
        {
            MemberRole.Column => [.. common, Length(CriteriaKeys.BucklingY, "y"), Length(CriteriaKeys.BucklingZ, "z"), checkOnly],
            MemberRole.Beam => [.. common, Deflection(CriteriaKeys.DeflectionTotal, 250, false), Deflection(CriteriaKeys.DeflectionActive, null, true), checkOnly],
            _ => [.. common, Length(CriteriaKeys.BucklingY, "y"), Length(CriteriaKeys.BucklingZ, "z"),
                  Deflection(CriteriaKeys.DeflectionTotal, null, false), Deflection(CriteriaKeys.DeflectionActive, null, true), checkOnly],
        };
    }
}
