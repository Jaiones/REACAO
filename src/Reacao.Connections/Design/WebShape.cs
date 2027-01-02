using System.Runtime.CompilerServices;
using Reacao.Catalogs;
using Reacao.Catalogs.Profiles;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Perfil de alma única que recebe ou apoia a chapa de cisalhamento (m): I de catálogo, U laminado, U simples ou U enrijecido
/// formado a frio. A chapa da viga U encosta nas costas da alma, e a alma fica fora do eixo da barra, que passa pelo centroide.
/// </summary>
/// <param name="Back">y local da face da alma em que a chapa encosta: −t_w/2 no I, as costas no U (positivo se o U abre para −y).</param>
/// <param name="Lip">Altura do enrijecedor de borda.</param>
internal sealed record WebShape(double Depth, double Flange, double Web, double FlangeThickness, double Back, double Lip, bool Channel, bool ColdFormed)
{
    private static readonly ConditionalWeakTable<CatalogProfile, WebShape> Channels = [];

    /// <summary>Do eixo da barra à borda mais afastada da seção, na largura.</summary>
    public double HalfWidth => Channel ? Math.Max(Math.Abs(Back), Flange - Math.Abs(Back)) : Flange / 2;

    /// <summary>Alma que se verifica pela NBR 14762 (até 4,75 mm); a mais grossa vai pela NBR 8800, como em <see cref="PurlinDesign"/>.</summary>
    public bool Thin => ColdFormed && Web <= 0.00475 + 1e-9;

    /// <summary>A forma da barra; nula fora desses perfis, no perfil composto e no U com a alma deitada ou em pé como pilar.</summary>
    public static WebShape? Of(Member m)
    {
        if (ConnectionChecks.Dimension(m, "d") is { } d && ConnectionChecks.Dimension(m, "bf") is { } bf && ConnectionChecks.Dimension(m, "tw") is { } tw
            && ConnectionChecks.Dimension(m, "tf") is { } tf)
        {
            return new(d, bf, tw, tf, -tw / 2, 0, false, false);
        }

        if (m.Section.Profile is not { Arrangement: null } reference || m.Section.AxisOnLocalY == SectionAxis.Y
            || m.LocalAxes() is var axes && (Math.Abs(axes[2, 2]) < 0.4 || Math.Abs(axes[1, 2]) > 0.1)
            || ProfileCatalogs.WithUser.FirstOrDefault(c => c.Name == reference.Catalog) is not { } catalog
            || !catalog.TryFind(reference.Designation, out var p)
            || p.Shape is not (ProfileShape.TaperedFlangeChannel or ProfileShape.ColdFormedChannel or ProfileShape.ColdFormedLippedChannel)
            || p.Properties.Contour?.Loops.FirstOrDefault(l => !l.IsHole) is not { } outer)
        {
            return null;
        }

        return Channels.GetValue(p, _ =>
        {
            double D(string n) => p.Dimensions.TryGetValue(n, out var v) ? v / 1000 : 0;
            var cold = p.Shape != ProfileShape.TaperedFlangeChannel;
            var (lo, hi) = (outer.Points.Min(q => q.X), outer.Points.Max(q => q.X));
            return new(cold ? D("bw") : D("d"), D("bf"), cold ? D("t") : D("tw"), cold ? D("t") : D("tf"), Math.Abs(lo) < Math.Abs(hi) ? lo : hi, D("D"), true, cold);
        });
    }

    /// <summary>
    /// Do eixo da viga principal à face da alma em que a secundária chega (m): no U, as costas dele, ou a face de dentro da alma, que
    /// fica além do eixo (negativa). <c>Open</c>: a secundária chega pelo lado das mesas.
    /// </summary>
    public (double Face, bool Open) Facing(StructuralModel model, int node, Member girder, Member beam)
    {
        if (!Channel)
            return (Web / 2, true);
        var side = ConnectionGeometry.Frame(model, node, new PartPlacement(girder.Id, 0, 0, 0, PartPlane.XY)).V;
        var away = ConnectionGeometry.Frame(model, node, new PartPlacement(beam.Id, 0, 0, 0, PartPlane.XY)).U;
        return Vector3.Dot(side, away) * Back > 0 ? (Math.Abs(Back), false) : (Web - Math.Abs(Back), true);
    }
}
