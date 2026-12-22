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
    /// Lista de ferros do lance: N1 com as barras longitudinais no comprimento da barra e N2 com os estribos fechados
    /// (perímetro pelo eixo e duas pontas de 135° com 5φt ≥ 5 cm, 9.4.6.1), do pé ao topo no espaçamento adotado.
    /// </summary>
    // shortcut: sem espera, emenda por traspasse nem arranque da fundação; entram quando o pilar souber os lances vizinhos.
    public static IReadOnlyList<BarMark> Schedule(double length, double b, double h, double cover, AdoptedBars bars, AdoptedStirrups stirrups)
    {
        var (sb, sh) = (b - 2 * cover - stirrups.Diameter, h - 2 * cover - stirrups.Diameter);
        var count = (int)Math.Floor(length / stirrups.Spacing + 1e-9) + 1;
        return
        [
            new("N1", bars.Diameter, bars.Count, length),
            new("N2", stirrups.Diameter, count, 2 * (sb + sh) + 2 * Math.Max(5 * stirrups.Diameter, 0.05)),
        ];
    }
}
