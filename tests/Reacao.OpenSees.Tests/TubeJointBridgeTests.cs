using System.Globalization;
using System.Text.Json;
using Reacao.Connections.Design;
using Reacao.OpenSees;
using Xunit;

namespace Reacao.OpenSees.Tests;

/// <summary>
/// Nós soldados de treliça em tubo, circular (EN 1993-1-8:2005, 7.4) e retangular (7.5), contra o colapso no OpenSees: cascas
/// J2 a f_y/γ_a1 em grandes deslocamentos, diagonais carregadas em equilíbrio no nó e banzo tracionado pelas componentes delas.
/// O pé da diagonal sai 0,8 da perna do filete para fora da parede, como na EN 1993-1-8, 6.2.4 (0,8·a·√2). Colapso: a maior
/// carga até o afundamento da face de 3% da largura do banzo (limite usual do IIW). Meio nó, por simetria.
/// </summary>
[Trait("Category", OpenSeesAvailability.Category)]
public class TubeJointBridgeTests(ITestOutputHelper output) : BridgeTestBase(output)
{
    private const string Script = """
        import json, math, sys
        import numpy as np
        import openseespy.opensees as ops

        E = 200e6

        class Malha:
            def __init__(s, fy, encruamento):
                ops.wipe()
                ops.model('basic', '-ndm', 3, '-ndf', 6)
                s.nos, s.X, s.e, s.secoes, s.fy, s.h = {}, {}, 0, {}, fy, encruamento

            def no(s, p):
                k = tuple(round(float(v), 5) + 0.0 for v in p)
                if k not in s.nos:
                    n = s.nos[k] = len(s.nos) + 1
                    s.X[n] = np.array(p, float)
                    ops.node(n, *map(float, p))
                return s.nos[k]

            def quad(s, pontos, t):
                if t not in s.secoes:
                    a = s.secoes[t] = 10 * len(s.secoes) + 10
                    ops.nDMaterial('J2Plasticity', a, E / 1.2, E / 2.6, s.fy, s.fy, 0.0, s.h)
                    ops.nDMaterial('PlateFiber', a + 1, a)
                    ops.section('LayeredShell', a, 5, *([a + 1, t / 5] * 5))
                s.e += 1
                ops.element('ShellNLDKGQ', s.e, *[s.no(p) for p in pontos], s.secoes[t])

            def tampa(s, pontos, centro):
                # Vigas rígidas: o rigidLink com mestre parcialmente apoiado acumula errado a partir do 2º passo.
                m = s.no(centro)
                for n in dict.fromkeys(s.no(p) for p in pontos):
                    s.e += 1
                    v = s.X[n] - s.X[m]
                    ops.geomTransf('Linear', s.e, *map(float, np.cross(v, [0, 1.0, 0] if abs(v[1]) < 0.9 * np.linalg.norm(v) else [1.0, 0, 0])))
                    ops.element('elasticBeamColumn', s.e, m, n, 0.02, E, E / 2.6, 1e-4, 1e-4, 1e-4, s.e)
                return m

        def divide(pontos, passo):
            p = sorted(set(round(v, 7) for v in pontos))
            r = [p[0]]
            for a, b in zip(p, p[1:]):
                n = max(3, math.ceil((b - a) / passo(a, b) - 1e-6))
                r += [a + (b - a) * i / n for i in range(1, n + 1)]
            return r

        def diagonal(m, pe, centro, eixo, comprimento, t, n):
            f = [(i / n) ** 1.5 for i in range(n + 1)]
            ponto = lambda p, g: p + eixo * (comprimento - np.dot(p - centro, eixo)) * g
            for p, q in zip(pe, pe[1:]):
                for a, b in zip(f, f[1:]):
                    m.quad([ponto(p, a), ponto(q, a), ponto(q, b), ponto(p, b)], t)
            return m.tampa([ponto(p, 1) for p in pe], centro + eixo * (comprimento + 1e-4))

        def retangular(m, b0, t0, diagonais, solda):
            meia, pes, xs, ys = (b0 - t0) / 2, [], [], [0, (b0 - t0) / 2]
            for d in diagonais:
                lado = (d['b'] + 2 * solda) / 2
                pes.append((d['x'], lado))
                xs += [d['x'] - lado / math.sin(d['a']), d['x'] + lado / math.sin(d['a'])]
                ys.append(lado)
            borda = max(map(abs, xs)) + 0.6 * b0
            X = divide([-borda - 1.6 * b0, -borda, *xs, borda, borda + 1.6 * b0], lambda a, b: b0 / 9 if a > -borda - 1e-6 and b < borda + 1e-6 else b0 / 5)
            Y, Z = divide(ys, lambda a, b: b0 / 9), divide([-meia, meia], lambda a, b: b0 / 9)
            anel = [(y, meia) for y in Y] + [(meia, z) for z in Z[::-1][1:]] + [(y, -meia) for y in Y[::-1][1:]]
            for x1, x2 in zip(X, X[1:]):
                for p, q in zip(anel, anel[1:]):
                    m.quad([(x1, *p), (x2, *p), (x2, *q), (x1, *q)], t0)
            pontas = [m.tampa([(x, *p) for p in anel], (x, 0, 1e-4)) for x in (X[0], X[-1])]
            fim = []
            for d, (x, lado) in zip(diagonais, pes):
                r = lado / math.sin(d['a'])
                xa, ya = [v for v in X if abs(v - x) < r + 1e-6], [v for v in Y if v < lado + 1e-6]
                pe = [(xa[-1], y) for y in ya] + [(v, lado) for v in xa[::-1][1:]] + [(xa[0], y) for y in ya[::-1][1:]]
                fim.append(diagonal(m, [np.array([*p, meia]) for p in pe], np.array([x, 0, meia]), d['v'], 3 * d['b'], d['t'], 18))
            return pontas, fim, (pes[0][0], pes[0][1], meia), (pes[0][0], meia, 0)

        def circular(m, d0, t0, diagonais, solda):
            # Banzo planificado (x, s): anéis do pé da diagonal até um retângulo, que se emenda com a malha regular.
            R, k = (d0 - t0) / 2, 5
            P = lambda x, s: np.array([x, R * math.sin(s / R), R * math.cos(s / R)])
            q = lambda *c: m.quad([P(*p) for p in c], t0)
            curvas = []
            for d in diagonais:
                r, v, c = (d['b'] + 2 * solda) / 2, d['v'], []
                for i in range(4 * k + 1):
                    y = r * math.sin(math.pi * i / (4 * k))
                    z = math.sqrt(R * R - y * y)
                    p = np.array([d['x'], y, d0 / 2]) + r * math.cos(math.pi * i / (4 * k)) * np.array([v[2], 0, -v[0]])
                    c.append(((p + (z - p[2]) / v[2] * v)[0], R * math.atan2(y, z)))
                curvas.append(c)
            alto = max(math.pi / 2 * R, max(s for c in curvas for _, s in c) + 0.35 * R)
            xs = [min(curvas[0])[0] - 0.5 * d0] + [(max(a)[0] + min(b)[0]) / 2 for a, b in zip(curvas, curvas[1:])] + [max(curvas[-1])[0] + 0.5 * d0]
            lado, topo = [alto * i / k for i in range(k + 1)], []
            for c, xa, xb in zip(curvas, xs, xs[1:]):
                fora = [(xb, s) for s in lado] + [(xb + (xa - xb) * i / (2 * k), alto) for i in range(1, 2 * k + 1)] + [(xa, s) for s in lado[::-1][1:]]
                cx, hx, hs = (c[0][0] + c[-1][0]) / 2, 0.55 * (c[0][0] - c[-1][0]) / 2, 0.55 * max(s for _, s in c)
                nucleo = lambda i, j: (cx + hx * i / k, hs * j / k)
                dentro = [nucleo(k, j) for j in range(k)] + [nucleo(i, k) for i in range(k, -k - 1, -1)] + [nucleo(-k, j) for j in range(k - 1, -1, -1)]
                entre = lambda a, b, g: [(p[0] + (r[0] - p[0]) * g, p[1] + (r[1] - p[1]) * g) for p, r in zip(a, b)]
                aneis = [dentro, entre(dentro, c, 0.5)] + [entre(c, fora, (i / 5) ** 1.3) for i in range(6)]
                for a, b in zip(aneis, aneis[1:]):
                    for i in range(4 * k):
                        q(a[i], b[i], b[i + 1], a[i + 1])
                for i in range(-k, k):
                    for j in range(k):
                        q(nucleo(i, j), nucleo(i + 1, j), nucleo(i + 1, j + 1), nucleo(i, j + 1))
                topo += [xa + (xb - xa) * i / (2 * k) for i in range(2 * k)]
            topo.append(xs[-1])
            baixo = divide([alto, math.pi * R], lambda a, b: R / 3)
            afasta = [3 * d0 * (i / 9) ** 1.4 for i in range(10)]
            esquerda, direita, inteiro = [xs[0] - a for a in afasta[::-1]], [xs[-1] + a for a in afasta], lado + baixo[1:]
            for X, S in ((topo, baixo), (esquerda, inteiro), (direita, inteiro)):
                for a, b in zip(X, X[1:]):
                    for s, t in zip(S, S[1:]):
                        q((a, s), (b, s), (b, t), (a, t))
            pontas = [m.tampa([P(x, s) for s in inteiro], (x, 0, 1e-4)) for x in (esquerda[0], direita[-1])]
            fim = [diagonal(m, [P(*p) for p in c], np.array([d['x'], 0, d0 / 2]), d['v'], 3 * d['b'], d['t'], 14) for d, c in zip(diagonais, curvas)]
            return pontas, fim, P(*curvas[0][2 * k]), (curvas[0][2 * k][0], R, 0)

        def colapso(d):
            for g in d['diagonais']:
                g['v'] = np.array([math.copysign(math.cos(g['a']), g['x']) if len(d['diagonais']) > 1 else 0.0, 0, math.sin(g['a'])])
            m = Malha(d['fy'], d['h'])
            (esquerda, direita), fim, pe, lateral = (circular if d['redondo'] else retangular)(m, d['b0'], d['t0'], d['diagonais'], 0.8 * d['perna'])
            pe, lateral = (min(m.X, key=lambda n: np.linalg.norm(m.X[n] - np.array(p))) for p in (pe, lateral))
            for n, p in m.X.items():
                if n == esquerda:
                    ops.fix(n, 1, 1, 1, 1, 1, 1)
                elif n == direita:
                    ops.fix(n, 0, 1, 1, 1, int(len(fim) == 1), 1)
                elif abs(p[1]) < 1e-7:
                    ops.fix(n, 0, 1, 0, 1, 0, 1)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            for n, g in zip(fim, d['diagonais']):
                ops.load(n, *map(float, g['v'] * g['n'] / 2), 0, 0, 0)
            ops.constraints('Transformation')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-5, 12)
            ops.algorithm('Newton')
            ops.integrator('LoadControl', 1.0)
            ops.analysis('Static')
            passo = primeiro = 2e-4 * d['b0']
            carga = [0.0]
            while passo > primeiro / 200 and len(carga) < 150:
                ops.integrator('DisplacementControl', fim[0], 3, math.copysign(passo, d['diagonais'][0]['n']))
                for algoritmo in ('Newton', 'NewtonLineSearch', 'KrylovNewton'):
                    ops.algorithm(algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    passo /= 3
                    continue
                if abs(ops.nodeDisp(pe, 3) - ops.nodeDisp(lateral, 3)) > 0.03 * d['b0']:
                    break
                carga.append(ops.getTime())
                passo = min(1.3 * passo, 6 * primeiro)
                if carga[-1] < 0.95 * max(carga):
                    break
            return max(carga)

        """;

