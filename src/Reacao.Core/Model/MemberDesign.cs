using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>Tipo da barra para a verificação pelas normas de dimensionamento (formato 7, ADR 0050).</summary>
public enum MemberRole
{
    /// <summary>Genérica: a norma verifica todos os esforços, sem hipótese própria do tipo.</summary>
    Generic,

    /// <summary>Pilar.</summary>
    Column,

    /// <summary>Viga.</summary>
    Beam,

    /// <summary>Diagonal ou contraventamento.</summary>
    Brace,

    /// <summary>Terça ou longarina de fechamento.</summary>
    Purlin,

    /// <summary>Tirante (só tração).</summary>
    Tie,
}

/// <summary>
/// Flambagem num eixo da seção: coeficiente K ou comprimento de flambagem informado. Os dois nulos valem K = 1 sobre
/// o comprimento da barra; os dois informados é erro (<see cref="MemberDesign.Validate"/>).
/// </summary>
public sealed record BucklingAxis
{
    /// <summary>Coeficiente de flambagem K (adimensional, maior que zero).</summary>
    public double? Factor { get; init; }

    /// <summary>Comprimento de flambagem informado (m, maior que zero).</summary>
    public double? Length { get; init; }

    /// <summary>Flambagem com coeficiente K.</summary>
    public static BucklingAxis WithFactor(double factor) => new() { Factor = factor };

    /// <summary>Flambagem com comprimento informado.</summary>
    public static BucklingAxis WithLength(double length) => new() { Length = length };

    /// <summary>Comprimento de flambagem: o informado, ou K vezes o comprimento da barra (K = 1 quando nulo).</summary>
    public double EffectiveLength(double memberLength) => Length ?? (Factor ?? 1.0) * memberLength;
}

/// <summary>
/// Travamento lateral de uma mesa: comprimento destravado Lb informado, ou posições dos travamentos ao longo da
/// barra (m, medidas a partir do nó inicial, sem contar as pontas). Os dois nulos valem Lb igual ao comprimento.
/// </summary>
public sealed record FlangeBracing
{
    /// <summary>Comprimento destravado informado (m).</summary>
    public double? UnbracedLength { get; init; }

    /// <summary>Posições dos travamentos (m, a partir do nó inicial), estritamente dentro da barra.</summary>
    public IReadOnlyList<double>? BracePositions { get; init; }

    /// <summary>
    /// Trechos destravados da mesa, do início para o fim: um só com o Lb informado (ou com o comprimento da barra),
    /// ou os trechos entre as pontas e os travamentos.
    /// </summary>
    public IReadOnlyList<double> Segments(double memberLength)
    {
        if (UnbracedLength is { } lb)
        {
            return new[] { lb };
        }

        var cuts = (BracePositions ?? Array.Empty<double>()).Order().Prepend(0.0).Append(memberLength).ToList();
        return cuts.Zip(cuts.Skip(1), (a, b) => b - a).Where(d => d > 0).ToList();
    }
}

/// <summary>Flambagem lateral com torção: travamentos das duas mesas e o Cb (nulo = calculado pela norma).</summary>
public sealed record LateralBuckling
{
    /// <summary>Mesa superior: a que fica em cima, também na barra girada de 180°. Onde não há em cima (pilar, longarina), o lado do z local positivo.</summary>
    public FlangeBracing? Top { get; init; }

    /// <summary>Mesa inferior: a oposta à <see cref="Top"/>.</summary>
    public FlangeBracing? Bottom { get; init; }

    /// <summary>Fator de modificação para diagrama de momento não uniforme; nulo = automático.</summary>
    public double? Cb { get; init; }
}

/// <summary>
/// Flecha limite: relativa (denominador de L/n, por exemplo 250) e/ou absoluta (m). Com as duas, vale a menor.
/// </summary>
/// <param name="Ratio">Denominador n da flecha relativa L/n; nulo quando não há limite relativo.</param>
/// <param name="Absolute">Flecha máxima absoluta (m); nula quando não há.</param>
public sealed record DeflectionLimit(double? Ratio = null, double? Absolute = null)
{
    /// <summary>Flecha admissível para o vão dado (m), ou nula quando não há limite.</summary>
    public double? Allowed(double span)
    {
        double? relative = Ratio is { } n ? span / n : null;
        return (relative, Absolute) switch
        {
            ({ } r, { } a) => Math.Min(r, a),
            ({ } r, null) => r,
            (null, { } a) => a,
            _ => null,
        };
    }
}

