using System.Globalization;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Timber;

/// <summary>Chaves dos campos de critério próprios da madeira (opções do critério, formato 14).</summary>
public static class TimberCriteriaKeys
{
    /// <summary>Classe de carregamento, de 1 (permanente) a 5 (instantânea), Tabela 4.</summary>
    public const string LoadClass = "timber.loadClass";

    /// <summary>Classe de umidade, de 1 a 4 (Tabela 5).</summary>
    public const string MoistureClass = "timber.moistureClass";

    /// <summary>Madeira colada (MLC, MLCC ou LVL) em vez de serrada ou roliça: muda o βc (6.5.5).</summary>
    public const string Glued = "timber.glued";

    /// <summary>k_mod3 = C_e·C_c·C_t da madeira colada (6.7.4.9): emendas, curvatura e temperatura.</summary>
    public const string Kmod3 = "timber.kmod3";

    /// <summary>Extensão a' do apoio, medida ao longo da barra (m), para a compressão normal às fibras (6.3.3); 0 = não informada.</summary>
    public const string BearingLength = "timber.bearingLength";
}

/// <summary>Critério de madeira da barra, lido das opções com as chaves de <see cref="TimberCriteriaKeys"/>.</summary>
/// <param name="Load">Classe de carregamento (vale para todas as combinações).</param>
/// <param name="Moisture">Classe de umidade, 1 a 4.</param>
/// <param name="Product">Serrada ou roliça, ou colada.</param>
public sealed record TimberCriteria(TimberLoadClass Load, int Moisture, TimberProduct Product)
{
    /// <summary>Padrões: longa duração, umidade classe 1 e madeira serrada.</summary>
    public static TimberCriteria Default { get; } = new(TimberLoadClass.Long, 1, TimberProduct.Solid);

    /// <summary>Extensão a' do apoio (m); nula quando não informada.</summary>
    public double? Bearing { get; init; }

    /// <summary>k_mod3 da madeira colada; nulo usa <see cref="Nbr7190.GluedKmod3"/>.</summary>
    public double? Kmod3 { get; init; }

    public static TimberCriteria For(StructuralModel model, Member member) => FromOptions(model.EffectiveDesignOptions(member));

    /// <summary>Lê as chaves <c>timber.*</c>; valor inválido gera <see cref="FormatException"/> com a chave.</summary>
    public static TimberCriteria FromOptions(IReadOnlyDictionary<string, string> options)
    {
        var c = Default;
        if (options.TryGetValue(TimberCriteriaKeys.LoadClass, out var l))
            c = c with { Load = Number(TimberCriteriaKeys.LoadClass, l) is var n && n is 1 or 2 or 3 or 4 or 5
                ? (TimberLoadClass)((int)n - 1)
                : throw new FormatException($"\"{TimberCriteriaKeys.LoadClass}\" deve ser 1 a 5 (permanente a instantânea), não \"{l}\".") };
        if (options.TryGetValue(TimberCriteriaKeys.MoistureClass, out var u))
            c = c with { Moisture = Number(TimberCriteriaKeys.MoistureClass, u) is var n && n is 1 or 2 or 3 or 4
                ? (int)n
                : throw new FormatException($"\"{TimberCriteriaKeys.MoistureClass}\" deve ser 1, 2, 3 ou 4, não \"{u}\".") };
        if (options.TryGetValue(TimberCriteriaKeys.Glued, out var g))
            c = c with { Product = bool.TryParse(g, out var b)
                ? b ? TimberProduct.Glued : TimberProduct.Solid
                : throw new FormatException($"\"{TimberCriteriaKeys.Glued}\" deve ser true ou false, não \"{g}\".") };
        if (options.TryGetValue(TimberCriteriaKeys.BearingLength, out var ap))
            c = c with { Bearing = Number(TimberCriteriaKeys.BearingLength, ap) is var n && n >= 0
                ? n > 0 ? n : null
                : throw new FormatException($"\"{TimberCriteriaKeys.BearingLength}\" deve ser zero ou positivo, não \"{ap}\".") };
        if (options.TryGetValue(TimberCriteriaKeys.Kmod3, out var k3))
            c = c with { Kmod3 = Number(TimberCriteriaKeys.Kmod3, k3) is var n && n is > 0 and <= 1
                ? n
                : throw new FormatException($"\"{TimberCriteriaKeys.Kmod3}\" deve ser maior que 0 e no máximo 1, não \"{k3}\".") };
        return c;
    }

