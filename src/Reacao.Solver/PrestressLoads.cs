using Reacao.Core.Model;

namespace Reacao.Solver;

/// <summary>
/// Cabo de protensão pós-tracionado numa barra. O traçado é uma poligonal de pontos (posição ao longo da barra,
/// excentricidade no eixo z local, positiva para o lado +z). A força cai ao longo do cabo pelo atrito:
/// P(x) = P₀·e^−(μ·Σα + k·x), com Σα a soma dos desvios angulares e x a distância à ancoragem ativa
/// (ABNT NBR 6118:2023, item 9.6.3.3.2.2).
/// </summary>
public sealed record PrestressTendon(Member Member, double JackingForce, IReadOnlyList<(double Position, double Eccentricity)> Profile)
{
    /// <summary>Coeficiente de atrito aparente μ entre cabo e bainha (por radiano).</summary>
    public double CurvatureFriction { get; init; }

    /// <summary>Coeficiente de perda por desvio não intencional k, por unidade de comprimento (na NBR 6118, k = 0,01·μ por metro).</summary>
    public double Wobble { get; init; }

    /// <summary>Extremidade em que o macaco atua.</summary>
    public MemberEnd JackingEnd { get; init; } = MemberEnd.Start;

    /// <summary>Outras perdas imediatas de força, iguais ao longo do cabo (encurtamento elástico, acomodação da ancoragem).</summary>
    public double OtherLosses { get; init; }

    /// <summary>
    /// Excentricidade no eixo y local em cada ponto do traçado (mesma quantidade de pontos de
    /// <see cref="Profile"/>); nulo quando o cabo fica no plano x–z da barra.
    /// </summary>
    public IReadOnlyList<double>? LateralProfile { get; init; }

    /// <summary>
    /// Barras seguintes, em sequência e alinhadas, pelas quais o cabo continua: as posições do traçado passam a ser
    /// medidas desde o início da primeira barra, e o atrito se acumula de uma ponta à outra do conjunto.
    /// </summary>
    public IReadOnlyList<Member>? Continuation { get; init; }

    /// <summary>Traçado parabólico pelas excentricidades do início, do meio e do fim da barra.</summary>
    public static PrestressTendon Parabolic(
        Member member, double jackingForce, double atStart, double atMiddle, double atEnd, int segments = 48)
    {
        var l = member.Length;
        var points = new List<(double, double)>();
        for (var i = 0; i <= segments; i++)
        {
            var t = (double)i / segments;
            // Polinômios de Lagrange em t = 0, 1/2 e 1.
            var e = atStart * 2 * (t - 0.5) * (t - 1) - atMiddle * 4 * t * (t - 1) + atEnd * 2 * t * (t - 0.5);
            points.Add((t * l, e));
        }

        return new PrestressTendon(member, jackingForce, points);
    }
}

