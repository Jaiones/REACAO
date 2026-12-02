"""Estudo comparativo Reação × OpenSeesPy: lado do OpenSees.

Monta cada caso no OpenSeesPy (testado com a versão 3.8) e grava resultados e tempos em os.json. Os mesmos casos,
com os mesmos dados, estão em Bench/Program.cs (lado do Reação). Unidades: kN, m, s, t.

Uso: python os_casos.py <registro_el_centro_m_s2.txt> [saida.json] [--grandes]
"""
import json
import math
import sys
import time

import openseespy.opensees as ops

RECORD = [float(v) for v in open(sys.argv[1]).read().split()]
OUT = sys.argv[2] if len(sys.argv) > 2 and not sys.argv[2].startswith("--") else "os.json"
G = 1.0  # o registro já está em m/s² (pico 3,13 m/s² = 0,319 g)
res = {}


def static_linear():
    ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack')
    ops.integrator('LoadControl', 1.0); ops.algorithm('Linear'); ops.analysis('Static')


# ---------------------------------------------------------------------------------------------------------------
# Grelha 3D: pilares e vigas elásticos, base engastada, massa de 10 t por nó nas translações.
GRID_A, GRID_E, GRID_G, GRID_J, GRID_I = 0.16, 2.5e7, 1.0e7, 0.004, 0.002


def grid(nb, ns, lumped=False):
    ops.wipe(); ops.model('basic', '-ndm', 3, '-ndf', 6)
    tag = lambda i, j, k: 1 + i + (nb + 1) * (j + (nb + 1) * k)
    for k in range(ns + 1):
        for j in range(nb + 1):
            for i in range(nb + 1):
                ops.node(tag(i, j, k), 6.0 * i, 6.0 * j, 3.0 * k)
                if k == 0:
                    ops.fix(tag(i, j, k), 1, 1, 1, 1, 1, 1)
                elif not lumped or (i == 0 and j == 0):
                    ops.mass(tag(i, j, k), 10.0, 10.0, 0.0 if lumped else 10.0, 0, 0, 0)
    ops.geomTransf('Linear', 1, 0, 0, 1); ops.geomTransf('Linear', 2, 1, 0, 0)
    e = 0
    for k in range(ns):
        for j in range(nb + 1):
            for i in range(nb + 1):
                e += 1; ops.element('elasticBeamColumn', e, tag(i, j, k), tag(i, j, k + 1), GRID_A, GRID_E, GRID_G, GRID_J, GRID_I, GRID_I, 2)
    for k in range(1, ns + 1):
        for j in range(nb + 1):
            for i in range(nb):
                e += 1; ops.element('elasticBeamColumn', e, tag(i, j, k), tag(i + 1, j, k), GRID_A, GRID_E, GRID_G, GRID_J, GRID_I, GRID_I, 1)
        for j in range(nb):
            for i in range(nb + 1):
                e += 1; ops.element('elasticBeamColumn', e, tag(i, j, k), tag(i, j + 1, k), GRID_A, GRID_E, GRID_G, GRID_J, GRID_I, GRID_I, 1)
    return tag


