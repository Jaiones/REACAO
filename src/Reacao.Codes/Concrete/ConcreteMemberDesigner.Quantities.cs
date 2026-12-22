using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>Pilar detalhado para a janela do elemento: seção, armaduras adotadas, As necessária e verificações.</summary>
/// <param name="Lap">Espera das barras para a emenda com o pilar de cima (m); zero no último lance.</param>
public sealed record ConcreteColumnDetail(double Width, double Height, double Cover, AdoptedBars Bars, AdoptedStirrups Stirrups,
    double RequiredArea, MemberCheck Check, IReadOnlyList<DetailingCheck> Checks, double Lap = 0, bool Circle = false)
{
    /// <summary>Flexo-compressão e detalhamento atendem.</summary>
    public bool Ok => Check.Ok && Checks.All(c => c.Ok);
}

/// <summary>Quantitativo de uma barra de concreto: volume, fôrma e lista de ferros; <c>Marks</c> vazia se não detalhou.</summary>
public sealed record ConcreteMemberQuantity(int MemberId, MemberRole Role, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo de uma laje ou fundação: volume, fôrma e as barras gravadas (vazio se não houver).</summary>
public sealed record ConcreteElementQuantity(int Id, double Volume, double Formwork, IReadOnlyList<BarMark> Marks)
{
    public double SteelMass => Marks.Sum(m => m.Mass);
}

/// <summary>Quantitativo do concreto do modelo: barras, lajes e fundações.</summary>
public sealed record ConcreteQuantities(IReadOnlyList<ConcreteMemberQuantity> Members)
{
    /// <summary>Lajes de concreto (placas do tipo laje).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Slabs { get; init; } = [];

    /// <summary>Fundações gravadas (formato 24).</summary>
    public IReadOnlyList<ConcreteElementQuantity> Foundations { get; init; } = [];

    private IEnumerable<(double Volume, double Formwork, IReadOnlyList<BarMark> Marks)> All =>
        Members.Select(m => (m.Volume, m.Formwork, m.Marks)).Concat(Slabs.Concat(Foundations).Select(e => (e.Volume, e.Formwork, e.Marks)));

    public double Volume => All.Sum(e => e.Volume);

    public double Formwork => All.Sum(e => e.Formwork);

    public double SteelMass => All.SelectMany(e => e.Marks).Sum(m => m.Mass);

    /// <summary>Aço por bitola, somado no modelo.</summary>
    public IReadOnlyList<BarSummaryLine> Summary => BarSchedule.Summary(All.SelectMany(e => e.Marks));

    /// <summary>Taxa de aço (kg/m³) das peças com barras.</summary>
    public double Rate => BarSchedule.Rate(All.SelectMany(e => e.Marks), All.Where(e => e.Marks.Count > 0).Sum(e => e.Volume));
}

public sealed partial class ConcreteMemberDesigner
{
    /// <summary>
    /// Detalha um pilar retangular ou circular (Width = Height = D, <c>Circle</c>) de concreto com as barras dadas ou, nas nulas, com as automáticas: 8 barras iguais de
    /// φ ≥ 10 mm que cobrem a As da flexo-compressão e o estribo de <see cref="ColumnDetailing.AutoStirrups"/>. Null se
    /// a barra não é pilar retangular de concreto com verificação de flexo-compressão.
    /// </summary>
    public static ConcreteColumnDetail? DetailColumn(StructuralModel model, int memberId, IDesignForces forces, AdoptedBars? bars = null,
        AdoptedStirrups? stirrups = null)
    {
        var m = model.GetMember(memberId);
        var diameter = CircleOf(m);
        if (model.EffectiveDesign(m).Role != MemberRole.Column || !IsConcrete(m.Material)
            || (diameter is { } dd ? (dd, dd) : WebOf(m)) is not var (b, h))
            return null;
        var circle = diameter is not null;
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
            // Espera para o lance de cima: traspasse comprimido de 9.5.2.3 (barra do pilar, boa aderência).
            var lap = ContinuesAbove(model, m) && Fck(m.Material) is { } fck
                ? Laps.Compression(bars.Diameter, new ConcreteDesignParameters(fck), double.IsFinite(required) ? required : bars.Area, bars.Area)
                : 0;
            return new ConcreteColumnDetail(b, h, cover, bars, stirrups, required, check, circle
                ? ColumnDetailing.CheckCircular(b, cover, required, bars, stirrups, criteria.Aggregate)
                : ColumnDetailing.Check(b, h, cover, required, bars, stirrups, criteria.Aggregate), lap, circle);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // Outro pilar de concreto sai do nó de cima desta barra e sobe.
    private static bool ContinuesAbove(StructuralModel model, Member m)
    {
        var top = m.End.Z >= m.Start.Z ? m.End : m.Start;
        return model.Members.Any(o => o.Id != m.Id && IsConcrete(o.Material) && model.EffectiveDesign(o).Role == MemberRole.Column
            && ((o.Start.Id == top.Id && o.End.Z > top.Z + 1e-6) || (o.End.Id == top.Id && o.Start.Z > top.Z + 1e-6)));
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
            var diameter = CircleOf(m);
            if ((diameter is { } dd ? (dd, dd) : WebOf(m)) is not var (b, h))
                continue;
            var section = diameter is null ? b * h : Math.PI * b * b / 4;
            var role = model.EffectiveDesign(m).Role;
            var saved = model.Reinforcements.FirstOrDefault(r => r.Member == m.Id);
            AdoptedBars? Bars(BarSet? s) => s is null ? null : new AdoptedBars(s.Count, s.Diameter);
            var stirrups = saved?.Stirrups is { } st ? new AdoptedStirrups(st.Diameter, st.Spacing, st.Legs) : null;
            IReadOnlyList<BarMark> marks = [];
            double formwork;
            if (role == MemberRole.Column)
            {
                formwork = (diameter is null ? 2 * (b + h) : Math.PI * b) * m.Length;
                if (DetailColumn(model, m.Id, forces, Bars(saved?.Longitudinal), stirrups) is { } c)
                    marks = ColumnDetailing.Schedule(m.Length, b, h, c.Cover, c.Bars, c.Stirrups, c.Lap, c.Circle);
            }
            else
            {
                formwork = (b + 2 * h) * m.Length;
                if (DetailBeam(model, m.Id, forces, Bars(saved?.Bottom), Bars(saved?.Top), stirrups) is { } d)
                    marks = d.Result.Schedule(d.Stirrups);
            }

            list.Add(new ConcreteMemberQuantity(m.Id, role, section * m.Length, formwork, marks));
        }

        // Lajes: área do contorno menos as aberturas × espessura; fôrma do fundo. Sem barras (a armadura vem das cascas).
        var slabs = model.Plates.Where(p => p.Kind == PlateKind.Slab && IsConcrete(p.Material)).OrderBy(p => p.Id).Select(p =>
        {
            var area = PlaneGeometry.Area(p.Outline) - (p.Openings ?? []).Sum(o => PlaneGeometry.Area(o));
            return new ConcreteElementQuantity(p.Id, area * p.Thickness, area, []);
        }).ToList();

        // Fundações: bloco a × b × h, fôrma das faces laterais e as barras gravadas na direção de a ou de b.
        // shortcut: barras retas de face a face menos cobrimentos, sem ganchos nem estacas; entram com o detalhamento das fundações.
        var foundations = model.Foundations.OrderBy(f => f.Id).Select(f => new ConcreteElementQuantity(f.Id, f.A * f.B * f.H,
            2 * (f.A + f.B) * f.H,
            (f.Bars ?? []).Select((bar, i) => new BarMark($"F{f.Id}.{i + 1}", bar.Diameter, bar.Count,
                (bar.Position.Trim().Equals("b", StringComparison.OrdinalIgnoreCase) ? f.B : f.A) - 2 * f.Cover)).ToList())).ToList();

        return new ConcreteQuantities(list) { Slabs = slabs, Foundations = foundations };
    }
}
