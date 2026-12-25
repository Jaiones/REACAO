using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Uma verificação de tensão numa faixa de 1 m de laje protendida: tensões nas faces, kN/m² (tração positiva).</summary>
/// <param name="Situation">"ato", "quase permanente", "frequente" ou "rara".</param>
/// <param name="Top">Tensão na face superior.</param>
/// <param name="Bottom">Tensão na face inferior.</param>
/// <param name="CompressionLimit">Limite de compressão (valor positivo).</param>
/// <param name="TensionLimit">Limite de tração (0 no ELS-D).</param>
public sealed record SlabStressCheck(string Situation, string Item, double Top, double Bottom, double CompressionLimit, double TensionLimit)
{
    /// <summary>Maior razão tensão/limite das duas faces, na compressão e na tração (tração com limite nulo: ∞ se houver).</summary>
    public double Utilization
    {
        get
        {
            var compression = Math.Max(Math.Max(-Top, -Bottom), 0) / CompressionLimit;
            var tension = Math.Max(Top, Bottom) is var t and > 1e-9 ? TensionLimit > 0 ? t / TensionLimit : double.PositiveInfinity : 0;
            return Math.Max(compression, tension);
        }
    }

    public bool Ok => Utilization <= 1 + 1e-9;
}

/// <summary>
/// Tensões no concreto das lajes protendidas pela ABNT NBR 6118:2023, por faixa de 1 m em seção não fissurada
/// (σ = N/h ± 6·M/h², M positivo tracionando a face inferior). Unidades kN e m; fck em MPa.
/// <list type="bullet">
/// <item>Ato da protensão (17.2.4.3.2): protensão com γp = 1,1 e peso próprio com γf = 1,0; compressão até 0,7·fckj
/// (reduzida acima de 50 MPa) e tração até 1,2·fctm(fckj); fckj pelo 12.3.3.</item>
/// <item>Serviço depois de todas as perdas (17.2.4.4.1): compressão até 0,45·fck na quase permanente e 0,6·fck na
/// frequente e na rara.</item>
/// <item>Tração (17.2.4.4.2 e Tabela 13.4): ELS-F com α·fctk,inf = 0,7·1,5·fctm (seção retangular) e ELS-D com zero,
/// nas combinações do nível de protensão; nas lajes lisas e cogumelo basta o ELS-F na frequente (Nota 2).</item>
/// </list>
/// </summary>
public static class PrestressedSlabStresses
{
    /// <summary>β1 = exp{s·[1 − (28/t)^½]} (12.3.3), t em dias; s = 0,25 (cimento CP I e CP II).</summary>
    // shortcut: cimento CP I/CP II fixo; quando o critério tiver o tipo de cimento, ler s de lá (0,38 CP III/IV, 0,20 CP V).
    public static double Fckj(double fckMPa, double ageDays) =>
        ageDays >= 28 ? fckMPa : fckMPa * Math.Exp(0.25 * (1 - Math.Sqrt(28 / ageDays)));

    /// <summary>fct,m pelo 8.2.5, kN/m²: 0,3·fck^(2/3) até C50 e 2,12·ln(1 + 0,11·fck) acima.</summary>
    public static double Fctm(double fckMPa) =>
        1000 * (fckMPa <= 50 ? 0.3 * Math.Pow(fckMPa, 2.0 / 3) : 2.12 * Math.Log(1 + 0.11 * fckMPa));

    /// <summary>Tensões nas faces (superior, inferior) de uma faixa de 1 m, kN/m²: N em kN/m (tração +), M em kN·m/m.</summary>
    public static (double Top, double Bottom) Faces(double n, double m, double h) =>
        (n / h - 6 * m / (h * h), n / h + 6 * m / (h * h));

    /// <summary>Ato da protensão (17.2.4.3.2): N e M já com γp = 1,1 na protensão e γf = 1,0 no peso próprio.</summary>
    public static SlabStressCheck Transfer(double n, double m, double h, double fckMPa, double ageDays)
    {
        var fckj = Fckj(fckMPa, ageDays);
        var compression = 0.7 * (fckj <= 50 ? 1 : 1 - (fckj - 50) / 200) * fckj * 1000;
        var (top, bottom) = Faces(n, m, h);
        return new SlabStressCheck("ato", "17.2.4.3.2", top, bottom, compression, 1.2 * Fctm(fckj));
    }

