using Reacao.Codes.Concrete.Beams;
using Reacao.Codes.Concrete.Detailing;
using Reacao.Codes.Design;
using Reacao.Codes.Trail;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete.Foundations;

public static partial class FoundationDesigner
{
    /// <summary>
    /// Malha de base ou de topo da sapata: a menor área que cobre a necessária com as barras entre 10 cm (prática, para concretar) e
    /// 20 cm (NBR 6118:2023, 20.1, como nas lajes). Nula quando nenhuma bitola serve.
    /// </summary>
    public static ChosenBars? MeshBars(double area, double free, IReadOnlyList<double>? diameters = null) => (diameters ?? BarChoice.Standard)
        .Select(phi => new ChosenBars(Math.Max((int)Math.Ceiling(area / Area(phi) - 1e-9), (int)Math.Ceiling(free / 0.20 - 1e-9) + 1), phi, 1))
        .Where(c => free / (c.Count - 1) >= 0.10 - 1e-9)
        .OrderBy(c => c.Area).FirstOrDefault();

    /// <summary>
    /// Barras de cima e estribos da sapata associada (<see cref="CombinedPositions"/>) para os esforços de VIGA_ASSOCIADA em
    /// <paramref name="check"/>, com a altura útil das próprias barras. Vazia quando não cabem: a sapata pede mais altura ou largura.
    /// </summary>
    public static IReadOnlyList<FoundationBars> CombinedBars(Foundation f, MemberCheckResult check, double aggregate = 0.019, IReadOnlyList<double>? diameters = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(check);
        if (check.Checks.FirstOrDefault(c => c.Id == "VIGA_ASSOCIADA") is not { } beam || !double.IsFinite(beam.Utilization))
            return [];
        double Of(string name) => beam.Trail.Symbols.First(x => x.Name == name).Value;
        var (width, md, vd, concrete) = (Of("bw"), -Of("Md−"), Of("VSd"), new ConcreteDesignParameters(f.Fck / 1000));
        List<FoundationBars> mesh = [.. (f.Bars ?? []).Where(b => !CombinedPositions.IsCombined(b))], list = [];
        try
        {
            // A bitola escolhida muda a altura útil, e ela, a área: duas ou três voltas bastam.
            for (var i = 0; i < 4; i++)
            {
                var d = CombinedDepth(f with { Bars = [.. mesh, .. list] }, width, aggregate);
                var shear = BeamShear.ModelI(width, d, vd, concrete);
                var hoops = Of("Asw/s") > 0 || width < 5 * d ? Hoops(width, f.Cover, d, shear.AswPerS, vd, shear.VRd2, 16) : null;
                var free = width - 2 * (f.Cover + (hoops?.Diameter ?? 0));
                if (MeshBars(RectangularBeamFlexure.Design(width, f.H, d, f.Cover + 0.01, md, concrete).As, free, diameters) is not { } top || (hoops is null && Of("Asw/s") > 0))
                    return [];
                List<FoundationBars> next = [new(CombinedPositions.Top, top.Diameter, top.Count, Math.Floor(free / (top.Count - 1) * 1000) / 1000)];
                if (hoops is not null)
                    next.Add(new(CombinedPositions.Stirrups, hoops.Diameter, hoops.Legs, hoops.Spacing));
                if (next.SequenceEqual(list))
                    break;
                list = next;
            }

            return list;
        }
        catch (ArgumentException)
        {
            return [];
        }
    }

