using Reacao.Catalogs.Profiles;
using Reacao.Catalogs.Sections;
using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Viga detalhada para a janela do elemento: seção, cobrimento, envoltória, armaduras adotadas e o resultado.</summary>
public sealed record ConcreteBeamDetail(double Width, double Height, double Cover, IReadOnlyList<BeamEnvelopePoint> Envelope,
    AdoptedBars Bottom, AdoptedBars? Top, AdoptedStirrups Stirrups, BeamDetailingResult Result);

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Detalha uma viga de concreto com as armaduras dadas, ou, nas que vierem nulas, com as escolhidas a partir da
    /// envoltória das combinações últimas: longitudinais pela <see cref="BarChoice"/> nas bitolas do critério e estribo
    /// do critério com o maior espaçamento, em cm inteiros, que cobre Asw/s e smáx. Null se a barra não é viga de
    /// concreto com seção retangular, T ou L, ou não tem esforços.
    /// </summary>
    public static ConcreteBeamDetail? DetailBeam(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bottom = null,
        AdoptedBars? top = null, AdoptedStirrups? stirrups = null)
    {
        var m = model.GetMember(memberId);
        if (model.EffectiveDesign(m).Role == MemberRole.Column || !IsConcrete(m.Material) || Fck(m.Material) is not { } fck || fck is < 20 or > 90)
            return null;
        if (WebOf(m) is not var (b, h))
            return null;
        ConcreteCriteria criteria;
        try
        {
            criteria = ConcreteCriteria.For(model, m);
        }
        catch (FormatException)
        {
            return null;
        }

        var ultimate = forces.Combinations.Where(c => c.Ultimate).Select(c => forces.Stations(m.Id, c.Name)).Where(s => s.Count > 0).ToList();
        if (ultimate.Count == 0)
            return null;
        var envelope = BeamDetailing.Envelope(ultimate);
        if (envelope.Count < 2)
            return null;
        var concrete = new ConcreteDesignParameters(fck);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        var phiT = stirrups?.Diameter ?? criteria.StirrupDiameter;
        var d = h - cover - phiT - 0.01;

        // Escolha com d de uma barra de 20 mm e, se a bitola achada der d menor, de novo com o d dela.
        AdoptedBars Choose(double moment)
        {
            AdoptedBars For(double dd)
            {
                var steel = RectangularBeamFlexure.Design(b, h, dd, cover + phiT + 0.01, moment, concrete).As;
                var c = BarChoice.ForArea(steel, b, cover, phiT, criteria.Aggregate, criteria.BarDiameters);
                return new AdoptedBars(Math.Max(2, c.Count), c.Diameter);
            }

            var first = For(d);
            var again = For(h - cover - phiT - first.Diameter / 2);
            return again.Area >= first.Area ? again : first;
        }

        try
        {
            bottom ??= Choose(envelope.Max(p => p.MPositive));
            var negative = -envelope.Min(p => p.MNegative);
            top ??= negative > 1e-6 ? Choose(negative) : null;
            if (stirrups is null)
            {
                var vMax = envelope.Max(p => Math.Abs(p.V));
                var shear = BeamShear.ModelI(b, d, vMax, concrete);
                var sMax = vMax <= 0.67 * shear.VRd2 ? Math.Min(0.6 * d, 0.300) : Math.Min(0.3 * d, 0.200);
                var s = Math.Min(sMax, 2 * Math.PI * phiT * phiT / 4 / shear.AswPerS);
                stirrups = new AdoptedStirrups(phiT, Math.Max(Math.Floor(s * 100 + 1e-9) / 100, 0.05));
            }

            return new ConcreteBeamDetail(b, h, cover, envelope, bottom, top, stirrups,
                BeamDetailing.Detail(m.Length, b, h, cover, envelope, bottom, top, stirrups, concrete));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Seção circular: caixa quadrada com área πD²/4 (1 %); devolve D.
    private static double? CircleOf(Member m) =>
        m.Section.Bounds is { } r && r.YMax - r.YMin is var d && d > 0 && Math.Abs(r.ZMax - r.ZMin - d) <= 1e-3 * d
            && Math.Abs(m.Section.Area - Math.PI * d * d / 4) <= 0.01 * m.Section.Area ? d : null;

    // Alma da viga: o retângulo da seção ou bw × h da designação T ou L do catálogo.
    private static (double B, double H)? WebOf(Member m)
    {
        if (m.Section.Bounds is { } r && Math.Abs(m.Section.Area - (r.YMax - r.YMin) * (r.ZMax - r.ZMin)) <= 0.01 * m.Section.Area)
            return (r.YMax - r.YMin, r.ZMax - r.ZMin);
        if (ConcreteSections.TryParse(m.Section.Name, out var p) && p!.Shape is ProfileShape.ConcreteTee or ProfileShape.ConcreteL)
            return (p.Dimensions["bw"] / 1000, p.Dimensions["h"] / 1000);
        return null;
    }
}
