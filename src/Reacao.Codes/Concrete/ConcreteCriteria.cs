using System.Globalization;
using Reacao.Core.Model;

namespace Reacao.Codes.Concrete;

/// <summary>
/// Critério de concreto que vale para uma barra, lido das opções do critério (formato 14, <c>options</c>) com as chaves
/// de <see cref="ConcreteCriteriaKeys"/>. Chave ausente fica com o padrão de <see cref="ConcreteCriteriaFields"/>.
/// Números com ponto decimal (cultura invariante), como no resto do arquivo.
/// </summary>
/// <param name="Exposure">Classe de agressividade ambiental.</param>
/// <param name="Cover">Cobrimento nominal em m; nulo = Tabela 7.2.</param>
/// <param name="RigorousControl">Controle rigoroso de execução (Δc = 5 mm, item 7.4.7.4).</param>
/// <param name="Humidity">Umidade média ambiente, %, para a fluência (Tabela 8.1).</param>
/// <param name="LoadingAge">Idade do concreto ao ser carregado, dias, para a fluência (Tabela 8.1).</param>
public sealed record ConcreteCriteria(ExposureClass Exposure, double? Cover, bool RigorousControl, double Humidity = 70, double LoadingAge = 30)
{
    /// <summary>Padrões: CAA II, cobrimento da tabela, sem controle rigoroso, 70 % de umidade e carga aos 30 dias.</summary>
    public static ConcreteCriteria Default { get; } = new(ExposureClass.II, null, false);

    /// <summary>Critério efetivo da barra: o do critério com os ajustes da própria barra por cima.</summary>
    public static ConcreteCriteria For(StructuralModel model, Member member) =>
        FromOptions(model.EffectiveDesignOptions(member));

    /// <summary>Lê as chaves <c>concrete.*</c>; as outras são ignoradas. Valor inválido gera <see cref="FormatException"/> com a chave.</summary>
    public static ConcreteCriteria FromOptions(IReadOnlyDictionary<string, string> options)
    {
        var c = Default;
        if (options.TryGetValue(ConcreteCriteriaKeys.Exposure, out var e))
        {
            var n = Number(ConcreteCriteriaKeys.Exposure, e);
            if (n is not (1 or 2 or 3 or 4))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Exposure}\" deve ser 1, 2, 3 ou 4 (classes I a IV), não \"{e}\".");
            c = c with { Exposure = (ExposureClass)((int)n - 1) };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.Cover, out var cv))
        {
            var cover = Number(ConcreteCriteriaKeys.Cover, cv);
            if (!(cover > 0))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Cover}\" deve ser maior que zero, em metros.");
            c = c with { Cover = cover };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.RigorousControl, out var r))
        {
            c = c with { RigorousControl = bool.TryParse(r, out var b) ? b
                : throw new FormatException($"\"{ConcreteCriteriaKeys.RigorousControl}\" deve ser true ou false, não \"{r}\".") };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.Humidity, out var u))
        {
            var humidity = Number(ConcreteCriteriaKeys.Humidity, u);
            if (!(humidity > 0 && humidity <= 100))
                throw new FormatException($"\"{ConcreteCriteriaKeys.Humidity}\" deve ficar entre 0 e 100 %.");
            c = c with { Humidity = humidity };
        }
        if (options.TryGetValue(ConcreteCriteriaKeys.LoadingAge, out var t))
        {
            var age = Number(ConcreteCriteriaKeys.LoadingAge, t);
            if (!(age > 0))
                throw new FormatException($"\"{ConcreteCriteriaKeys.LoadingAge}\" deve ser maior que zero, em dias.");
            c = c with { LoadingAge = age };
        }
        return c;
    }

    /// <summary>Cobrimento nominal em m: o informado ou o da Tabela 7.2, nunca menor que a barra (item 7.4.7.5).</summary>
    public double NominalCover(ConcreteKind kind, CoverElement element, double barDiameterMm = 0) =>
        Cover is { } given
            ? Math.Max(given, barDiameterMm / 1000)
            : Nbr6118.NominalCover(kind, element, Exposure, RigorousControl, barDiameterMm);

    private static double Number(string key, string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"\"{key}\" deve ser um número, não \"{text}\".");
}
