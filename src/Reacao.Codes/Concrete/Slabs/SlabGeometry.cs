namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Uso da laje maciça para a espessura mínima de 13.2.4.1.</summary>
public enum SolidSlabUse
{
    /// <summary>a) cobertura não em balanço: 7 cm.</summary>
    Roof,
    /// <summary>b) piso não em balanço: 8 cm.</summary>
    Floor,
    /// <summary>c) em balanço: 10 cm.</summary>
    Cantilever,
    /// <summary>d) veículos de peso total até 30 kN: 10 cm.</summary>
    LightVehicles,
    /// <summary>e) veículos acima de 30 kN: 12 cm.</summary>
    HeavyVehicles,
    /// <summary>g) laje lisa: 16 cm.</summary>
    Flat,
    /// <summary>g) laje-cogumelo, fora do capitel: 14 cm.</summary>
    Mushroom,
}

/// <summary>Como verificar o cisalhamento das nervuras (13.2.4.2).</summary>
public enum RibShearCheck
{
    /// <summary>Pelos critérios de laje (19.4).</summary>
    AsSlab,
    /// <summary>Como viga (17.4).</summary>
    AsBeam,
}

/// <summary>Verificação geométrica de laje nervurada (13.2.4.2). Comprimentos em m.</summary>
/// <param name="MinimumFlange">Espessura mínima da mesa.</param>
/// <param name="FlangeOk">Mesa ≥ mínima.</param>
/// <param name="RibOk">Nervura com pelo menos 5 cm.</param>
/// <param name="CompressionSteelAllowed">Nervura com 8 cm ou mais pode ter armadura de compressão.</param>
/// <param name="FlangeBendingRequired">Entre-eixo acima de 65 cm: verificar a flexão da mesa.</param>
/// <param name="FlangeAsSolidSlab">Entre-eixo acima de 110 cm: a mesa é laje maciça sobre a grelha de vigas.</param>
/// <param name="Shear">Critério de cisalhamento das nervuras.</param>
public sealed record RibbedSlabCheck(double MinimumFlange, bool FlangeOk, bool RibOk, bool CompressionSteelAllowed,
    bool FlangeBendingRequired, bool FlangeAsSolidSlab, RibShearCheck Shear)
{
    public bool Ok => FlangeOk && RibOk;
}

/// <summary>
/// Limites de geometria de lajes da ABNT NBR 6118:2023 (13.2.4): espessura mínima da maciça (13.2.4.1), γn de balanço
/// (Tabela 13.2) e regras da nervurada (13.2.4.2), mais a espessura equivalente de flexão da nervurada para a análise
/// como casca (ADR 0132). Unidades em m.
/// shortcut: lajes com protensão (13.2.4.1 f) ainda não.
/// </summary>
public static class SlabGeometry
{
    /// <summary>Espessura mínima da laje maciça (13.2.4.1).</summary>
    public static double MinimumThickness(SolidSlabUse use) => use switch
    {
        SolidSlabUse.Roof => 0.07,
        SolidSlabUse.Floor => 0.08,
        SolidSlabUse.Cantilever or SolidSlabUse.LightVehicles => 0.10,
        SolidSlabUse.HeavyVehicles => 0.12,
        SolidSlabUse.Flat => 0.16,
        SolidSlabUse.Mushroom => 0.14,
        _ => throw new ArgumentOutOfRangeException(nameof(use)),
    };

    /// <summary>γn = 1,95 − 0,05·h (h em cm) ≥ 1 das lajes em balanço (Tabela 13.2); h abaixo de 10 cm é recusado.</summary>
    public static double CantileverGammaN(double h)
    {
        if (h < 0.10 - 1e-9) throw new ArgumentOutOfRangeException(nameof(h), h, "Laje em balanço com menos de 10 cm (13.2.4.1 c).");
        return Math.Max(1.95 - 0.05 * h * 100, 1);
    }

    /// <param name="ribSpacing">Distância entre eixos das nervuras.</param>
    /// <param name="ribWidth">Largura média da nervura.</param>
    /// <param name="flange">Espessura da mesa.</param>
    /// <param name="pipeDiameter">Maior tubulação horizontal embutida na mesa; 0 se não houver.</param>
    /// <param name="crossingPipes">As tubulações se cruzam.</param>
    public static RibbedSlabCheck Ribbed(double ribSpacing, double ribWidth, double flange, double pipeDiameter = 0,
        bool crossingPipes = false)
    {
        if (!(ribSpacing > ribWidth && ribWidth > 0 && flange > 0)) throw new ArgumentException("Exige entre-eixo > nervura > 0 e mesa > 0.");
        var clear = ribSpacing - ribWidth;
        var minimum = pipeDiameter <= 0 ? Math.Max(clear / 15, 0.04)
            : pipeDiameter <= 0.010 ? 0.05
            : 0.04 + (crossingPipes ? 2 : 1) * pipeDiameter;
        var shear = ribSpacing <= 0.65 || (ribSpacing <= 0.90 && ribWidth > 0.12) ? RibShearCheck.AsSlab : RibShearCheck.AsBeam;
        return new RibbedSlabCheck(minimum, flange >= minimum - 1e-12, ribWidth >= 0.05 - 1e-12, ribWidth >= 0.08 - 1e-12,
            ribSpacing > 0.65, ribSpacing > 1.10, shear);
    }

    /// <summary>
    /// Espessura da laje maciça com a mesma inércia por metro que a seção T de uma nervura (largura da mesa = entre-eixo,
    /// altura total h, mesa hf, nervura bw): h_eq = ∛(12·I/s). É a espessura de flexão da casca equivalente.
    /// </summary>
    public static double EquivalentBendingThickness(double ribSpacing, double ribWidth, double h, double flange)
    {
        if (!(ribSpacing >= ribWidth && ribWidth > 0 && h > flange && flange > 0)) throw new ArgumentException("Exige s ≥ bw > 0 e h > hf > 0.");
        var (aFlange, aWeb) = (ribSpacing * flange, ribWidth * (h - flange));
        var y = (aFlange * flange / 2 + aWeb * (flange + (h - flange) / 2)) / (aFlange + aWeb);  // do topo
        var i = ribSpacing * flange * flange * flange / 12 + aFlange * (y - flange / 2) * (y - flange / 2)
            + ribWidth * Math.Pow(h - flange, 3) / 12 + aWeb * Math.Pow(flange + (h - flange) / 2 - y, 2);
        return Math.Cbrt(12 * i / ribSpacing);
    }
}
