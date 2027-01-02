using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Emenda e base engastadas do gerador (ADR 0164, item 6 do catálogo, roteiro 8.9f): sobe os degraus da ligação de
/// <see cref="ConnectionDefaults"/> até a verificação com momento passar em todas as combinações últimas. A emenda é
/// verificada por <see cref="SpliceDesign"/> (Pfeil, 8. ed., 9.4.2) e a base por <see cref="ColumnBaseDesign"/> (NBR
/// 8800, 6.7). Sem degrau que passe, devolve o mais pesado, e a verificação mostra o que falta.
/// </summary>
public static class SpliceBaseSizing
{
    private static readonly double[] BoltDiameters = { 0.016, 0.020, 0.022, 0.024, 0.027 };
    private static readonly double[] PlateThicknesses = { 0.0095, 0.0125, 0.016, 0.019, 0.0224, 0.025, 0.0315, 0.0375 };
    private static readonly double[] WebPlates = { 0.0063, 0.008, 0.0095, 0.0125, 0.016 };
    private static readonly double[] AnchorDiameters = { 0.019, 0.022, 0.025, 0.032 };
    private static readonly double[] BasePlates = { 0.025, 0.0315, 0.0375, 0.045, 0.050, 0.0635, 0.075 };

    /// <summary>
    /// Emenda: para cada diâmetro (mesa e alma juntos, furos a 3·d), mais colunas na alma (até 2), mais linhas na alma
    /// (até caber entre as mesas), a tala da mesa da espessura da mesa para cima e 2 a 4 colunas de parafusos na mesa.
    /// Quando só as talas da alma não passam, o mesmo degrau ganha talas mais grossas antes de subir.
    /// </summary>
    public static SpliceConnection Size(StructuralModel model, IDesignForces forces, SpliceConnection c)
    {
        var last = c;
        foreach (var x in SpliceLadder(model, c))
        {
            var trail = SpliceDesign.Governing(model, forces, x).Trail;
            if (trail is { Verdict.Ok: true })
            {
                return x;
            }

            if (trail is not null && trail.Steps.Where(s => s.Verdict is { Ok: false }).All(s => s.Title.Contains("das talas da alma", StringComparison.Ordinal))
                && WebPlates.Where(t => t > x.WebPlate.Thickness + 1e-9)
                    .Select(t => new SpliceConnection(x.Id, x.Node, x.MemberA, x.MemberB, x.FlangePlate, x.FlangeBolts, x.WebPlate with { Thickness = t }, x.WebBolts))
                    .FirstOrDefault(y => SpliceDesign.Governing(model, forces, y) is { Trail.Verdict.Ok: true }) is { } thicker)
            {
                return thicker;
            }

            last = x;
        }

        return last;
    }

    /// <summary>
    /// Base tipo 1: 4, 6 e 8 chumbadores (mesma largura da placa, se cabem a 4·d_a), para cada número os diâmetros e para cada diâmetro
    /// as espessuras da placa.
    /// </summary>
    /// Quando só a cortante não passa (atrito insuficiente, 6.7.2.3), a mesma placa ganha um dente de cisalhamento
    /// (6.7.2.4), em vez de subir a escada inteira à toa.
    /// A base que passa na conta fechada ainda sobe pelo que a malha dos elementos finitos reprova (momento no eixo
    /// fraco e torção, <see cref="ConnectionChecks.MeshFailures"/>): a peça que falhou engrossa até passar.
    public static ColumnBaseConnection Size(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        var tests = new BaseTests(model, forces, c);
        var x = Closed(tests, ColumnBaseDesign.WithWeldLeg(model, forces, c, tests.Ends));
        for (var round = 0; round < 12 && tests.Passes(x); round++)
        {
            var failures = ConnectionChecks.MeshFailures(model, forces, x);
            if (failures.Count == 0)
            {
                return x;
            }

            // Solda: a perna seguinte. Chumbador: o diâmetro seguinte e, esgotado, mais chumbadores. Chapa ou pressão de
            // contato: a placa seguinte.
            var anchors = failures.Any(f => f.Contains("Chumbador", StringComparison.Ordinal) && !f.Contains("contato", StringComparison.Ordinal));
            var thicker = BasePlates.FirstOrDefault(t => t > x.PlateThickness + 1e-9);
            var wider = AnchorDiameters.FirstOrDefault(d => d > x.AnchorDiameter + 1e-9);
            var leg = failures.Any(f => f.StartsWith("Solda", StringComparison.Ordinal)) ? ColumnBaseDesign.WeldLegs.FirstOrDefault(a => a > x.WeldLeg + 1e-9) : 0;
            var next = (anchors, wider, x.Type, x.Anchors) switch
            {
                _ when leg > 0 => x with { WeldLeg = leg },
                (true, > 0, _, _) => With(x, diameter: wider),
                (true, _, 1, < 8) => With(x, anchors: x.Anchors + 2),
                _ when thicker > 0 => With(x, plate: thicker),
                _ => null,
            };
            if (next is null || !tests.Passes(next))
            {
                break;
            }

            x = next;
        }

        return x;
    }