def case_grid(nb, ns, modes=12, solvers=('-genBandArpack',), lumped=False):
    key = f"grelha_{nb}x{nb}x{ns}" + ("_concentrada" if lumped else "")
    t0 = time.perf_counter(); tag = grid(nb, ns, lumped); t1 = time.perf_counter()
    ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1)
    for j in range(nb + 1):
        for i in range(nb + 1):
            ops.load(tag(i, j, ns), 1.0, 0, 0, 0, 0, 0)
    static_linear(); ops.analyze(1); t2 = time.perf_counter()
    r = {"gl": 6 * (nb + 1) ** 2 * ns, "montagem": t1 - t0, "estatico": t2 - t1, "ux_topo": ops.nodeDisp(tag(0, 0, ns), 1)}
    ops.reactions(); r["mx_base"] = ops.nodeReaction(tag(0, 0, 0), 5)
    for s in solvers:
        t3 = time.perf_counter()
        try:
            lam = ops.eigen(s, modes)
            r[f"modal{s}"] = time.perf_counter() - t3
            r["periodos"] = [2 * math.pi / math.sqrt(x) for x in lam]
        except Exception as ex:  # noqa: BLE001
            r[f"modal{s}"] = None
    res[key] = r
    print(key, {k: v for k, v in r.items() if k != "periodos"}, flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Histórico linear na grelha 5×5×20: El Centro (em m/s²) em X, Rayleigh 5% nos modos 1 e 3, Newmark média, 0,01 s.
def case_grid_history(nb=5, ns=20, steps=1500, factor_once=False):
    tag = grid(nb, ns)
    lam = ops.eigen(3); w1, w3 = math.sqrt(lam[0]), math.sqrt(lam[2])
    a0 = 0.05 * 2 * w1 * w3 / (w1 + w3); a1 = 0.05 * 2 / (w1 + w3)
    ops.rayleigh(a0, 0, a1, 0)
    ops.timeSeries('Path', 2, '-dt', 0.01, '-values', *RECORD, '-factor', G)
    ops.pattern('UniformExcitation', 2, 1, '-accel', 2)
    ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack'); ops.test('NormDispIncr', 1e-10, 10)
    # Com '-factorOnce' o OpenSees fatora a matriz efetiva uma vez só (válido no linear com passo constante).
    ops.algorithm('Linear', *(['-factorOnce'] if factor_once else [])); ops.integrator('Newmark', 0.5, 0.25); ops.analysis('Transient')
    t0 = time.perf_counter(); u = []
    for _ in range(steps):
        ops.analyze(1, 0.01); u.append(ops.nodeDisp(tag(0, 0, ns), 1))
    key = "historico_grelha" + ("_fatora_uma_vez" if factor_once else "")
    res[key] = {"a0": a0, "a1": a1, "tempo": time.perf_counter() - t0, "ux_topo": u}
    print(key, res[key]["tempo"], max(map(abs, u)), flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Pilar em balanço (L = 6 m, E = 2·10⁸, A = 0,01, I = 10⁻⁴) com P = 0,5·Pcr e H = 10 kN no topo.
COL_L, COL_E, COL_A, COL_I = 6.0, 2.0e8, 0.01, 1.0e-4
PCR = math.pi ** 2 * COL_E * COL_I / (4 * COL_L ** 2)


def column(n, transf):
    ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
    for k in range(n + 1):
        ops.node(k + 1, 0.0, COL_L * k / n)
    ops.fix(1, 1, 1, 1); ops.geomTransf(transf, 1)
    for k in range(n):
        ops.element('elasticBeamColumn', k + 1, k + 1, k + 2, COL_A, COL_E, COL_I, 1)


def case_pdelta():
    out = {}
    for transf in ('PDelta', 'Corotational'):
        for n in (1, 2, 4, 8):
            column(n, transf)
            ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1); ops.load(n + 1, 10.0, -0.5 * PCR, 0.0)
            ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack'); ops.test('NormDispIncr', 1e-12, 50)
            ops.algorithm('Newton'); ops.integrator('LoadControl', 0.1); ops.analysis('Static')
            ok = ops.analyze(10)
            ops.reactions()
            out[f"{transf}_{n}"] = {"ux": ops.nodeDisp(n + 1, 1), "m_base": ops.nodeReaction(1, 3), "ok": ok}
    res["pdelta"] = out
    print("pdelta", out, flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Grandes deslocamentos: balanço de 1 m (EI = 1) com momento na ponta M = 2π·EI/L (fecha um círculo) e com força
# transversal P·L²/EI = 2; viga corrotacional com n elementos, controle de carga em 40 passos.
def cantilever(n):
    ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
    for k in range(n + 1):
        ops.node(k + 1, k / n, 0.0)
    ops.fix(1, 1, 1, 1); ops.geomTransf('Corotational', 1)
    for k in range(n):
        ops.element('elasticBeamColumn', k + 1, k + 1, k + 2, 1.0e4, 1.0, 1.0, 1)


def case_large():
    out = {}
    for name, load in (("momento", lambda n: (0.0, 0.0, 2 * math.pi)), ("forca", lambda n: (0.0, -2.0, 0.0))):
        for n in (4, 8, 16, 32):
            cantilever(n)
            ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1); ops.load(n + 1, *load(n))
            ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack'); ops.test('NormDispIncr', 1e-12, 100)
            ops.algorithm('Newton'); ops.integrator('LoadControl', 1 / 40); ops.analysis('Static')
            t0 = time.perf_counter(); ok = ops.analyze(40)
            out[f"{name}_{n}"] = {"ux": ops.nodeDisp(n + 1, 1), "uy": ops.nodeDisp(n + 1, 2), "ok": ok, "tempo": time.perf_counter() - t0}
    res["grandes"] = out
    print("grandes", out, flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Oscilador bilinear: m = 1 t, k = 400 kN/m (T = 0,314 s), Fy = 4 kN, encruamento cinemático 2% (Steel01),
# amortecimento 2% proporcional à massa, El Centro (m/s²), 0,01 s, 2000 passos.
def case_sdof():
    ops.wipe(); ops.model('basic', '-ndm', 1, '-ndf', 1)
    ops.node(1, 0.0); ops.node(2, 0.0); ops.fix(1, 1); ops.mass(2, 1.0)
    ops.uniaxialMaterial('Steel01', 1, 4.0, 400.0, 0.02)
    ops.element('zeroLength', 1, 1, 2, '-mat', 1, '-dir', 1)
    w = math.sqrt(400.0); ops.rayleigh(2 * 0.02 * w, 0, 0, 0)
    ops.timeSeries('Path', 2, '-dt', 0.01, '-values', *RECORD, '-factor', G)
    ops.pattern('UniformExcitation', 2, 1, '-accel', 2)
    ops.constraints('Plain'); ops.numberer('Plain'); ops.system('FullGeneral'); ops.test('NormDispIncr', 1e-12, 50)
    ops.algorithm('Newton'); ops.integrator('Newmark', 0.5, 0.25); ops.analysis('Transient')
    t0 = time.perf_counter(); u = []; f = []
    for _ in range(2000):
        ops.analyze(1, 0.01); u.append(ops.nodeDisp(2, 1)); f.append(ops.eleResponse(1, 'force')[1])
    res["oscilador"] = {"u": u, "f": f, "tempo": time.perf_counter() - t0}
    print("oscilador", max(map(abs, u)), max(map(abs, f)), flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Pushover com fibras: pilar em balanço de concreto armado, 3 m, seção 0,40 × 0,60 (flexão na altura de 0,60),
# Concrete01 (fc = 30 MPa, εc0 = 0,002, patamar até εcu = 0,0035, sem tração) e Steel01 (fy = 500 MPa,
# E = 200 GPa, 1% de encruamento), 4 + 4 barras de 25 mm a 0,05 m das faces. Um elemento formulado
# em forças com 5 pontos de Gauss–Lobatto, transformação linear (sem 2ª ordem), controle de deslocamento até 3% de
# deriva em 60 passos, sem força normal (a análise com fibras do Reação não tem carga constante com controle de
# deslocamento, ver o relatório). Também o mesmo pilar em aço (seção retangular cheia, só Steel01).
RC_B, RC_H, RC_L, RC_FC, RC_FY = 0.40, 0.60, 3.0, 30.0e3, 500.0e3
BAR = math.pi * 0.025 ** 2 / 4


def fiber_column(concrete):
    ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
    ops.node(1, 0.0, 0.0); ops.node(2, 0.0, RC_L); ops.fix(1, 1, 1, 1)
    ops.uniaxialMaterial('Steel01', 2, RC_FY, 2.0e8, 0.01)
    layers = 60
    if concrete:
        ops.uniaxialMaterial('Concrete01', 1, -RC_FC, -0.002, -RC_FC, -0.0035)
        ops.section('Fiber', 1)
        for k in range(layers):
            y = -RC_H / 2 + (k + 0.5) * RC_H / layers
            ops.fiber(y, 0.0, RC_B * RC_H / layers, 1)
        for y in (-RC_H / 2 + 0.05, RC_H / 2 - 0.05):
            ops.fiber(y, 0.0, 4 * BAR, 2)
    else:
        ops.section('Fiber', 1)
        for k in range(layers):
            y = -RC_H / 2 + (k + 0.5) * RC_H / layers
            ops.fiber(y, 0.0, RC_B * RC_H / layers, 2)
    ops.geomTransf('Linear', 1); ops.beamIntegration('Lobatto', 1, 1, 5)
    ops.element('forceBeamColumn', 1, 1, 2, 1, 1)


def case_pushover():
    out = {}
    for name, concrete in (("concreto", True), ("aco", False)):
        fiber_column(concrete)
        axial = 0.0
        if axial:
            ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1); ops.load(2, 0.0, -axial, 0.0)
            ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack'); ops.test('NormDispIncr', 1e-10, 50)
            ops.algorithm('Newton'); ops.integrator('LoadControl', 0.1); ops.analysis('Static'); ops.analyze(10)
            ops.loadConst('-time', 0.0); ops.wipeAnalysis()
        ops.timeSeries('Linear', 2); ops.pattern('Plain', 2, 2); ops.load(2, 1.0, 0.0, 0.0)
        ops.constraints('Plain'); ops.numberer('RCM'); ops.system('UmfPack'); ops.test('NormDispIncr', 1e-10, 100)
        ops.algorithm('Newton'); ops.integrator('DisplacementControl', 2, 1, 0.03 * RC_L / 60); ops.analysis('Static')
        t0 = time.perf_counter(); curve = []
        for _ in range(60):
            if ops.analyze(1) != 0:
                break
            ops.reactions(); curve.append([ops.nodeDisp(2, 1), -ops.nodeReaction(1, 1)])
        out[name] = {"curva": curve, "tempo": time.perf_counter() - t0, "axial": axial}
    res["pushover"] = out
    print("pushover", {k: (v["curva"][-1], v["tempo"]) for k, v in out.items()}, flush=True)


# ---------------------------------------------------------------------------------------------------------------
# Placa quadrada simplesmente apoiada (4 m, t = 0,10 m, E = 2,5·10⁷, ν = 0,2) com q = 10 kN/m²: ShellMITC4 com
# malha n × n e carga nos nós por área de influência. Navier: w = 0,00406·q·a⁴/D (placa fina).
def case_plate():
    out = {}
    a, t, e, nu, q = 4.0, 0.10, 2.5e7, 0.2, 10.0
    for n in (8, 16, 32):
        ops.wipe(); ops.model('basic', '-ndm', 3, '-ndf', 6)
        tag = lambda i, j: 1 + i + (n + 1) * j
        h = a / n
        for j in range(n + 1):
            for i in range(n + 1):
                ops.node(tag(i, j), i * h, j * h, 0.0)
                edge = i in (0, n) or j in (0, n)
                ops.fix(tag(i, j), 1 if (i, j) == (0, 0) else 0, 1 if (i, j) in ((0, 0), (n, 0)) else 0, 1 if edge else 0, 0, 0, 1)
        ops.section('ElasticMembranePlateSection', 1, e, nu, t, 0.0)
        k = 0
        for j in range(n):
            for i in range(n):
                k += 1; ops.element('ShellMITC4', k, tag(i, j), tag(i + 1, j), tag(i + 1, j + 1), tag(i, j + 1), 1)
        ops.timeSeries('Linear', 1); ops.pattern('Plain', 1, 1)
        for j in range(n + 1):
            for i in range(n + 1):
                share = (0.5 if i in (0, n) else 1.0) * (0.5 if j in (0, n) else 1.0)
                ops.load(tag(i, j), 0, 0, -q * h * h * share, 0, 0, 0)
        static_linear(); t0 = time.perf_counter(); ops.analyze(1)
        out[str(n)] = {"w": ops.nodeDisp(tag(n // 2, n // 2), 3), "tempo": time.perf_counter() - t0}
    res["placa"] = out
    print("placa", out, flush=True)


if "--historico" in sys.argv:
    case_sdof()
    case_grid_history(factor_once=True)
    case_grid_history()
    json.dump(res, open(OUT, "w"))
    sys.exit(0)

BIG = "--grandes" in sys.argv
if BIG:
    # Só as grelhas grandes (e o histórico com fatoração única), para juntar a uma rodada --rapido.
    case_grid_history(factor_once=True)
    for nb, ns in [(12, 40), (16, 50)]:
        case_grid(nb, ns, solvers=())
    json.dump(res, open(OUT, "w"))
    sys.exit(0)

case_plate()
case_pdelta()
case_large()
case_sdof()
case_pushover()
case_grid_history(factor_once=True)
case_grid_history()
for nb, ns in [(3, 10), (5, 20), (8, 30)]:
    case_grid(nb, ns)
for nb, ns in [(5, 20), (8, 30)]:
    case_grid(nb, ns, modes=3 * ns // 2, lumped=True)
json.dump(res, open(OUT, "w"))
