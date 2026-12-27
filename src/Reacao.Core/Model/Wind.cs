using System.Text.Json.Serialization;

namespace Reacao.Core.Model;

/// <summary>
/// Dados do vento do projeto pela NBR 6123 (formato 15, ADR 0059), que o gerador de casos de vento (5.1c, frente Vento)
/// usa. O solver os ignora: os casos gerados são casos de carga comuns, com cargas nos panos.
/// </summary>
public sealed record WindSettings
{
    /// <summary>Edição da norma, por exemplo "NBR6123:2023".</summary>
    public string Edition { get; init; } = "NBR6123:2023";

    /// <summary>Velocidade básica V0 (m/s).</summary>
    public double V0 { get; init; }

    /// <summary>Fator topográfico S1 (o projetista calcula o valor no topo do talude).</summary>
    public double S1 { get; init; } = 1.0;

    /// <summary>Categoria de rugosidade do S2, "I" a "V".</summary>
    public string Category { get; init; } = "II";

    /// <summary>Classe da edificação do S2, "A", "B" ou "C"; nula = automática pela maior dimensão.</summary>
    public string? BuildingClass { get; init; }

    /// <summary>Grupo do fator estatístico S3, de 1 a 5.</summary>
    public int S3Group { get; init; } = 2;

    /// <summary>Coeficientes de pressão interna; cada valor gera um caso por direção.</summary>
    public IReadOnlyList<double> Cpi { get; init; } = Array.Empty<double>();

    /// <summary>Direções do vento, em graus a partir de +X, anti-horário visto de +Z.</summary>
    public IReadOnlyList<double> Directions { get; init; } = [0, 90, 180, 270];

    /// <summary>Panos que recebem vento, pelo número; nulo = todos.</summary>
    public IReadOnlyList<int>? Panels { get; init; }

    /// <summary>
    /// Coeficiente de atrito C_f das superfícies paralelas ao vento (formato 33, ADR 0257); nulo = o padrão do gerador.
    /// 0 desliga o atrito.
    /// </summary>
    public double? Friction { get; init; }

    /// <summary>
    /// Coeficiente de atrito das coberturas isoladas (NBR 6123:2023, 7.2.2; formato 46, ADR 0270); nulo = o valor da
    /// edição (0,5 na de 2023). 0 desliga o atrito.
    /// </summary>
    public double? IsolatedFriction { get; init; }

    /// <summary>Gera também os casos com a excentricidade da NBR 6123 6.1.4 (e+ e e−; formato 33, ADR 0257).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Eccentric { get; init; }

    /// <summary>
    /// Abertura dominante (NBR 6123 6.3.2.2; formato 36, ADR 0260): o Cpi de cada direção sai da posição do pano em
    /// relação ao vento. Nula = sem abertura dominante. O pano não é conferido na leitura: quem confere é o gerador.
    /// </summary>
    public WindDominantOpening? DominantOpening { get; init; }

    /// <summary>
    /// Força de arrasto global com Ca (NBR 6123:2023, 6.1.2; formato 57, ADR 0121) no lugar dos Ce das paredes. Nula = pelas
    /// faces (Ce), o padrão.
    /// </summary>
    public WindGlobalDrag? GlobalDrag { get; init; }

    // Igualdade pelo conteúdo das listas (o record compararia por referência).
    public bool Equals(WindSettings? other) =>
        other is not null && Edition == other.Edition && V0.Equals(other.V0) && S1.Equals(other.S1) && Category == other.Category
        && BuildingClass == other.BuildingClass && S3Group == other.S3Group && Friction.Equals(other.Friction) && IsolatedFriction.Equals(other.IsolatedFriction) && Eccentric == other.Eccentric && DominantOpening == other.DominantOpening && GlobalDrag == other.GlobalDrag && Cpi.SequenceEqual(other.Cpi)
        && Directions.SequenceEqual(other.Directions)
        && (Panels is null ? other.Panels is null : other.Panels is not null && Panels.SequenceEqual(other.Panels));

    public override int GetHashCode() => HashCode.Combine(Edition, V0, S1, Category, BuildingClass, S3Group, Cpi.Count, Directions.Count);

    /// <summary>Problemas nos valores (vazio quando estão certos).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!(V0 > 0 && double.IsFinite(V0)))
            errors.Add("Vento: a velocidade básica V0 precisa ser maior que zero.");
        if (!(S1 > 0 && double.IsFinite(S1)))
            errors.Add("Vento: o S1 precisa ser maior que zero.");
        if (Category is not ("I" or "II" or "III" or "IV" or "V"))
            errors.Add($"Vento: categoria \"{Category}\" desconhecida (I a V).");
        if (BuildingClass is not (null or "A" or "B" or "C"))
            errors.Add($"Vento: classe \"{BuildingClass}\" desconhecida (A, B ou C).");
        if (S3Group is < 1 or > 5)
            errors.Add("Vento: o grupo do S3 vai de 1 a 5.");
        if (Directions.Count == 0 || Directions.Any(d => !double.IsFinite(d)))
            errors.Add("Vento: informe ao menos uma direção.");
        if (Cpi.Any(c => !double.IsFinite(c)))
            errors.Add("Vento: Cpi inválido.");
        if (Friction is { } cf && !(cf >= 0 && cf < 1))
            errors.Add("Vento: o coeficiente de atrito vai de 0 a 1 (exclusive).");
        if (IsolatedFriction is { } ci && !(ci >= 0 && ci < 1))
            errors.Add("Vento: o coeficiente de atrito da cobertura isolada vai de 0 a 1 (exclusive).");
        if (DominantOpening is { } o && !(o.Ratio > 0 && double.IsFinite(o.Ratio)))
            errors.Add("Vento: a razão de áreas da abertura dominante precisa ser maior que zero.");
        if (GlobalDrag is { } g && new[] { g.AlongX, g.AlongY }.Any(ca => ca is { } v && !(v > 0 && v < 5)))
            errors.Add("Vento: o coeficiente de arrasto Ca precisa ficar entre 0 e 5.");
        return errors;
    }
}

