namespace Reacao.Codes.Concrete.Beams;

/// <summary>
/// Furo que atravessa a viga na direção da largura (ABNT NBR 6118:2023, 13.2.5.1). Medidas em m.
/// </summary>
/// <param name="Size">Maior dimensão do furo no plano da viga (diâmetro ou lado).</param>
/// <param name="ToNearestFace">Distância da borda do furo à face (de cima ou de baixo) mais próxima.</param>
/// <param name="ToSupport">Distância do furo à face do apoio mais próximo.</param>
/// <param name="ToNextHole">Distância entre faces deste e do furo vizinho no mesmo tramo (∞ se for o único).</param>
/// <param name="InTensionZone">O furo fica na zona tracionada da seção.</param>
public sealed record BeamHole(double Size, double ToNearestFace, double ToSupport, double ToNextHole, bool InTensionZone);

/// <summary>Resultado: <see cref="Allowed"/> = distância mínima à face cumprida; <see cref="Exempt"/> = dispensa da verificação.</summary>
/// <param name="Failed">Condições não cumpridas, pelo item: "face", "a", "b", "c".</param>
public sealed record BeamHoleResult(bool Allowed, bool Exempt, IReadOnlyList<string> Failed);

public static class BeamHoles
{
    /// <summary>
    /// Distância mínima do furo à face: 5 cm e 2·cobrimento (obrigatória). Dispensa da verificação da seção
    /// remanescente só com as quatro condições juntas: a) zona tracionada e a 2h ou mais do apoio; b) furo até 12 cm e
    /// h/3; c) furos do mesmo tramo a 2h ou mais entre faces; d) armaduras não cortadas (fica com quem detalha).
    /// </summary>
    public static BeamHoleResult Check(BeamHole hole, double h, double cover)
    {
        if (!(hole.Size > 0 && h > 0 && cover > 0 && hole.ToNearestFace >= 0 && hole.ToSupport >= 0 && hole.ToNextHole > 0))
            throw new ArgumentException("Exige furo, altura e cobrimento maiores que zero e distâncias não negativas.");
        var failed = new List<string>();
        var allowed = hole.ToNearestFace >= Math.Max(0.05, 2 * cover) - 1e-12;
        if (!allowed) failed.Add("face");
        if (!(hole.InTensionZone && hole.ToSupport >= 2 * h - 1e-12)) failed.Add("a");
        if (hole.Size > Math.Min(0.12, h / 3) + 1e-12) failed.Add("b");
        if (hole.ToNextHole < 2 * h - 1e-12) failed.Add("c");
        return new BeamHoleResult(allowed, failed.Count == 0, failed);
    }
}
