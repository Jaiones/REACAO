namespace Reacao.Codes.Concrete.Detailing;

/// <summary>
/// Detalhamento do pilar retangular com as barras adotadas: distribuição no contorno (uma barra em cada canto e as
/// demais nos lados, mais nos lados maiores) e as verificações de 17.3.5.3, 18.4.2 e 18.4.3.
/// </summary>
public static class ColumnDetailing
{
    /// <summary>
    /// Barras por face, cantos incluídos: <c>PerWidth</c> em cada face de largura b e <c>PerHeight</c> em cada face de
    /// altura h. Quantidade par e ≥ 4 (uma em cada vértice, 18.4.2.2).
    /// </summary>
    public static (int PerWidth, int PerHeight) Layout(double b, double h, int count)
    {
        if (count < 4 || count % 2 != 0)
            throw new ArgumentException("Pilar retangular pede quantidade par de barras, 4 ou mais (uma em cada canto).", nameof(count));
        var extra = (count - 4) / 2;
        var onWidth = (int)Math.Round(extra * b / (b + h), MidpointRounding.AwayFromZero);
        return (2 + onWidth, 2 + extra - onWidth);
    }

    /// <summary>Centros das barras (y ao longo de b, z ao longo de h), a partir do canto da seção.</summary>
    public static IReadOnlyList<(double Y, double Z)> Positions(double b, double h, double cover, double stirrup, double diameter, int count)
    {
        var (nw, nh) = Layout(b, h, count);
        var e = cover + stirrup + diameter / 2;
        var list = new List<(double, double)>();
        for (var i = 0; i < nw; i++)
        {
            var y = e + (b - 2 * e) * i / (nw - 1);
            list.Add((y, e));
            list.Add((y, h - e));
        }

        for (var i = 1; i < nh - 1; i++)
        {
            var z = e + (h - 2 * e) * i / (nh - 1);
            list.Add((e, z));
            list.Add((b - e, z));
        }

        return list;
    }

    /// <summary>
    /// Estribo automático: φt = maior entre o do critério e φℓ/4 na série comercial, e o maior espaçamento em cm
    /// inteiros que atende 18.4.3 (200 mm, menor dimensão e 12φℓ do CA-50).
    /// </summary>
    public static AdoptedStirrups AutoStirrups(double b, double h, double diameter, double criterionStirrup)
    {
        var phiT = new[] { 0.005, 0.0063, 0.008, 0.010, 0.0125 }.FirstOrDefault(d => d >= Math.Max(criterionStirrup, diameter / 4) - 1e-9);
        var s = Math.Min(Math.Min(0.200, Math.Min(b, h)), 12 * diameter);
        return new AdoptedStirrups(phiT > 0 ? phiT : diameter / 4, Math.Floor(s * 100 + 1e-9) / 100);
    }

    /// <summary>Verificações do pilar com as barras e os estribos adotados; <paramref name="requiredArea"/> em m².</summary>
    public static IReadOnlyList<DetailingCheck> Check(double b, double h, double cover, double requiredArea, AdoptedBars bars,
        AdoptedStirrups stirrups, double aggregate)
    {
        var (nw, nh) = Layout(b, h, bars.Count);
        var phi = bars.Diameter;
        var least = Math.Min(b, h);
        var ac = b * h;
        // Distância entre eixos na face com menos e na com mais barras.
        double Axis(double side, int n) => (side - 2 * (cover + stirrups.Diameter) - phi) / (n - 1);
        var axisMax = Math.Max(Axis(b, nw), Axis(h, nh));
        var freeMin = Math.Min(Axis(b, nw), Axis(h, nh)) - phi;
        return Checks(least, ac, requiredArea, bars, stirrups, aggregate, axisMax, freeMin);
    }