    // Altura útil da associada: o estribo por fora, a malha de baixo com "b" por cima de "a" (vale a camada de dentro) e as barras de
    // cima; sem barras gravadas, estribo φ 8, malha φ 10 e topo φ 20.
    private static double CombinedDepth(Foundation f, double width, double aggregate)
    {
        FoundationBars? Of(string position) => f.Bars?.FirstOrDefault(b => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase));
        var stirrup = Of(CombinedPositions.Stirrups)?.Diameter ?? 0.008;
        var bottom = f.Cover + stirrup + (Of("a")?.Diameter ?? 0.010) + (Of("b")?.Diameter ?? 0.010) / 2;
        var top = Of(CombinedPositions.Top) is { } t ? BeamDetailing.FaceEdge(new(t.Count, t.Diameter), width, f.Cover, stirrup, aggregate) : f.Cover + stirrup + 0.010;
        return Math.Max(f.H - Math.Max(bottom, top), 0.01);
    }

    /// <summary>Barras de cima e estribos gravados contra VIGA_ASSOCIADA; sem todos eles, a nota com o que falta.</summary>
    private static (MemberCheck? Check, CriteriaIssue? Note) CombinedAdopted(Foundation f, MemberCheck beam)
    {
        double Of(string name) => beam.Trail.Symbols.First(s => s.Name == name).Value;
        var (top, asw) = (Of("As,sup"), Of("Asw/s"));
        if (!double.IsFinite(top))
            return default;
        FoundationBars? Bar(string position) => f.Bars?.FirstOrDefault(b => b.Position.Trim().Equals(position, StringComparison.OrdinalIgnoreCase));
        var (bars, hoops) = (Bar(CombinedPositions.Top), Bar(CombinedPositions.Stirrups));
        if (bars is null || (asw > 0 && hoops?.Spacing is null))
            return (null, new(CriteriaIssueKind.Note, "ASSOCIADA_BARRAS", string.Create(System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
                $"Sapata associada sem todas as barras: a de cima pede As = {top:0.0} cm² na largura toda{(asw > 0 ? $" e os estribos, Asw/s = {asw:0.0} cm²/m" : "")}; sugira ou digite as posições \"{CombinedPositions.Top}\"{(asw > 0 ? $" e \"{CombinedPositions.Stirrups}\"" : "")} no Detalhamento e grave."), Norm with { Item = "17.2.2 e 17.4.2" }));
        var (uTop, uHoops, gaps) = (top / 1e4 / (bars.Count * Area(bars.Diameter)), 0.0, 0.0);
        if (asw > 0)
        {
            var (st, d, v, v2) = (new AdoptedStirrups(hoops!.Diameter, hoops.Spacing!.Value, hoops.Count), Of("d"), Of("VSd"), Of("VRd2"));
            uHoops = asw / 1e4 / (st.Legs * Area(st.Diameter) / st.Spacing);
            gaps = Math.Max(st.Spacing / MaxLeverSpacing(d, v, v2), st.Legs < 2 ? double.PositiveInfinity : BeamDetailing.LegSpacing(Of("bw"), f.Cover, st) / BeamDetailing.MaxLegSpacing(d, v, v2));
        }

        var u = Math.Max(Math.Max(uTop, uHoops), gaps);
        return (new("ASSOCIADA_ARMADURA", "Sapata associada: barras de cima e estribos gravados", Norm with { Item = "17.2.2, 17.4.2.2 e 18.3.3.2" }, beam.Combination, 0, u,
            Step("ASSOCIADA_ARMADURA", "Barras gravadas contra as pedidas e espaçamentos dos estribos", "pedido ≤ gravado", u,
                Sym("superior", uTop, "", "As pedida sobre a gravada, em cima"), Sym("estribo", uHoops, "", "Asw/s pedida sobre a gravada"),
                Sym("espaçamento", gaps, "", "maior espaçamento ou distância entre ramos sobre o máximo (18.3.3.2)"))), null);
    }

    // Espaçamento múltiplo de 1 cm, de 7 cm (18.3.2.2 com folga para o vibrador) ao máximo de 18.3.3.2, com os ramos na distância dela.
    private static AdoptedStirrups? Hoops(double width, double cover, double d, double asw, double v, double vRd2, int maxLegs)
    {
        var (sMax, legMax) = (MaxLeverSpacing(d, v, vRd2), BeamDetailing.MaxLegSpacing(d, v, vRd2));
        return (from phi in new[] { 0.0063, 0.008, 0.010, 0.0125 }
                from half in Enumerable.Range(1, maxLegs / 2)
                let legs = 2 * half
                let gap = Math.Floor(Math.Min(sMax, legs * Area(phi) / asw) * 100 + 1e-6) / 100
                where gap >= 0.07 - 1e-9 && BeamDetailing.LegSpacing(width, cover, new(phi, gap, legs)) <= legMax + 1e-9
                orderby gap < 0.10 - 1e-9, legs, legs * Area(phi) / gap
                select new AdoptedStirrups(phi, gap, legs)).FirstOrDefault();
    }
}
