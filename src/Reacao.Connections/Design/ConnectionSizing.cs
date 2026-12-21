using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Dimensionamento automático das ligações articuladas geradas (ADR 0164): parte dos valores iniciais
/// (<see cref="ConnectionDefaults"/>) e sobe, nesta ordem, a espessura da chapa (ou da cantoneira) e o diâmetro dos
/// parafusos, até a verificação de <see cref="ConnectionChecks"/> passar na cortante dada. Para no primeiro degrau que
/// passa; se nenhum passar, fica o de menor aproveitamento. A furação (linhas, passo e distâncias) é a dos valores
/// iniciais.
/// </summary>
public static class ConnectionSizing
{
    private static readonly double[] Diameters = { 0.016, 0.019, 0.022, 0.025 };
    private static readonly double[] Thicknesses = { 0.0095, 0.0125, 0.016, 0.019 };

    /// <summary>Os valores iniciais do tipo.</summary>
    public static SteelConnection Start(StructuralModel model, ConnectionKind kind, int id, int node, int supportingMember, int supportedMember, SupportFace face) =>
        kind switch
        {
            ConnectionKind.DoubleAngle => ConnectionDefaults.DoubleAngle(model, id, node, supportingMember, supportedMember, face),
            ConnectionKind.EndPlate => ConnectionDefaults.EndPlate(model, id, node, supportingMember, supportedMember, face),
            _ => ConnectionDefaults.ShearPlate(model, id, node, supportingMember, supportedMember, face),
        };

    /// <summary>A primeira ligação da escada que passa na cortante (kN), na ordem dos tipos dados.</summary>
    public static SteelConnection Size(StructuralModel model, IReadOnlyList<SteelConnection> kinds, double shear)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(kinds);
        SteelConnection? best = null;
        var lowest = double.MaxValue;
        foreach (var c in kinds.SelectMany(Ladder))
        {
            var (trail, _) = ConnectionChecks.Check(model, c, shear);
            if (trail?.Verdict is not { } verdict)
            {
                continue;
            }

            if (verdict.Ok)
            {
                return c;
            }

            if (verdict.Utilization < lowest)
            {
                (best, lowest) = (c, verdict.Utilization);
            }
        }

        return best ?? kinds[0];
    }

    /// <summary>
    /// Os degraus de um tipo, do mais leve ao mais pesado: para cada diâmetro, as espessuras. O filete acompanha a chapa:
    /// 6 mm até 12,5 mm e 8 mm acima (escolha prática; a perna mínima da NBR 8800 fica abaixo disso).
    /// </summary>
    public static IEnumerable<SteelConnection> Ladder(SteelConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var first = c switch
        {
            ShearPlateConnection p => p.Plate.Thickness,
            EndPlateConnection p => p.Plate.Thickness,
            DoubleAngleConnection a => a.Angles.Thickness,
            _ => 0,
        };
        foreach (var d in Diameters)
        {
            foreach (var t in Thicknesses.Where(x => x > first + 1e-9).Prepend(first))
            {
                var leg = t > 0.0125 + 1e-9 ? 0.008 : 0.006;
                switch (c)
                {
                    case ShearPlateConnection p:
                        yield return new ShearPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face,
                            p.Plate with { Thickness = t }, p.Bolts with { Diameter = d }, p.Weld with { Leg = leg });
                        break;
                    case EndPlateConnection p:
                        yield return new EndPlateConnection(p.Id, p.Node, p.SupportingMember, p.SupportedMember, p.Face,
                            p.Plate with { Thickness = t }, p.Bolts with { Diameter = d }, p.FlangeWeld with { Leg = leg }, p.WebWeld with { Leg = leg });
                        break;
                    case DoubleAngleConnection a:
                        yield return new DoubleAngleConnection(a.Id, a.Node, a.SupportingMember, a.SupportedMember, a.Face,
                            a.Angles with { Thickness = t }, a.BeamBolts with { Diameter = d }, a.SupportBolts with { Diameter = d });
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Articulada soldada: a chapa de cisalhamento dimensionada, soldada no apoio (como já vem) e na alma da viga no lugar
    /// dos parafusos, com filete da mesma perna dos dois lados da chapa ao longo da altura dela.
    /// </summary>
    public static GenericConnection Welded(StructuralModel model, ShearPlateConnection p)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(p);
        var g = ConnectionTemplates.ToGeneric(model, p);
        var plate = g.Operations.OfType<PlateOperation>().First().Id;
        var ops = g.Operations.Select(o => o is BoltOperation b
            ? new WeldOperation(b.Id, plate, p.SupportedMember, true, p.Weld with { Length = 2 * p.Plate.Height })
            : o).ToList();
        return new GenericConnection(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, ops);
    }

    /// <summary>Chave de agrupamento: tipo, espessura e diâmetro (ligações iguais depois do dimensionamento).</summary>
    internal static string Key(SteelConnection c) => c switch
    {
        ShearPlateConnection p => $"{nameof(ShearPlateConnection)}|{p.Plate.Thickness}|{p.Bolts.Diameter}",
        EndPlateConnection p => $"{nameof(EndPlateConnection)}|{p.Plate.Thickness}|{p.Bolts.Diameter}",
        DoubleAngleConnection a => $"{nameof(DoubleAngleConnection)}|{a.Angles.Thickness}|{a.BeamBolts.Diameter}",
        GenericConnection g => $"{nameof(GenericConnection)}|{string.Join(";", g.Operations.OfType<PlateOperation>().Select(o => o.Thickness))}",
        _ => c.GetType().Name,
    };
}
