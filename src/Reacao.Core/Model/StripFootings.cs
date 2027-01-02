namespace Reacao.Core.Model;

/// <summary>Barras da sapata corrida numa direção: diâmetro e espaçamento (m).</summary>
public sealed record StripBars(double Diameter, double Spacing);

/// <summary>Borda da sapata corrida em que a parede fica, para quem olha da primeira para a segunda ponta da base dela; nenhuma = no centro.</summary>
public enum StripEdge
{
    None,
    Left,
    Right,
}

/// <summary>
/// Travessas da sapata corrida de divisa: vigas perpendiculares a ela, de <paramref name="Spacing"/> em <paramref name="Spacing"/> (m), que levam o
/// momento da parede fora do centro a uma fundação interna, a <paramref name="Span"/> (m) do eixo da parede.
/// </summary>
public sealed record StripTie(double Spacing, double Span, double Width, double Height)
{
    /// <summary>Barras de uma travessa, nas posições de <see cref="LeverPositions"/>; nulo = ainda sem barras.</summary>
    public IReadOnlyList<FoundationBars>? Bars { get; init; }

    /// <summary>Pilares cujas fundações seguram as travessas (números dos nós, formato 72); nulo = não informado ou <see cref="InnerStrip"/>.</summary>
    public IReadOnlyList<int>? InnerNodes { get; init; }

    /// <summary>Sapata corrida que segura as travessas (formato 72); nula = não informada ou <see cref="InnerNodes"/>.</summary>
    public int? InnerStrip { get; init; }

    /// <summary>Alguém do modelo segura a outra ponta das travessas.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Held => InnerStrip is not null || InnerNodes is { Count: > 0 };
}

/// <summary>
/// Sapata corrida sob parede (formato 69, ADR 0293), com a parede no centro ou rente a uma borda (divisa): sob uma parede de concreto do modelo
/// (<see cref="Wall"/>), a carga sai das reações da base dela; sob alvenaria, é a digitada em <see cref="Dead"/> e <see cref="Live"/>.
/// Só números (m, kN, kN/m²); o cálculo fica em <c>Reacao.Codes.Concrete.Foundations</c>.
/// </summary>
/// <param name="Id">Número da sapata corrida, à parte do das fundações dos pilares.</param>
/// <param name="WallThickness">Espessura da parede (m).</param>
/// <param name="Length">Comprimento da sapata, o da parede (m).</param>
/// <param name="B">Largura da sapata (m).</param>
/// <param name="H">Altura (m).</param>
/// <param name="Cover">Cobrimento nominal da armadura (m).</param>
/// <param name="Fck">f_ck (kN/m²).</param>
/// <param name="SoilPressure">Tensão admissível do solo (kN/m², serviço).</param>
public sealed record StripFooting(int Id, double WallThickness, double Length, double B, double H, double Cover, double Fck, double SoilPressure)
{
    /// <summary>Parede de concreto do modelo (<see cref="Plate"/> do tipo parede) que a sapata recebe; nula = carga digitada.</summary>
    public int? Wall { get; init; }

    /// <summary>Carga permanente característica no topo da sapata, com o peso da parede (kN/m); só sem <see cref="Wall"/>.</summary>
    public double Dead { get; init; }

    /// <summary>Sobrecarga característica (kN/m); só sem <see cref="Wall"/>.</summary>
    public double Live { get; init; }

    /// <summary>Aterro sobre a sapata (m); nulo = sem aterro.</summary>
    public double? FillHeight { get; init; }

    /// <summary>Peso específico do aterro (kN/m³); nulo com altura informada = o padrão de quem calcula (18).</summary>
    public double? FillUnitWeight { get; init; }

    /// <summary>Coeficiente de atrito base–solo μ = tg δ; nulo = não informado.</summary>
    public double? SoilFriction { get; init; }

    /// <summary>Borda em que a parede fica (sapata de divisa).</summary>
    public StripEdge Edge { get; init; }

    /// <summary>Travessas da sapata de divisa; nulas = o solo sozinho equilibra a parede fora do centro.</summary>
    public StripTie? Tie { get; init; }

    /// <summary>Do centro da sapata ao eixo da parede (m), positivo para a esquerda.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double Offset => Edge switch { StripEdge.Left => 1, StripEdge.Right => -1, _ => 0 } * (B - WallThickness) / 2;

