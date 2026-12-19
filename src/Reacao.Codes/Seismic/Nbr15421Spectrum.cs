using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.Codes.Seismic;

/// <summary>Classe do terreno da ABNT NBR 15421:2006 (6.2, Tabela 2). A classe F pede estudo específico.</summary>
public enum SiteClass
{
    A,
    B,
    C,
    D,
    E,
    F,
}

/// <summary>
/// Espectro de resposta de projeto da ABNT NBR 15421:2006 (6.3), amortecimento de 5%, para acelerações horizontais
/// (roteiro 7.2c). Elástico: os fatores I/R das forças e C_d/R dos deslocamentos (10.2) ficam com quem combina as
/// respostas. Aceleração em m/s².
/// </summary>
public sealed class Nbr15421Spectrum : IDesignSpectrum, ISpectrumParameters
{
    /// <summary>Gravidade usada para passar a_g/g para m/s² (a mesma das análises do Reação).</summary>
    public const double Gravity = 9.80665;

    /// <param name="groundAcceleration">a_g/g, aceleração sísmica horizontal característica da zona (6.1, Tabela 1), de 0 a 0,15.</param>
    /// <param name="site">Classe do terreno (6.2).</param>
    /// <param name="vertical">Espectro vertical, 50% do horizontal (6.3).</param>
    public Nbr15421Spectrum(double groundAcceleration, SiteClass site, bool vertical = false)
    {
        if (!(groundAcceleration > 0 && groundAcceleration <= 0.15))
            throw new ArgumentOutOfRangeException(nameof(groundAcceleration), groundAcceleration, "a_g/g fica entre 0 e 0,15 (6.1, Tabela 1).");
        if (site == SiteClass.F)
            throw new NotSupportedException("Classe de terreno F: a NBR 15421 (6.3) pede estudo específico de amplificação no solo.");
        GroundAcceleration = groundAcceleration;
        Site = site;
        Vertical = vertical;
        (Ca, Cv) = Amplification(groundAcceleration, site);
    }

    public double GroundAcceleration { get; }

    public SiteClass Site { get; }

    public bool Vertical { get; }

    /// <summary>Fator de amplificação no solo para T = 0 (Tabela 3).</summary>
    public double Ca { get; }

    /// <summary>Fator de amplificação no solo para T = 1 s (Tabela 3).</summary>
    public double Cv { get; }

    /// <summary>a_gs0 = C_a·a_g (m/s²).</summary>
    public double Ags0 => Ca * GroundAcceleration * Gravity;

    /// <summary>a_gs1 = C_v·a_g (m/s²).</summary>
    public double Ags1 => Cv * GroundAcceleration * Gravity;

    /// <summary>Fim do ramo ascendente, C_v/C_a·0,08 s.</summary>
    public double RisingEnd => Cv / Ca * 0.08;

    /// <summary>Fim do patamar, C_v/C_a·0,4 s.</summary>
    public double PlateauEnd => Cv / Ca * 0.4;

    /// <summary>S_a(T) em m/s² pelas três faixas de 6.3.</summary>
    public double Acceleration(double period)
    {
        if (!(period >= 0))
            throw new ArgumentOutOfRangeException(nameof(period), period, "O período precisa ser um número não negativo.");
        var sa = period <= RisingEnd ? Ags0 * (18.75 * period * Ca / Cv + 1.0)
            : period <= PlateauEnd ? 2.5 * Ags0
            : Ags1 / period;
        return Vertical ? 0.5 * sa : sa;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, string>? Parameters => new Dictionary<string, string>
    {
        ["norma"] = "ABNT NBR 15421:2006",
        ["ag/g"] = GroundAcceleration.ToString(CultureInfo.InvariantCulture),
        ["classe"] = Site.ToString(),
        ["vertical"] = Vertical ? "sim" : "não",
    };

    /// <summary>C_a e C_v da Tabela 3, com interpolação linear entre a_g = 0,10g e 0,15g.</summary>
    public static (double Ca, double Cv) Amplification(double groundAcceleration, SiteClass site)
    {
        var (ca10, ca15, cv10, cv15) = site switch
        {
            SiteClass.A => (0.8, 0.8, 0.8, 0.8),
            SiteClass.B => (1.0, 1.0, 1.0, 1.0),
            SiteClass.C => (1.2, 1.2, 1.7, 1.7),
            SiteClass.D => (1.6, 1.5, 2.4, 2.2),
            SiteClass.E => (2.5, 2.1, 3.5, 3.4),
            _ => throw new NotSupportedException("Classe de terreno F: estudo específico (6.3)."),
        };
        var t = Math.Clamp((groundAcceleration - 0.10) / 0.05, 0, 1);
        return (ca10 + t * (ca15 - ca10), cv10 + t * (cv15 - cv10));
    }
}