    /// <summary>
    /// Barras do pilar circular de diâmetro <paramref name="d"/> igualmente espaçadas num círculo, a primeira no eixo y;
    /// centros a partir do canto do quadrado que contém a seção.
    /// </summary>
    public static IReadOnlyList<(double Y, double Z)> CircularPositions(double d, double cover, double stirrup, double diameter, int count)
    {
        var r = d / 2 - (cover + stirrup + diameter / 2);
        return Enumerable.Range(0, count).Select(i => (d / 2 + r * Math.Cos(2 * Math.PI * i / count), d / 2 + r * Math.Sin(2 * Math.PI * i / count))).ToList();
    }

    /// <summary>Verificações do pilar circular de diâmetro <paramref name="d"/>: as do retangular com D como menor dimensão, Ac = πD²/4 e ao menos 6 barras (18.4.2.2).</summary>
    public static IReadOnlyList<DetailingCheck> CheckCircular(double d, double cover, double requiredArea, AdoptedBars bars,
        AdoptedStirrups stirrups, double aggregate)
    {
        // Distância entre eixos pela corda do círculo das barras.
        var axis = 2 * (d / 2 - (cover + stirrups.Diameter + bars.Diameter / 2)) * Math.Sin(Math.PI / Math.Max(bars.Count, 2));
        return
        [
            new("BARRAS_CIRCULAR", "Ao menos 6 barras na seção circular", "18.4.2.2", 6, bars.Count, "", bars.Count >= 6),
            .. Checks(d, Math.PI * d * d / 4, requiredArea, bars, stirrups, aggregate, axis, axis - bars.Diameter),
        ];
    }

    private static IReadOnlyList<DetailingCheck> Checks(double least, double ac, double requiredArea, AdoptedBars bars, AdoptedStirrups stirrups,
        double aggregate, double axisMax, double freeMin)
    {
        var phi = bars.Diameter;
        var freeReq = Math.Max(Math.Max(0.020, phi), 1.2 * aggregate);
        var axisLimit = Math.Min(2 * least, 0.400);
        var sLimit = Math.Min(Math.Min(0.200, least), 12 * phi);
        var phiTMin = Math.Max(0.005, phi / 4);
        return
        [
            new("AS_PILAR", "Armadura adotada cobre a da flexo-compressão", "17.2.5 e 17.3.5.3.1", requiredArea * 1e4, bars.Area * 1e4, "cm²",
                double.IsFinite(requiredArea) && bars.Area >= requiredArea - 1e-12),
            new("AS_MAXIMA", "Armadura máxima com a emenda (2·As ≤ 8 % de Ac)", "17.3.5.3.2", 0.08 * ac * 1e4, 2 * bars.Area * 1e4, "cm²",
                2 * bars.Area <= 0.08 * ac + 1e-12),
            new("DIAMETRO_BARRA", "φℓ entre 10 mm e 1/8 da menor dimensão", "18.4.2.1", least / 8, phi, "m",
                phi >= 0.010 - 1e-9 && phi <= least / 8 + 1e-9),
            new("ESPACAMENTO_LIVRE", "Espaçamento livre entre barras ≥ 20 mm, φ e 1,2·agregado", "18.4.2.2", freeReq, freeMin, "m",
                freeMin >= freeReq - 1e-9),
            new("ESPACAMENTO_MAXIMO", "Espaçamento entre eixos ≤ 2× a menor dimensão e 400 mm", "18.4.2.2", axisLimit, axisMax, "m",
                axisMax <= axisLimit + 1e-9),
            new("DIAMETRO_ESTRIBO", "φt ≥ 5 mm e φℓ/4", "18.4.3", phiTMin, stirrups.Diameter, "m", stirrups.Diameter >= phiTMin - 1e-9),
            new("ESPACAMENTO_ESTRIBO", "Espaçamento dos estribos ≤ 200 mm, menor dimensão e 12φℓ", "18.4.3", sLimit, stirrups.Spacing, "m",
                stirrups.Spacing <= sLimit + 1e-9),
        ];
    }

