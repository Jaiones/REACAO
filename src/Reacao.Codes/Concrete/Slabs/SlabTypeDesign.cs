using Reacao.Catalogs.Slabs;
using Reacao.Codes.Concrete.Beams;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Slabs;

/// <summary>
/// Verificações por tipo de laje a partir do <see cref="SlabSystem"/> gravado na placa (ADR 0132, formato 19):
/// geometria e flexão da nervura em T da nervurada (13.2.4.2 com 17.2.2, mesa colaborante igual ao entre-eixo) e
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

    private static (double S, double Bw, double H, double Hf) Ribbed(SlabSystem system)
    {
        if (system.Type != SlabType.Ribbed || system.Validate("Laje").Count > 0)
            throw new ArgumentException("Exige uma laje nervurada com entre-eixo, nervura, altura total e mesa.", nameof(system));
        return (system.RibSpacing!.Value, system.RibWidth!.Value, system.TotalHeight!.Value, system.Topping!.Value);
    }
}
