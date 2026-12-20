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
    /// Ponta da barra na ligação, ao longo dela a partir do nó (m): o corte recua, o prolongamento (formato 28) passa
    /// do nó e fica negativo. Recortes e enrijecedores medem a partir daqui.
    /// </summary>
    public static double Start(GenericConnection g, int member)
    {
        ArgumentNullException.ThrowIfNull(g);
        return g.Operations.OfType<CutOperation>().Where(o => o.Member == member).Select(o => o.Distance).DefaultIfEmpty(0).Max()
            - g.Operations.OfType<ExtendOperation>().Where(o => o.Member == member).Select(o => o.Distance).DefaultIfEmpty(0).Max();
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
            _ => (PartPlane.YZ, 1.0, Start(g, member.Id)),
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
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face, operations) { MemberModels = g.MemberModels };
}