    /// <summary>A base com outro chumbador ou outra placa, na mesma largura se os chumbadores cabem a 4·d_a entre eixos (ACI 318-19, 17.9.2).</summary>
    private static ColumnBaseConnection With(ColumnBaseConnection c, double? diameter = null, int? anchors = null, double? plate = null)
    {
        var (n, d) = (anchors ?? c.Anchors, diameter ?? c.AnchorDiameter);
        var share = (0.5 * c.Anchors - 1) * c.A2 / (0.5 * n - 1);
        return new(c.Id, c.Node, c.Column, c.Type, n, d, c.A1, share < 4 * d - 1e-9 ? Math.Ceiling(4 * d / 0.005 - 1e-9) * 0.005 : share, plate ?? c.PlateThickness,
            c.PlateSteel, c.AnchorSteel, c.Fck, c.ConcreteAreaRatio)
        {
            AnchorArm = c.AnchorArm,
            ShearLug = c.ShearLug,
            WeldLeg = c.WeldLeg,
        };
    }

    private static ColumnBaseConnection Closed(BaseTests tests, ColumnBaseConnection c)
    {
        var bf = tests.Model.Members.FirstOrDefault(m => m.Id == c.Column) is { } column ? ConnectionChecks.BaseShape(column)?.Bf : null;
        ColumnBaseConnection last = c;
        foreach (var x in BaseLadder(c))
        {
            var check = tests.Check(x);
            if (check is { Result.Ok: true })
            {
                return x;
            }

            // Os dentes só entram quando a cortante passa do atrito; o mais raso que passar (dente fundo pede chapa grossa).
            // O dente que a base já tem e não leva a cortante dá lugar ao seguinte da série.
            if (bf is { } w && check is { } k && k.Shear > k.Result.ShearResistance
                && Lugs(w).Where(l => c.ShearLug is not { } own || l.Depth >= own.Depth && l.Thickness >= own.Thickness).Select(l => WithLug(x, l)).FirstOrDefault(tests.Passes) is { } lugged)
            {
                return lugged;
            }

            last = x;
        }

        return last;
    }