/// <summary>
/// Abertura dominante numa parede (formato 36, ADR 0260).
/// </summary>
/// <param name="Panel">Id do pano de carga (parede) que tem a abertura.</param>
/// <param name="Ratio">Área da abertura dominante sobre a soma das áreas das demais aberturas (NBR 6123 6.3.2.2).</param>
public sealed record WindDominantOpening(int Panel, double Ratio);

/// <summary>
/// Força de arrasto global da edificação (NBR 6123:2023, 6.1.2): o gerador troca os Ce das paredes pelo Ca. Sem
/// <paramref name="AlongX"/> (vento em X, 0° e 180°) ou <paramref name="AlongY"/> (em Y), o Ca sai da Figura 4 por ℓ1/ℓ2 e
/// h/ℓ1. <paramref name="HighTurbulence"/>: quem projeta declara a vizinhança de 6.1.3.1 b); o gerador confere a) e a altura.
/// Formato 57 (ADR 0121): <c>wind.globalDrag</c>.
/// </summary>
public sealed record WindGlobalDrag(
    double? AlongX = null, double? AlongY = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HighTurbulence = false);

/// <summary>
/// Origem de um caso de vento gerado (formato 15, ADR 0059): direção (graus) e Cpi. Caso com origem foi gerado e pode ser
/// substituído pelo gerador; caso sem origem é do usuário e nunca é apagado.
/// </summary>
public sealed record WindCaseOrigin(double Direction, double Cpi);

/// <summary>
/// Uso de um piso na redução das cargas variáveis da NBR 6120 (formato 15, ADR 0059), pela cota do piso.
/// </summary>
/// <param name="Elevation">Cota do piso (m).</param>
/// <param name="Use">Código estável do uso (linha da Tabela 10) ou texto do usuário; nunca o rótulo traduzido da tela.</param>
/// <param name="Reducible">Falso para piso inteiramente ocupado por carga não redutível.</param>
public sealed record LoadReductionFloor(double Elevation, string Use, bool Reducible);

/// <summary>
/// Edificação vizinha (formato 41, ADR 0265): bloco prismático com o contorno da base e a altura. O gerador de vento tira
/// dela o lado e o afastamento (NBR 6123 6.4.4) e o túnel virtual a põe como sólido, sem Cp.
/// </summary>
/// <param name="Footprint">Contorno da base (m), anti-horário visto de cima, polígono simples, todos os pontos no mesmo z (o terreno).</param>
/// <param name="Height">Altura acima da base (m).</param>
public sealed record NeighborBuilding(IReadOnlyList<Vector3> Footprint, double Height)
{
    public bool Equals(NeighborBuilding? other) =>
        other is not null && Height == other.Height && Footprint.SequenceEqual(other.Footprint);

    public override int GetHashCode() => HashCode.Combine(Height, Footprint.Count);

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var p = Footprint ?? [];
        if (!(Height > 0 && double.IsFinite(Height)))
            errors.Add("Edificação vizinha: a altura precisa ser maior que zero.");
        if (p.Count < 3 || p.Any(v => !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z)))
        {
            errors.Add("Edificação vizinha: o contorno precisa de ao menos 3 pontos válidos.");
            return errors;
        }

        if (p.Any(v => Math.Abs(v.Z - p[0].Z) > 1e-6))
            errors.Add("Edificação vizinha: os pontos do contorno precisam estar no mesmo z (o terreno).");
        var area = 0.0;
        for (var i = 0; i < p.Count; i++)
            area += p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y;
        if (area <= 0)
            errors.Add("Edificação vizinha: o contorno precisa ser anti-horário visto de cima.");
        else if (!Simple(p))
            errors.Add("Edificação vizinha: o contorno se cruza.");
        return errors;
    }

    // Arestas não vizinhas não se tocam.
    private static bool Simple(IReadOnlyList<Vector3> p)
    {
        static double Cross(Vector3 o, Vector3 a, Vector3 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var n = p.Count;
        for (var i = 0; i < n; i++)
        for (var j = i + 1; j < n; j++)
        {
            if (j == i + 1 || (i == 0 && j == n - 1))
                continue;
            var (a, b, c, d) = (p[i], p[(i + 1) % n], p[j], p[(j + 1) % n]);
            if (Math.Sign(Cross(a, b, c)) * Math.Sign(Cross(a, b, d)) <= 0 && Math.Sign(Cross(c, d, a)) * Math.Sign(Cross(c, d, b)) <= 0)
                return false;
        }

        return true;
    }
}
