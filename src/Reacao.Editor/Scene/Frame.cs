namespace Reacao.Editor.Scene;

/// <summary>
/// Faixa da vista: o que está entre <see cref="Min"/> e <see cref="Max"/> ao longo de <see cref="Normal"/> é desenhado
/// normalmente; o resto vira "fantasma" (linha apagada) ou some. Planta usa Z; elevação, Y; corte, X.
/// </summary>
public sealed record ViewRange(Vec3 Normal, double Min, double Max)
{
    public const double Tolerance = 1e-4;

    public bool Contains(Vec3 p)
    {
        var d = Vec3.Dot(p, Normal);
        return d >= Min - Tolerance && d <= Max + Tolerance;
    }

    /// <summary>Faixa de um único plano (um nível, um pórtico).</summary>
    public static ViewRange At(Vec3 normal, double value) => new(normal, value, value);
}

/// <summary>Plano de trabalho para a grade: origem e dois eixos unitários no plano.</summary>
public sealed record WorkPlane(Vec3 Origin, Vec3 AxisA, Vec3 AxisB)
{
    public Vec3 Normal => Vec3.Cross(AxisA, AxisB).Normalized();

    public static WorkPlane Horizontal(double z) => new(new Vec3(0, 0, z), Vec3.UnitX, Vec3.UnitY);

    /// <summary>Plano vertical X–Z em Y dado (elevação).</summary>
    public static WorkPlane FrontAt(double y) => new(new Vec3(0, y, 0), Vec3.UnitX, Vec3.UnitZ);

    /// <summary>Plano vertical Y–Z em X dado (corte).</summary>
    public static WorkPlane SideAt(double x) => new(new Vec3(x, 0, 0), Vec3.UnitY, Vec3.UnitZ);
}

/// <summary>O que entra no desenho (estado só de tela).</summary>
public sealed record DisplayOptions
{
    /// <summary>Barras em perfil real (extrudadas); desligado, só o eixo.</summary>
    public bool ShowProfiles { get; init; } = true;

    public bool ShowSupports { get; init; } = true;

    public bool ShowNodeNumbers { get; init; }

    public bool ShowGrid { get; init; } = true;

    /// <summary>Elementos fora da faixa da vista aparecem apagados (senão somem).</summary>
    public bool ShowGhosts { get; init; } = true;

    public ViewRange? Range { get; init; }

    /// <summary>Plano da grade; nulo usa o horizontal na cota mais baixa do modelo.</summary>
    public WorkPlane? GridPlane { get; init; }
}

public enum LineKind
{
    Member,
    Ghost,
    Grid,
    GridMajor,
}

public enum FaceKind
{
    Member,
    Shell,
}

/// <summary>Primitiva do corpo do desenho, ordenada pela profundidade (pintor: de trás para a frente).</summary>
public abstract record BodyPrim(double Depth);

/// <summary>Face plana sombreada (0 = escura, 1 = clara). <see cref="Holes"/> usa a regra par-ímpar.</summary>
public sealed record FacePrim(Vec2[] Points, double Shade, FaceKind Kind, int Id, double Depth, IReadOnlyList<Vec2[]>? Holes = null) : BodyPrim(Depth);

public sealed record LinePrim(Vec2 A, Vec2 B, LineKind Kind, int Id, double Depth) : BodyPrim(Depth);

public sealed record NodePrim(Vec2 P, int Id, bool InRange);

/// <summary>Símbolo de apoio; <see cref="Down"/> é a direção de −Z na tela (zero quando Z aponta para o olho).</summary>
public sealed record SupportPrim(Vec2 P, SupportKind Kind, Vec2 Down, int NodeId);

public sealed record LabelPrim(Vec2 P, string Text);

/// <summary>Elemento atingido por um clique.</summary>
public enum PickKind
{
    Node,
    Member,
}

public readonly record struct PickHit(PickKind Kind, int Id);

/// <summary>
/// Um quadro pronto para pintar: grade de fundo, corpo ordenado de trás para a frente, nós, apoios e rótulos,
/// tudo em pixels. Também responde a cliques (<see cref="Pick"/>).
/// </summary>
public sealed class Frame
{
    public required double Width { get; init; }

    public required double Height { get; init; }

    public required DisplayOptions Options { get; init; }

    public IReadOnlyList<LinePrim> Grid { get; init; } = [];

    public IReadOnlyList<BodyPrim> Body { get; init; } = [];

    public IReadOnlyList<NodePrim> Nodes { get; init; } = [];

    public IReadOnlyList<SupportPrim> Supports { get; init; } = [];

    public IReadOnlyList<LabelPrim> Labels { get; init; } = [];

    /// <summary>Eixos das barras na tela (para o clique), só os dentro da faixa.</summary>
    public IReadOnlyList<(Vec2 A, Vec2 B, int Id)> MemberAxes { get; init; } = [];

    /// <summary>Passo da grade em metros (zero sem grade).</summary>
    public double GridStep { get; init; }

    /// <summary>
    /// Elemento sob o ponto: o nó mais próximo dentro da tolerância e, se não houver, a barra mais próxima.
    /// Só o que está dentro da faixa da vista responde.
    /// </summary>
    public PickHit? Pick(Vec2 p, double tolerance = 6)
    {
        NodePrim? bestNode = null;
        var bestD = tolerance;
        foreach (var n in Nodes)
        {
            if (!n.InRange)
                continue;
            var d = (n.P - p).Length;
            if (d <= bestD)
            {
                bestD = d;
                bestNode = n;
            }
        }

        if (bestNode is not null)
            return new PickHit(PickKind.Node, bestNode.Id);

        int? bestMember = null;
        bestD = tolerance;
        foreach (var (a, b, id) in MemberAxes)
        {
            var d = Vec2.DistanceToSegment(p, a, b);
            if (d <= bestD)
            {
                bestD = d;
                bestMember = id;
            }
        }

        return bestMember is { } m ? new PickHit(PickKind.Member, m) : null;
    }
}