    /// <summary>
    /// Dente de cisalhamento (6.7.2.4) para a base em que a cortante de alguma combinação última passa do atrito
    /// (6.7.2.3): a combinação de maior cortante entre essas, o atrito dela e o dente mais raso que a leva com a menor
    /// placa de base a partir da atual. Só a cortante: placa e chumbadores que não passem continuam reprovando. Nulo
    /// quando o atrito (ou o dente que a base já tem) basta; <c>Lug</c> nulo quando nenhum dente da série leva a cortante.
    /// </summary>
    public static (string Combination, double Shear, double Friction, ShearLug? Lug, double PlateThickness)? SuggestLug(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var worst = ColumnBaseDesign.Each(model, forces, c).Checks.Where(x => x.Shear > x.Result.ShearResistance).MaxBy(x => x.Shear);
        if (worst is null || c.ShearLug is { } own && ColumnBaseDesign.LugHolds(c, own, c.PlateThickness, worst.Vy, worst.Vz))
        {
            return null;
        }

        var bf = ConnectionChecks.BaseShape(model.Members.First(m => m.Id == c.Column))!.Value.Bf;
        var fit = (from t in BasePlates.Where(x => x > c.PlateThickness + 1e-9).Prepend(c.PlateThickness)
                   from lug in Lugs(bf)
                   where ColumnBaseDesign.LugHolds(c, lug, t, worst.Vy, worst.Vz)
                   select ((ShearLug Lug, double Plate)?)(lug, t)).FirstOrDefault();
        return (worst.Combination, worst.Shear, worst.Result.ShearResistance, fit?.Lug, fit?.Plate ?? c.PlateThickness);
    }

    /// <summary>Dentes da largura da mesa do pilar, do menor ao maior: altura e espessura.</summary>
    private static IEnumerable<ShearLug> Lugs(double width) =>
        from depth in new[] { 0.10, 0.15, 0.20 }
        from t in new[] { 0.016, 0.019, 0.025, 0.0315, 0.0375, 0.050 }
        select new ShearLug(depth, width, t);

    /// <summary>A mesma base com o dente e, se dada, outra espessura de placa.</summary>
    public static ColumnBaseConnection WithLug(ColumnBaseConnection c, ShearLug lug, double? plateThickness = null) =>
        new(c.Id, c.Node, c.Column, c.Type, c.Anchors, c.AnchorDiameter, c.A1, c.A2, plateThickness ?? c.PlateThickness, c.PlateSteel, c.AnchorSteel, c.Fck, c.ConcreteAreaRatio)
        {
            AnchorArm = c.AnchorArm,
            ShearLug = lug,
            WeldLeg = c.WeldLeg,
        };

    /// <summary>A emenda ou a base passa na conta fechada que a escada usa; <see cref="Size(StructuralModel, IDesignForces, ColumnBaseConnection)"/> devolve o último degrau mesmo quando nenhum passa.</summary>
    internal static bool Holds(StructuralModel model, IDesignForces forces, SteelConnection c) => c switch
    {
        ColumnBaseConnection b => new BaseTests(model, forces, b).Passes(b),
        SpliceConnection s => SpliceDesign.Governing(model, forces, s).Trail is { Verdict.Ok: true },
        _ => true,
    };

    /// <summary>
    /// A conta fechada das bases da escada com os mesmos esforços, lidos uma vez. A combinação que reprovou um degrau vai na
    /// frente no seguinte, e o degrau que ela reprova não passa pelas outras: no galpão com ponte rolante são 12 mil
    /// combinações por degrau. O que passa nelas ainda passa por todas.
    /// </summary>
    private sealed class BaseTests(StructuralModel model, IDesignForces forces, ColumnBaseConnection c)
    {
        private readonly List<MemberEndForces> _worst = [];

        public StructuralModel Model => model;

        public IReadOnlyList<MemberEndForces> Ends { get; } = ConnectionForces.At(model, forces, c, ForceFilter.All);

        public bool Passes(ColumnBaseConnection x) => Check(x) is { Result.Ok: true };

