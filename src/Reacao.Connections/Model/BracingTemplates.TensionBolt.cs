using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

public static partial class BracingTemplates
{
    /// <summary>Nome do parafuso no eixo da barra chata (<see cref="TensionBolt"/>).</summary>
    public const string TensionBoltName = "Parafuso de tração";

    /// <summary>
    /// Barra chata com parafuso de tração ("Flat bracing with tension bolt" do Revit): cartela soldada em <paramref name="support"/>;
    /// sobre ela, um batente perpendicular à barra; a barra, cortada antes do nó, é soldada pelas bordas entre as abas de um
    /// estribo em U, e o parafuso, no eixo da barra, atravessa o batente e o fundo do U. A barra fica afastada da cartela de
    /// <see cref="TensionBoltLayout.Arm"/>, no eixo do parafuso.
    /// </summary>
    public static GenericConnection TensionBolt(StructuralModel model, int id, int node, int brace, int support, TensionBoltLayout k)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(k);
        var (_, s, p) = Resolve(model, node, brace, support);
        if (s.Shape != BraceShape.Flat)
        {
            throw new ArgumentException($"A barra {brace} não é barra chata: o parafuso de tração é só para elas.");
        }

        var (b, t, d) = (s.Width, k.Gusset, k.Diameter);
        var tu = k.Bracket;
        var half = Math.Max(k.StopWidth, b + 2 * tu) / 2 + 0.020;
        double Face(double v) => (p.Face - v * p.Nv) / p.Nu;
        // Batente depois do canto da cartela na face e da cabeça do parafuso; depois a folga, o fundo do U e a porca.
        var us = Math.Max(Face(-half), Face(half)) + 0.7 * d + 0.010;
        var ub = us + k.Stop + k.Gap;
        var nut = 0.8 * d + 0.010;
        var cut = ub + tu + nut;
        var end = ub + tu;
        var arm = k.Arm;
        var xy = p.Kind == PartPlane.XY;
        // Peças perpendiculares à barra (plano YZ dela): v ao longo da cartela e o ao longo da normal dela.
        (double, double) Across(double v, double o) => xy ? (v, o) : (-o, v);
        IReadOnlyList<(double U, double V)> Box(double v0, double v1, double o0, double o1) => new[] { Across(v0, o0), Across(v1, o0), Across(v1, o1), Across(v0, o1) };

        var ops = new List<ConnectionOperation>
        {
            new CutOperation(1, brace, cut) { Name = "Corte da diagonal" },
            new PlateOperation(2, new[] { (Face(-half), -half), (end, -half), (end, half), (Face(half), half) }, t, BracingDesign.Steel, Place(p, brace, 0, 0, -arm - t)) { Name = "Cartela" },
            new WeldOperation(3, 2, support, true, new FilletWeld(k.SupportWeldLeg, 2 * half / p.Nu, BracingDesign.Fw)) { Name = "Solda da cartela no apoio" },
            new PlateOperation(4, Box(-k.StopWidth / 2, k.StopWidth / 2, -arm, 2 * d), k.Stop, BracingDesign.Steel, new PartPlacement(brace, us, 0, 0, PartPlane.YZ)) { Name = "Batente" },
            new WeldOperation(5, 4, 2, false, new FilletWeld(k.StopWeldLeg, k.StopWidth, BracingDesign.Fw)) { Name = "Solda do batente na cartela" },
            new PlateOperation(6, Box(-b / 2 - tu, b / 2 + tu, -k.BracketHeight / 2, k.BracketHeight / 2), tu, BracingDesign.Steel, new PartPlacement(brace, ub, 0, 0, PartPlane.YZ))
                { Name = "Fundo do U" },
        };

