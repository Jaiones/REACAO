namespace Reacao.Codes.Concrete.Slabs;

/// <summary>
/// Punção em pilar interno com capitel (19.5.2.5). C na face do pilar com dc; C1' a 2·da da face do pilar com da;
/// C2' a 2·d da borda do capitel, tratando o capitel como um pilar c1 + 2ℓc por c2 + 2ℓc.
/// </summary>
/// <param name="AtColumn">Contorno C (e o C' a 2·dc, que não é exigido aqui) com dc.</param>
/// <param name="AtC1">Contorno C1' (TauSdC1 e TauRd1), ou nulo quando a norma dispensa.</param>
/// <param name="AtC2">Contorno C2' (TauSdC1 e TauRd1), ou nulo quando a norma dispensa.</param>
public sealed record CapitalPunchingResult(PunchingResult AtColumn, PunchingResult? AtC1, PunchingResult? AtC2)
{
    /// <summary>τSd ≤ τRd2 no contorno C.</summary>
    public bool CrushingOk => AtColumn.CrushingOk;

    /// <summary>Algum contorno exigido passa de τRd1.</summary>
    public bool NeedsReinforcement => AtC1?.NeedsReinforcement == true || AtC2?.NeedsReinforcement == true;
}

public static partial class Punching
{
    /// <summary>
    /// Contornos a verificar com capitel (19.5.2.5): ℓc ≤ 2(dc − d) só C2'; 2(dc − d) &lt; ℓc ≤ 2·dc só C1'; ℓc &gt; 2·dc os dois.
    /// </summary>
    public static (bool C1, bool C2) CapitalContours(double lc, double dc, double d) =>
        lc <= 2 * (dc - d) ? (false, true) : lc <= 2 * dc ? (true, false) : (true, true);

    /// <summary>
    /// Pilar interno c1 × c2 com capitel de balanço ℓc (borda do capitel à face do pilar) em todas as faces.
    /// shortcut: uma só altura útil por contorno (dx = dy) e a mesma FSd nos três; descontar a carga dentro de C2' fica com quem chama.
    /// </summary>
    /// <param name="dc">Altura útil na face do pilar.</param>
    /// <param name="da">Altura útil no contorno C1'.</param>
    /// <param name="d">Altura útil da laje fora do capitel (contorno C2').</param>
    public static CapitalPunchingResult InteriorWithCapital(double c1, double c2, double lc, double dc, double da, double d,
        double rhoX, double rhoY, double fsd, ConcreteDesignParameters concrete, double msd1 = 0, double msd2 = 0,
        double slabThickness = 0, bool studs = true, bool multiaxial = false, double sigmaCp = 0,
        PunchingSettings? settings = null)
    {
        if (!(lc > 0 && dc >= da && da >= d && d > 0)) throw new ArgumentException("Exige ℓc > 0 e dc ≥ da ≥ d > 0.");
        PunchingResult Check(double a, double b, double depth) =>
            Interior(a, b, depth, depth, rhoX, rhoY, fsd, concrete, msd1, msd2, slabThickness, studs, multiaxial, sigmaCp, settings);

        var (atC1, atC2) = CapitalContours(lc, dc, d);
        return new CapitalPunchingResult(
            Check(c1, c2, dc),
            atC1 ? Check(c1, c2, da) : null,
            atC2 ? Check(c1 + 2 * lc, c2 + 2 * lc, d) : null);
    }
}
