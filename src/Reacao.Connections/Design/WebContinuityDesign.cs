using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Codes.Trail;
using Reacao.Connections.Model;
using Reacao.Core.Model;

namespace Reacao.Connections.Design;

/// <summary>
/// Chapas de continuidade da viga rígida na alma do pilar (<see cref="ClassicTemplates.WebContinuity"/>): a mesma chapa leva
/// a força da mesa desta viga, no eixo fraco do pilar, e a das vigas rígidas que chegam nas mesas dele. Cada verificação por
/// elementos finitos carrega uma viga só, então a parte da espessura que as outras usam fica reservada para elas
/// (F/(b·f_y/γ_a1), NBR 8800, 5.2.2 a), somada do lado seguro às tensões desta.
/// </summary>
internal static class WebContinuityDesign
{
    /// <summary>A espessura que as outras vigas usam e a que esta pede (m); nulo se a ligação não é desse modelo.</summary>
    internal static (double Reserved, double Own, double Thickness)? Need(StructuralModel model, IDesignForces forces, GenericConnection g)
    {
        if (g.Template != nameof(ClassicTemplates.WebContinuity)
            || model.Members.FirstOrDefault(m => m.Id == g.SupportingMember) is not { } column || model.Members.FirstOrDefault(m => m.Id == g.SupportedMember) is not { } beam
            || g.Operations.OfType<StiffenerOperation>().Where(o => o.Enabled && o.Member == column.Id).MinBy(o => o.Thickness) is not { } plate)
        {
            return null;
        }

        double D(Member m, string n) => ConnectionChecks.Dimension(m, n) ?? 0;
        var fd = ConnectionMaterials.Steel(plate.Steel).Fy / 1.10;
        // Força na mesa da viga: o binário do momento e meia normal, na combinação que mais pede.
        double Flange(Member m) => ConnectionForces.At(model, forces, new GenericConnection(0, g.Node, column.Id, m.Id, g.Face, []), ForceFilter.All).Where(e => e.Member == m.Id)
            .Select(e => Math.Max(Math.Abs(e.Forces.My), Math.Abs(e.Forces.Mz)) / (D(m, "d") - D(m, "tf")) + Math.Abs(e.Forces.N) / 2).DefaultIfEmpty(0).Max();
        // Duas vigas opostas nas mesas puxam a mesma chapa de um lado ao outro: vale a maior, não a soma.
        var others = model.Members.Where(m => m.Id != beam.Id && (m.Start.Id == g.Node || m.End.Id == g.Node) && m.Id != column.Id
                && m.Design?.Role is not (MemberRole.Brace or MemberRole.Purlin or MemberRole.Tie) && ConnectionChecks.Dimension(m, "d") is not null
                && Math.Abs(ClassicTemplates.Skew(m, column)) <= Math.Sin(25 * Math.PI / 180)
                && ConnectionGenerator.FaceAt(column, m, g.Node) == SupportFace.ColumnFlange && ConnectionGenerator.Rigid(m, g.Node, false))
            .Select(Flange).DefaultIfEmpty(0).Max();
        var across = D(column, "bf") - D(column, "tw") - 2 * plate.Chamfer;
        return (others / (across * fd), Flange(beam) / (D(beam, "bf") * fd), plate.Thickness);
    }

    /// <summary>A ligação com a espessura das chapas de continuidade já sem a parte das outras vigas, para a malha.</summary>
    internal static GenericConnection Reserve(GenericConnection g, double reserved) =>
        new(g.Id, g.Node, g.SupportingMember, g.SupportedMember, g.Face,
            [.. g.Operations.Select(o => o is StiffenerOperation s && s.Member == g.SupportingMember ? s with { Thickness = Math.Max(s.Thickness - reserved, 0.001) } : o)], g.OtherMembers)
        { MemberModels = g.MemberModels, Template = g.Template };

    internal static CalcStep Step((double Reserved, double Own, double Thickness) need)
    {
        var u = (need.Reserved + need.Own) / need.Thickness;
        return new CalcStep
        {
            Id = "ligacao.continuidade",
            Title = "Chapas de continuidade: escoamento com as vigas dos dois eixos do pilar",
            Formula = "t ≥ F/(b·f_y/γ_a1) desta viga + F/(b·f_y/γ_a1) da maior viga rígida nas mesas do pilar",
            Comment = ((FormattableString)$"Esta viga pede {need.Own * 1000:0.0} mm e as das mesas do pilar, {need.Reserved * 1000:0.0} mm, de {need.Thickness * 1000:0.0} mm. Nos elementos finitos, a chapa entra sem a parte das outras vigas.").ToString(System.Globalization.CultureInfo.GetCultureInfo("pt-BR")),
            Value = need.Reserved + need.Own,
            Unit = "m",
            Norm = Nbr8800.Ref("5.2.2"),
            Verdict = new TrailVerdict(u <= 1, u),
        };
    }
}
