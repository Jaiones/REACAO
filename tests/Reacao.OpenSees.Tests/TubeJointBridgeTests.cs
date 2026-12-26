using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Reacao.Catalogs;
using Reacao.Catalogs.Materials;
using Reacao.Catalogs.Profiles;
using Reacao.Codes.Design;
using Reacao.Codes.Nbr;
using Reacao.Connections.Design;
using Reacao.Connections.Model;
using Reacao.Core.Model;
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
            def __init__(s, fy, encruamento, meio=False):  # meio: nó X, só a metade z >= 0, com simetria em z = 0
                ops.wipe()
                ops.model('basic', '-ndm', 3, '-ndf', 6)
                s.nos, s.X, s.e, s.secoes, s.fy, s.h = {}, {}, 0, {}, fy, encruamento
                s.meio = meio

            def no(s, p):
                k = tuple(round(float(v), 5) + 0.0 for v in p)
                if k not in s.nos:
                    n = s.nos[k] = len(s.nos) + 1
                    s.X[n] = np.array(p, float)
                    ops.node(n, *map(float, p))
                return s.nos[k]

            def quad(s, pontos, t):
                if s.meio and sum(p[2] for p in pontos) < 0:
                    return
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
                for n in dict.fromkeys(s.no(p) for p in pontos if not s.meio or p[2] > -1e-7):
                    s.viga(m, n)
                return m

            def viga(s, a, b):
                s.e += 1
                v = s.X[b] - s.X[a]
                ops.geomTransf('Linear', s.e, *map(float, np.cross(v, [0, 1.0, 0] if abs(v[1]) < 0.9 * np.linalg.norm(v) else [1.0, 0, 0])))
                ops.element('elasticBeamColumn', s.e, a, b, 0.02, E, E / 2.6, 1e-4, 1e-4, 1e-4, s.e)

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
                fim.append(diagonal(m, [np.array([*p, meia]) for p in pe], np.array([x, 0, meia]), d['v'], d['L'] * d['b'], d['t'], 6 * d['L']))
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
            alto = max(math.pi / 2 * R, max(s for c in curvas for _, s in c) + (0.22 if m.meio else 0.35) * R)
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
            fim = [diagonal(m, [P(*p) for p in c], np.array([d['x'], 0, d0 / 2]), d['v'], d['L'] * d['b'], d['t'], 5 * d['L']) for d, c in zip(diagonais, curvas)]
            return pontas, fim, P(*curvas[0][2 * k]), (curvas[0][2 * k][0], R, 0)

        def colapso(d):
            for g in d['diagonais']:
                g['v'] = np.array([math.copysign(math.cos(g['a']), g['x']) if len(d['diagonais']) > 1 else 0.0, 0, math.sin(g['a'])])
            m = Malha(d['fy'], d['h'], d.get('x', False))
            (esquerda, direita), fim, pe, lateral = (circular if d['redondo'] else retangular)(m, d['b0'], d['t0'], d['diagonais'], 0.8 * d['perna'])
            pe, lateral = (min(m.X, key=lambda n: np.linalg.norm(m.X[n] - np.array(p))) for p in (pe, lateral))
            for n, p in m.X.items():
                if n == esquerda:
                    ops.fix(n, 1, 1, 1, 1, 1, 1)
                elif n == direita:
                    ops.fix(n, 0, 1, 1, 1, int(len(fim) == 1), 1)
                elif m.meio and abs(p[2]) < 1e-7:
                    ops.fix(n, 0, 0, 1, 1, 1, 0)
                elif abs(p[1]) < 1e-7:
                    ops.fix(n, 0, 1, 0, 1, 0, 1)
            if len(fim) == 2:  # a ponta é o meio da diagonal, ponto de inflexão da treliça: gira, mas não sai do eixo
                for n, g in zip(fim, d['diagonais']):
                    longe = len(m.X) + 1000 + n
                    ops.node(longe, *map(float, m.X[n] + np.array([-g['v'][2], 0, g['v'][0]])))
                    ops.fix(longe, 1, 1, 1, 1, 1, 1)
                    m.e += 1
                    ops.uniaxialMaterial('Elastic', m.e, E)
                    ops.element('Truss', m.e, n, longe, 1e-2, m.e)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            for n, g in zip(fim, d['diagonais']):
                ops.load(n, *map(float, g['v'] * g['n'] / 2), 0, 0, 0)
            return empurra(fim[0], math.copysign(1, d['diagonais'][0]['n']), pe, lateral, d['b0'])

        def empurra(no, sentido, pe, lateral, b0):
            ops.constraints('Transformation')
            ops.numberer('RCM')
            ops.system('UmfPack')
            ops.test('NormDispIncr', 1e-5, 12)
            ops.algorithm('Newton')
            ops.integrator('LoadControl', 1.0)
            ops.analysis('Static')
            passo = primeiro = 2e-4 * b0
            carga = [0.0]
            while passo > primeiro / 200 and len(carga) < 150:
                ops.integrator('DisplacementControl', no, 3, sentido * passo)
                for algoritmo in ('Newton', 'NewtonLineSearch', 'KrylovNewton'):
                    ops.algorithm(algoritmo)
                    if ops.analyze(1) == 0:
                        break
                else:
                    passo /= 3
                    continue
                if abs(ops.nodeDisp(pe, 3) - ops.nodeDisp(lateral, 3)) > 0.03 * b0:
                    break
                carga.append(ops.getTime())
                passo = min(1.3 * passo, 6 * primeiro)
                if carga[-1] < 0.95 * max(carga):
                    break
            return max(carga)

        def cartela(d):
            # Meia seção do tubo com as costas apoiadas; cartela elástica no plano de simetria; chapa de reforço em cascas
            # próprias, presa à face só pelo contorno. A faixa do filete ganha a perna na espessura.
            m = Malha(d['fy'], d['h'])
            b0, t0, h1, meia = d['b0'], d['t0'], d['h1'], (d['b0'] - d['t0']) / 2
            w, tp, bp, lp = d['tg'] / 2 + 0.8 * d['perna'], d['tp'], d['bp'], d['lp']
            comprido, largo = (lp / 2, bp / 2) if tp else (h1 / 2, w)
            borda = comprido + 0.8 * b0
            X = divide([-borda - 2.2 * b0, -borda, -comprido, -h1 / 2, 0, h1 / 2, comprido, borda, borda + 2.2 * b0], lambda a, b: b0 / 6 if max(abs(a), abs(b)) < borda + 1e-6 else b0 / 2)
            Y, Z = divide([0, w, largo, meia], lambda a, b: b0 / 10), divide([-meia, meia], lambda a, b: b0 / 8)
            anel = [(y, meia) for y in Y] + [(meia, z) for z in Z[::-1][1:]] + [(y, -meia) for y in Y[::-1][1:]]
            solda = lambda x1, x2, y: d['perna'] if y < w + 1e-6 and abs(x1 + x2) < h1 else 0
            for x1, x2 in zip(X, X[1:]):
                for p, q in zip(anel, anel[1:]):
                    m.quad([(x1, *p), (x2, *p), (x2, *q), (x1, *q)], t0 + (solda(x1, x2, q[0]) if not tp and p[1] == q[1] == meia else 0))
            z = meia
            if tp:
                z += (t0 + tp) / 2
                xs, ys = [x for x in X if abs(x) < lp / 2 + 1e-6], [y for y in Y if y < bp / 2 + 1e-6]
                for x1, x2 in zip(xs, xs[1:]):
                    for y1, y2 in zip(ys, ys[1:]):
                        m.quad([(x1, y1, z), (x2, y1, z), (x2, y2, z), (x1, y2, z)], tp + solda(x1, x2, y2))
                for x in xs:
                    for y in ys:
                        if abs(x) > lp / 2 - 1e-6 or y > bp / 2 - 1e-6:
                            m.viga(m.no((x, y, meia)), m.no((x, y, z)))
            ops.section('ElasticMembranePlateSection', 999, E, 0.3, d['tg'] / 2, 0.0)
            xs, alto = [x for x in X if abs(x) < h1 / 2 + 1e-6], [z + 0.02 * i for i in range(7)]
            for x1, x2 in zip(xs, xs[1:]):
                for a, b in zip(alto, alto[1:]):
                    m.e += 1
                    ops.element('ShellNLDKGQ', m.e, *[m.no(p) for p in ((x1, 0, a), (x2, 0, a), (x2, 0, b), (x1, 0, b))], 999)
            cabo = m.tampa([(x, 0, alto[-1]) for x in xs], (0, 0, alto[-1] + 1e-4))
            pontas = [m.tampa([(x, *p) for p in anel], (x, 0, 1e-4)) for x in (X[0], X[-1])]
            for n, p in m.X.items():
                if n in pontas:
                    ops.fix(n, int(n == pontas[0]), 1, 1, 1, 1, 1)
                elif abs(p[1]) < 1e-7:
                    ops.fix(n, 0, 1, 0, 1, 0, 1)
                elif abs(p[1] - meia) < 1e-7 and abs(p[2] + meia) < 1e-7:
                    ops.fix(n, 0, 0, 1, 0, 0, 0)
            ops.timeSeries('Linear', 1)
            ops.pattern('Plain', 1, 1)
            ops.load(cabo, 0, 0, d['n'] / 2, 0, -d['m'] / 2, 0)
            x = h1 / 2 if d['m'] else 0.0
            pe = m.no((x, 0, z))
            lateral = min(m.X, key=lambda n: np.linalg.norm(m.X[n] - np.array([x, meia, 0])))
            return empurra(pe, 1, pe, lateral, b0)

        """;

    /// <summary>Banzo e diagonais iguais, quadrados ou circulares, A36; nó T ou X (uma diagonal de cada lado) a 90° com a diagonal comprimida, ou nó K a 45° com as pontas das diagonais presas ao eixo delas.</summary>
    [Theory]
    [InlineData(false, "T", 0.150, 0.0063, 0.090, 0.0063)]
    [InlineData(false, "K", 0.150, 0.0063, 0.090, 0.0063)]
    [InlineData(false, "K", 0.150, 0.0063, 0.0675, 0.0063)]
    [InlineData(true, "T", 0.1683, 0.0063, 0.0889, 0.0063)]
    [InlineData(true, "K", 0.1683, 0.0063, 0.0889, 0.0063)]
    [InlineData(true, "X", 0.1683, 0.0042, 0.0889, 0.0042)]
    public async Task No_soldado_contra_o_colapso(bool round, string joint, double b0, double t0, double b, double t)
    {
        const double leg = 0.005;
        const string steel = "ASTM A36";
        var k = joint == "K";
        var angle = k ? Math.PI / 4 : Math.PI / 2;
        var area = round ? Math.PI * (b0 - t0) * t0 : 4 * (b0 - t0) * t0;
        var leans = k ? new[] { -Math.Cos(angle), Math.Cos(angle) } : new[] { 0.0 };
        // Banzo só tracionado (k_n = k_p = 1); 1 kN na diagonal: a resistência é o inverso do aproveitamento, sem a solda.
        var braces = leans.Select((x, i) => new RhsBrace(i + 1, b, b, t, false, angle, x, i, 1 - i, leg)).ToList();
        var step = round
            ? TubeJointDesign.Check(b0, t0, area, steel, 0, leans.Select((x, i) => new TubeBrace(i + 1, b, t, angle, i, 1 - i, leg) { Lean = x, Crossed = joint == "X" }).ToList(), steel)
            : RhsJointDesign.Check(b0, b0, t0, area, steel, 0, braces, steel);
        // Diagonais afastadas até o afastamento mínimo, como na verificação.
        var e = k && !round ? Math.Ceiling(1000 * Math.Max(0, Math.Max(2 * t, 0.5 * (b0 - b)) - RhsJointDesign.Gap(b0, braces[0], braces[1])) * Math.Tan(angle) / 2) / 1000 : 0;
        var norm = 1 / step.Steps.Where(s => s.Id.EndsWith(".modo", StringComparison.Ordinal) || s.Id.EndsWith(".face", StringComparison.Ordinal) || s.Id.EndsWith(".puncao", StringComparison.Ordinal))
            .Max(s => s.Verdict!.Utilization);
        Assert.True(step.Steps[0].Verdict!.Ok, step.Steps[0].Comment);

        var data = JsonSerializer.Serialize(new
        {
            redondo = round,
            x = joint == "X",
            b0,
            t0,
            perna = leg,
            fy = 250e3 / 1.1,
            h = Hardening,
            diagonais = leans.Select((x, i) => new { b, t, a = angle, x = (b0 / 2 + e) * x / Math.Sin(angle), n = i == 0 ? -1.0 : 1.0, L = k ? 5 : 3 }),
        });
        var last = await Collapse("colapso", data);
        Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"nó {joint} {(round ? "circular" : "retangular")}: norma {norm:F0} kN, colapso {last:F0} kN, razão {last / norm:F2}"));

        // No K retangular com β < 0,6 e b₀/t₀ > 15 a verificação usa (N_7.10 + 2·N_7.11)/3; só a tabela 7.10 daria 0,82 no caso de β 0,45.
        Assert.InRange(last / norm, 1.0, 2.0);
    }

    /// <summary>
    /// O modelo contra ensaio: nó KJ-22 de O. Fleischer, "Axial beanspruchte K-Knoten aus dünnwandigen Rechteckhohlprofilen",
    /// tese, KIT, Karlsruhe, 2014, tabelas 5.2 e 5.3: 163 kN com 3% de b₀ de afundamento (medidas e f_y medidos).
    /// </summary>
    [Fact]
    public async Task No_K_retangular_contra_ensaio()
    {
        const double b = 0.080, t = 0.003, gap = 0.0369;
        var angle = Math.PI / 4;
        var x = gap / 2 + b / 2 / Math.Sin(angle);
        var last = await Collapse("colapso", JsonSerializer.Serialize(new
        {
            redondo = false,
            b0 = 0.1502,
            t0 = 0.0037,
            perna = 1.2 * t,
            fy = 459e3,
            h = Hardening,
            diagonais = new[] { -1.0, 1.0 }.Select(side => new { b, t, a = angle, x = side * x, n = side, L = 5 }),
        }));
        Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"KJ-22: ensaio 163 kN, modelo {last:F0} kN, razão {last / 163:F2}"));
        Assert.InRange(last / 163, 0.85, 1.05);
    }

    /// <summary>
    /// Cartela de 8 mm soldada na face de pilar 100 × 100 × 4,75 (MR250), diagonal tracionada a 90° ou a 45° do pilar. Compara com o
    /// colapso a maior força que o Reação aprova sem reforço (EN 1993-1-8, tabela 7.12) e a maior com a chapa de reforço que ele
    /// propõe, limitada também pelas paredes laterais do tubo (tabelas 7.11 e 7.14).
    /// </summary>
    [Theory]
    [InlineData(4.0, false)]
    [InlineData(4.0, true)]
    [InlineData(7.0, false)]
    [InlineData(7.0, true)]
    public async Task Cartela_na_face_de_pilar_tubular_contra_o_colapso(double top, bool reinforced)
    {
        const double b0 = 0.1, t0 = 0.00475;
        var model = new StructuralModel();
        var steel = SteelGrades.MR250.ToCoreMaterial();
        Section P(string name) => ProfileCatalogs.All.SelectMany(x => x.Profiles).First(p => p.Designation == name).ToCoreSection();
        var n = new[] { model.AddNode(1, 0, 0, 0), model.AddNode(2, 0, 0, 4), model.AddNode(3, 0, 0, 8), model.AddNode(4, 3, 0, top) };
        model.AddMember(new Member(1, n[0], n[1], P("Tubo 100 x 100 x 4,75"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(2, n[1], n[2], P("Tubo 100 x 100 x 4,75"), steel) { Design = new MemberDesign { Role = MemberRole.Column } });
        model.AddMember(new Member(3, n[1], n[3], P("Tubo Ø 60,30 x 3,00"), steel) { Design = new MemberDesign { Role = MemberRole.Brace } });
        model.AddSupport(Support.Pinned(n[0]));
        model.Connections = BracingTemplates.Generate(model, new ConnectionPreference(Welded: true), new BraceForce(150), nodes: new HashSet<int> { 2 }).Connections;
        var c = Assert.IsType<GenericConnection>(Assert.Single(model.Connections));
        var weld = c.Operations.OfType<WeldOperation>().Single(w => w.TargetIsMember && w.Target == c.SupportingMember);
        var gusset = c.Operations.OfType<PlateOperation>().Single(o => o.Id == weld.Part);

        // Maior força aprovada: na parede sozinha, ou com a chapa da "Saída proposta" (com as medidas que o texto dá).
        (double Plate, double Width, double Length)? Approved(double f)
        {
            var steps = BracingDesign.Governing(model, new BraceForce(f), c)!.Value.Trail!.All().ToList();
            if (steps.Single(x => x.Title.StartsWith("Parede do tubo sob a cartela", StringComparison.Ordinal)).Verdict!.Ok)
            {
                return (0, 0, 0);
            }

            var plate = Regex.Match(steps.Single(x => x.Title == "Saída proposta").Comment!, @"chapa de reforço de ([\d.,]+) mm soldada .*?, de (\d+) × (\d+) mm");
            double Metres(int i) => double.Parse(plate.Groups[i].Value.Replace(',', '.'), CultureInfo.InvariantCulture) / 1000;
            return reinforced && plate.Success ? (Metres(1), Metres(2), Metres(3)) : null;
        }

        var (low, high) = (1.0, 5000.0);
        while (high - low > 0.5)
        {
            var middle = (low + high) / 2;
            (low, high) = Approved(middle) is null ? (low, middle) : (middle, high);
        }

        var (tp, bp, lp) = Approved(low)!.Value;
        Assert.Equal(reinforced, tp > 0);
        var angle = Math.Atan2(3, top - 4);
        var data = JsonSerializer.Serialize(new
        {
            b0,
            t0,
            h1 = weld.Weld.Length,
            tg = gusset.Thickness,
            perna = weld.Weld.Leg,
            tp,
            bp,
            lp,
            fy = 250e3 / 1.1,
            h = Hardening,
            n = Math.Sin(angle),
            m = top > 4 ? Math.Cos(angle) * b0 / 2 : 0,
        });
        var last = await Collapse("cartela", data);
        Output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cartela {weld.Weld.Length * 1000:F0} mm, reforço {tp * 1000:F1} × {bp * 1000:F0} × {lp * 1000:F0} mm: aprovado {low:F0} kN, colapso {last:F0} kN, razão {last / low:F2}"));
        Assert.InRange(last / low, 0.97, 2.5);
    }

    private async Task<double> Collapse(string function, string data)
    {
        var script = Script.ReplaceLineEndings("\n") + $"resultado = {function}(json.loads('{data}'))\nwith open(sys.argv[1], 'w') as arquivo: json.dump([resultado], arquivo)\n";
        var run = await OpenSeesRunner.RunAsync(OpenSeesAvailability.Require(), script, cancellationToken: Token);
        Assert.True(run.Succeeded, string.Join(" | ", run.Diagnostics.Select(x => x.Message)));
        return JsonDocument.Parse(run.ResultJson!).RootElement[0].GetDouble();
    }

    private sealed class BraceForce(double n) : IDesignForces
    {
        public IReadOnlyList<DesignCombination> Combinations { get; } = [new DesignCombination("ELU", true)];

        public IReadOnlyList<SectionForces> Stations(int memberId, string combination) =>
            [new SectionForces(0, memberId == 3 ? n : 0, 0, 0, 0, 0, 0), new SectionForces(1, memberId == 3 ? n : 0, 0, 0, 0, 0, 0)];
    }

    /// <summary>Encruamento linear até f_u: (400 − 250) MPa em 15% de deformação, E/200. Sem ele o nó K retangular cai a 0,8.</summary>
    private const double Hardening = 200e6 / 200;
}
