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
public sealed record MemberUniformLoad(Member Member, LoadDirection Direction, double Value, bool Projected = false);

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
    bool Projected = false);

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

    public LoadCase(string name, bool includeSelfWeight = false)
    {
        Name = name;
        IncludeSelfWeight = includeSelfWeight;
    }

    public string Name { get; }

    /// <summary>Quando verdadeiro, gera o peso próprio de cada barra (γ·A) e de cada casca (γ·t) na direção −Z global.</summary>
    public bool IncludeSelfWeight { get; }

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
        _distributedLoads.Add(load);
        return this;
    }

    public LoadCase Add(MemberPointLoad load)
    {
        EnsurePosition(load.Member, load.Position);
        _pointLoads.Add(load);
        return this;
    }

    public LoadCase Add(MemberPointMoment load)
    {
        EnsurePosition(load.Member, load.Position);
        _pointMoments.Add(load);
        return this;
    }

    public LoadCase Add(MemberDistributedMoment load)
    {
        EnsureRange(load.Member, load.StartPosition, load.EndPosition);
        _distributedMoments.Add(load);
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

    private static void EnsurePosition(Member member, double position)
    {
        if (position < 0 || position > member.Length * (1 + 1e-12))
        {
            throw new ArgumentOutOfRangeException(nameof(position), "A posição da carga precisa estar dentro da barra.");
        }
    }

    private static void EnsureRange(Member member, double start, double? end)
    {
        var length = member.Length;
        var b = end ?? length;
        if (start < 0 || b > length * (1 + 1e-12) || b <= start)
        {
            throw new ArgumentOutOfRangeException(nameof(start),
                "O trecho carregado precisa estar dentro da barra e ter comprimento positivo.");
        }
    }
}
