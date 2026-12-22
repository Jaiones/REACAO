using Reacao.Connections.Design;
using Reacao.Core.Model;

namespace Reacao.Connections.Model;

/// <summary>
/// Preparo da lista de operações da ligação genérica para o 3D e as contas (formato 25): tira as operações desligadas
/// e o que depende delas, e encosta as chapas na face pedida ("encostada a", como no fluxo de referência).
/// </summary>
public static class ConnectionOperations
{
    /// <summary>
    /// Ponta da barra na ligação, ao longo dela a partir do nó (m), no eixo: o corte recua, o prolongamento (formato 28)
    /// passa do nó e fica negativo. Recortes e enrijecedores medem a partir daqui.
    /// </summary>
    public static double Start(StructuralModel model, GenericConnection g, int member) => Ends(model, g, member)(0, 0);

    /// <summary>
    /// Ponta de cada fibra (u na largura, v na altura, como no trecho da barra) ao longo da barra a partir do nó (m). O
    /// corte reto vale para a seção inteira; o corte pela face de uma chapa (formato 29) segue o plano dela, com a folga
    /// medida na normal: a viga inclinada termina rente à chapa na mesa do pilar.
    /// </summary>
    internal static Func<double, double, double> Ends(StructuralModel model, GenericConnection g, int member)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(g);
        var extend = g.Operations.OfType<ExtendOperation>().Where(o => o.Member == member).Select(o => o.Distance).DefaultIfEmpty(0).Max();
        var straight = g.Operations.OfType<CutOperation>().Where(o => o.Member == member && o.Part is null).Select(o => o.Distance).DefaultIfEmpty(0).Max();
        // shortcut: corte por barra (Part < 0) fica como reto, pela folga; seguir a face da mesa da outra barra quando um modelo pronto pedir.
        // Plano de referência (formato 32) corta como uma chapa sem espessura.
        var byPlate = g.Operations.OfType<CutOperation>().Where(o => o.Member == member && o.Part > 0)
            .Select(o => (Cut: o, Plate: g.Operations.OfType<PlateOperation>().FirstOrDefault(p => p.Id == o.Part)
                ?? g.Operations.OfType<ReferencePlaneOperation>().Where(p => p.Id == o.Part).Select(p => new PlateOperation(p.Id, [(0, 0), (1, 0), (0, 1)], 0, "", p.At)).FirstOrDefault()))
            .FirstOrDefault(x => x.Plate is not null);
        straight = Math.Max(straight, g.Operations.OfType<CutOperation>().Where(o => o.Member == member && o.Part < 0).Select(o => o.Distance).DefaultIfEmpty(0).Max());
        if (byPlate.Plate is null)
        {
            return (_, _) => straight - extend;
        }

        var m = model.Members.First(x => x.Id == member);
        var lying = m.Section.AxisOnLocalY == SectionAxis.Y ? Math.PI / 2 : 0;
        var axis = ConnectionGeometry.Frame(model, g.Node, new PartPlacement(member, 0, 0, 0, PartPlane.YZ, lying));
        var plate = ConnectionGeometry.Frame(model, g.Node, byPlate.Plate.At);
        // A face da chapa voltada para a barra, com a normal apontando para ela.
        var n = plate.N;
        var face = plate.Origin;
        if (Vector3.Dot(axis.N, n) < 0)
        {
            n = n * -1;
        }
        else
        {
            face += plate.N * byPlate.Plate.Thickness;
        }

        var cos = Vector3.Dot(axis.N, n);
        if (cos < 1e-6)
        {
            throw new ArgumentException($"Ligação {g.Id}: a chapa {byPlate.Plate.Id} do corte {byPlate.Cut.Id} é paralela à barra {member}.");
        }

