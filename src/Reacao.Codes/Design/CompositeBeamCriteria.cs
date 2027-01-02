using System.Globalization;
using Reacao.Codes.Nbr;

namespace Reacao.Codes.Design;

/// <summary>Chaves do critério de viga mista (opções do critério, formato 14), lidas pela fachada de aço.</summary>
public static class CompositeBeamKeys
{
    /// <summary>Espessura t_c da laje (m): total na maciça, acima da fôrma com steel deck. Vazio ou 0 = viga de aço só.</summary>
    public const string SlabThickness = "composite.slab.thickness";

    /// <summary>f_ck do concreto da laje (MPa).</summary>
    public const string Fck = "composite.slab.fck";

    /// <summary>Tipo de laje: 1 maciça, 2 fôrma de aço com nervuras perpendiculares à viga, 3 paralelas.</summary>
    public const string SlabKind = "composite.slab.kind";

    /// <summary>Altura h_F da fôrma de aço (m).</summary>
    public const string FormHeight = "composite.slab.formHeight";

    /// <summary>Distância entre a viga e as vizinhas (m), para a largura efetiva; vale metade de cada lado.</summary>
    public const string BeamSpacing = "composite.beamSpacing";

    /// <summary>Diâmetro do conector pino com cabeça (m).</summary>
    public const string StudDiameter = "composite.stud.diameter";

    /// <summary>f_u do aço do conector (MPa).</summary>
    public const string StudFu = "composite.stud.fu";

    /// <summary>Conectores entre o apoio e o meio do vão.</summary>
    public const string StudCount = "composite.stud.count";

    /// <summary>Armadura da laje transversal à viga, em cima mais embaixo, que cruza cada lado da mesa (cm²/m, CA-50). Vazio: a ficha diz quanto precisa.</summary>
    public const string TransverseSteel = "composite.slab.transverseSteel";

    /// <summary>Construção escorada.</summary>
    public const string Shored = "composite.shored";

    /// <summary>
    /// Não escorada: perfil fabricado com a contraflecha que falta para o limite da flecha total (ao milímetro, para cima),
    /// até a flecha do peso próprio e do concreto fresco no perfil sozinho (δ_c), descontada da soma (δ_0 da Tabela B.1).
    /// </summary>
    public const string CamberFresh = "composite.camberFresh";

    /// <summary>Sobrecarga de construção na fase não escorada (kN/m²). Vazio: 1 kN/m².</summary>
    public const string ConstructionLoad = "composite.constructionLoad";
}

/// <summary>Viga mista informada no critério da barra (NBR 8800:2024, Anexo L).</summary>
public sealed record CompositeBeamCriteria(CompositeSlab Slab, double BeamSpacing, StudConnector Stud, int StudCount, bool Shored)
{
    /// <summary>Lê as chaves <c>composite.*</c>; nulo sem espessura de laje. Valor inválido gera <see cref="FormatException"/> com a chave.</summary>
    public static CompositeBeamCriteria? FromOptions(IReadOnlyDictionary<string, string> options)
    {
        double Get(string key, double fallback) => options.TryGetValue(key, out var t) && !string.IsNullOrWhiteSpace(t)
            ? double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 && !double.IsInfinity(v)
                ? v
                : throw new FormatException($"\"{key}\" deve ser um número positivo, não \"{t}\".")
            : fallback;
        var tc = Get(CompositeBeamKeys.SlabThickness, 0);
        if (tc == 0)
            return null;
        var kind = Get(CompositeBeamKeys.SlabKind, 1) switch
        {
            1 => SlabKind.Solid,
            2 => SlabKind.DeckPerpendicular,
            3 => SlabKind.DeckParallel,
            var k => throw new FormatException($"\"{CompositeBeamKeys.SlabKind}\" deve ser 1 (maciça), 2 ou 3 (fôrma de aço), não \"{k}\"."),
        };
        var hf = Get(CompositeBeamKeys.FormHeight, 0);
        if (kind != SlabKind.Solid && hf == 0)
            throw new FormatException($"\"{CompositeBeamKeys.FormHeight}\": a laje com fôrma de aço precisa da altura da fôrma.");
        var spacing = Get(CompositeBeamKeys.BeamSpacing, 0);
        if (spacing == 0)
            throw new FormatException($"\"{CompositeBeamKeys.BeamSpacing}\": a viga mista precisa da distância às vigas vizinhas.");
        var count = Get(CompositeBeamKeys.StudCount, 0);
        if (count < 1 || count != Math.Floor(count))
            throw new FormatException($"\"{CompositeBeamKeys.StudCount}\": informe o número inteiro de conectores entre o apoio e o meio do vão.");
        var shored = options.TryGetValue(CompositeBeamKeys.Shored, out var s) && !string.IsNullOrWhiteSpace(s)
            ? bool.TryParse(s, out var b) ? b : throw new FormatException($"\"{CompositeBeamKeys.Shored}\" deve ser true ou false, não \"{s}\".")
            : false;
        var concrete = Reacao.Catalogs.Materials.Concrete.FromFck(Get(CompositeBeamKeys.Fck, 25));
        var (rg, rp) = StudConnector.DeckFactors(kind);
        return new(new CompositeSlab(tc, concrete.Fck, concrete.SecantModulus, kind == SlabKind.Solid ? 0 : hf, kind),
            spacing, new StudConnector(Get(CompositeBeamKeys.StudDiameter, 0.019), Get(CompositeBeamKeys.StudFu, 415) * 1000, rg, rp), (int)count, shored);
    }
}

