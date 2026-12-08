using Reacao.Codes.Trail;

namespace Reacao.Codes.Nbr;

/// <summary>
/// Barras de seção variável (NBR 8800:2024, Anexo G, numeração impressa G.5 a G.8): perfil I, H ou caixão duplamente
/// simétrico, mesas constantes entre seções contidas e altura da alma variando linearmente. Tração e compressão pela
/// seção de menor altura; flexão com os parâmetros de esbeltez da seção de maior altura (G.8.2). Unidades: kN e m.
/// </summary>
public static class Nbr8800Tapered
{
    /// <summary>Perfil I soldado na posição relativa ξ (0 na menor altura, 1 na maior), alma variando linearmente.</summary>
    public static ISection At(double smallDepth, double largeDepth, double bf, double tf, double tw, double xi)
    {
        if (xi < 0 || xi > 1) throw new ArgumentOutOfRangeException(nameof(xi));
        return ISection.Welded3Plates(smallDepth + (largeDepth - smallDepth) * xi, bf, tf, tw);
    }

    /// <summary>Tração (G.6): 5.2 com a área bruta da seção de menor altura e a área líquida da seção sujeita à ruptura.</summary>
    public static TensionResult Tension(ISection smallest, double netArea, double ct, SteelGrade g, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(smallest);
        var r = Nbr8800Tension.Resistance(smallest.Area, netArea, ct, g, force);
        r.Trail.Norm = Nbr8800.Ref("G.6 e 5.2");
        return r;
    }

    /// <summary>
    /// Compressão (G.7): 5.3 com a seção de menor altura e N_e de análise racional no eixo de maior inércia e na torção;
    /// no eixo de menor inércia, como barra prismática com a seção de menor altura.
    /// </summary>
    /// <param name="smallest">Seção de menor altura.</param>
    /// <param name="g">Aço.</param>
    /// <param name="majorAxisForce">N_ex de análise racional (kN).</param>
    /// <param name="torsionalForce">N_ez de análise racional (kN).</param>
    /// <param name="minorAxisLength">L_y destravado (m).</param>
    /// <param name="force">N_Sd (kN).</param>
    public static CompressionResult Compression(ISection smallest, SteelGrade g, double majorAxisForce, double torsionalForce, double minorAxisLength, double? force = null)
    {
        ArgumentNullException.ThrowIfNull(smallest);
        var ney = Nbr8800Compression.Euler(g.E, smallest.Iy, minorAxisLength);
        var ne = Math.Min(majorAxisForce, Math.Min(ney, torsionalForce));
        var section = new CompressionSection(smallest.Area, smallest.Ix, smallest.Iy, smallest.J, smallest.Cw)
        {
            Elements = new[]
            {
                new PlateElement("mesas", smallest.Bf / 2, smallest.Tf, PlateGroup.AL4, 4, Kc: Nbr8800Compression.Kc(smallest.H, smallest.Tw)),
                new PlateElement("alma", smallest.H, smallest.Tw, PlateGroup.AA2),
            },
        };
        var mode = ne == ney ? "flexão em y (seção de menor altura)" : ne == majorAxisForce ? "flexão em x (análise)" : "torção (análise)";
        var detail = new CalcStep
        {
            Id = "nbr8800.conica.ne",
            Title = "Forças de flambagem da barra de seção variável",
            Formula = "N_e = min(N_ex de análise; N_ey prismática na menor seção; N_ez de análise)",
            Symbols = new[] { Nbr8800Compression.S("N_ex", majorAxisForce, "kN", "análise racional"), Nbr8800Compression.S("N_ey", ney, "kN", "menor seção"), Nbr8800Compression.S("N_ez", torsionalForce, "kN", "análise racional") },
            Value = ne,
            Unit = "kN",
            Norm = Nbr8800.Ref("G.7"),
        };
        return Nbr8800Compression.ResistanceFromNe(section, ne, mode, g, force, detail);
    }

    /// <summary>
    /// Flexão (G.8): FLT, FLM e FLA com os parâmetros de esbeltez da seção de maior altura e C_b de análise ou 1,0;
    /// como as mesas são constantes, o estado-limite é o da mesa comprimida, e o momento resistente na seção verificada
    /// é o da maior seção escalado por W_x (a mesma tensão-limite na mesa). Para comparar com M_Sd na seção de maior
    /// compressão nas mesas.
    /// </summary>
    public static FlexureResult Flexure(ISection largest, ISection checkedSection, SteelGrade g, double unbracedLength, double cb = 1.0, double? moment = null)
    {
        ArgumentNullException.ThrowIfNull(largest);
        ArgumentNullException.ThrowIfNull(checkedSection);
        var r = Nbr8800Flexure.Resistance(largest, g, unbracedLength, cb);
        var scale = Math.Min(1.0, checkedSection.Wx / largest.Wx);
        var resistance = Math.Min(r.Resistance * scale, checkedSection.Zx * g.Fy / Nbr8800.GammaA1);
        r.Trail.Title = "Barra de seção variável: " + r.Trail.Title;
        r.Trail.Comment = $"Parâmetros de esbeltez da maior seção (G.8.2); momento na seção verificada pela mesma tensão na mesa: ×{scale:0.###}.";
        r.Trail.Value = resistance;
        r.Trail.Norm = Nbr8800.Ref("G.8");
        r.Trail.Verdict = moment is { } m ? Nbr8800.Verdict(m, resistance) : null;
        return r with { Resistance = resistance };
    }
}