    /// <summary>Armadura principal, na largura; com travessas, estribo fechado em volta da sapata. Nula = ainda sem barras.</summary>
    public StripBars? Main { get; init; }

    /// <summary>Armadura de distribuição, ao longo da parede; nula = ainda sem barras.</summary>
    public StripBars? Distribution { get; init; }

    /// <summary>Extremos da base de uma parede do modelo: os pontos mais baixos do contorno.</summary>
    public static (Vector3 From, Vector3 To) BaseOf(Plate wall)
    {
        ArgumentNullException.ThrowIfNull(wall);
        var bottom = wall.Outline.Min(p => p.Z);
        var line = wall.Outline.Where(p => p.Z - bottom < 1e-3).ToList();
        return line.SelectMany(p => line, (a, b) => (a, b)).MaxBy(x => (x.b - x.a).Length);
    }

    /// <summary>A sapata com a espessura e o comprimento que a parede do modelo tem agora; a mesma sob alvenaria.</summary>
    public StripFooting On(StructuralModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Plates.FirstOrDefault(p => p.Id == Wall) is not { } wall || BaseOf(wall) is var (a, b) && !((b - a).Length > 1e-3))
            return this;
        return this with { WallThickness = wall.Thickness, Length = (BaseOf(wall).To - BaseOf(wall).From).Length };
    }

    /// <summary>Confere os valores; devolve os problemas (vazio quando está certo).</summary>
    public IReadOnlyList<string> Validate()
    {
        var what = $"Sapata corrida {Id}";
        var errors = new List<string>();
        void Positive(double value, string name)
        {
            if (!(value > 0) || double.IsInfinity(value))
                errors.Add($"{what}: informe {name} maior que zero.");
        }

        Positive(WallThickness, "a espessura da parede");
        Positive(Length, "o comprimento");
        Positive(B, "a largura");
        Positive(H, "a altura");
        Positive(Cover, "o cobrimento");
        Positive(Fck, "o f_ck");
        Positive(SoilPressure, "a tensão admissível do solo");
        if (B <= WallThickness) errors.Add($"{what}: a largura precisa ser maior que a espessura da parede.");
        if (Cover + 0.01 >= H) errors.Add($"{what}: a altura precisa ser maior que o cobrimento mais 1 cm.");
        if (!(Dead >= 0 && Live >= 0 && double.IsFinite(Dead + Live))) errors.Add($"{what}: a carga da parede não pode ser negativa.");
        if (FillHeight is { } fh && !(fh >= 0 && double.IsFinite(fh)) || FillUnitWeight is { } fw && !(fw > 0 && double.IsFinite(fw)))
            errors.Add($"{what}: a altura do aterro não pode ser negativa e o peso específico do aterro precisa ser maior que zero.");
        if (SoilFriction is { } mu && !(mu > 0 && mu <= 1)) errors.Add($"{what}: o atrito base–solo fica entre 0 e 1.");
        if (!Enum.IsDefined(Edge)) errors.Add($"{what}: borda da parede inválida.");
        if (Tie is { } tie)
        {
            if (Edge == StripEdge.None) errors.Add($"{what}: as travessas são da sapata com a parede na borda.");
            if (!(tie.Spacing > 0 && tie.Span > B && tie.Width > 0 && tie.Height > Cover + 0.05 && double.IsFinite(tie.Spacing + tie.Span + tie.Width + tie.Height)))
                errors.Add($"{what}: confira as travessas: espaçamento, largura e altura maiores que zero, e distância à fundação interna maior que a largura da sapata.");
            if (tie.InnerStrip == Id || tie.InnerStrip is not null && tie.InnerNodes is { Count: > 0 } || tie.InnerNodes is { } inner && inner.Distinct().Count() != inner.Count)
                errors.Add($"{what}: as travessas vão às fundações de pilares, sem repetir, ou a outra sapata corrida.");
            foreach (var bar in tie.Bars ?? [])
                if (!(bar.Diameter > 0 && bar.Count > 0 && bar.Spacing is null or > 0)) errors.Add($"{what}: barras das travessas inválidas.");
        }

        foreach (var bar in new[] { Main, Distribution }.OfType<StripBars>())
            if (!(bar.Diameter > 0 && bar.Spacing > bar.Diameter && double.IsFinite(bar.Spacing))) errors.Add($"{what}: bitola ou espaçamento das barras inválido.");
        return errors;
    }
}