    /// <summary>
    /// Barras que o estribo poligonal não protege contra a flambagem (18.2.4): no meio das faces, a mais de 20φt da
    /// barra do canto ou com mais de duas barras entre ela e o canto. Cada par (índices em <see cref="Positions"/>) é uma
    /// barra e a da face oposta, ligadas por um grampo que atravessa a seção. Pilar circular: o estribo circular protege
    /// todas (lista vazia).
    /// </summary>
    public static IReadOnlyList<(int A, int B)> SupplementaryTies(double b, double h, double cover, double stirrup, double diameter, int count)
    {
        var (nw, nh) = Layout(b, h, count);
        var e = cover + stirrup + diameter / 2;
        var limit = 20 * stirrup;
        var ties = new List<(int, int)>();
        // Faces de largura b: índices 2i e 2i+1 (z = e e z = h − e); faces de altura h: 2nw + 2(k−1) e +1.
        for (var i = 1; i < nw - 1; i++)
            if (!Protected(Math.Min(i, nw - 1 - i) * (b - 2 * e) / (nw - 1), Math.Min(i, nw - 1 - i)))
                ties.Add((2 * i, 2 * i + 1));
        for (var k = 1; k < nh - 1; k++)
            if (!Protected(Math.Min(k, nh - 1 - k) * (h - 2 * e) / (nh - 1), Math.Min(k, nh - 1 - k)))
                ties.Add((2 * nw + 2 * (k - 1), 2 * nw + 2 * (k - 1) + 1));
        return ties;

        // Distância ao canto e posição contada do canto (1 = a primeira depois dele): até duas barras em 20φt.
        bool Protected(double distance, int order) => distance <= limit + 1e-9 && order <= 2;
    }

    /// <summary>Estribos do lance: ⌊ℓ/s⌋, o primeiro a s/2 do pé e o último a s/2 do topo, sem repetir o do lance de cima.</summary>
    public static int StirrupCount(double length, double spacing) => Math.Max(1, (int)Math.Floor(length / spacing + 1e-9));

    /// <summary>
    /// Lista de ferros do lance: N1 com as barras longitudinais no comprimento da barra mais a espera
    /// <paramref name="lap"/> para a emenda com o lance de cima, N2 com os estribos fechados (perímetro pelo eixo e
    /// duas pontas de 135° com 5φt ≥ 5 cm, 9.4.6.1) de <see cref="StirrupCount"/> e N3 com os grampos de 18.2.4
    /// (um por barra desprotegida em cada estribo, mesma bitola e pontas).
    /// </summary>
    /// <remarks>Com <paramref name="circle"/>, b é o diâmetro e o estribo é circular (π pelo eixo), sem grampos.</remarks>
    public static IReadOnlyList<BarMark> Schedule(double length, double b, double h, double cover, AdoptedBars bars, AdoptedStirrups stirrups,
        double lap = 0, bool circle = false)
    {
        var (sb, sh) = (b - 2 * cover - stirrups.Diameter, h - 2 * cover - stirrups.Diameter);
        var count = StirrupCount(length, stirrups.Spacing);
        var hooks = 2 * Math.Max(5 * stirrups.Diameter, 0.05);
        var marks = new List<BarMark>
        {
            new("N1", bars.Diameter, bars.Count, length + lap),
            new("N2", stirrups.Diameter, count, (circle ? Math.PI * sb : 2 * (sb + sh)) + hooks),
        };
        if (!circle)
        {
            var positions = Positions(b, h, cover, stirrups.Diameter, bars.Diameter, bars.Count);
            var ties = SupplementaryTies(b, h, cover, stirrups.Diameter, bars.Diameter, bars.Count);
            // Grampo na direção em que liga as duas barras: lado do estribo (sb ou sh).
            foreach (var group in ties.GroupBy(t => Math.Abs(positions[t.A].Z - positions[t.B].Z) > 1e-9 ? sh : sb))
                marks.Add(new($"N{marks.Count + 1}", stirrups.Diameter, count * group.Count(), group.Key + hooks));
        }

        return marks;
    }
}