/// <summary>
/// Flechas limites separadas pela parcela da combinação: total (todas as cargas) e ativa (o que ocorre depois da
/// construção do elemento que pode ser danificado). Quais casos entram em cada parcela é da norma de dimensionamento.
/// </summary>
public sealed record DeflectionLimits
{
    /// <summary>Limite da flecha total; nulo quando não se verifica.</summary>
    public DeflectionLimit? Total { get; init; }

    /// <summary>Limite da flecha ativa; nulo quando não se verifica.</summary>
    public DeflectionLimit? Active { get; init; }
}

/// <summary>
/// Grupo de flecha: barras em sequência que formam um vão entre apoios. A flecha é medida em relação à reta que liga
/// as pontas do grupo, com o vão igual à soma dos comprimentos. As barras são referidas pelo número.
/// </summary>
/// <param name="Name">Nome do grupo, único no modelo (sem diferenciar maiúsculas).</param>
/// <param name="Members">Números das barras, na ordem do vão.</param>
/// <param name="Limits">Flechas limites do grupo.</param>
public sealed record DeflectionGroup(string Name, IReadOnlyList<int> Members, DeflectionLimits Limits);

/// <summary>
/// Propriedades de projeto de uma barra (formato 7, ADR 0050): dados para as normas de dimensionamento (NBR 8800 na
/// v0.4). O solver as ignora. Os padrões são os da norma: K = 1, Lb igual ao comprimento, Cb automático, sem flecha
/// limite própria, barra verificada e dimensionada.
/// </summary>
public sealed record MemberDesign
{
    /// <summary>Propriedades padrão.</summary>
    public static MemberDesign Default { get; } = new();

    /// <summary>Tipo da barra para a verificação.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public MemberRole Role { get; init; }

    /// <summary>Flambagem em torno do eixo y local; nulo = K = 1.</summary>
    public BucklingAxis? BucklingY { get; init; }

    /// <summary>Flambagem em torno do eixo z local; nulo = K = 1.</summary>
    public BucklingAxis? BucklingZ { get; init; }

    /// <summary>Verdadeiro para não verificar a flambagem por compressão ("não verificar flambagem").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipBuckling { get; init; }

    /// <summary>Flambagem lateral com torção; nulo = Lb igual ao comprimento nas duas mesas e Cb automático.</summary>
    public LateralBuckling? LateralBuckling { get; init; }

    /// <summary>Flechas limites próprias da barra; nulo = os limites da norma ou do grupo de flecha.</summary>
    public DeflectionLimits? Deflection { get; init; }

    /// <summary>Verdadeiro quando a barra fica fora do dimensionamento ("considerar no cálculo" desligado).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExcludeFromDesign { get; init; }

    /// <summary>Verdadeiro para só verificar o perfil, sem trocá-lo por outro no dimensionamento.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CheckOnly { get; init; }

    /// <summary>
    /// Verdadeiro para barra montada com pré-tensão (tirante de barra redonda esticado na montagem): fica fora do
    /// limite de esbeltez das barras tracionadas (NBR 8800, 5.2.8.1).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Pretensioned { get; init; }

    /// <summary>Verdadeiro quando todas as propriedades são as padrão.</summary>
    [JsonIgnore]
    public bool IsDefault => this == Default;

    /// <summary>
    /// Campos que uma barra pode herdar de um critério de projeto ou ajustar só para si (formato 14, ADR 0058), pela chave
    /// estável. As chaves são as de <c>Reacao.Codes.Design.CriteriaKeys</c> (roteiro 4.2b), mais as dos campos que a
    /// norma não lista: tipo, travamentos das mesas e "considerar no dimensionamento". Cada chave cobre o campo inteiro:
    /// <c>buckling.y.factor</c> leva K ou o comprimento de flambagem em y; <c>deflection.total.ratio</c>, o limite
    /// relativo e o absoluto da flecha total.
    /// </summary>
    public static IReadOnlyList<string> Fields { get; } =
    [
        "role", "buckling.y.factor", "buckling.z.factor", "skipBuckling", "lateralBuckling.top", "lateralBuckling.bottom",
        "lateralBuckling.cb", "deflection.total.ratio", "deflection.active.ratio", "excludeFromDesign", "checkOnly", "pretensioned",
    ];

