using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>Chapas (e enrijecedores) de mesma espessura e aço: número, área de uma face (m²) e massa (kg).</summary>
public sealed record PlateQuantity(double Thickness, string Steel, int Count, double Area, double Mass);

/// <summary>Parafusos ou chumbadores de mesmo diâmetro (m) e classe; nos chumbadores, também a ancoragem (m).</summary>
public sealed record BoltQuantity(double Diameter, string Grade, bool Anchor, double? Embedment, int Count);

/// <summary>Solda de filete de mesma perna (m): comprimento total dos cordões (m), volume (m³) e massa do metal depositado (kg).</summary>
public sealed record WeldQuantity(double Leg, double Length)
{
    /// <summary>Seção do filete de pernas iguais, perna²/2, vezes o comprimento.</summary>
    public double Volume => Leg * Leg / 2 * Length;

    public double Mass => Volume * ConnectionQuantities.SteelDensity;
}

/// <summary>Lista de fabricação de uma ligação: peças de chapa, parafusos, chumbadores e cordões, com a massa de aço (kg).</summary>
public sealed record ConnectionLine(int Connection, int Plates, double PlateMass, int Bolts, int Anchors, double WeldLength, double WeldMass)
{
    /// <summary>Chapas e solda (kg); parafusos e chumbadores ficam em unidades.</summary>
    public double Mass => PlateMass + WeldMass;
}

/// <summary>Quantitativo das ligações do modelo, com as que não puderam ser lidas (ids e motivo) e cada ligação lida.</summary>
public sealed record ConnectionTakeoff(
    IReadOnlyList<PlateQuantity> Plates,
    IReadOnlyList<BoltQuantity> Bolts,
    IReadOnlyList<WeldQuantity> Welds,
    IReadOnlyList<(int Connection, string Reason)> Skipped,
    IReadOnlyList<ConnectionLine>? PerConnection = null)
{
    /// <summary>Massa de aço das ligações (chapas e solda), em kg; parafusos ficam em unidades.</summary>
    public double SteelMass => Plates.Sum(p => p.Mass) + Welds.Sum(w => w.Mass);
}

/// <summary>
/// Quantitativo das ligações gravadas no modelo (5.3a): chapas por espessura e aço, parafusos e chumbadores por
/// diâmetro e classe, solda por perna. Ligações prontas entram pela genérica equivalente
/// (<see cref="ConnectionTemplates.ToGeneric"/>); operações desligadas ficam de fora.
/// </summary>
/// <remarks>
/// shortcut: a chapa vale pelo contorno cheio, sem descontar furos nem cantos modificados (formato 25); diferença de
/// poucos por cento na massa. Trocar por <see cref="ConnectionGeometry.Plates"/> se o quantitativo pedir a peça exata.
/// </remarks>
public static class ConnectionQuantities
{
    /// <summary>Massa específica do aço, kg/m³ (ABNT NBR 8800:2024, 4.6.2.9).</summary>
    public const double SteelDensity = 7850;

    public static ConnectionTakeoff Of(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var plates = new List<(double T, string Steel, double Area)>();
        var bolts = new List<(BoltGroup B, bool Anchor, double? Embedment)>();
        var welds = new List<FilletWeld>();
        var skipped = new List<(int, string)>();
        var lines = new List<ConnectionLine>();
        foreach (var connection in model.Connections)
        {
            try
            {
                var c = connection as GenericConnection ?? ConnectionTemplates.ToGeneric(model, connection);
                var pieces = new List<(double, string, double)>();
                var groups = new List<(BoltGroup, bool, double?)>();
                var cords = new List<FilletWeld>();
                foreach (var op in c.Operations.Where(o => o.Enabled))
                {
                    switch (op)
                    {
                        case PlateOperation p:
                            pieces.Add((p.Thickness, p.Steel, Area(p.Outline)));
                            break;
                        case StiffenerOperation s when CountedElsewhere(model, c, s):
                            break;
                        case StiffenerOperation s:
                            pieces.AddRange(ConnectionGeometry.Stiffener(model, c, s).Select(x => (s.Thickness, s.Steel, Area(x.Outline))));
                            break;
                        case BoltOperation b:
                            groups.Add((b.Layout, false, null));
                            break;
                        case AnchorOperation a:
                            groups.Add((a.Layout, true, a.Embedment));
                            break;
                        case WeldOperation w:
                            cords.Add(w.Weld);
                            break;
                    }
                }
                // Só depois de ler a ligação inteira, para não contar meia ligação.
                plates.AddRange(pieces);
                bolts.AddRange(groups);
                welds.AddRange(cords);
                lines.Add(new ConnectionLine(connection.Id, pieces.Count, pieces.Sum(p => p.Item3 * p.Item1 * SteelDensity),
                    groups.Where(g => !g.Item2).Sum(g => g.Item1.Count), groups.Where(g => g.Item2).Sum(g => g.Item1.Count),
                    cords.Sum(w => w.Length), cords.Sum(w => new WeldQuantity(w.Leg, w.Length).Mass)));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or InvalidOperationException)
            {
                skipped.Add((connection.Id, e.Message));
            }
        }

        return new ConnectionTakeoff(
            plates.GroupBy(p => (p.T, p.Steel)).OrderBy(g => g.Key.Steel).ThenBy(g => g.Key.T)
                .Select(g => new PlateQuantity(g.Key.T, g.Key.Steel, g.Count(), g.Sum(p => p.Area), g.Sum(p => p.Area) * g.Key.T * SteelDensity)).ToList(),
            bolts.GroupBy(b => (b.B.Diameter, b.B.Grade, b.Anchor, b.Embedment)).OrderBy(g => g.Key.Anchor).ThenBy(g => g.Key.Diameter)
                .Select(g => new BoltQuantity(g.Key.Diameter, g.Key.Grade, g.Key.Anchor, g.Key.Embedment, g.Sum(b => b.B.Count))).ToList(),
            welds.GroupBy(w => w.Leg).OrderBy(g => g.Key).Select(g => new WeldQuantity(g.Key, g.Sum(w => w.Length))).ToList(),
            skipped,
            [.. lines.OrderBy(l => l.Connection)]);
    }

    /// <summary>
    /// Chapa de continuidade comum a duas ligações do nó: entra uma vez, na ligação em que é mais grossa (na igualdade, na
    /// de menor número).
    /// </summary>
    private static bool CountedElsewhere(StructuralModel model, GenericConnection c, StiffenerOperation s) =>
        model.Connections.OfType<GenericConnection>().Where(o => o.Id != c.Id && o.Node == c.Node).Any(o => o.Operations.OfType<StiffenerOperation>()
            .Any(x => x.Enabled && (x.BothSides || !s.BothSides) && ConnectionInterference.Same(c, s, o, x)
                && (x.Thickness > s.Thickness || (x.Thickness == s.Thickness && o.Id < c.Id))));

    /// <summary>Área do polígono pela fórmula do laço (valor absoluto, qualquer sentido).</summary>
    private static double Area(IReadOnlyList<(double U, double V)> outline)
    {
        double a = 0;
        for (var i = 0; i < outline.Count; i++)
        {
            var (p, q) = (outline[i], outline[(i + 1) % outline.Count]);
            a += p.U * q.V - q.U * p.V;
        }
        return Math.Abs(a) / 2;
    }
}