        // Abas do U nas bordas da barra, no plano que contém a barra e a normal da cartela.
        var length = nut + k.BracketWeldLength;
        var outline = new[] { (ub + tu, -k.BracketHeight / 2), (ub + tu + length, -k.BracketHeight / 2), (ub + tu + length, k.BracketHeight / 2), (ub + tu, k.BracketHeight / 2) };
        foreach (var side in new[] { 1, -1 })
        {
            // XY: plano XZ da barra (normal −y), ocupa y de y0 − t_u a y0. XZ: plano XY (normal z), ocupa z de z0 a z0 + t_u.
            var at = xy
                ? new PartPlacement(brace, 0, side > 0 ? b / 2 + tu : -b / 2, 0, PartPlane.XZ)
                : new PartPlacement(brace, 0, 0, side > 0 ? b / 2 : -b / 2 - tu, PartPlane.XY);
            var leg = ops.Count + 1;
            ops.Add(new PlateOperation(leg, outline, tu, BracingDesign.Steel, at) { Name = side > 0 ? "Aba do U (1)" : "Aba do U (2)" });
            ops.Add(new ContactOperation(leg + 1, 6, leg, ContactKind.Welded) { Name = "Fundo e aba do U" });
            ops.Add(new WeldOperation(leg + 2, leg, brace, true, new FilletWeld(k.BracketWeldLeg, k.BracketWeldLength, BracingDesign.Fw)) { Name = "Solda da aba do U na barra" });
        }

        ops.Add(new BoltOperation(ops.Count + 1, new BoltGroup(d, BracingDesign.Grade, 1, 1, 0, 0, 1.5 * d, 1.5 * d), new PartPlacement(brace, us, 0, 0, PartPlane.YZ), new[] { 4, 6 })
            { Name = TensionBoltName });
        return new GenericConnection(id, node, support, brace, SupportFace.ColumnFlange, ops)
        {
            MemberModels = [new ConnectionMemberModel(brace, ForceComponents.N)],
            Template = nameof(TensionBolt),
        };
    }

    /// <summary>A barra chata com parafuso de tração montada por <see cref="TensionBolt"/>, com as medidas lidas; nula se não for uma.</summary>
    public static (Member Brace, Member Support, BraceSection Section, TensionBoltLayout Layout, double SupportWeld)? ReadTensionBolt(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        PlateOperation? Plate(int partId) => ops.OfType<PlateOperation>().FirstOrDefault(x => x.Id == partId);
        if (ops.OfType<BoltOperation>().FirstOrDefault(x => x.Name == TensionBoltName && x.Parts.Count == 2) is not { } bolt
            || Plate(bolt.Parts[0]) is not { } stop || Plate(bolt.Parts[1]) is not { } bottom
            || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } brace || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support
            || BracingDesign.Section(brace) is not { Shape: BraceShape.Flat } s || PlaneOf(model, c.Node, brace, support) is not { } p)
        {
            return null;
        }

        var welds = ops.OfType<WeldOperation>().ToList();
        var onStop = welds.FirstOrDefault(w => w.Part == stop.Id && !w.TargetIsMember);
        var gusset = onStop is null ? null : Plate(onStop.Target);
        var onSupport = gusset is null ? null : welds.FirstOrDefault(w => w.Part == gusset.Id && w.TargetIsMember && w.Target == support.Id);
        var onBar = welds.FirstOrDefault(w => w.TargetIsMember && w.Target == brace.Id);
        if (onStop is null || gusset is null || onBar is null)
        {
            return null;
        }

        // Extensões das peças perpendiculares à barra: ao longo da cartela (v) e da normal dela (o).
        double Along(PlateOperation x) => p.Kind == PartPlane.XY ? x.Outline.Max(z => z.U) - x.Outline.Min(z => z.U) : x.Outline.Max(z => z.V) - x.Outline.Min(z => z.V);
        double Normal(PlateOperation x) => p.Kind == PartPlane.XY ? x.Outline.Max(z => z.V) - x.Outline.Min(z => z.V) : x.Outline.Max(z => z.U) - x.Outline.Min(z => z.U);
        var layout = new TensionBoltLayout(bolt.Layout.Diameter, gusset.Thickness, onSupport?.Weld.Leg ?? 0, stop.Thickness, Along(stop), onStop.Weld.Leg,
            bottom.Thickness, Normal(bottom), onBar.Weld.Leg, onBar.Weld.Length, bottom.At.X - stop.At.X - stop.Thickness);
        return (brace, support, s, layout, onSupport?.Weld.Length ?? 0);
    }
}
