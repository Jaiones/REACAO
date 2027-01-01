using Reacao.Catalogs.Slabs;
using Reacao.Codes.Nbr;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Slabs;

/// <summary>Escoramento da laje treliçada ou da pré-laje na concretagem (kN e m).</summary>
/// <param name="Span">Vão das vigotas, entre as bordas da laje.</param>
/// <param name="Lines">Linhas de escoras entre as vigas; 0 = a vigota vence o vão sozinha.</param>
/// <param name="Spacing">Distância entre linhas (e da viga à primeira), com o vão dividido por igual.</param>
/// <param name="Governing">O que limita a distância.</param>
/// <param name="Utilization">Aproveitamento dessa verificação com a distância adotada.</param>
/// <param name="Deflection">Flecha da treliça entre linhas.</param>
/// <param name="Weight">Peso da laje fresca, kN/m².</param>
/// <param name="LineLoad">Carga característica por metro na linha mais carregada, com as cargas da NBR 15696.</param>
public sealed record LatticeShoringResult(double Span, int Lines, double Spacing, string Governing, double Utilization, double Deflection, double Weight, double LineLoad);

/// <summary>
/// Vigota treliçada trabalhando sozinha entre as linhas de escoras enquanto o concreto está fresco (El Debs, Concreto pré-moldado,
/// 2000, 14.1, fig. 14.6 e 14.7): banzo de cima à flambagem entre nós (K = 1; Gaspar, 1997), diagonais à flambagem, solda dos nós
/// (NBR 14859-3) e flecha de até ℓ/1000 e 3 mm (EF-96, citada por El Debs). O negativo sobre a escora traciona o banzo de cima
/// inteiro e não governa.
/// </summary>
public static class LatticeShoring
{
    /// <summary>Sobrecarga de obra na vigota, kN/m² (Elliott, 2002, ex. 4.13, e Sartorti, Fontes e Pinheiro, 2013; El Debs pede ao menos 1,0).</summary>
    public const double ConstructionLoad = 1.5;

    private const double Pitch = 0.20; // passo dos nós (NBR 14859-3)
    private const double HalfWidth = 0.045; // meia distância entre os banzos de baixo; com ela e o passo sai a massa do catálogo
    private const double Fyk = 600e3; // CA-60, treliça eletrossoldada
    private const double Es = 210e6;

    // Diagonal entre a rótula (1,0) e o engaste nas pontas (0,5): 0,8 é o valor que acompanha a tabela de distâncias da
    // Termotécnica (Laje Fácil, TTCA-TEC003, 2007), em que a diagonal governa as treliças de 16 e 25 cm (LatticeShoringTests).
    private const double DiagonalK = 0.8;

    /// <summary>Escoramento da laje; nulo se ela não é treliçada nem pré-laje, falta medida ou a treliça não está no catálogo.</summary>
    /// <remarks>shortcut: vão pelo contorno, sem as vigas que cruzam a laje por dentro; trocar quando a paginação das vigotas estiver no modelo.</remarks>
    public static LatticeShoringResult? Of(Plate plate)
    {
        if (plate.System is not ({ Type: SlabType.Lattice, RibWidth: > 0, TotalHeight: > 0 } or { Type: SlabType.PrecastPlank })
            || plate.System is not { RibSpacing: > 0 and var s, Topping: > 0, Product: { } product } system
            || SlabCatalog.Embedded.Find(product) is not LatticeGirder girder)
            return null;
        var axis = (system.Direction ?? plate.Outline[1] - plate.Outline[0]).Normalized();
        var along = plate.Outline.Select(p => Vector3.Dot(p, axis)).ToList();
        var (span, unitWeight) = (along.Max() - along.Min(), plate.Material.UnitWeight > 0 ? plate.Material.UnitWeight : 25);
        return system.Type == SlabType.PrecastPlank ? Design(girder, s, unitWeight * plate.Thickness, span) : Design(girder, system, span, unitWeight);
    }