/// <summary>Chaves da vibração de piso (Anexo I da NBR 8800:2024), lidas pela fachada de aço nas vigas de piso.</summary>
public static class VibrationKeys
{
    /// <summary>Massa do piso na combinação frequente (kg/m²). Vazio: vibração não verificada.</summary>
    public const string FloorMass = "vibration.floorMass";

    /// <summary>Largura do piso na direção das vigas principais, n_p·L_p (m).</summary>
    public const string FloorWidth = "vibration.floorWidth";

    /// <summary>Razão de amortecimento crítico β (Tabela I.2).</summary>
    public const string Damping = "vibration.damping";

    /// <summary>Aceleração de pico-limite (m/s², Tabela I.3).</summary>
    public const string PeakLimit = "vibration.peakLimit";
}

/// <summary>Chaves do pilar misto (Anexo M da NBR 8800:2024): tubo preenchido ou perfil I totalmente revestido.</summary>
public static class CompositeColumnKeys
{
    /// <summary>f_ck do concreto de enchimento do tubo ou do revestimento do I (MPa). Vazio: perfil de aço só.</summary>
    public const string Fck = "compositeColumn.fck";

    /// <summary>I revestido: largura b_c do concreto, paralela às mesas (mm).</summary>
    public const string Width = "compositeColumn.width";

    /// <summary>I revestido: altura h_c do concreto, paralela à alma (mm).</summary>
    public const string Height = "compositeColumn.height";

    /// <summary>I revestido: diâmetro das 4 barras CA-50 de canto (mm).</summary>
    public const string BarDiameter = "compositeColumn.barDiameter";

    /// <summary>I revestido: distância do eixo das barras de canto às faces do concreto (mm).</summary>
    public const string BarCover = "compositeColumn.barCover";
}

/// <summary>Chave da flecha horizontal (viga de rolamento, Tabela B.1 da NBR 8800:2024).</summary>
public static class DeflectionKeys
{
    /// <summary>n de L/n da flecha horizontal (eixo local y). Vazio: só a flecha total, sem separar as direções.</summary>
    public const string HorizontalRatio = "deflection.horizontalRatio";

    /// <summary>n de H/n do deslocamento horizontal do topo do pilar em relação à base. Vazio: 300 com um pavimento, 400 com mais.</summary>
    public const string ColumnTopRatio = "deflection.columnTopRatio";

    /// <summary>
    /// "true": deslocamento do topo do pilar também nas combinações raras (alvenaria ou outro elemento sujeito à fissuração,
    /// NBR 8800:2024, B.2.4). Vazio: só as frequentes, quando o modelo as tem (estado-limite reversível, B.2.3).
    /// </summary>
    public const string ColumnTopRare = "deflection.columnTopRare";
}

/// <summary>Chaves da fadiga (Anexo H da NBR 8800:2024).</summary>
public static class FatigueKeys
{
    /// <summary>Categoria do detalhe da Tabela H.1 (A, B, B', C, D, E ou E'). Vazio: fadiga não verificada.</summary>
    public const string Category = "fatigue.category";

    /// <summary>N, ciclos de variação de tensões na vida útil.</summary>
    public const string Cycles = "fatigue.cycles";

    /// <summary>Grupos de cargas alternativas que se repetem (posições da ponte rolante), separados por vírgula.</summary>
    public const string LoadGroups = "fatigue.loadGroups";
}
