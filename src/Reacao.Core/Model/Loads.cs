namespace Reacao.Core.Model;

/// <summary>Direção de uma carga aplicada em barra. Para momentos, é o eixo em torno do qual o momento atua.</summary>
public enum LoadDirection
{
    /// <summary>Eixo local x da barra (ao longo do eixo).</summary>
    LocalX,

    /// <summary>Eixo local y da barra.</summary>
    LocalY,

    /// <summary>Eixo local z da barra.</summary>
    LocalZ,

    /// <summary>Eixo global X.</summary>
    GlobalX,

    /// <summary>Eixo global Y.</summary>
    GlobalY,

    /// <summary>Eixo global Z (positivo para cima; gravidade é negativa).</summary>
    GlobalZ,
}

/// <summary>Forças e momentos aplicados diretamente num nó (eixos globais, regra da mão direita).</summary>
public sealed record NodalLoad(
    Node Node,
    double Fx = 0.0,
    double Fy = 0.0,
    double Fz = 0.0,
    double Mx = 0.0,
    double My = 0.0,
    double Mz = 0.0);

/// <summary>
/// Carga uniformemente distribuída ao longo de toda a barra (força por unidade de comprimento).
/// </summary>
/// <param name="Projected">
/// Somente para direções globais: quando verdadeiro, o valor é por unidade de comprimento projetado
/// no plano perpendicular à direção da carga (por exemplo, sobrecarga em cobertura inclinada).
/// </param>
public sealed record MemberUniformLoad(Member Member, LoadDirection Direction, double Value, bool Projected = false)
{
    /// <summary>Item da biblioteca de cargas que deu a carga (formato 74, ADR 0297); nulo = digitada.</summary>
    public LoadSource? Source { get; init; }
}

/// <summary>
/// Carga distribuída com variação linear (trapezoidal ou triangular) num trecho da barra.
/// </summary>
/// <param name="StartValue">Força por unidade de comprimento em <paramref name="StartPosition"/>.</param>
/// <param name="EndValue">Força por unidade de comprimento em <paramref name="EndPosition"/>.</param>
/// <param name="StartPosition">Início do trecho carregado, medido da extremidade inicial da barra.</param>
/// <param name="EndPosition">Fim do trecho carregado; nulo = até o fim da barra.</param>
/// <param name="Projected">Ver <see cref="MemberUniformLoad"/>.</param>
public sealed record MemberDistributedLoad(
    Member Member,
    LoadDirection Direction,
    double StartValue,
    double EndValue,
    double StartPosition = 0.0,
    double? EndPosition = null,
    bool Projected = false)
{
    /// <summary>Item da biblioteca de cargas que deu a carga (formato 74, ADR 0297); nulo = digitada.</summary>
    public LoadSource? Source { get; init; }
}

/// <summary>Força concentrada aplicada na barra a uma distância <paramref name="Position"/> da extremidade inicial.</summary>
public sealed record MemberPointLoad(Member Member, LoadDirection Direction, double Value, double Position);

/// <summary>Momento concentrado aplicado na barra, em torno do eixo <paramref name="Direction"/>.</summary>
public sealed record MemberPointMoment(Member Member, LoadDirection Direction, double Value, double Position);

/// <summary>
/// Momento distribuído com variação linear num trecho da barra (momento por unidade de comprimento),
/// em torno do eixo <paramref name="Direction"/>.
/// </summary>
public sealed record MemberDistributedMoment(
    Member Member,
    LoadDirection Direction,
    double StartValue,
    double EndValue,
    double StartPosition = 0.0,
    double? EndPosition = null);

/// <summary>
/// Variação de temperatura na barra (Martha, seção 4.3.1.2). Usa o coeficiente α do material.
/// </summary>
/// <param name="Uniform">Variação uniforme de temperatura na seção (positiva = aquecimento, a barra tende a alongar).</param>
/// <param name="GradientY">Gradiente de temperatura ao longo do y local (graus por unidade de comprimento; positivo = face +y mais quente).</param>
/// <param name="GradientZ">Gradiente ao longo do z local (positivo = face +z mais quente; numa viga horizontal, a face de cima).</param>
/// <param name="UniformAtEnd">Variação uniforme na extremidade final; nulo = igual a <paramref name="Uniform"/>.
/// Com valor, a variação de temperatura muda linearmente ao longo do eixo da barra.</param>
public sealed record MemberTemperatureLoad(
    Member Member,
    double Uniform,
    double GradientY = 0.0,
    double GradientZ = 0.0,
    double? UniformAtEnd = null);