    /// <summary>Laje treliçada, com o peso das nervuras, da capa e do enchimento.</summary>
    public static LatticeShoringResult Design(LatticeGirder girder, SlabSystem system, double span, double unitWeight = 25)
    {
        var (s, bw, h, hf) = (system.RibSpacing!.Value, system.RibWidth!.Value, system.TotalHeight!.Value, system.Topping!.Value);
        // Enchimento pelo volume cheio (NBR 6120:2019, Tabela 1, blocos vazados); EPS não pesa.
        var filler = system.Filler is { } name && SlabCatalog.Embedded.Find(name) is FillerBlock block
            ? block.Material switch { "ceramico" => 12.0, "concreto" => 14.0, _ => 0.0 } : 0;
        var g = (unitWeight * (s * hf + bw * (h - hf)) + filler * (s - bw) * (h - hf)) / s;
        return Design(girder, s, g, span);
    }

    /// <summary>Menor número de linhas de escoras que atende, com o vão dividido por igual; <paramref name="g"/> é o peso da laje fresca (kN/m²).</summary>
    public static LatticeShoringResult Design(LatticeGirder girder, double s, double g, double span)
    {
        for (var n = 1; ; n++)
        {
            var l = span / n;
            var (governing, utilization, deflection) = Check(girder, s, g, l, n);
            if (utilization > 1 && l > Pitch)
                continue;
            // Linha de escoras: trabalho de 2,0 kN/m² e total de ao menos 4,0 kN/m² (NBR 15696), com a reação da viga contínua.
            return new(span, n - 1, l, governing, utilization, deflection, g, n == 1 ? 0 : (n == 2 ? 1.25 : 1.2) * Math.Max(g + 2, 4) * l);
        }
    }

    /// <summary>Verificação mais solicitada com <paramref name="spans"/> vãos iguais de <paramref name="l"/>.</summary>
    public static (string Governing, double Utilization, double Deflection) Check(LatticeGirder girder, double ribSpacing, double weight, double l, int spans)
    {
        // Viga contínua de 1, 2 e 3 ou mais vãos iguais: peso em todos, sobrecarga no pior arranjo.
        var (mg, mq, vg, vq, dg, dq) = spans switch
        {
            1 => (0.125, 0.125, 0.5, 0.5, 5.0 / 384, 5.0 / 384),
            2 => (0.0703, 0.0957, 0.625, 0.625, 0.0054, 0.0092),
            _ => (0.08, 0.1013, 0.6, 0.6167, 0.0069, 0.0099),
        };
        // Combinação de construção (NBR 6118:2023, Tabela 11.1).
        var (gd, qd) = (1.3 * weight * ribSpacing, 1.2 * ConstructionLoad * ribSpacing);
        var (m, v) = ((mg * gd + mq * qd) * l * l, (vg * gd + vq * qd) * l);
        var (phi, dia, z) = (girder.TopChord / 1000, girder.Diagonal / 1000, girder.Height / 1000);

        var diagonal = Math.Sqrt(Pitch * Pitch / 4 + HalfWidth * HalfWidth + z * z);
        var checks = new[]
        {
            ("banzo superior (flambagem)", m / (Buckling(phi, Pitch) * z)),
            ("diagonal (flambagem)", v / (2 * Buckling(dia, DiagonalK * diagonal) * z / diagonal)),
            ("solda do nó", v * Pitch / z / (0.25 * Fyk * girder.TopChordArea / 1.15)),
        };
        // Treliça como viga de dois banzos; o concreto da base não conta.
        var inertia = girder.TopChordArea * girder.BottomChordArea / (girder.TopChordArea + girder.BottomChordArea) * z * z;
        var deflection = (dg * weight + dq * ConstructionLoad) * ribSpacing * Math.Pow(l, 4) / (Es * inertia);
        var (name, utilization) = checks.Append(("flecha entre escoras", deflection / Math.Min(l / 1000, 0.003))).MaxBy(c => c.Item2);
        return (name, utilization, deflection);
    }

    // Barra redonda comprimida (NBR 8800, 5.3, γa1 = 1,10).
    private static double Buckling(double diameter, double length) =>
        Nbr8800Compression.Chi(length / (diameter / 4) / Math.PI * Math.Sqrt(Fyk / Es)) * Math.PI * diameter * diameter / 4 * Fyk / 1.10;
}
