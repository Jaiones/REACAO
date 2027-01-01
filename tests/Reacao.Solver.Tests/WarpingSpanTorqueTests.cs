using Reacao.Core.Model;
using Xunit;

namespace Reacao.Solver.Tests;

/// <summary>
/// Torque no vão de barra com o empenamento impedido: a divisão entre as pontas sai da torção não uniforme de Vlasov, e não
/// da distância (Saint-Venant). Referência independente: a analogia da torção de Vlasov com a viga tracionada
/// (E·Cw·φ⁗ − G·J·φ″ = m, McGuire, Gallagher e Ziemian, Matrix Structural Analysis, 2. ed., 2000, seç. 7.3), com φ como
/// flecha, E·Cw como rigidez à flexão, G·J como tração e o empenamento impedido como engaste, resolvida aqui por 400
/// elementos de viga com rigidez geométrica.
/// </summary>
public class WarpingSpanTorqueTests
{
    private const double E = 29000, G = E / 2.6, L = 136, J = 3.02, Cw = 5380; // W14×68 do Exemplo 7.5 (kip e pol.)

    /// <summary>Parte do torque T a α·L que vai à ponta inicial pela viga tracionada equivalente.</summary>
    private static double Reference(double alpha, bool start, bool end, double gj = G * J, double eiw = E * Cw)
    {
        const int n = 400;
        var h = L / n;
        var size = 2 * (n + 1);
        var k = new double[size, size];
        double[,] bend = { { 12, 6 * h, -12, 6 * h }, { 6 * h, 4 * h * h, -6 * h, 2 * h * h }, { -12, -6 * h, 12, -6 * h }, { 6 * h, 2 * h * h, -6 * h, 4 * h * h } };
        double[,] geo = { { 36, 3 * h, -36, 3 * h }, { 3 * h, 4 * h * h, -3 * h, -h * h }, { -36, -3 * h, 36, -3 * h }, { 3 * h, -h * h, -3 * h, 4 * h * h } };
        for (var e = 0; e < n; e++)
            for (var i = 0; i < 4; i++)
                for (var j = 0; j < 4; j++)
                    k[2 * e + i, 2 * e + j] += eiw / (h * h * h) * bend[i, j] + gj / (30 * h) * geo[i, j];
        var f = new double[size];
        f[2 * (int)Math.Round(alpha * n)] = 1;
        var fixedDofs = new List<int> { 0, 2 * n };
        if (start) fixedDofs.Add(1);
        if (end) fixedDofs.Add(2 * n + 1);
        var free = Enumerable.Range(0, size).Except(fixedDofs).ToArray();
        // Eliminação de Gauss em banda (meia banda 3) no sistema livre, simétrico e positivo.
        var a = new double[free.Length, free.Length + 1];
        for (var i = 0; i < free.Length; i++)
        {
            for (var j = 0; j < free.Length; j++)
                a[i, j] = k[free[i], free[j]];
            a[i, free.Length] = f[free[i]];
        }

        for (var c = 0; c < free.Length; c++)
            for (var r = c + 1; r < Math.Min(free.Length, c + 4); r++)
            {
                var m = a[r, c] / a[c, c];
                for (var j = c; j <= free.Length; j++)
                    a[r, j] -= m * a[c, j];
            }

        var u = new double[size];
        for (var i = free.Length - 1; i >= 0; i--)
        {
            var s = a[i, free.Length];
            for (var j = i + 1; j < Math.Min(free.Length, i + 4); j++)
                s -= a[i, j] * u[free[j]];
            u[free[i]] = s / a[i, i];
        }

        // Reação no apoio inicial: −(K·u)₀, com a carga unitária fora dele.
        var r0 = 0.0;
        for (var j = 0; j < size; j++)
            r0 += k[0, j] * u[j];
        return -r0;
    }

    private static double StartTorque(WarpingRestraint w, Func<Member, LoadCase> load)
    {
        var m = new StructuralModel();
        Node a = m.AddNode(1, 0, 0, 0), b = m.AddNode(2, L, 0, 0);
        var bar = m.AddMember(new Member(1, a, b, new Section("W14×68", 20, 723, 121, J, WarpingConstant: Cw), new Material("aço", E, 0, G)) { WarpingRestraint = w });
        m.AddSupport(Support.Fixed(a));
        m.AddSupport(Support.Fixed(b));
        var r = LinearStaticAnalysis.Run(m, load(bar));
        Assert.Equal(0, r.Reaction(1).Mx + r.Reaction(2).Mx + 1, 9);
        return -r.Reaction(1).Mx;
    }

    [Theory]
    [InlineData(WarpingRestraint.Both, 0.25)]
    [InlineData(WarpingRestraint.Both, 0.7)]
    [InlineData(WarpingRestraint.Start, 0.25)]
    [InlineData(WarpingRestraint.End, 0.25)]
    [InlineData(WarpingRestraint.None, 0.25)]
    public void Point_torque_splits_by_Vlasov(WarpingRestraint w, double alpha)
    {
        var got = StartTorque(w, bar => new LoadCase("T").Add(new MemberPointMoment(bar, LoadDirection.LocalX, 1, alpha * L)));
        var expected = w == WarpingRestraint.None ? 1 - alpha
            : Reference(alpha, w is WarpingRestraint.Start or WarpingRestraint.Both, w is WarpingRestraint.End or WarpingRestraint.Both);
        Assert.InRange(got, expected - 1e-4, expected + 1e-4);
        if (w == WarpingRestraint.Both && alpha == 0.25)
            Assert.True(got > 1.05 * (1 - alpha), $"{got}: a ponta perto do torque leva mais que 1 − α"); // antes, 0,75
    }

    [Fact]
    public void Uniform_torque_on_half_the_span_integrates_the_point_solution()
    {
        // m = 1/(L/2) em [0, L/2]: a parte da ponta inicial é a média da solução pontual nessa metade.
        var got = StartTorque(WarpingRestraint.Both,
            bar => new LoadCase("t").Add(new MemberDistributedMoment(bar, LoadDirection.LocalX, 2 / L, 2 / L, 0, L / 2)));
        var expected = Enumerable.Range(0, 50).Average(i => Reference((i + 0.5) / 100, true, true));
        Assert.InRange(got, expected - 1e-4, expected + 1e-4);
    }

    [Theory]
    [InlineData(WarpingRestraint.Both, 0.25)]
    [InlineData(WarpingRestraint.Start, 0.4)]
    public void Without_torsion_stiffness_it_is_the_beam_reaction(WarpingRestraint w, double alpha)
    {
        // λL → 0: viga biengastada, (1 − α)²(1 + 2α); engastada e apoiada, b(3L² − b²)/(2L³) com b = (1 − α)L.
        var b = 1 - alpha;
        var beam = w == WarpingRestraint.Both ? b * b * (1 + 2 * alpha) : b * (3 - b * b) / 2;
        Assert.InRange(MemberMatrices.WarpingShare(1e-4, w, alpha), beam - 1e-3, beam + 1e-3);
        Assert.InRange(MemberMatrices.WarpingShare(200, w, alpha), b - 0.01, b + 0.01);
    }
}
