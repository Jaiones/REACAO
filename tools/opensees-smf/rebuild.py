# Remonta no OpenSees o modelo convertido para o Reação (barras EI' + molas de ponta + trechos rígidos) e confere os
# períodos: separa erro de conversão de diferença do motor.
import json, sys, math
import openseespy.opensees as ops
r = json.load(open(sys.argv[1]))
ops.wipe(); ops.model('basic', '-ndm', 2, '-ndf', 3)
nodes = {int(k): v for k, v in r['nodes'].items()}
for n, (x, y) in nodes.items(): ops.node(n, x, y)
for n, f in r['fix'].items(): ops.fix(int(n), *f)
for n, m in r['mass'].items(): ops.mass(int(n), *m)
for a, b in r['uxTies']: ops.equalDOF(a, b, 1)
ops.uniaxialMaterial('Elastic', 1, 1.0)
extra = 10_000_000; tag = 1; mat = 2
for m in r['members']:
    i, j = m['i'], m['j']
    ends = []
    for side, n in ((0, i), (1, j)):
        k = m['conn'][side]
        if k is None or m['truss']:
            ends.append(n); continue
        extra += 1
        x, y = nodes[n]
        ops.node(extra, x, y)
        ops.equalDOF(n, extra, 1, 2)
        ops.uniaxialMaterial('Elastic', mat, k if k > 0 else 1e-9)
        ops.element('zeroLength', 5_000_000 + extra, n, extra, '-mat', mat, '-dir', 3)
        mat += 1
        ends.append(extra)
    if m['truss']:
        ops.uniaxialMaterial('Elastic', mat, m['E']); ops.element('truss', tag, ends[0], ends[1], m['A'], mat); mat += 1
    else:
        (x1, y1), (x2, y2) = nodes[i], nodes[j]; L = math.hypot(x2 - x1, y2 - y1)
        a = m['offset']; b = m.get('offsetEnd', 0.0)
        ux, uy = (x2 - x1) / L, (y2 - y1) / L
        ops.geomTransf('Linear', tag, '-jntOffset', ux * a, uy * a, -ux * b, -uy * b)
        ops.element('elasticBeamColumn', tag, ends[0], ends[1], m['A'], m['E'], m['I'], tag)
    tag += 1
lam = ops.eigen(4)
print("remontado:", [2 * math.pi / math.sqrt(l) for l in lam])
print("original :", [2 * math.pi / math.sqrt(l) for l in r['eigenvalues']])