        /// <summary>A combinação que governa; nulo se a base não cabe (6.7.2.2-c): o próximo degrau tenta.</summary>
        public ColumnBaseCheck? Check(ColumnBaseConnection x)
        {
            try
            {
                if (_worst.Count > 0 && ColumnBaseDesign.Governing(model, forces, x, _worst).Check is { Result.Ok: false } known)
                {
                    return known;
                }

                var check = ColumnBaseDesign.Governing(model, forces, x, Ends).Check;
                if (check is { Result.Ok: false })
                {
                    _worst.Add(Ends.First(e => e.Combination == check.Combination));
                }

                return check;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    private static IEnumerable<SpliceConnection> SpliceLadder(StructuralModel model, SpliceConnection c)
    {
        var fb = c.FlangeBolts;
        var wb = c.WebBolts;
        var tf = c.FlangePlate.Thickness;
        var member = model.Members.FirstOrDefault(m => m.Id == c.MemberA);
        double? D(string n) => member is null ? null : ConnectionChecks.Dimension(member, n);
        var clear = (D("d") ?? 0.300) - 2 * (D("tf") ?? 0.0095) - 2 * 0.010; // a tala da alma longe 10 mm de cada mesa
        foreach (var d in BoltDiameters.Where(x => x >= fb.Diameter - 1e-9))
        {
            // 3·d entre furos (NBR 8800, 6.3.9), arredondado a 5 mm.
            var s = Math.Max(Math.Max(fb.Gauge, wb.Pitch), Math.Ceiling(3 * d / 0.005 - 1e-9) * 0.005);
            var most = Math.Max(wb.Rows, (int)Math.Floor((clear - 2 * wb.EdgeDistance) / s + 1e-9) + 1);
            foreach (var webColumns in new[] { wb.Columns, 2 }.Distinct())
            {
                for (var rows = wb.Rows; rows <= most; rows++)
                {
                    var web = wb with { Diameter = d, Rows = rows, Pitch = s, Columns = webColumns, Gauge = s };
                    var webPlate = c.WebPlate with
                    {
                        Width = 2 * (web.EndDistance + (webColumns - 1) * s + web.EdgeDistance),
                        Height = 2 * web.EdgeDistance + (rows - 1) * s,
                    };
                    foreach (var t in PlateThicknesses.Where(x => x > tf + 1e-9).Prepend(tf))
                    {
                        for (var columns = fb.Columns; columns <= 4; columns++)
                        {
                            var flange = fb with { Diameter = d, Columns = columns, Gauge = s };
                            var plate = c.FlangePlate with { Thickness = t, Width = 2 * (flange.EndDistance + (columns - 1) * s + flange.EdgeDistance) };
                            yield return new SpliceConnection(c.Id, c.Node, c.MemberA, c.MemberB, plate, flange, webPlate, web);
                        }
                    }
                }
            }
        }
    }

    private static IEnumerable<ColumnBaseConnection> BaseLadder(ColumnBaseConnection c)
    {
        // Placa maior em planta (a_1 maior: ℓ_x = d + 4·a_1 e ℓ_y cresce junto) só depois de esgotar chumbadores e
        // espessuras: é o que resolve o contato no concreto (6.7.1.5-d), que nenhum dos outros degraus muda.
        // Por último, os chumbadores que só cabem a 4·d_a entre eixos (AnchorBreakout.Layout) alargando a placa.
        foreach (var widen in new[] { false, true })
        foreach (var a1 in new[] { 0.0, 0.025, 0.05, 0.075, 0.10 }.Select(x => c.A1 + x))
        {
            foreach (var n in new[] { 4, 6, 8 }.Where(x => c.Type == 1 ? x >= c.Anchors : x == 4))
            {
                var share = c.Type == 1 ? (0.5 * c.Anchors - 1) * c.A2 / (0.5 * n - 1) : c.A2;
                foreach (var d in AnchorDiameters.Where(x => x >= c.AnchorDiameter - 1e-9 && (n > c.Anchors && share < 4 * x - 1e-9) == widen))
                {
                    var a2 = share < 4 * d - 1e-9 ? Math.Ceiling(4 * d / 0.005 - 1e-9) * 0.005 : share;
                    foreach (var t in BasePlates.Where(x => x > c.PlateThickness + 1e-9).Prepend(c.PlateThickness))
                    {
                        yield return new ColumnBaseConnection(c.Id, c.Node, c.Column, c.Type, n, d, a1, a2, t, c.PlateSteel, c.AnchorSteel, c.Fck, c.ConcreteAreaRatio)
                        {
                            AnchorArm = c.AnchorArm is { } arm ? arm + (a1 - c.A1) : null,
                            ShearLug = c.ShearLug,
                            WeldLeg = c.WeldLeg,
                        };
                    }
                }
            }
        }
    }
}
