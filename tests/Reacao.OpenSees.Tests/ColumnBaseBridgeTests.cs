using System.Globalization;
using System.Text.Json;
using Reacao.Codes.Nbr;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Base de pilar com chumbadores (NBR 8800:2024, 6.7) no OpenSees: placa em cascas em camadas de von Mises com f_y/γ_a1, toco do
/// pilar em cascas elásticas, concreto só à compressão com teto σ_c,Rd e chumbadores só à tração com teto F_t,Sd. A placa e os
/// chumbadores entram com os mínimos que a norma calcula para (N, M), então a carga última do modelo não pode ficar
/// abaixo desses esforços. Metade da base, por simetria.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class ColumnBaseBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const string Script = """
        import json, math, sys
        import openseespy.opensees as ops

        def linhas(pontos, h):
            p = sorted(set(round(v, 6) for v in pontos))
            r = [p[0]]
            for a, b in zip(p, p[1:]):
                n = max(1, math.ceil((b - a) / h - 1e-9))
                r += [a + (b - a) * i / n for i in range(1, n + 1)]
            return r

        def base(d, bf, tw, tf, lx, ly, xa, ya, t, db, fyd, sigma, ft, N, M):
            ops.wipe()
            ops.model('basic', '-ndm', 3, '-ndf', 6)
            E, h, altura, kc, w, passos = 200e6, 0.04, 0.4, 4e7, 0.012, 40
            hm = (d - tf) / 2
            X = linhas([-lx / 2, lx / 2, -hm, hm, -xa, xa, 0], h)
            Y = linhas([0, ly / 2, bf / 2] + ya, h)
            Z = linhas([0, altura], 0.05)
            nos = {}
            def no(x, y, z):
                k = (round(x, 5), round(y, 5), round(z, 5))
                if k not in nos:
                    nos[k] = len(nos) + 1
                    ops.node(nos[k], x, y, z)
                return nos[k]
            ops.nDMaterial('J2Plasticity', 1, E / 1.2, E / 2.6, fyd, fyd, 0.0, E / 999)
            ops.nDMaterial('PlateFiber', 2, 1)
            ops.section('LayeredShell', 1, 5, *([2, t / 5] * 5))
            ops.section('ElasticMembranePlateSection', 2, E, 0.3, tf, 0.0)
            ops.section('ElasticMembranePlateSection', 3, E, 0.3, tw / 2, 0.0)
            e = 0
            for x1, x2 in zip(X, X[1:]):
                for y1, y2 in zip(Y, Y[1:]):
                    e += 1
                    ops.element('ShellMITC4', e, no(x1, y1, 0), no(x2, y1, 0), no(x2, y2, 0), no(x1, y2, 0), 1)
            for z1, z2 in zip(Z, Z[1:]):
                for s in (-hm, hm):
                    for y1, y2 in zip(Y, Y[1:]):
                        if y2 <= bf / 2 + 1e-6:
                            e += 1
                            ops.element('ShellMITC4', e, no(s, y1, z1), no(s, y2, z1), no(s, y2, z2), no(s, y1, z2), 2)
                for x1, x2 in zip(X, X[1:]):
                    if x1 >= -hm - 1e-6 and x2 <= hm + 1e-6:
                        e += 1
                        ops.element('ShellMITC4', e, no(x1, 0, z1), no(x2, 0, z1), no(x2, 0, z2), no(x1, 0, z2), 3)
            m = no(0, 0, altura)
            for k, n in list(nos.items()):
                if abs(k[2] - altura) < 1e-6 and n != m:
                    e += 1
                    ops.geomTransf('Linear', e, 0, 0, 1)
                    ops.element('elasticBeamColumn', e, m, n, 1.0, E, E / 2.6, 1.0, 1.0, 1.0, e)
                if abs(k[1]) < 1e-6:
                    ops.fix(n, 1 if k == (0, 0, 0) else 0, 1, 0, 1, 0, 1)
            def mola(x, y, *material):
                nonlocal e
                e += 1
                ops.node(50000 + e, x, y, 0.0)
                ops.fix(50000 + e, 1, 1, 1, 1, 1, 1)
                ops.uniaxialMaterial('ElasticMultiLinear', e, *material)
                ops.element('zeroLength', e, 50000 + e, no(x, y, 0), '-mat', e, '-dir', 3)
            def largura(v, i):
                return ((v[i] - v[i - 1] if i else 0) + (v[i + 1] - v[i] if i + 1 < len(v) else 0)) / 2
            for i, x in enumerate(X):
                for j, y in enumerate(Y):
                    f = sigma * largura(X, i) * largura(Y, j)
                    mola(x, y, '-strain', -1.0, -sigma / kc, 0.0, 1.0, '-stress', -1.01 * f, -f, 0.0, 1e-6 * f)
            if db > 0:
                u = ft / (E * 0.75 * math.pi * db / 32)  # comprimento livre de 8 d_b
                for x in (-xa, xa):
                    for y in ya:
                        mola(x, y, '-strain', -1.0, 0.0, u, 1.0, '-stress', -1e-3, 0.0, ft, 1.01 * ft)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            ops.load(m, 0, 0, -N / 2, 0, M / 2, 0)
            ops.constraints('Plain')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-6, 30)
            ops.analysis('Static')
            grau, alvo = (5, w / (lx / 2)) if M > 0 else (3, -math.copysign(w, N))
            ops.integrator('DisplacementControl', m, grau, alvo / passos)
            curva = []
            for _ in range(passos):
                for algoritmo in (('Newton',), ('KrylovNewton',), ('NewtonLineSearch',)):
                    ops.algorithm(*algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    break
                curva.append(ops.getTime())
            return curva

        """;

    /// <summary>N de compressão positiva (kN), M (kN·m); <paramref name="upper"/>, a maior folga esperada da carga última.</summary>
    [Theory]
    [InlineData("C1", 1500, 0, 4, 0.28, 1.80)] // governa a placa em balanço, que é uma estimativa por faixas
    [InlineData("C2", 1100, 60, 4, 0.28, 1.90)]
    [InlineData("C3", 600, 130, 4, 0.28, 1.03)]
    [InlineData("C3", 200, 100, 4, 0.28, 1.03)]
    [InlineData("C3", 50, 80, 4, 0.28, 1.03)]
    [InlineData("C3", 200, 160, 8, 0.13, 1.03)]
    [InlineData("T1", -150, 0, 4, 0.28, 1.03)]
    [InlineData("T2", -100, 10, 4, 0.28, 1.12)]
    [InlineData("T3", -60, 60, 4, 0.28, 1.08)]
    public async Task Carga_ultima_da_base_dimensionada_no_limite(string kase, double axial, double moment, int anchors, double a2, double upper)
    {
        const double d = 0.300, bf = 0.300, tw = 0.008, tf = 0.0125, a1 = 0.060;
        var steel = new SteelGrade(250e3, 400e3);
        var b = new ColumnBase(d, bf, tw, 1, anchors, 0.030, a1, a2, d / 2 + a1, 0.050, steel, steel, 20e3);
        var r = Nbr8800ColumnBase.Check(b, axial, moment);
        Assert.Equal(kase, r.Case);
        var sigma = 0.85 * b.Fck / 1.4;
        var rows = Enumerable.Range(0, anchors / 4).Select(i => (i + 0.5) * a2);
        string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        var args = new[] { d, bf, tw, tf, b.Lx, b.Ly, b.AnchorArm }.Select(N).Append($"[{string.Join(", ", rows.Select(N))}]")
            .Concat(new[] { r.MinPlateThickness, r.MinAnchorDiameter, steel.Fy / 1.1, sigma, r.AnchorTension, axial, moment }.Select(N));
        var script = Script.ReplaceLineEndings("\n") + $"with open(sys.argv[1], 'w') as arquivo: json.dump(base({string.Join(", ", args)}), arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(x => x.Message)));
        var last = JsonDocument.Parse(run.ResultJson!).RootElement.EnumerateArray().Select(x => x.GetDouble()).Max();
        Output.WriteLine($"{kase}, N {axial} kN, M {moment} kN·m, {anchors} chumbadores: t_p,min {1000 * r.MinPlateThickness:F1} mm, d_b,min {1000 * r.MinAnchorDiameter:F1} mm, F_t {r.AnchorTension:F0} kN, σ_c/σ_c,Rd {r.BearingStress / sigma:F2}; carga última do modelo {last:F3} vezes a de cálculo");
        Assert.InRange(last, 0.98, upper);
    }
}
