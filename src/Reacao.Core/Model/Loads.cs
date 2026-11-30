namespace Reacao.Core.Model;

/// <summary>Direção de uma carga aplicada em barra.</summary>
public enum LoadDirection
{
    /// <summary>Eixo local x da barra (ao longo do eixo).</summary>
    LocalX,

    /// <summary>Eixo local y da barra (perpendicular, anti-horário a partir de x).</summary>
    LocalY,

    /// <summary>Eixo global X.</summary>
    GlobalX,

    /// <summary>Eixo global Y (positivo para cima; gravidade é negativa).</summary>
    GlobalY,
}

/// <summary>Força e momento aplicados diretamente num nó (eixos globais, momento anti-horário positivo).</summary>
public sealed record NodalLoad(Node Node, double Fx, double Fy, double Mz = 0.0);

/// <summary>
/// Carga uniformemente distribuída ao longo de toda a barra (força por unidade de comprimento).
/// </summary>
/// <param name="Projected">
/// Somente para direções globais: quando verdadeiro, o valor é por unidade de comprimento projetado
/// (perpendicular à direção da carga), como sobrecarga em telhado inclinado.
/// </param>
public sealed record MemberUniformLoad(Member Member, LoadDirection Direction, double Value, bool Projected = false);

/// <summary>Força concentrada aplicada na barra a uma distância <paramref name="Position"/> do nó inicial.</summary>
public sealed record MemberPointLoad(Member Member, LoadDirection Direction, double Value, double Position);

/// <summary>Caso de carga: conjunto de ações que atuam juntas.</summary>
public sealed class LoadCase
{
    private readonly List<NodalLoad> _nodalLoads = new();
    private readonly List<MemberUniformLoad> _uniformLoads = new();
    private readonly List<MemberPointLoad> _pointLoads = new();

    public LoadCase(string name, bool includeSelfWeight = false)
    {
        Name = name;
        IncludeSelfWeight = includeSelfWeight;
    }

    public string Name { get; }

    /// <summary>Quando verdadeiro, gera o peso próprio (γ·A) de cada barra na direção −Y global.</summary>
    public bool IncludeSelfWeight { get; }

    public IReadOnlyList<NodalLoad> NodalLoads => _nodalLoads;
    public IReadOnlyList<MemberUniformLoad> UniformLoads => _uniformLoads;
    public IReadOnlyList<MemberPointLoad> PointLoads => _pointLoads;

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

    public LoadCase Add(MemberPointLoad load)
    {
        if (load.Position < 0 || load.Position > load.Member.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(load), "A posição da carga concentrada precisa estar dentro da barra.");
        }

        _pointLoads.Add(load);
        return this;
    }
}