        return (u, v) => Math.Max(straight, (Vector3.Dot(face - axis.Origin - axis.U * u - axis.V * v, n) + byPlate.Cut.Distance) / cos) - extend;
    }

    /// <summary>
    /// Só as operações ligadas. Sai também, em ordem, o que depende de uma peça desligada: parafusos, chumbadores,
    /// soldas, furos e contatos que passam por ela.
    /// </summary>
    public static GenericConnection Active(GenericConnection g)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (g.Operations.All(o => o.Enabled))
        {
            return g;
        }

        var off = g.Operations.Where(o => !o.Enabled).Select(o => o.Id).ToHashSet();
        foreach (var o in g.Operations)
        {
            if (o switch
            {
                BoltOperation b => b.Parts.Any(off.Contains),
                AnchorOperation a => a.Parts.Any(off.Contains),
                WeldOperation w => off.Contains(w.Part) || (!w.TargetIsMember && off.Contains(w.Target)),
                HoleOperation h => off.Contains(h.Part),
                ContactOperation x => off.Contains(x.PartA) || off.Contains(x.PartB),
                _ => false,
            })
            {
                off.Add(o.Id);
            }
        }

        return With(g, g.Operations.Where(o => !off.Contains(o.Id)).ToList());
    }

    /// <summary>
    /// As operações ligadas (<see cref="Active"/>) com cada chapa "encostada a" uma face de barra já na posição
    /// (<see cref="Resolve"/>). É o que o 3D, a malha e as verificações usam.
    /// </summary>
    public static GenericConnection Prepared(StructuralModel model, GenericConnection g)
    {
        ArgumentNullException.ThrowIfNull(model);
        var active = Active(g);
        if (!active.Operations.OfType<PlateOperation>().Any(p => p.At.Against == PartContact.Member && p.At.Face is not null))
        {
            return active;
        }

        return With(active, active.Operations.Select(o => o is PlateOperation p ? p with { At = Resolve(model, active, p) } : o).ToList());
    }

    /// <summary>
    /// Posição da chapa encostada numa face da barra de referência: a coordenada normal à face sai do perfil (alma em
    /// ±t_w/2; mesa de cima em d/2 por fora e d/2 − t_f por dentro; mesa de baixo em −d/2 + t_f por dentro e −d/2 por
    /// fora; topo no corte da barra), e a espessura fica do lado pedido. As outras coordenadas ficam como estão. Chapa
    /// solta, encostada noutra peça, de plano que não é paralelo à face ou barra sem perfil I de catálogo: como está.
    /// </summary>
    public static PartPlacement Resolve(StructuralModel model, GenericConnection g, PlateOperation p)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(g);
        ArgumentNullException.ThrowIfNull(p);
        var at = p.At;
        // shortcut: encostada noutra peça e perfil deitado (alma no y local) ficam como estão; tratar quando a tela pedir.
        if (at.Against != PartContact.Member || at.Face is not { } face || model.Members.FirstOrDefault(m => m.Id == at.Member) is not { } member
            || member.Section.AxisOnLocalY == SectionAxis.Y)
        {
            return at;
        }

        double? D(string n) => ConnectionChecks.Dimension(member, n);
        if (D("d") is not { } d || D("tw") is not { } tw || D("tf") is not { } tf)
        {
            return at;
        }

        var s = at.Side == PartSide.Front ? 1.0 : -1.0;
        // Plano que encosta na face e sentido da normal da chapa no eixo normal à face (Frame: XY → +z, XZ → −y, YZ → +x).
        var (plane, normal, position) = face switch
        {
            PartFace.Web => (PartPlane.XZ, -1.0, s * tw / 2),
            PartFace.TopFlange => (PartPlane.XY, 1.0, s > 0 ? d / 2 : d / 2 - tf),
            PartFace.BottomFlange => (PartPlane.XY, 1.0, s > 0 ? -d / 2 + tf : -d / 2),
            _ => (PartPlane.YZ, 1.0, Start(model, g, member.Id)),
        };
        if (at.Plane != plane)
        {
            return at;
        }

        // A espessura cresce no sentido da normal: do lado oposto, a origem recua uma espessura.
        var origin = s == normal ? position : position + s * p.Thickness;
        return plane switch
        {
            PartPlane.XZ => at with { Y = origin },
            PartPlane.XY => at with { Z = origin },
            _ => at with { X = origin },
        };
    }

    private static GenericConnection With(GenericConnection g, IReadOnlyList<ConnectionOperation> operations) =>
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, operations, g.OtherMembers) { MemberModels = g.MemberModels, Template = g.Template };
}
