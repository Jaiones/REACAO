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
    /// <summary>
    /// Chaves de <see cref="Parameters"/>. I e Cd têm o mesmo texto das chaves que o Motor lê no Core; as demais são
    /// só desta norma. Números em cultura invariante.
    /// </summary>
    public static class Keys
    {
        public const string Code = "norma";
        public const string Zone = "zona";
        public const string GroundAcceleration = "ag/g";
        public const string SiteClass = "classe";
        public const string Vertical = "vertical";

        /// <summary>Fator de importância I (7.2, Tabela 4).</summary>
        public const string Importance = SpectrumKeys.Importance;

        /// <summary>Coeficiente de modificação de resposta R (8.2, Tabela 6).</summary>
        public const string ResponseModification = "R";

        /// <summary>Coeficiente de amplificação de deslocamentos C_d (8.2, Tabela 6).</summary>
        public const string DisplacementAmplification = SpectrumKeys.Cd;
    }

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

    /// <summary>Fator de importância de utilização I (7.2, Tabela 4); ver <see cref="ImportanceFactor"/>.</summary>
    public double Importance { get; init; } = 1.0;

    /// <summary>Coeficientes R, Ω_0 e C_d do sistema sismo-resistente (8.2, Tabela 6); nulo quando não informado.</summary>
    public SeismicSystem? System { get; init; }

    /// <summary>Zona sísmica pela faixa de a_g da Tabela 1 (6.1).</summary>
    public int Zone => GroundAcceleration switch
    {
        <= 0.025 => 0,
        <= 0.05 => 1,
        <= 0.10 => 2,
        < 0.15 => 3,
        _ => 4,
    };

    /// <inheritdoc />
    /// <remarks>Chaves de <see cref="Keys"/>; o arquivo grava o espectro com escala I/R (10.2).</remarks>
    public IReadOnlyDictionary<string, string>? Parameters
    {
        get
        {
            static string N(double v) => v.ToString(CultureInfo.InvariantCulture);
            var p = new Dictionary<string, string>
            {
                [Keys.Code] = "ABNT NBR 15421:2006",
                [Keys.Zone] = Zone.ToString(CultureInfo.InvariantCulture),
                [Keys.GroundAcceleration] = N(GroundAcceleration),
                [Keys.SiteClass] = Site.ToString(),
                [Keys.Vertical] = Vertical ? "sim" : "não",
                [Keys.Importance] = N(Importance),
            };
            if (System is { } sys)
            {
                p[Keys.ResponseModification] = N(sys.R);
                p[Keys.DisplacementAmplification] = N(sys.Cd);
            }

            return p;
        }
    }

    /// <summary>Fator I da categoria de utilização I, II ou III (7.2, Tabela 4).</summary>
    public static double ImportanceFactor(int useCategory) => useCategory switch
    {
        1 => 1.0,
        2 => 1.25,
        3 => 1.5,
        _ => throw new ArgumentOutOfRangeException(nameof(useCategory), useCategory, "Categoria de utilização I, II ou III (7.2, Tabela 4)."),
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

/// <summary>Sistema básico sismo-resistente com os coeficientes R, Ω_0 e C_d da Tabela 6 (8.2) da NBR 15421:2006.</summary>
public sealed record SeismicSystem(string Id, string Name, double R, double Omega0, double Cd)
{
    /// <summary>Os sistemas da Tabela 6, na ordem da norma.</summary>
    public static IReadOnlyList<SeismicSystem> All { get; } = new SeismicSystem[]
    {
        new("pilar-parede-concreto-especial", "Pilares-parede de concreto com detalhamento especial", 5, 2.5, 5),
        new("pilar-parede-concreto-usual", "Pilares-parede de concreto com detalhamento usual", 4, 2.5, 4),
        new("portico-concreto-especial", "Pórticos de concreto com detalhamento especial", 8, 3, 5.5),
        new("portico-concreto-intermediario", "Pórticos de concreto com detalhamento intermediário", 5, 3, 4.5),
        new("portico-concreto-usual", "Pórticos de concreto com detalhamento usual", 3, 3, 2.5),
        new("portico-aco-especial", "Pórticos de aço momento-resistentes com detalhamento especial", 8, 3, 5.5),
        new("portico-aco-intermediario", "Pórticos de aço momento-resistentes com detalhamento intermediário", 4.5, 3, 4),
        new("portico-aco-usual", "Pórticos de aço momento-resistentes com detalhamento usual", 3.5, 3, 3),
        new("trelica-aco-especial", "Pórticos de aço contraventados em treliça com detalhamento especial", 6, 2, 5),
        new("trelica-aco-usual", "Pórticos de aço contraventados em treliça com detalhamento usual", 3.25, 2, 3.25),
        new("dual-especial-pilar-parede-especial", "Dual: pórticos especiais e pilares-parede de concreto especiais", 7, 2.5, 5.5),
        new("dual-especial-pilar-parede-usual", "Dual: pórticos especiais e pilares-parede de concreto usuais", 6, 2.5, 5),
        new("dual-especial-trelica-especial", "Dual: pórticos especiais e pórticos de aço contraventados em treliça especiais", 7, 2.5, 5.5),
        new("dual-intermediario-pilar-parede-especial", "Dual: pórticos intermediários e pilares-parede de concreto especiais", 6.5, 2.5, 5),
        new("dual-intermediario-pilar-parede-usual", "Dual: pórticos intermediários e pilares-parede de concreto usuais", 5.5, 2.5, 4.5),
        new("dual-usual-pilar-parede-usual", "Dual: pórticos usuais e pilares-parede de concreto usuais", 4.5, 2.5, 4),
        new("pendulo-invertido", "Pêndulo invertido e colunas em balanço", 2.5, 2, 2.5),
    };

    /// <summary>O sistema pelo id.</summary>
    public static SeismicSystem Find(string id) =>
        All.FirstOrDefault(s => s.Id == id) ?? throw new ArgumentException($"Sistema sismo-resistente \"{id}\" não está na Tabela 6.", nameof(id));
}
