namespace Reacao.Codes.Concrete.Detailing;

/// <summary>
/// Detalhamento do pilar retangular com as barras adotadas: distribuição no contorno (uma barra em cada canto e as
/// demais nos lados, mais nos lados maiores) e as verificações de 17.3.5.3, 18.4.2 e 18.4.3.
/// </summary>
public static class ColumnDetailing
{
    /// <summary>
    /// Barras por face, cantos incluídos: <c>PerWidth</c> em cada face de largura b e <c>PerHeight</c> em cada face de
    /// altura h. Quantidade par e ≥ 4 (uma em cada vértice, 18.4.2.2). Com <paramref name="longFaces"/>, as de fora dos cantos
    /// vão só nas duas faces maiores.
    /// </summary>
    public static (int PerWidth, int PerHeight) Layout(double b, double h, int count, bool longFaces = false)
    {
        if (count < 4 || count % 2 != 0)
            throw new ArgumentException("Pilar retangular pede quantidade par de barras, 4 ou mais (uma em cada canto).", nameof(count));
        var extra = (count - 4) / 2;
        // Menor face acima de 40 cm pede barra no meio (18.4.2.2): volta à divisão pelos lados.
        if (longFaces && Math.Abs(b - h) > 1e-9 && Math.Min(b, h) <= 0.400 + 1e-9)
            return b > h ? (2 + extra, 2) : (2, 2 + extra);
        var onWidth = (int)Math.Round(extra * b / (b + h), MidpointRounding.AwayFromZero);
        return (2 + onWidth, 2 + extra - onWidth);
    }