/// <summary>
/// Variação de comprimento imposta à barra: falta de ajuste, encurtamento de tirante ou protensão por
/// encurtamento. Positivo = a barra livre ficaria mais longa; negativo = mais curta.
/// </summary>
public sealed record MemberElongation(Member Member, double Value);

/// <summary>
/// Deslocamento imposto num apoio (recalque), nos eixos do apoio. Num grau de liberdade fixo, o nó assume o valor.
/// Num grau de liberdade com mola, o valor é o deslocamento do terreno, transmitido ao nó pela mola.
/// </summary>
public sealed record SupportDisplacement(
    Node Node,
    double Ux = 0.0,
    double Uy = 0.0,
    double Uz = 0.0,
    double Rx = 0.0,
    double Ry = 0.0,
    double Rz = 0.0)
{
    /// <summary>Valores na ordem Ux, Uy, Uz, Rx, Ry, Rz.</summary>
    public IReadOnlyList<double> Values => new[] { Ux, Uy, Uz, Rx, Ry, Rz };
}

/// <summary>Caso de carga: conjunto de ações que atuam juntas.</summary>
public sealed class LoadCase
{
    private readonly List<NodalLoad> _nodalLoads = new();
    private readonly List<MemberUniformLoad> _uniformLoads = new();
    private readonly List<MemberDistributedLoad> _distributedLoads = new();
    private readonly List<MemberPointLoad> _pointLoads = new();
    private readonly List<MemberPointMoment> _pointMoments = new();
    private readonly List<MemberDistributedMoment> _distributedMoments = new();
    private readonly List<SupportDisplacement> _supportDisplacements = new();
    private readonly List<MemberTemperatureLoad> _temperatureLoads = new();
    private readonly List<MemberElongation> _elongations = new();
    private readonly List<ShellPressure> _shellPressures = new();
    private readonly List<ShellTemperature> _shellTemperatures = new();
    private readonly List<ShellPointLoad> _shellPointLoads = new();
    private readonly List<ShellEdgeLoad> _shellEdgeLoads = new();
    private readonly List<SolidFaceLoad> _solidFaceLoads = new();
    private readonly List<SolidTemperature> _solidTemperatures = new();
    private readonly List<SolidPressure> _solidPressures = new();
    private readonly List<PlatePressure> _platePressures = new();
    private readonly List<PlateLineLoad> _plateLineLoads = new();
    private readonly List<PanelLoad> _panelLoads = new();
    private readonly List<StairLoad> _stairLoads = new();

    public LoadCase(string name, bool includeSelfWeight = false)
    {
        Name = name;
        IncludeSelfWeight = includeSelfWeight;
    }

    public string Name { get; }

    /// <summary>Descrição livre do caso (o que ele representa), para a tela e o memorial. Vazia por padrão.</summary>
    public string Description
    {
        get => _description;
        set => _description = value ?? string.Empty;
    }

    private string _description = string.Empty;

    /// <summary>Quando verdadeiro, gera o peso próprio de cada barra (γ·A) e de cada casca (γ·t) na direção −Z global.</summary>
    public bool IncludeSelfWeight { get; }

    /// <summary>Fator que multiplica o peso próprio quando <see cref="IncludeSelfWeight"/> é verdadeiro (padrão 1).</summary>
    public double SelfWeightFactor { get; init; } = 1.0;

    /// <summary>Natureza da ação (permanente, variável, vento…). Usada pela camada de normas; o motor não a usa.</summary>
    public LoadNature Nature { get; set; }

    /// <summary>Situação em que a ação variável ocorre: uso normal, ou especial ou de construção.</summary>
    public LoadOccurrence Occurrence { get; set; }

