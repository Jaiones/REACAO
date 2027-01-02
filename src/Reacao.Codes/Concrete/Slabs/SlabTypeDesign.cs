using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete.Beams;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Slabs;

/// <summary>
/// Verificações por tipo de laje a partir do <see cref="SlabSystem"/> gravado na placa (ADR 0132, formato 19):
/// geometria, flexão e cortante da nervura em T da nervurada, da treliçada e da vigota de concreto armado (13.2.4.2
/// com 17.2.2 e 19.4.1, mesa colaborante igual ao entre-eixo) e
/// vigota protendida e alveolar pela tabela do fabricante (13.2.4.3 remete à ABNT NBR 9062 e à NBR 14861).
/// </summary>
public static class SlabTypeDesign
{
    /// <summary>Regras de 13.2.4.2 com os dados da nervurada.</summary>
    public static RibbedSlabCheck Geometry(SlabSystem system, double pipeDiameter = 0, bool crossingPipes = false)
    {
        var (s, bw, _, hf) = Ribbed(system);
        return SlabGeometry.Ribbed(s, bw, hf, pipeDiameter, crossingPipes);
    }

    /// <summary>
    /// Menor largura da nervura, m: na cubeta do catálogo o <see cref="SlabSystem.RibWidth"/> gravado é a largura média (a do
    /// peso e da rigidez), e bw na resistência é a menor largura ao longo da altura útil (17.4.2.2 e 19.4.1). Largura digitada
    /// diferente da média da fôrma: vale a digitada.
    /// </summary>
    public static double? MinimumWidth(SlabSystem system) =>
        system is { Type: SlabType.Ribbed, Filler: { } filler, RibWidth: { } mean, TotalHeight: { } h, Topping: { } hf }
            && SlabCatalog.Embedded.Find(filler) is RibForm form && form.At((h - hf) * 1000) is { } height && Math.Abs(mean * 1000 - height.RibMean) < 0.5
            ? Math.Min(height.RibBottom, height.RibTop) / 1000 : system.RibWidth;

    /// <summary>
    /// Peso do enchimento da treliçada e da vigota por área de laje, kN/m²: o volume entre as nervuras vezes o peso médio, 7,5 kN/m³
    /// na lajota cerâmica (Gerdau, Gibi de Lajes Treliçadas, p. 7) e 14 no bloco de concreto vazado (NBR 6120:2019, Tabela 1); EPS não
    /// pesa. Nulo sem o enchimento escolhido: o peso próprio fica só com o concreto.
    /// </summary>
    public static double? FillerWeight(SlabSystem system) =>
        system is { Type: SlabType.Lattice or SlabType.PrecastJoist, Filler: { } name, RibSpacing: > 0 and var s, RibWidth: { } bw, TotalHeight: { } h, Topping: { } hf }
            && SlabCatalog.Embedded.Find(name) is FillerBlock block
            ? (block.Material switch { "ceramico" => CeramicFiller, "concreto" => 14, _ => 0 }) * Math.Max(0, s - bw) * Math.Max(0, h - hf) / s * (system.TwoWay ? Math.Max(0, s - bw) / s : 1)
            : null;

    /// <summary>Peso médio da lajota cerâmica de laje, kN/m³ (Gerdau, Gibi de Lajes Treliçadas, p. 7: 750 kg/m³).</summary>
    public const double CeramicFiller = 7.5;

    /// <summary>
    /// Armadura de uma nervura como viga T com mesa igual ao entre-eixo. <paramref name="mdPerRib"/> é o momento de uma
    /// nervura (o da casca equivalente por metro vezes o entre-eixo).
    /// </summary>
    public static BeamFlexureResult RibFlexure(SlabSystem system, double d, double mdPerRib, ConcreteDesignParameters concrete,
        double dCompression = 0.03, double fyk = 500_000)
    {
        var (s, bw, h, hf) = Ribbed(system);
        return TeeBeamFlexure.Design(s, hf, bw, h, d, dCompression, mdPerRib, concrete, fyk);
    }

    /// <summary>
    /// Aproveitamento pela tabela do fabricante: demanda (sobrecarga característica em kN/m², ou momento de cálculo em
    /// kN·m/m, conforme a grandeza da tabela) sobre o valor tabelado no vão. Nulo fora da faixa de vãos da tabela.
    /// </summary>
    public static double? TableUtilization(CapacityTable table, double span, double demand) =>
        table.At(span) is { } capacity ? (capacity > 0 ? demand / capacity : double.PositiveInfinity) : null;

    /// <summary>
    /// Cortante numa nervura (13.2.4.2 com 19.4.1): pelo critério de laje, VSd ≤ VRd1 com bw a menor largura da nervura e sem estribo;
    /// pelo de viga, VSd/VRd2 do modelo I com os estribos de <c>AswPerS</c>. Acima de 65 cm a nervura que não passa como laje vai como viga. <paramref name="vdPerRib"/> é a cortante de
    /// uma nervura e <paramref name="as1"/> a armadura de tração ancorada da nervura.
    /// </summary>
    public static (double Utilization, RibShearCheck Mode, double? AswPerS) RibShear(SlabSystem system, double d, double vdPerRib,
        double as1, ConcreteDesignParameters concrete)
    {
        var (s, bw, _, hf) = Ribbed(system);
        var mode = SlabGeometry.Ribbed(s, bw, hf).Shear;
        bw = MinimumWidth(system)!.Value;
        var vd = Math.Abs(vdPerRib);
        if (mode == RibShearCheck.AsSlab && vd / SlabShear.VRd1(bw, d, as1, concrete) is var slab && (slab <= 1 || s <= 0.65))
            return (slab, mode, null);
        // De 65 a 90 cm a regra de laje é uma permissão (13.2.4.2 b): quando ela não passa, a nervura é viga, com estribos.
        mode = RibShearCheck.AsBeam;
        var beam = BeamShear.ModelI(bw, d, vd, concrete);
        return (vd / beam.VRd2, mode, beam.AswPerS);
    }

    // Nervurada moldada no local, treliçada e vigota de concreto armado: nervura em T com a capa (13.2.4.2); nas duas
    // últimas os dados vêm do catálogo do fabricante, copiados para a placa pela interface.
    private static (double S, double Bw, double H, double Hf) Ribbed(SlabSystem system)
    {
        if (system.Type is not (SlabType.Ribbed or SlabType.Lattice or SlabType.PrecastJoist) || system.Validate("Laje").Count > 0
            || system.RibSpacing is not { } s || system.RibWidth is not { } bw || system.TotalHeight is not { } h || system.Topping is not { } hf)
            throw new ArgumentException("Exige nervurada, treliçada ou vigota com entre-eixo, nervura, altura total e capa.", nameof(system));
        return (s, bw, h, hf);
    }
}