    /// <summary>Centros das barras (y ao longo de b, z ao longo de h), a partir do canto da seção.</summary>
    public static IReadOnlyList<(double Y, double Z)> Positions(double b, double h, double cover, double stirrup, double diameter, int count, bool longFaces = false)
    {
        var (nw, nh) = Layout(b, h, count, longFaces);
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
    /// inteiros que atende 18.4.3 (200 mm, menor dimensão e 12φℓ do CA-50). No pilar-parede com <paramref name="count"/>
    /// barras, muda φt e o espaçamento, pelo mais leve, até a armadura horizontal de 18.5 (<see cref="WallHorizontalSteel"/>),
    /// e do mesmo jeito em qualquer pilar até um ramo cobrir <paramref name="leg"/> (m²/m, torção com cortante, 17.7.2.3).
    /// <paramref name="most"/>: o passo máximo das vigas, m, no pilar com cortante ou torção a resistir (18.4.3).
    /// <paramref name="highStrength"/>: concreto C55 a C90, com metade do espaçamento máximo, como 18.4.3 recomenda (o gravado não reprova por isso).
    /// </summary>
    public static AdoptedStirrups AutoStirrups(double b, double h, double diameter, double criterionStirrup, int count = 0, SpacingRule? spacing = null, bool longFaces = false, double leg = 0, double most = double.PositiveInfinity, bool highStrength = false)
    {
        double[] series = [0.005, 0.0063, 0.008, 0.010, 0.0125];
        var phiT = series.FirstOrDefault(d => d >= Math.Max(criterionStirrup, diameter / 4) - 1e-9);
        var s = (spacing ?? new()).Round(Math.Min(most, Math.Min(Math.Min(0.200, Math.Min(b, h)), 12 * diameter) * (highStrength ? 0.5 : 1)));
        var auto = new AdoptedStirrups(phiT > 0 ? phiT : diameter / 4, s);
        var wall = count < 4 ? null : WallHorizontalSteel(b, h, new AdoptedBars(count, diameter), longFaces);
        var need = Math.Max(leg, wall ?? 0);
        if (need <= 0)
            return auto;
        static double PerMeter(AdoptedStirrups t) => Math.PI * t.Diameter * t.Diameter / 4 / t.Spacing;
        // O mais leve que cobre, com passo de 7 cm ou mais: engrossar só a bitola empurra as barras para dentro e gasta mais aço.
        var lightest = series.Where(d => d >= auto.Diameter - 1e-9)
            .Select(d => auto with { Diameter = d, Spacing = Math.Min(s, (spacing ?? new()).Round(Math.PI * d * d / 4 / need + 1e-9)) })
            .Where(t => t.Spacing >= 0.07 - 1e-9 && PerMeter(t) >= need - 1e-12).OrderBy(PerMeter).ThenBy(t => t.Diameter).ToList();
        // Quase empatados, o mais fino: as barras ficam mais perto da face, e o pilar pode fechar com menos delas (no
        // pilar-parede são muitas, e os 2 mm não pagam o estribo a mais).
        if (lightest.Count > 0)
            return lightest.Where(t => PerMeter(t) <= (wall is null ? 1.06 : 1) * PerMeter(lightest[0])).MinBy(t => t.Diameter)!;
        var big = auto with { Diameter = Math.Max(auto.Diameter, series[^1]) };
        for (var sp = s; sp >= 0.05 - 1e-9; sp -= 0.01)
            if (PerMeter(big with { Spacing = Math.Round(sp, 2) }) >= need - 1e-12)
                return big with { Spacing = Math.Round(sp, 2) };
        return big with { Spacing = 0.05 };
    }

    /// <summary>
    /// Pilar-parede (maior lado &gt; 5× o menor, 18.5): armadura horizontal mínima por metro de face, 25 % da longitudinal
    /// por metro da maior face (barras dessa face, cantos incluídos, pelo comprimento dela), m²/m. Null fora do pilar-parede.
    /// </summary>
    public static double? WallHorizontalSteel(double b, double h, AdoptedBars bars, bool longFaces = false)
    {
        if (Math.Max(b, h) <= 5 * Math.Min(b, h)) return null;
        var (nw, nh) = Layout(b, h, bars.Count, longFaces);
        var (n, side) = b >= h ? (nw, b) : (nh, h);
        return 0.25 * n * Math.PI * bars.Diameter * bars.Diameter / 4 / side;
    }

    // Distâncias entre eixos de barras vizinhas em cada face, com as barras onde elas são montadas.
    private static IEnumerable<double> Spacings(double b, double h, double e, IReadOnlyList<(double Y, double Z)> bars)
    {
        IEnumerable<double> Face(Func<(double Y, double Z), double> across, double at, Func<(double Y, double Z), double> along) =>
            bars.Where(p => Math.Abs(across(p) - at) < 1e-6).Select(along).Order().ToList() is var face ? face.Zip(face.Skip(1), (x, y) => y - x) : [];
        return [.. Face(p => p.Y, e, p => p.Z), .. Face(p => p.Y, b - e, p => p.Z), .. Face(p => p.Z, e, p => p.Y), .. Face(p => p.Z, h - e, p => p.Y)];
    }

    /// <summary>Verificações do pilar com as barras e os estribos adotados; <paramref name="requiredArea"/> em m².
    /// <paramref name="laid"/>: centros das barras onde são montadas; sem eles, a distribuição igual de <see cref="Positions"/>.</summary>
    public static IReadOnlyList<DetailingCheck> Check(double b, double h, double cover, double requiredArea, AdoptedBars bars,
        AdoptedStirrups stirrups, double aggregate, bool longFaces = false, IReadOnlyList<(double Y, double Z)>? laid = null)
    {
        var (nw, nh) = Layout(b, h, bars.Count, longFaces);
        var phi = bars.Diameter;
        var least = Math.Min(b, h);
        var ac = b * h;
        // Distância entre eixos na face com menos e na com mais barras.
        double Axis(double side, int n) => (side - 2 * (cover + stirrups.Diameter) - phi) / (n - 1);
        var axisMax = Math.Max(Axis(b, nw), Axis(h, nh));
        var freeMin = Math.Min(Axis(b, nw), Axis(h, nh)) - phi;
        if (laid is not null && Spacings(b, h, cover + stirrups.Diameter + phi / 2, laid).ToList() is { Count: > 0 } real)
            (axisMax, freeMin) = (real.Max(), real.Min() - phi);
        var checks = Checks(least, ac, requiredArea, bars, stirrups, aggregate, axisMax, freeMin);
        if (WallHorizontalSteel(b, h, bars, longFaces) is not { } wall)
            return checks;
        // Cada estribo dá uma barra horizontal em cada face maior.
        var provided = Math.PI * stirrups.Diameter * stirrups.Diameter / 4 / stirrups.Spacing;
        return [.. checks, new("ARMADURA_HORIZONTAL_PAREDE", "Pilar-parede: horizontal por metro de face ≥ 25 % da longitudinal por metro da maior face",
            "18.5", wall * 1e4, provided * 1e4, "cm²/m", provided >= wall - 1e-12)];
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
    /// todas (lista vazia). Com <paramref name="laid"/> (as barras onde são montadas), vale a maior distância entre a daqui e a delas.
    /// </summary>
    public static IReadOnlyList<(int A, int B)> SupplementaryTies(double b, double h, double cover, double stirrup, double diameter, int count, bool longFaces = false,
        IReadOnlyList<(double Y, double Z)>? laid = null)
    {
        var (nw, nh) = Layout(b, h, count, longFaces);
        var e = cover + stirrup + diameter / 2;
        var limit = 20 * stirrup;
        var ties = new List<(int, int)>();
        // Faces de largura b: índices 2i e 2i+1 (z = e e z = h − e); faces de altura h: 2nw + 2(k−1) e +1.
        for (var i = 1; i < nw - 1; i++)
            if (!Protected(Math.Max(Math.Min(i, nw - 1 - i) * (b - 2 * e) / (nw - 1), Corner(2 * i, b, p => p.Y)), Math.Min(i, nw - 1 - i)))
                ties.Add((2 * i, 2 * i + 1));
        for (var k = 1; k < nh - 1; k++)
            if (!Protected(Math.Max(Math.Min(k, nh - 1 - k) * (h - 2 * e) / (nh - 1), Corner(2 * nw + 2 * (k - 1), h, p => p.Z)), Math.Min(k, nh - 1 - k)))
                ties.Add((2 * nw + 2 * (k - 1), 2 * nw + 2 * (k - 1) + 1));
        return ties;

        // Maior distância ao canto mais próximo, entre a barra i e a da face oposta, onde são montadas.
        double Corner(int i, double side, Func<(double Y, double Z), double> along) =>
            laid is null ? 0 : new[] { laid[i], laid[i + 1] }.Max(p => Math.Min(along(p), side - along(p)) - e);

        // Distância ao canto e posição contada do canto (1 = a primeira depois dele): até duas barras em 20φt.
        bool Protected(double distance, int order) => distance <= limit + 1e-9 && order <= 2;
    }

    /// <summary>Estribos do lance: ⌈ℓ/s⌉, centrados nele: o primeiro e o último a até s/2 do pé e do topo, para o passo não passar de s na
    /// troca de lance; sobra de até 3 cm não pede mais um, que cairia encostado no do lance vizinho.</summary>
    public static int StirrupCount(double length, double spacing) => Math.Max(1, (int)Math.Ceiling((length - 0.03) / spacing));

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