    /// <summary>Estes valores com os campos dados (chaves de <see cref="Fields"/>) trocados pelos de <paramref name="own"/>.</summary>
    public MemberDesign Override(MemberDesign own, IEnumerable<string> fields)
    {
        var d = this;
        LateralBuckling Lateral(MemberDesign x) => x.LateralBuckling ?? new LateralBuckling();
        DeflectionLimits Limits(MemberDesign x) => x.Deflection ?? new DeflectionLimits();
        foreach (var f in fields)
        {
            d = f switch
            {
                "role" => d with { Role = own.Role },
                "buckling.y.factor" => d with { BucklingY = own.BucklingY },
                "buckling.z.factor" => d with { BucklingZ = own.BucklingZ },
                "skipBuckling" => d with { SkipBuckling = own.SkipBuckling },
                "lateralBuckling.top" => d with { LateralBuckling = Lateral(d) with { Top = own.LateralBuckling?.Top } },
                "lateralBuckling.bottom" => d with { LateralBuckling = Lateral(d) with { Bottom = own.LateralBuckling?.Bottom } },
                "lateralBuckling.cb" => d with { LateralBuckling = Lateral(d) with { Cb = own.LateralBuckling?.Cb } },
                "deflection.total.ratio" => d with { Deflection = Limits(d) with { Total = own.Deflection?.Total } },
                "deflection.active.ratio" => d with { Deflection = Limits(d) with { Active = own.Deflection?.Active } },
                "excludeFromDesign" => d with { ExcludeFromDesign = own.ExcludeFromDesign },
                "checkOnly" => d with { CheckOnly = own.CheckOnly },
                "pretensioned" => d with { Pretensioned = own.Pretensioned },
                _ => throw new ArgumentException($"Campo de projeto da barra desconhecido: \"{f}\".", nameof(fields)),
            };
        }

        // Sub-registros vazios voltam a nulo, como a barra sem eles.
        if (d.LateralBuckling == new LateralBuckling())
            d = d with { LateralBuckling = null };
        if (d.Deflection == new DeflectionLimits())
            d = d with { Deflection = null };
        return d;
    }

    /// <summary>Campos em que <paramref name="other"/> difere destes valores, na ordem de <see cref="Fields"/>.</summary>
    public IReadOnlyList<string> Differences(MemberDesign other) =>
        Fields.Where(f => Override(other, [f]) != this).ToList();

    /// <summary>Confere os valores para uma barra do comprimento dado e devolve os problemas encontrados (vazio quando estão certos).</summary>
    public IReadOnlyList<string> Validate(double memberLength)
    {
        var errors = new List<string>();
        void Axis(BucklingAxis? a, string name)
        {
            if (a is null)
            {
                return;
            }

            if (a.Factor is not null && a.Length is not null)
            {
                errors.Add($"Flambagem em {name}: informe o coeficiente K ou o comprimento, não os dois.");
            }

            if (a.Factor is <= 0 || a.Length is <= 0)
            {
                errors.Add($"Flambagem em {name}: K e comprimento precisam ser maiores que zero.");
            }
        }

        Axis(BucklingY, "y");
        Axis(BucklingZ, "z");
        void Flange(FlangeBracing? f, string name)
        {
            if (f is null)
            {
                return;
            }

            if (f.UnbracedLength is not null && f.BracePositions is { Count: > 0 })
            {
                errors.Add($"Mesa {name}: informe o Lb ou as posições dos travamentos, não os dois.");
            }

            if (f.UnbracedLength is <= 0)
            {
                errors.Add($"Mesa {name}: o Lb precisa ser maior que zero.");
            }

            if (f.BracePositions?.Any(x => x <= 0 || x >= memberLength) == true)
            {
                errors.Add($"Mesa {name}: os travamentos precisam ficar dentro da barra (entre 0 e {memberLength:0.###} m).");
            }
        }

        Flange(LateralBuckling?.Top, "superior");
        Flange(LateralBuckling?.Bottom, "inferior");
        if (LateralBuckling?.Cb is <= 0)
        {
            errors.Add("O Cb precisa ser maior que zero.");
        }

        CheckLimits(Deflection, errors);
        return errors;
    }

    /// <summary>Confere flechas limites: denominadores e valores absolutos maiores que zero.</summary>
    public static void CheckLimits(DeflectionLimits? limits, List<string> errors)
    {
        foreach (var (limit, name) in new[] { (limits?.Total, "total"), (limits?.Active, "ativa") })
        {
            if (limit is { Ratio: <= 0 } or { Absolute: <= 0 })
            {
                errors.Add($"Flecha {name}: o denominador e o valor absoluto precisam ser maiores que zero.");
            }
        }
    }
}