/// <summary>
/// Protensão por cargas equivalentes: o cabo é retirado e substituído pelas forças que exerce sobre a barra — a
/// força de ancoragem em cada ponta e, em cada ponto do traçado, a diferença vetorial das trações dos dois trechos
/// vizinhos (força de desvio e atrito), aplicadas na excentricidade do cabo. O conjunto é autoequilibrado.
/// Referências: Lin e Burns, Design of Prestressed Concrete Structures (método das cargas equivalentes);
/// ABNT NBR 6118:2023, itens 9.6.3.3.2.2 (perdas por atrito) e 11.3.3.5 (ação da protensão).
/// </summary>
public static class PrestressLoads
{
    /// <summary>
    /// Acrescenta ao caso de carga as cargas equivalentes do cabo e devolve a força no cabo em cada trecho do traçado.
    /// O traçado é uma poligonal no espaço local da barra (x, y, z); em cada ponto entra a diferença vetorial das
    /// trações dos trechos vizinhos e o momento da excentricidade, e × F. Vários cabos na mesma barra são várias
    /// chamadas no mesmo caso de carga.
    /// </summary>
    public static IReadOnlyList<double> AddTo(LoadCase loadCase, PrestressTendon tendon)
    {
        var points = tendon.Profile;
        if (points.Count < 2)
        {
            throw new ArgumentException("O traçado do cabo precisa de pelo menos dois pontos.", nameof(tendon));
        }

        var lateral = tendon.LateralProfile;
        if (lateral is not null && lateral.Count != points.Count)
        {
            throw new ArgumentException("A excentricidade lateral precisa de um valor por ponto do traçado.", nameof(tendon));
        }

        var members = new List<Member> { tendon.Member };
        if (tendon.Continuation is not null)
        {
            members.AddRange(tendon.Continuation);
        }

        var n = points.Count - 1;
        var tx = new double[n];
        var ty = new double[n];
        var tz = new double[n];
        var length = new double[n];
        for (var j = 0; j < n; j++)
        {
            var dx = points[j + 1].Position - points[j].Position;
            var dy = lateral is null ? 0.0 : lateral[j + 1] - lateral[j];
            var dz = points[j + 1].Eccentricity - points[j].Eccentricity;
            if (dx <= 0)
            {
                throw new ArgumentException("As posições do traçado precisam ser crescentes.", nameof(tendon));
            }

            length[j] = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            tx[j] = dx / length[j];
            ty[j] = dy / length[j];
            tz[j] = dz / length[j];
        }

        // Força em cada trecho, a partir da ancoragem ativa: desvio acumulado até o meio do trecho.
        var force = new double[n];
        var order = tendon.JackingEnd == MemberEnd.Start ? Enumerable.Range(0, n) : Enumerable.Range(0, n).Reverse();
        double deviation = 0, distance = 0;
        int? previous = null;
        foreach (var j in order)
        {
            if (previous is { } p)
            {
                var cos = tx[j] * tx[p] + ty[j] * ty[p] + tz[j] * tz[p];
                deviation += Math.Acos(Math.Clamp(cos, -1, 1));
                distance += 0.5 * length[p];
            }

            distance += 0.5 * length[j];
            force[j] = tendon.JackingForce * Math.Exp(-(tendon.CurvatureFriction * deviation + tendon.Wobble * distance))
                - tendon.OtherLosses;
            previous = j;
        }

        var total = members.Sum(m => m.Length);
        for (var i = 0; i <= n; i++)
        {
            // Força do cabo sobre a barra no ponto i: tração do trecho seguinte menos a do anterior.
            var fx = (i < n ? force[i] * tx[i] : 0.0) - (i > 0 ? force[i - 1] * tx[i - 1] : 0.0);
            var fy = (i < n ? force[i] * ty[i] : 0.0) - (i > 0 ? force[i - 1] * ty[i - 1] : 0.0);
            var fz = (i < n ? force[i] * tz[i] : 0.0) - (i > 0 ? force[i - 1] * tz[i - 1] : 0.0);
            var (position, ez) = points[i];
            var ey = lateral is null ? 0.0 : lateral[i];
            if (position < -1e-9 * total || position > total * (1 + 1e-9))
            {
                throw new ArgumentException("O traçado do cabo sai do comprimento das barras.", nameof(tendon));
            }

            // Barra que contém o ponto e posição dentro dela.
            var member = members[0];
            var local = position;
            for (var k = 0; k < members.Count; k++)
            {
                member = members[k];
                if (local <= member.Length * (1 + 1e-12) || k == members.Count - 1)
                {
                    break;
                }

                local -= member.Length;
            }

            local = Math.Clamp(local, 0, member.Length);
            Add(new MemberPointLoad(member, LoadDirection.LocalX, fx, local), fx);
            Add(new MemberPointLoad(member, LoadDirection.LocalY, fy, local), fy);
            Add(new MemberPointLoad(member, LoadDirection.LocalZ, fz, local), fz);
            var mx = ey * fz - ez * fy;
            var my = ez * fx;
            var mz = -ey * fx;
            AddMoment(LoadDirection.LocalX, mx);
            AddMoment(LoadDirection.LocalY, my);
            AddMoment(LoadDirection.LocalZ, mz);

            void Add(MemberPointLoad load, double value)
            {
                if (value != 0 || load.Direction != LoadDirection.LocalY)
                {
                    loadCase.Add(load);
                }
            }

            void AddMoment(LoadDirection direction, double value)
            {
                if (value != 0 || direction == LoadDirection.LocalY)
                {
                    loadCase.Add(new MemberPointMoment(member, direction, value, local));
                }
            }
        }

        return force;
    }
}