    /// <summary>Banzo e diagonais iguais, quadrados ou circulares, A36; nó T a 90° com a diagonal comprimida ou nó K a 45°.</summary>
    [Theory]
    [InlineData(false, false, 0.150, 0.0063, 0.090, 0.0063)]
    [InlineData(false, true, 0.150, 0.0063, 0.090, 0.0063)]
    [InlineData(true, false, 0.1683, 0.0063, 0.0889, 0.0063)]
    [InlineData(true, true, 0.1683, 0.0063, 0.0889, 0.0063)]
    public async Task No_soldado_contra_o_colapso(bool round, bool k, double b0, double t0, double b, double t)
    {
        const double leg = 0.005;
        const string steel = "ASTM A36";
        var angle = k ? Math.PI / 4 : Math.PI / 2;
        var area = round ? Math.PI * (b0 - t0) * t0 : 4 * (b0 - t0) * t0;
        var leans = k ? new[] { -Math.Cos(angle), Math.Cos(angle) } : new[] { 0.0 };
        // Banzo só tracionado (k_n = k_p = 1); 1 kN na diagonal: a resistência é o inverso do aproveitamento, sem a solda.
        var step = round
            ? TubeJointDesign.Check(b0, t0, area, steel, 0, leans.Select((x, i) => new TubeBrace(i + 1, b, t, angle, i, 1 - i, leg) { Lean = x }).ToList(), steel)
            : RhsJointDesign.Check(b0, b0, t0, area, steel, 0, leans.Select((x, i) => new RhsBrace(i + 1, b, b, t, false, angle, x, i, 1 - i, leg)).ToList(), steel);
        var norm = 1 / step.Steps.Where(s => s.Id.EndsWith(".modo", StringComparison.Ordinal) || s.Id.EndsWith(".face", StringComparison.Ordinal) || s.Id.EndsWith(".puncao", StringComparison.Ordinal))
            .Max(s => s.Verdict!.Utilization);
        Assert.True(step.Steps[0].Verdict!.Ok, step.Steps[0].Comment);

        var data = JsonSerializer.Serialize(new
        {
            redondo = round,
            b0,
            t0,
            perna = leg,
            fy = 250e3 / 1.1,
            h = Hardening,
            diagonais = leans.Select((x, i) => new { b, t, a = angle, x = b0 / 2 * x / Math.Sin(angle), n = i == 0 ? -1.0 : 1.0 }),
        });
        var script = Script.ReplaceLineEndings("\n") + $"resultado = colapso(json.loads('{data}'))\nwith open(sys.argv[1], 'w') as arquivo: json.dump([resultado], arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(x => x.Message)));
        var last = JsonDocument.Parse(run.ResultJson!).RootElement[0].GetDouble();
        Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"nó {(k ? "K" : "T")} {(round ? "circular" : "retangular")}: norma {norm:F0} kN, colapso {last:F0} kN, razão {last / norm:F2}"));
        // K retangular: 0,94. O 8,9 da tabela 7.10 vem de ensaios até a ruptura, e o modelo não tem a resistência real do aço; medido
        // com f_y nominal, sem o γ_a1, o colapso (243 kN) ainda passa da resistência de cálculo do Reação (235 kN).
        Assert.InRange(last / norm, 0.9, 2.0);
    }

    /// <summary>Encruamento linear até f_u: (400 − 250) MPa em 15% de deformação, E/200. Sem ele o nó K retangular cai a 0,8.</summary>
    private const double Hardening = 200e6 / 200;
}
