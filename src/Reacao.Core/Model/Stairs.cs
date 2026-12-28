namespace Reacao.Core.Model;

/// <summary>
/// Lance de escada de concreto lançado no modelo (formato 61, ADR 0283): laje inclinada biapoiada na direção do lance, com
/// patamar opcional em cada ponta. Não tem rigidez no pórtico; as reações dela vão, como carga em linha na largura, para
/// a viga ou a laje embaixo de cada ponta (<see cref="StairLoad"/>). Escada em L ou U: um lance por trecho, cada um até o patamar dele.
/// </summary>
/// <param name="Id">Número do lance, único entre as escadas.</param>
/// <param name="Start">Meio da largura no apoio de baixo (m).</param>
/// <param name="End">Meio da largura no apoio de cima (m).</param>
/// <param name="Width">Largura do lance (m).</param>
/// <param name="Risers">Número de espelhos entre as duas cotas.</param>
/// <param name="Thickness">Espessura da laje, medida na perpendicular (m).</param>
public sealed record StairRun(int Id, Vector3 Start, Vector3 End, double Width, int Risers, double Thickness)
{
    /// <summary>Peso específico do concreto armado, kN/m³ (ABNT NBR 6120:2019, Tabela 1).</summary>
    public const double ConcreteUnitWeight = 25;

    public string Name { get; init; } = "";

    /// <summary>Comprimento do patamar de baixo e do de cima, em planta (m).</summary>
    public double StartLanding { get; init; }

    public double EndLanding { get; init; }

    /// <summary>Revestimento e o mais que for permanente (guarda-corpo), kN/m² de projeção horizontal.</summary>
    public double Finish { get; init; } = 1;

    /// <summary>Carga de uso, kN/m² de projeção horizontal (ABNT NBR 6120:2019, Tabela 10, conforme o uso).</summary>
    public double Live { get; init; } = 3;

    /// <summary>fck do concreto da escada (MPa).</summary>
    public double Fck { get; init; } = 25;

    /// <summary>Diâmetro das barras principais (m).</summary>
    public double BarDiameter { get; init; } = 0.010;

    /// <summary>Apoio de baixo direto no terreno (arranque com fundação própria): a reação dele não entra na estrutura.</summary>
    public bool OnGround { get; init; }

    /// <summary>Vão em planta, entre os dois apoios (m).</summary>
    public double Span => double.Hypot(End.X - Start.X, End.Y - Start.Y);

    /// <summary>Projeção horizontal só do lance, sem os patamares (m).</summary>
    public double Flight => Span - StartLanding - EndLanding;

    /// <summary>Altura do espelho (m).</summary>
    public double Riser => (End.Z - Start.Z) / Risers;

    /// <summary>Largura do piso do degrau (m): o último espelho chega ao patamar de cima ou à viga.</summary>
    public double Tread => Flight / (Risers - 1);

    /// <summary>Carga permanente por m² de projeção do patamar e do lance (kN/m²): laje, degraus e revestimento.</summary>
    public (double Landing, double Flight) DeadLoad => (ConcreteUnitWeight * Thickness + Finish,
        ConcreteUnitWeight * (Thickness / Math.Cos(Math.Atan(Riser / Tread)) + Riser / 2) + Finish);

    /// <summary>
    /// Reações por metro de largura (kN/m) do vão biapoiado com <paramref name="dead"/> vezes a carga permanente mais
    /// <paramref name="live"/> vezes a de uso.
    /// </summary>
    public (double Start, double End) Reactions(double dead, double live)
    {
        var (landing, flight) = DeadLoad;
        var (span, end, total) = (Span, 0.0, 0.0);
        foreach (var (from, length, q) in new[]
                 {
                     (0, StartLanding, landing), (StartLanding, Flight, flight), (StartLanding + Flight, EndLanding, landing),
                 })
        {
            var force = (dead * q + live * Live) * length;
            total += force;
            end += force * (from + length / 2) / span;
        }

        return (total - end, end);
    }

    /// <summary>Linha do apoio na largura, de uma borda à outra (m).</summary>
    public (Vector3 A, Vector3 B) SupportLine(bool end)
    {
        var p = end ? End : Start;
        var side = new Vector3(-(End.Y - Start.Y), End.X - Start.X, 0) * (Width / 2 / Span);
        return (p - side, p + side);
    }

    /// <summary>Mensagens do que está errado; vazia quando o lance está bom.</summary>
    public IReadOnlyList<string> Validate()
    {
        var who = $"Escada {Id}";
        var values = new[] { Start.X, Start.Y, Start.Z, End.X, End.Y, End.Z, Width, Thickness, StartLanding, EndLanding, Finish, Live, Fck, BarDiameter };
        if (!values.All(double.IsFinite))
            return [$"{who}: há valor que não é número."];
        if (!(Width > 0 && Thickness > 0 && BarDiameter > 0) || StartLanding < 0 || EndLanding < 0 || Finish < 0 || Live < 0)
            return [$"{who}: largura, espessura e barra precisam ser positivas; patamares e cargas, não negativos."];
        if (Fck is < 20 or > 90)
            return [$"{who}: fck de {Fck} MPa fora da faixa de 20 a 90 MPa."];
        if (Risers < 2 || End.Z - Start.Z < 0.05)
            return [$"{who}: o apoio de cima precisa estar acima do de baixo, com pelo menos dois espelhos."];
        return Flight > 0.05 ? [] : [$"{who}: os patamares não cabem no vão de {Span:0.##} m."];
    }
}

/// <summary>
/// Carga de uma escada num caso: <paramref name="Dead"/> vezes a carga permanente dela e <paramref name="Live"/> vezes a de uso
/// (1 e 0 no caso permanente; 0 e 1 no de uso). No modelo de análise vira as reações nos apoios.
/// </summary>
public sealed record StairLoad(int Stair, double Dead, double Live);