    private static double Number(string key, string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"\"{key}\" deve ser um número, não \"{text}\".");
}

/// <summary>Campos do critério de madeira (NBR 7190-1:2022), no mesmo contrato do <see cref="CriteriaFields"/> de aço.</summary>
public static class TimberCriteriaFields
{
    public static IReadOnlyList<CriteriaField> For(MemberRole role)
    {
        var load = new CriteriaField(TimberCriteriaKeys.LoadClass, new("Classe de carregamento (1 a 5)", "Load-duration class (1 to 5)", null),
            CriteriaFieldKind.Number, string.Empty, 2.0,
            new("1 permanente, 2 longa duração, 3 média, 4 curta, 5 instantânea: a da ação variável principal. Define k_mod1. Combinação com o vento principal já usa a 5.",
                "1 permanent, 2 long term, 3 medium term, 4 short term, 5 instantaneous: that of the leading variable action. Sets k_mod1. Combinations led by wind already use 5.",
                Nbr7190.Ref("5.8.4.1", "Tabela 4")));
        var moisture = new CriteriaField(TimberCriteriaKeys.MoistureClass, new("Classe de umidade (1 a 4)", "Moisture class (1 to 4)", null),
            CriteriaFieldKind.Number, string.Empty, 1.0,
            new("Classe de umidade do ambiente da peça. Define k_mod2.", "Service moisture class of the member. Sets k_mod2.", Nbr7190.Ref("5.8.4.2", "Tabela 5")));
        var glued = new CriteriaField(TimberCriteriaKeys.Glued, new("Madeira colada (MLC, MLCC, LVL)", "Glued timber (glulam, CLT, LVL)", null),
            CriteriaFieldKind.Boolean, string.Empty, false,
            new("Ligado: βc = 0,1 na estabilidade das peças comprimidas e k_mod3 nas resistências; desligado (serrada ou roliça): βc = 0,2.",
                "On: βc = 0.1 in the stability of compressed members and k_mod3 on the strengths; off (sawn or round): βc = 0.2.", Nbr7190.Ref("6.5.5")));
        var kmod3 = new CriteriaField(TimberCriteriaKeys.Kmod3, new("k_mod3 da madeira colada", "k_mod3 of glued timber", null),
            CriteriaFieldKind.Number, string.Empty, Nbr7190.GluedKmod3,
            new("k_mod3 = C_e·C_c·C_t. C_e = 0,95 com emendas dentadas nas lamelas e 1 sem elas; C_c = 1 − 2000·(t/r)² na peça curva; C_t < 1 acima de 38 °C. Só entra na madeira colada.",
                "k_mod3 = C_e·C_c·C_t. C_e = 0.95 with finger joints in the laminations, 1 without; C_c = 1 − 2000·(t/r)² in curved members; C_t < 1 above 38 °C. Glued timber only.",
                Nbr7190.Ref("6.7.4.9", "Tabela 11")));
        CriteriaField Buckling(string key, string axis) => new(key, new($"Flambagem em {axis}: K_E", $"Buckling about {axis}: K_E", null),
            CriteriaFieldKind.Number, string.Empty, 1.0,
            new($"Coeficiente K_E em {axis}: L_0 = K_E·L.", $"Factor K_E about {axis}: L_0 = K_E·L.", Nbr7190.Ref("6.5.3", "Tabela 7")));
        var checkOnly = new CriteriaField(CriteriaKeys.CheckOnly, new("Só verificar", "Check only", null), CriteriaFieldKind.Boolean, string.Empty, false,
            new("Verifica a seção sem trocá-la por outra no dimensionamento.", "Checks the section without replacing it during design.", null));
        var bearing = new CriteriaField(TimberCriteriaKeys.BearingLength, new("Comprimento do apoio a' (m)", "Bearing length a' (m)", null),
            CriteriaFieldKind.Number, "m", 0.0,
            new("Extensão do apoio ao longo da barra, para a compressão normal às fibras; 0 mostra só o comprimento mínimo.",
                "Bearing length along the member, for compression perpendicular to the grain; 0 only reports the minimum length.", Nbr7190.Ref("6.3.3")));
        return [load, moisture, glued, kmod3, bearing, Buckling(CriteriaKeys.BucklingY, "y"), Buckling(CriteriaKeys.BucklingZ, "z"), checkOnly];
    }
}