    /// <summary>
    /// Verificações de serviço do nível de protensão (Tabela 13.4) para uma combinação, com a protensão depois de todas
    /// as perdas. <paramref name="combination"/>: o tipo da combinação de serviço calculada. Vazio quando a tabela não pede
    /// nada nessa combinação (ou pede o ELS-W da protensão parcial, que vai pelo <see cref="PrestressedSlabCracking"/>).
    /// </summary>
    /// <param name="flatSlab">Laje lisa ou cogumelo: só o ELS-F na frequente (Tabela 13.4, Nota 2).</param>
    public static IEnumerable<SlabStressCheck> Service(double n, double m, double h, double fckMPa, PrestressLevel level,
        CombinationKind combination, bool flatSlab)
    {
        var (top, bottom) = Faces(n, m, h);
        var fck = fckMPa * 1000;
        var elsF = 0.7 * 1.5 * Fctm(fckMPa);
        var (name, compression) = combination switch
        {
            CombinationKind.ServiceQuasiPermanent => ("quase permanente", 0.45 * fck),
            CombinationKind.ServiceFrequent => ("frequente", 0.6 * fck),
            CombinationKind.ServiceRare => ("rara", 0.6 * fck),
            _ => (null, 0),
        };
        if (name is null)
            yield break;

        // Tração: qual estado-limite a tabela pede nesta combinação.
        double? tension = flatSlab
            ? combination == CombinationKind.ServiceFrequent ? elsF : null
            : (level, combination) switch
            {
                (PrestressLevel.Limited, CombinationKind.ServiceFrequent) => elsF,
                (PrestressLevel.Limited, CombinationKind.ServiceQuasiPermanent) => 0,
                (PrestressLevel.Complete, CombinationKind.ServiceRare) => elsF,
                (PrestressLevel.Complete, CombinationKind.ServiceFrequent) => 0,
                _ => null,
            };
        var compressionApplies = level is PrestressLevel.Limited or PrestressLevel.Complete
            && (combination != CombinationKind.ServiceRare || level == PrestressLevel.Complete);
        if (tension is null && !compressionApplies)
            yield break;
        yield return new SlabStressCheck(name, tension is null ? "17.2.4.4.1" : "17.2.4.4 e Tabela 13.4", top, bottom,
            compressionApplies ? compression : double.PositiveInfinity, tension ?? double.PositiveInfinity);
    }

    /// <summary>
    /// Fator Ic/Ieq da flecha de uma faixa de 1 m de laje protendida (17.3.2.1.1 com a protensão): a compressão média σN
    /// soma ao momento de fissuração, Mr = (1,5·fct,m − σN)·W, e Ma = σM·W, com σN e σM tirados das tensões nas faces
    /// (tração positiva). Ieq de Branson pela <see cref="Beams.BeamDeflection.Stiffness"/> com a passiva <paramref name="As"/>
    /// no estádio II (a ativa não entra: a favor da segurança). 1 sem fissura.
    /// </summary>
    public static double CrackedFactor(double top, double bottom, double h, double d, double As, ConcreteDesignParameters concrete, double ecs)
    {
        var (sn, sm) = ((top + bottom) / 2, Math.Abs(top - bottom) / 2);
        var fr = 1.5 * concrete.Fctm;
        if (sm <= 1e-9 && sn < fr) return 1;
        // Stiffness usa Mr = fr·W; Ma ajustado para que Mr/Ma = (fr − σN)/σM. Seção toda tracionada além de fr: estádio II puro.
        var w = h * h / 6;
        var ma = sn >= fr ? double.MaxValue / 1e6 : sm * w * fr / (fr - sn);
        var k = Beams.BeamDeflection.Stiffness(1, h, d, As, ma, concrete, ecs);
        return ecs * k.Ic / k.EI;
    }
}
