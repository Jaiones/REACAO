namespace Reacao.Core.Model;

/// <summary>Comportamento estrutural da barra.</summary>
public enum MemberBehavior
{
    /// <summary>Barra de pórtico: esforço normal, cortante e momento.</summary>
    Frame,

    /// <summary>Barra de treliça: rotuladas nas duas extremidades (só esforço normal sob cargas nodais).</summary>
    Truss,
}

/// <summary>
/// Barra entre dois nós. O eixo local x vai do nó inicial (I) para o final (J);
/// o eixo local y é o eixo x girado 90° no sentido anti-horário.
/// </summary>
public sealed class Member
{
    public Member(
        int id,
        Node start,
        Node end,
        Section section,
        Material material,
        MemberBehavior behavior = MemberBehavior.Frame,
        bool releaseMomentAtStart = false,
        bool releaseMomentAtEnd = false)
    {
        Id = id;
        Start = start;
        End = end;
        Section = section;
        Material = material;
        Behavior = behavior;
        ReleaseMomentAtStart = releaseMomentAtStart;
        ReleaseMomentAtEnd = releaseMomentAtEnd;
    }

    public int Id { get; }
    public Node Start { get; }
    public Node End { get; }
    public Section Section { get; }
    public Material Material { get; }
    public MemberBehavior Behavior { get; }

    /// <summary>Rótula (liberação de momento) na extremidade inicial.</summary>
    public bool ReleaseMomentAtStart { get; }

    /// <summary>Rótula (liberação de momento) na extremidade final.</summary>
    public bool ReleaseMomentAtEnd { get; }

    /// <summary>Verdadeiro quando a extremidade inicial não transmite momento.</summary>
    public bool IsMomentFreeAtStart => Behavior == MemberBehavior.Truss || ReleaseMomentAtStart;

    /// <summary>Verdadeiro quando a extremidade final não transmite momento.</summary>
    public bool IsMomentFreeAtEnd => Behavior == MemberBehavior.Truss || ReleaseMomentAtEnd;

    public double Length
    {
        get
        {
            var dx = End.X - Start.X;
            var dy = End.Y - Start.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }

    /// <summary>Cosseno diretor do eixo local x em relação ao X global.</summary>
    public double Cos => (End.X - Start.X) / Length;

    /// <summary>Seno diretor do eixo local x em relação ao X global.</summary>
    public double Sin => (End.Y - Start.Y) / Length;

    public override string ToString() => $"B{Id} (N{Start.Id} → N{End.Id})";
}
