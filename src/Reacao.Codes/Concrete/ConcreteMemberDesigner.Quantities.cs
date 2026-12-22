using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Pilar detalhado para a janela do elemento: seção, armaduras adotadas, As necessária e verificações.</summary>
public sealed record ConcreteColumnDetail(double Width, double Height, double Cover, AdoptedBars Bars, AdoptedStirrups Stirrups,
    double RequiredArea, MemberCheck Check, IReadOnlyList<DetailingCheck> Checks)
{
    /// <summary>Flexo-compressão e detalhamento atendem.</summary>
    public bool Ok => Check.Ok && Checks.All(c => c.Ok);
}

/// <summary>Quantitativo de uma barra de concreto: volume, fôrma e lista de ferros; <c>Marks</c> vazia se não detalhou.</summary>
public sealed record ConcreteMemberQuantity(int MemberId, MemberRole Role, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo das barras de concreto do modelo.</summary>
public sealed record ConcreteQuantities(IReadOnlyList<ConcreteMemberQuantity> Members)
{
    public double Volume => Members.Sum(m => m.Volume);

    public double Formwork => Members.Sum(m => m.Formwork);

    public double SteelMass => Members.Sum(m => m.SteelMass);

    /// <summary>Aço por bitola, somado no modelo.</summary>
    public IReadOnlyList<BarSummaryLine> Summary => BarSchedule.Summary(Members.SelectMany(m => m.Marks));

    /// <summary>Taxa de aço (kg/m³) das barras detalhadas.</summary>
    public double Rate => BarSchedule.Rate(Members.SelectMany(m => m.Marks), Members.Where(m => m.Marks.Count > 0).Sum(m => m.Volume));
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Detalha um pilar retangular de concreto com as barras dadas ou, nas nulas, com as automáticas: 8 barras iguais de
    /// φ ≥ 10 mm que cobrem a As da flexo-compressão e o estribo de <see cref="ColumnDetailing.AutoStirrups"/>. Null se
    /// a barra não é pilar retangular de concreto com verificação de flexo-compressão.
    /// </summary>
    public static ConcreteColumnDetail? DetailColumn(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bars = null,
        AdoptedStirrups? stirrups = null)
    {
        var m = model.GetMember(memberId);
        if (model.EffectiveDesign(m).Role != MemberRole.Column || !IsConcrete(m.Material) || WebOf(m) is not var (b, h))
            return null;
        var result = new ConcreteMemberDesigner().Check(model, forces, [memberId]).FirstOrDefault();
        if (result?.Checks.FirstOrDefault(c => c.Id == "FLEXO_COMPRESSAO") is not { } check)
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

        var required = check.Trail.Symbols.FirstOrDefault(s => s.Name == "As")?.Value / 1e4 ?? double.NaN;
        if (bars is null)
        {
            if (!double.IsFinite(required))
                return null;
            var phi = criteria.BarDiameters.Where(d => d >= 0.010).FirstOrDefault(d => 8 * Math.PI * d * d / 4 >= required - 1e-12);
            if (phi <= 0)
                return null;
            bars = new AdoptedBars(8, phi);
        }

        stirrups ??= ColumnDetailing.AutoStirrups(b, h, bars.Diameter, criteria.StirrupDiameter);
        var cover = criteria.NominalCover(ConcreteKind.Reinforced, CoverElement.BeamOrColumn);
        try
        {
            return new ConcreteColumnDetail(b, h, cover, bars, stirrups, required, check,
                ColumnDetailing.Check(b, h, cover, required, bars, stirrups, criteria.Aggregate));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Quantitativo das vigas e pilares de concreto com as armaduras gravadas (formato 26) ou automáticas: volume e
    /// fôrma da alma (fundo e lados na viga, contorno no pilar, sem descontar encontros) e a lista de ferros do
    /// detalhamento. Barra que não se detalha entra só com volume e fôrma.
    /// </summary>
    public static ConcreteQuantities Quantities(StructuralModel model, IDesignForces forces, CancellationToken cancellationToken = default)
    {
        var list = new List<ConcreteMemberQuantity>();
        foreach (var m in model.Members.Where(m => IsConcrete(m.Material)).OrderBy(m => m.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (WebOf(m) is not var (b, h))
                continue;
            var role = model.EffectiveDesign(m).Role;
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
            AdoptedBars? Bars(BarSet? s) => s is null ? null : new AdoptedBars(s.Count, s.Diameter);
            var stirrups = saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null;
            IReadOnlyList<BarMark> marks = [];
            double formwork;
            if (role == MemberRole.Column)
            {
                formwork = 2 * (b + h) * m.Length;
                if (DetailColumn(model, m.Id, forces, Bars(saved?.Longitudinal), stirrups) is { } c)
                    marks = ColumnDetailing.Schedule(m.Length, b, h, c.Cover, c.Bars, c.Stirrups);
            }
            else
            {
                formwork = (b + 2 * h) * m.Length;
                if (DetailBeam(model, m.Id, forces, Bars(saved?.Bottom), Bars(saved?.Top), stirrups) is { } d)
                    marks = d.Result.Schedule(d.Stirrups);
            }

            list.Add(new ConcreteMemberQuantity(m.Id, role, b * h * m.Length, formwork, marks));
        }

        return new ConcreteQuantities(list);
    }
}
