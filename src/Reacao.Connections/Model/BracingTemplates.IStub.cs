using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Toco do perfil da diagonal I soldado no apoio e emendado nela com talas nas mesas e na alma (<see cref="BracingTemplates.IStub"/>).
/// </summary>
/// <param name="Stub">Comprimento do toco, da face do apoio até a junta.</param>
/// <param name="WeldLeg">Perna do filete do toco no apoio, em todo o contorno do perfil.</param>
public sealed record IStubLayout(double Stub, double WeldLeg, ConnectionPlate FlangePlate, BoltGroup FlangeBolts, ConnectionPlate WebPlate, BoltGroup WebBolts);

public static partial class BracingTemplates
{
    private const string StubName = "Toco do perfil", FlangeSplice = "Tala da mesa", WebSplice = "Tala da alma";

    /// <summary>
    /// Medidas usuais (editáveis): as talas e os parafusos da emenda padrão (<see cref="ConnectionDefaults.Splice"/>), filete de
    /// 6 mm e toco que passa a tala mais longa em 30 mm.
    /// </summary>
    public static IStubLayout IStubDefault(StructuralModel model, int brace)
    {
        ArgumentNullException.ThrowIfNull(model);
        var splice = ConnectionDefaults.Splice(model, 1, 1, brace, brace + 1);
        var (fp, wp) = (splice.FlangePlate with { Width = Math.Round(splice.FlangePlate.Width, 6) }, splice.WebPlate with { Width = Math.Round(splice.WebPlate.Width, 6) });
        return new IStubLayout(Math.Round(Math.Max(fp.Width, wp.Width) / 2 + 0.030, 6), 0.006, fp, splice.FlangeBolts, wp, splice.WebBolts);
    }

    /// <summary>
    /// Diagonal I com "cartela inteira" ("I bracing splice full gusset simple" do Revit): um toco do mesmo perfil, soldado em
    /// todo o contorno na face de <paramref name="support"/>, e a emenda com talas por fora das mesas e dos dois lados da alma
    /// entre o toco e a diagonal, como a emenda de viga. A alma fica no plano x–z da diagonal.
    /// </summary>
    public static GenericConnection IStub(StructuralModel model, int id, int node, int brace, int support, IStubLayout k)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(k);
        var (b, _, p) = Resolve(model, node, brace, support);
        double? D(string n) => ConnectionChecks.Dimension(b, n);
        if (D("d") is not { } d || D("bf") is not { } bf || D("tf") is not { } tf || D("tw") is not { } tw || b.Section.Profile is not { } profile)
        {
            throw new ArgumentException($"A barra {brace} não é perfil I de catálogo.");
        }

        // O toco começa onde o canto mais afastado do perfil chega à face (corte reto) e termina meia folga antes da junta.
        var half = p.Kind == PartPlane.XZ ? d / 2 : bf / 2;
        double At(double v) => (p.Face - v * p.Nv) / p.Nu;
        var x0 = Math.Max(At(-half), At(half));
        var joint = x0 + k.Stub;
        var h = d / 2;
        var ops = new List<ConnectionOperation>
        {
            new ProfileOperation(1, profile.Designation, BracingDesign.Steel, k.Stub - Gap / 2, new PartPlacement(brace, x0, 0, 0, PartPlane.XZ)) { Name = StubName },
            new WeldOperation(2, 1, support, true, new FilletWeld(k.WeldLeg, 4 * bf + 2 * (d - 2 * tf) - 2 * tw, BracingDesign.Fw)) { Name = "Solda do toco no apoio" },
            new CutOperation(3, brace, joint + Gap / 2) { Name = "Corte da diagonal" },
        };

        int Next() => ops.Count + 1;
        void Bolted(PlateOperation plate, BoltGroup g, Func<double, PartPlacement> at, string name, params int[] through)
        {
            ops.Add(plate);
            var x = g.EndDistance + (g.Columns - 1) * g.Gauge / 2;
            ops.Add(new BoltOperation(Next(), g, at(joint + x), through.Append(-brace).ToArray()) { Name = name });
            ops.Add(new BoltOperation(Next(), g, at(joint - x), through.Append(1).ToArray()) { Name = name });
        }

        var (fp, wp) = (k.FlangePlate, k.WebPlate);
        foreach (var z in new[] { h, -h - fp.Thickness })
        {
            var plate = PlateOperation.Rectangle(Next(), fp.Width, fp.Height, fp.Thickness, fp.Steel, new PartPlacement(brace, joint, 0, z, PartPlane.XY)) with { Name = FlangeSplice };
            Bolted(plate, k.FlangeBolts, x => new PartPlacement(brace, x, 0, z, PartPlane.XY), "Parafusos da mesa", plate.Id);
        }

        var minus = PlateOperation.Rectangle(Next(), wp.Width, wp.Height, wp.Thickness, wp.Steel, new PartPlacement(brace, joint, -tw / 2, 0, PartPlane.XZ)) with { Name = WebSplice };
        ops.Add(minus);
        var plus = PlateOperation.Rectangle(Next(), wp.Width, wp.Height, wp.Thickness, wp.Steel, new PartPlacement(brace, joint, tw / 2 + wp.Thickness, 0, PartPlane.XZ)) with { Name = WebSplice };
        Bolted(plus, k.WebBolts, x => new PartPlacement(brace, x, 0, 0, PartPlane.XZ), "Parafusos da alma", minus.Id, plus.Id);
        // No topo do pilar o toco passa da ponta: o pilar sobe até cobri-lo, senão metade da solda fica no ar.
        return ConnectionTemplates.CoverColumnTop(model, new GenericConnection(id, node, support, brace, SupportFace.ColumnFlange, ops)
        {
            MemberModels = [new ConnectionMemberModel(brace, ForceComponents.N)],
            Template = nameof(IStub),
        });
    }

    /// <summary>O toco emendado de <see cref="IStub"/>, com as medidas lidas; nulo se não for um.</summary>
    public static (Member Brace, Member Support, IStubLayout Layout)? ReadIStub(StructuralModel model, GenericConnection c)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(c);
        var ops = c.Operations.Where(o => o.Enabled).ToList();
        if (ops.OfType<ProfileOperation>().FirstOrDefault(x => x.Name == StubName) is not { } stub
            || ops.OfType<WeldOperation>().FirstOrDefault(w => w.Part == stub.Id && w.TargetIsMember && w.Target == c.SupportingMember) is not { } weld
            || ops.OfType<PlateOperation>().FirstOrDefault(x => x.Name == FlangeSplice) is not { } fp
            || ops.OfType<PlateOperation>().FirstOrDefault(x => x.Name == WebSplice) is not { } wp
            || ops.OfType<BoltOperation>().FirstOrDefault(x => x.Name == "Parafusos da mesa") is not { } fb
            || ops.OfType<BoltOperation>().FirstOrDefault(x => x.Name == "Parafusos da alma") is not { } wb
            || model.Members.FirstOrDefault(m => m.Id == c.SupportedMember) is not { } brace || model.Members.FirstOrDefault(m => m.Id == c.SupportingMember) is not { } support)
        {
            return null;
        }

        static ConnectionPlate Plate(PlateOperation x) => new(x.Thickness, Math.Round(x.Outline.Max(z => z.U) - x.Outline.Min(z => z.U), 6),
            Math.Round(x.Outline.Max(z => z.V) - x.Outline.Min(z => z.V), 6), x.Steel);
        return (brace, support, new IStubLayout(Math.Round(stub.Length + Gap / 2, 6), weld.Weld.Leg, Plate(fp), fb.Layout, Plate(wp), wb.Layout));
    }
}