    /// <summary>
    /// Classe da ação para o coeficiente de ponderação γ, pela chave da norma do projeto (por exemplo
    /// <c>pp-metalica</c>). Nulo = a norma escolhe pelo perfil de critérios e pela natureza.
    /// </summary>
    public string? GammaClass { get; set; }

    /// <summary>
    /// Classe da ação variável para os fatores ψ, pela chave da norma do projeto (por exemplo
    /// <c>uso-sem-predominancia</c>). Nulo = a norma escolhe pelo perfil de critérios e pela natureza.
    /// </summary>
    public string? PsiClass { get; set; }

    /// <summary>
    /// Preenchido quando o caso é uma imperfeição global gerada a partir de outro caso. Um caso assim não é uma ação
    /// independente: acompanha o caso de origem nas combinações.
    /// </summary>
    public ImperfectionLink? Imperfection { get; set; }

    /// <summary>Origem do caso de vento gerado (formato 15, ADR 0059); nulo = caso do usuário.</summary>
    public WindCaseOrigin? WindOrigin { get; set; }

    /// <summary>Cor do caso na tela, em <c>#RRGGBB</c> (formato 17, ADR 0241); nula = a cor automática da tela.</summary>
    public string? Color { get; set; }

    /// <summary>
    /// Caso de carga único equivalente a uma combinação: todas as ações dos casos, já multiplicadas pelos
    /// coeficientes. É o que as análises não lineares (2ª ordem, barras de um só sentido, base que descola, grandes
    /// deslocamentos) precisam, porque nelas os resultados dos casos não podem ser somados.
    /// </summary>
    public static LoadCase FromCombination(LoadCombination combination)
    {
        var weight = combination.Terms.Where(t => t.Case.IncludeSelfWeight).Sum(t => t.Factor * t.Case.SelfWeightFactor);
        var merged = new LoadCase(combination.Name, weight != 0) { SelfWeightFactor = weight != 0 ? weight : 1.0 };
        foreach (var (c, f) in combination.Terms)
        {
            foreach (var l in c.NodalLoads)
            {
                merged.Add(new NodalLoad(l.Node, f * l.Fx, f * l.Fy, f * l.Fz, f * l.Mx, f * l.My, f * l.Mz));
            }

            foreach (var l in c.UniformLoads)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.DistributedLoads)
            {
                merged.Add(l with { StartValue = f * l.StartValue, EndValue = f * l.EndValue });
            }

            foreach (var l in c.PointLoads)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.PointMoments)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.DistributedMoments)
            {
                merged.Add(l with { StartValue = f * l.StartValue, EndValue = f * l.EndValue });
            }

            foreach (var l in c.SupportDisplacements)
            {
                merged.Add(new SupportDisplacement(l.Node, f * l.Ux, f * l.Uy, f * l.Uz, f * l.Rx, f * l.Ry, f * l.Rz));
            }

            foreach (var l in c.TemperatureLoads)
            {
                merged.Add(l with { Uniform = f * l.Uniform, GradientY = f * l.GradientY, GradientZ = f * l.GradientZ, UniformAtEnd = l.UniformAtEnd * f });
            }

            foreach (var l in c.Elongations)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.ShellPressures)
            {
                merged.Add(l with { Value = f * l.Value, NodeValues = l.NodeValues?.Select(v => f * v).ToArray() });
            }

            foreach (var l in c.ShellTemperatures)
            {
                merged.Add(l with { Uniform = f * l.Uniform, Gradient = f * l.Gradient });
            }

            foreach (var l in c.ShellPointLoads)
            {
                merged.Add(l with { Force = l.Force * f });
            }

            foreach (var l in c.ShellEdgeLoads)
            {
                merged.Add(l with { Force = l.Force * f, ForceAtEnd = l.ForceAtEnd is { } e ? e * f : null });
            }

            foreach (var l in c.SolidFaceLoads)
            {
                merged.Add(l with { Traction = l.Traction * f });
            }

            foreach (var l in c.SolidTemperatures)
            {
                merged.Add(l with { Uniform = f * l.Uniform });
            }

            foreach (var l in c.SolidPressures)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.PlatePressures)
            {
                merged.Add(l.Times(f));
            }

            foreach (var l in c.PlateLineLoads)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.PanelLoads)
            {
                merged.Add(l with { Value = f * l.Value });
            }

            foreach (var l in c.StairLoads)
            {
                merged.Add(l with { Dead = f * l.Dead, Live = f * l.Live });
            }
        }

        return merged;
    }

    /// <summary>Verdadeiro quando o caso tem alguma carga além do peso próprio.</summary>
    public bool HasAppliedLoads =>
        NodalLoads.Count + UniformLoads.Count + DistributedLoads.Count + PointLoads.Count
        + PointMoments.Count + DistributedMoments.Count + SupportDisplacements.Count + TemperatureLoads.Count
        + Elongations.Count + ShellPressures.Count + ShellTemperatures.Count + ShellPointLoads.Count
        + ShellEdgeLoads.Count + SolidFaceLoads.Count + SolidTemperatures.Count + SolidPressures.Count
        + PlatePressures.Count + PlateLineLoads.Count + PanelLoads.Count + StairLoads.Count > 0;

    public IReadOnlyList<NodalLoad> NodalLoads => _nodalLoads;
    public IReadOnlyList<MemberUniformLoad> UniformLoads => _uniformLoads;
    public IReadOnlyList<MemberDistributedLoad> DistributedLoads => _distributedLoads;
    public IReadOnlyList<MemberPointLoad> PointLoads => _pointLoads;
    public IReadOnlyList<MemberPointMoment> PointMoments => _pointMoments;
    public IReadOnlyList<MemberDistributedMoment> DistributedMoments => _distributedMoments;
    public IReadOnlyList<SupportDisplacement> SupportDisplacements => _supportDisplacements;
    public IReadOnlyList<MemberTemperatureLoad> TemperatureLoads => _temperatureLoads;
    public IReadOnlyList<MemberElongation> Elongations => _elongations;
    public IReadOnlyList<ShellPressure> ShellPressures => _shellPressures;
    public IReadOnlyList<ShellTemperature> ShellTemperatures => _shellTemperatures;
    public IReadOnlyList<ShellPointLoad> ShellPointLoads => _shellPointLoads;
    public IReadOnlyList<ShellEdgeLoad> ShellEdgeLoads => _shellEdgeLoads;
    public IReadOnlyList<SolidFaceLoad> SolidFaceLoads => _solidFaceLoads;
    public IReadOnlyList<SolidTemperature> SolidTemperatures => _solidTemperatures;
    public IReadOnlyList<SolidPressure> SolidPressures => _solidPressures;

    /// <summary>Cargas por área nas placas (formato 7); viram pressões nas cascas geradas no modelo de análise.</summary>
    public IReadOnlyList<PlatePressure> PlatePressures => _platePressures;

    /// <summary>Cargas em linha nas placas (formato 60); viram cargas pontuais nas cascas geradas no modelo de análise.</summary>
    public IReadOnlyList<PlateLineLoad> PlateLineLoads => _plateLineLoads;

    /// <summary>Cargas por área nos panos de carga (formato 7); viram cargas nas barras no modelo de análise.</summary>
    public IReadOnlyList<PanelLoad> PanelLoads => _panelLoads;

    /// <summary>Cargas das escadas (formato 61); viram as reações delas nas vigas e lajes no modelo de análise.</summary>
    public IReadOnlyList<StairLoad> StairLoads => _stairLoads;

    public LoadCase Add(PlatePressure pressure)
    {
        ArgumentNullException.ThrowIfNull(pressure);
        _platePressures.Add(pressure);
        return this;
    }

    public LoadCase Add(StairLoad load)
    {
        ArgumentNullException.ThrowIfNull(load);
        _stairLoads.Add(load);
        return this;
    }

    public LoadCase Add(PlateLineLoad load)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (!(load.Length > 1e-6) || !double.IsFinite(load.Value))
        {
            throw new ArgumentException($"A carga em linha da placa {load.Plate} precisa de comprimento e de valor finito.", nameof(load));
        }

        _plateLineLoads.Add(load);
        return this;
    }

    public LoadCase Add(PanelLoad load)
    {
        ArgumentNullException.ThrowIfNull(load);
        if (load.Direction is not (LoadDirection.GlobalX or LoadDirection.GlobalY or LoadDirection.GlobalZ or LoadDirection.LocalZ))
        {
            throw new ArgumentException("A carga do pano precisa estar numa direção global ou na normal do pano (z local).", nameof(load));
        }

        _panelLoads.Add(load);
        return this;
    }

    /// <summary>Tira do caso as cargas de placa e de pano (o modelo de análise as troca por cargas nas cascas e barras).</summary>
    /// <summary>Troca uma carga nodal do caso (modelo de análise); a carga sem componente nenhuma sai.</summary>
    internal void ReplaceNodalLoad(NodalLoad old, NodalLoad replacement)
    {
        var i = _nodalLoads.IndexOf(old);
        if (replacement is { Fx: 0, Fy: 0, Fz: 0, Mx: 0, My: 0, Mz: 0 })
        {
            _nodalLoads.RemoveAt(i);
        }
        else
        {
            _nodalLoads[i] = replacement;
        }
    }

    internal void ClearAreaLoads()
    {
        _platePressures.Clear();
        _plateLineLoads.Clear();
        _stairLoads.Clear();
        _panelLoads.Clear();
    }

    /// <summary>
    /// Troca as cargas da barra <paramref name="old"/> pelas mesmas cargas nos trechos dados (modelo de análise, ADR
    /// 0050). Cada trecho cobre a fração [T0, T1] da barra deformável antiga; as posições são convertidas pela fração,
    /// os valores interpolados nos trechos parciais e o alongamento imposto repartido pelo comprimento.
    /// </summary>
    internal void ReplaceMember(Member old, IReadOnlyList<(Member Piece, double T0, double T1)> pieces)
    {
        var length = old.Length;
        double Fraction(double x) => x / length;
        double Local((Member Piece, double T0, double T1) p, double t) => (t - p.T0) / (p.T1 - p.T0) * p.Piece.Length;
        double Lerp(double a, double b, double s) => a + (b - a) * s;
        (Member Piece, double T0, double T1) At(double t) =>
            pieces.FirstOrDefault(p => t >= p.T0 - 1e-12 && t <= p.T1 + 1e-12) is { Piece: not null } found ? found : pieces[^1];

        IEnumerable<(Member Piece, double A, double B, double Va, double Vb)> Clip(double a, double b, double va, double vb)
        {
            var ta = Fraction(a);
            var tb = Fraction(b);
            foreach (var p in pieces)
            {
                var lo = Math.Max(ta, p.T0);
                var hi = Math.Min(tb, p.T1);
                if (hi - lo <= 1e-12)
                {
                    continue;
                }

                yield return (p.Piece, Local(p, lo), Math.Min(Local(p, hi), p.Piece.Length),
                    Lerp(va, vb, (lo - ta) / (tb - ta)), Lerp(va, vb, (hi - ta) / (tb - ta)));
            }
        }

        // De uma vez por lista: retirar carga por carga percorria a lista inteira em cada uma (com vento em panos são
        // dezenas de milhares de trechos por caso, e a divisão das vigas de um prédio levava 10 s).
        void Swap<T>(List<T> loads, Func<T, Member> member, Func<T, IEnumerable<T>> parts)
        {
            var mine = loads.Where(l => member(l) == old).ToList();
            if (mine.Count > 0)
            {
                loads.RemoveAll(l => member(l) == old);
                loads.AddRange(mine.SelectMany(parts));
            }
        }

        Swap(_uniformLoads, l => l.Member, l => pieces.Select(p => l with { Member = p.Piece }));
        Swap(_distributedLoads, l => l.Member, l => Clip(l.StartPosition, l.EndPosition ?? length, l.StartValue, l.EndValue)
            .Select(c => l with { Member = c.Piece, StartPosition = c.A, EndPosition = c.B, StartValue = c.Va, EndValue = c.Vb }));
        Swap(_distributedMoments, l => l.Member, l => Clip(l.StartPosition, l.EndPosition ?? length, l.StartValue, l.EndValue)
            .Select(c => l with { Member = c.Piece, StartPosition = c.A, EndPosition = c.B, StartValue = c.Va, EndValue = c.Vb }));
        for (var i = 0; i < _pointLoads.Count; i++)
        {
            if (_pointLoads[i] is var l && l.Member == old)
            {
                var p = At(Fraction(l.Position));
                _pointLoads[i] = l with { Member = p.Piece, Position = Math.Clamp(Local(p, Fraction(l.Position)), 0, p.Piece.Length) };
            }
        }

        for (var i = 0; i < _pointMoments.Count; i++)
        {
            if (_pointMoments[i] is var l && l.Member == old)
            {
                var p = At(Fraction(l.Position));
                _pointMoments[i] = l with { Member = p.Piece, Position = Math.Clamp(Local(p, Fraction(l.Position)), 0, p.Piece.Length) };
            }
        }

        Swap(_temperatureLoads, l => l.Member, l => pieces.Select(p => l with
        {
            Member = p.Piece,
            Uniform = Lerp(l.Uniform, l.UniformAtEnd ?? l.Uniform, p.T0),
            UniformAtEnd = l.UniformAtEnd is null ? null : Lerp(l.Uniform, l.UniformAtEnd.Value, p.T1),
        }));
        Swap(_elongations, l => l.Member, l => pieces.Select(p => l with { Member = p.Piece, Value = l.Value * (p.T1 - p.T0) }));
    }

    public LoadCase Add(SolidPressure pressure)
    {
        if (pressure.Face < 0 || pressure.Face >= pressure.Solid.Faces.Count)
        {
            throw new ArgumentException($"O sólido {pressure.Solid.Id} não tem a face {pressure.Face}.", nameof(pressure));
        }

        _solidPressures.Add(pressure);
        return this;
    }

    public LoadCase Add(SolidTemperature temperature)
    {
        _solidTemperatures.Add(temperature);
        return this;
    }

    public LoadCase Add(SolidFaceLoad load)
    {
        if (load.Face < 0 || load.Face >= load.Solid.Faces.Count)
        {
            throw new ArgumentException($"O sólido {load.Solid.Id} não tem a face {load.Face}.", nameof(load));
        }

        _solidFaceLoads.Add(load);
        return this;
    }

    public LoadCase Add(NodalLoad load)
    {
        _nodalLoads.Add(load);
        return this;
    }

    public LoadCase Add(MemberUniformLoad load)
    {
        _uniformLoads.Add(load);
        return this;
    }

    public LoadCase Add(MemberDistributedLoad load)
    {
        EnsureRange(load.Member, load.StartPosition, load.EndPosition);
        _distributedLoads.Add(load.EndPosition > load.Member.Length ? load with { EndPosition = null } : load);
        return this;
    }

    public LoadCase Add(MemberPointLoad load)
    {
        EnsurePosition(load.Member, load.Position);
        _pointLoads.Add(load.Position > load.Member.Length ? load with { Position = load.Member.Length } : load);
        return this;
    }

    public LoadCase Add(MemberPointMoment load)
    {
        EnsurePosition(load.Member, load.Position);
        _pointMoments.Add(load.Position > load.Member.Length ? load with { Position = load.Member.Length } : load);
        return this;
    }

    public LoadCase Add(MemberDistributedMoment load)
    {
        EnsureRange(load.Member, load.StartPosition, load.EndPosition);
        _distributedMoments.Add(load.EndPosition > load.Member.Length ? load with { EndPosition = null } : load);
        return this;
    }

    public LoadCase Add(MemberTemperatureLoad load)
    {
        _temperatureLoads.Add(load);
        return this;
    }

    public LoadCase Add(MemberElongation elongation)
    {
        _elongations.Add(elongation);
        return this;
    }

    public LoadCase Add(ShellTemperature temperature)
    {
        _shellTemperatures.Add(temperature);
        return this;
    }

    public LoadCase Add(ShellEdgeLoad load)
    {
        if (load.Edge < 0 || load.Edge >= load.Shell.Nodes.Count)
        {
            throw new ArgumentException($"A casca {load.Shell.Id} não tem o lado {load.Edge}.", nameof(load));
        }

        _shellEdgeLoads.Add(load);
        return this;
    }

    /// <summary>
    /// Carga em linha (força por unidade de comprimento, eixos globais) sobre os lados dos elementos que caem no
    /// segmento de <paramref name="start"/> a <paramref name="end"/>: parede sobre a laje, carga de borda. A linha
    /// precisa coincidir com lados da malha em todo o comprimento; um lado comum a dois elementos é carregado uma vez.
    /// </summary>
    public LoadCase AddLineLoad(IEnumerable<ShellElement> shells, Vector3 start, Vector3 end, Vector3 forcePerLength, double tolerance = 1e-6)
    {
        var axis = end - start;
        var length = axis.Length;
        if (length <= tolerance)
        {
            throw new ArgumentException("A linha de carga precisa de comprimento.");
        }

        double? Station(Node n)
        {
            var p = new Vector3(n.X, n.Y, n.Z) - start;
            var t = Vector3.Dot(p, axis) / (length * length);
            return t >= -tolerance / length && t <= 1 + tolerance / length && (p - axis * t).Length <= tolerance ? t : null;
        }

        var seen = new HashSet<(int, int)>();
        var found = new List<ShellEdgeLoad>();
        var covered = 0.0;
        foreach (var shell in shells)
        {
            var count = shell.Nodes.Count;
            for (var edge = 0; edge < count; edge++)
            {
                var a = shell.Nodes[edge];
                var b = shell.Nodes[(edge + 1) % count];
                if (Station(a) is not { } ta || Station(b) is not { } tb || !seen.Add((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id))))
                {
                    continue;
                }

                covered += Math.Abs(tb - ta) * length;
                found.Add(new ShellEdgeLoad(shell, edge, forcePerLength));
            }
        }

        if (Math.Abs(covered - length) > 10 * tolerance)
        {
            throw new ArgumentException(
                $"A linha de carga precisa coincidir com lados da malha: só {covered:G6} de {length:G6} de comprimento caem sobre lados de elementos.");
        }

        _shellEdgeLoads.AddRange(found);
        return this;
    }

    public LoadCase Add(ShellPointLoad load)
    {
        _shellPointLoads.Add(load);
        return this;
    }

    /// <summary>
    /// Pressão hidrostática (água, solo em repouso) nos elementos dados: p = <paramref name="unitWeight"/> × profundidade
    /// abaixo da cota <paramref name="surfaceZ"/>, nula acima dela, normal a cada elemento. Positiva no sentido de +z
    /// local; use <paramref name="againstNormal"/> quando o líquido está do lado +z e empurra para −z.
    /// Num elemento cortado pela superfície a pressão é interpolada entre os nós (aproximação que some com a malha).
    /// </summary>
    public LoadCase AddHydrostatic(IEnumerable<ShellElement> shells, double unitWeight, double surfaceZ, bool againstNormal = false)
    {
        var sign = againstNormal ? -1.0 : 1.0;
        foreach (var shell in shells)
        {
            var values = shell.Nodes.Select(n => sign * unitWeight * Math.Max(0.0, surfaceZ - n.Z)).ToArray();
            if (values.Any(v => v != 0))
            {
                _shellPressures.Add(new ShellPressure(shell, 0.0) { NodeValues = values });
            }
        }

        return this;
    }

    public LoadCase Add(ShellPressure pressure)
    {
        _shellPressures.Add(pressure);
        return this;
    }

    public LoadCase Add(SupportDisplacement displacement)
    {
        _supportDisplacements.Add(displacement);
        return this;
    }

    /// <summary>
    /// Folga da carga além da ponta (0,1 mm, a mesma distância em que dois pontos são o mesmo nó): a barra girada ou unida a
    /// outro nó muda de comprimento nessa ordem, e a carga dela vai até a ponta.
    /// </summary>
    private const double EndTolerance = 1e-4;

    private static void EnsurePosition(Member member, double position)
    {
        if (position < 0 || position > member.Length + EndTolerance)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "A posição da carga precisa estar dentro da barra.");
        }
    }

    private static void EnsureRange(Member member, double start, double? end)
    {
        var length = member.Length;
        var b = end ?? length;
        if (start < 0 || b > length + EndTolerance || Math.Min(b, length) <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(start),
                "O trecho carregado precisa estar dentro da barra e ter comprimento positivo.");
        }
    }
}
