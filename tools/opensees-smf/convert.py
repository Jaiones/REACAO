# Converte o modelo registrado do OpenSees (capture.py) num modelo de barras planas do Reação, com a mesma rigidez:
# - nós ligados nas translações (equalDOF 1 2; mola de comprimento nulo rígida em 1 e 2) viram um nó só;
# - molas de rotação de comprimento nulo entre dois encaixes de rotação do mesmo nó entram em série na ponta da barra
#   do encaixe secundário (rígida = mesmo encaixe; 1e-9 = rótula);
# - cada barra é representada pela sua flexibilidade básica total f (2 × 2, giros em relação à corda), igual à do
#   OpenSees: barra EI' com molas nas pontas quando as flexibilidades de ponta s = f_ii + 2·f_12 são ≥ 0; quando uma
#   é negativa (emenda de pilar com rigidez modificada), trecho rígido de comprimento a nessa ponta, sem mola.
# - equalDOF só em 1 vira igualdade de Ux entre nós.
import json, sys, math
r = json.load(open(sys.argv[1]))
nodes = {int(k): v for k, v in r["nodes"].items()}
mats = {int(k): v for k, v in r["materials"].items()}

def k_initial(tag):
    m = mats[tag]
    if m[0] in ("Elastic", "IMKBilin"): return m[2]
    if m[0] == "Hysteretic": return m[2] / m[3]
    if m[0] == "MinMax": return k_initial(m[2])
    if m[0] == "Pinching4": return m[2] / m[3]
    raise ValueError(m)

parent = {n: n for n in nodes}
def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]; a = parent[a]
    return a
def union(a, b):
    a, b = find(a), find(b)
    if a != b: parent[max(a, b)] = min(a, b)
rot = {n: n for n in nodes}
def rfind(a):
    while rot[a] != a:
        rot[a] = rot[rot[a]]; a = rot[a]
    return a
def runion(a, b):
    a, b = rfind(a), rfind(b)
    if a != b: rot[max(a, b)] = min(a, b)

ux_ties = []
for e in r["equalDOF"]:
    m, s, dofs = e[0], e[1], e[2:]
    if 1 in dofs and 2 in dofs: union(m, s)
    elif dofs == [1]: ux_ties.append((m, s))
    else: raise ValueError(e)
    if 3 in dofs: runion(m, s)

springs, members = [], []
for e in r["elements"]:
    t = e[0]
    if t == "zeroLength":
        i, j = e[2], e[3]
        im, idr = e.index("-mat"), e.index("-dir")
        mt = e[im + 1:idr]
        dirs = [x for x in e[idr + 1:] if not isinstance(x, str)][:len(mt)]
        dk = {d: k_initial(m) for d, m in zip(dirs, mt)}
        # Rígida só a mola elástica "de ligação" (1e9 nos modelos); mola IMK de pilar grande pode passar de 1e8.
        rigid6 = 6 in dk and mats[mt[dirs.index(6)]][0] == "Elastic" and dk[6] >= 1e8
        if 1 in dk or 2 in dk:
            assert dk.get(1, 0) >= 1e8 and dk.get(2, 0) >= 1e8, e
            union(i, j)
        if 6 in dk:
            if rigid6: runion(i, j)
            else: springs.append((i, j, dk[6]))
    elif t == "elasticBeamColumn":
        members.append(dict(i=e[2], j=e[3], A=e[4], E=e[5], d=(4.0, 4.0, 2.0), I=e[6], truss=False))
    elif t == "ModElasticBeam2d":
        members.append(dict(i=e[2], j=e[3], A=e[4], E=e[5], I=e[6], d=(e[7], e[8], e[9]), truss=False))
    elif t == "truss":
        members.append(dict(i=e[2], j=e[3], A=e[4], E=k_initial(e[5]), I=0.0, d=None, truss=True))
    else:
        raise ValueError(t)

ends = {}
for idx, m in enumerate(members):
    if m["truss"]: continue
    for side, n in ((0, m["i"]), (1, m["j"])):
        ends.setdefault(rfind(n), []).append((idx, side))
end_flex = {}
for (i, j, k) in springs:
    a, b = rfind(i), rfind(j)
    assert find(i) == find(j), ("mola sem translações ligadas", i, j)
    ea, eb = ends.get(a, []), ends.get(b, [])
    if len(eb) == 1: slot, other = b, a
    elif len(ea) == 1: slot, other = a, b
    else: raise ValueError(("encaixe com várias barras dos dois lados", i, j))
    (idx, side), = ends.pop(slot)
    end_flex[(idx, side)] = end_flex.get((idx, side), 0.0) + (1 / k if k > 1e-6 else math.inf)
    rot[slot] = rfind(other)
    ends.setdefault(rfind(other), []).append((idx, side))

# Encaixes de rotação ainda separados num mesmo nó (só as translações ligadas, sem mola): no OpenSees cada encaixe
# tem o seu giro, isto é, rótula. O encaixe com mais pontas de barra fica como o giro do nó; as pontas dos outros
# encaixes (uma por encaixe) ganham rótula.
by_node = {}
for slot, lst in ends.items():
    by_node.setdefault(find(slot), []).append((slot, lst))
released = 0
for node, slots in by_node.items():
    if len(slots) < 2: continue
    slots.sort(key=lambda t: -len(t[1]))
    for slot, lst in slots[1:]:
        assert len(lst) == 1, ("encaixe secundário com várias barras", node, lst)
        (idx, side), = lst
        end_flex[(idx, side)] = math.inf
        released += 1
print("rótulas por giros independentes:", released)

def basic_flex_with_zones(EI, L, a, b):
    # Barra de comprimento L com trechos rígidos a (ponta inicial) e b (final): flexibilidade básica (giros em
    # relação à corda). φ = T·θ, com ψ = −(a·θ1 + b·θ2)/l' o giro da corda do trecho flexível.
    l = L - a - b
    T = [[1 + a / l, b / l], [a / l, 1 + b / l]]
    k = [[4 * EI / l, 2 * EI / l], [2 * EI / l, 4 * EI / l]]
    kb = [[sum(T[p][r] * k[p][q] * T[q][c] for p in range(2) for q in range(2)) for c in range(2)] for r in range(2)]
    det = kb[0][0] * kb[1][1] - kb[0][1] ** 2
    return [[kb[1][1] / det, -kb[0][1] / det], [-kb[1][0] / det, kb[0][0] / det]]

def represent(f, L, force=(False, False)):
    """Barra EI' + (mola ou trecho rígido) em cada ponta com a flexibilidade básica f. Devolve (EI', [a, b], [s1, s2])."""
    EIp = -L / (6 * f[0][1])
    s = [f[0][0] + 2 * f[0][1], f[1][1] + 2 * f[0][1]]
    tol = 1e-12 * f[0][0]
    neg = [s[0] < -tol or force[0], s[1] < -tol or force[1]]
    if not any(neg):
        return EIp, [0.0, 0.0], [max(s[0], 0.0), max(s[1], 0.0)]
    # Incógnitas: EI' e o trecho rígido de cada ponta negativa; equações: f12 e o termo diagonal de cada ponta
    # negativa. A mola das pontas positivas fecha o termo diagonal delas.
    zones = [k for k in (0, 1) if neg[k]]
    x = [EIp] + [0.02 * L for _ in zones]
    def model(x):
        ab = [0.0, 0.0]
        for n, k in enumerate(zones): ab[k] = x[1 + n]
        return basic_flex_with_zones(x[0], L, ab[0], ab[1]), ab
    def residual(x):
        g, _ = model(x)
        return [g[0][1] - f[0][1]] + [g[k][k] - f[k][k] for k in zones]
    for it in range(200):
        rsd = residual(x)
        if max(abs(v) for v in rsd) < 1e-14 * f[0][0]: break
        n = len(x)
        J = [[0.0] * n for _ in range(n)]
        for p in range(n):
            h = 1e-7 * (x[0] if p == 0 else L)
            y = list(x); y[p] += h
            rp = residual(y)
            for q in range(n): J[q][p] = (rp[q] - rsd[q]) / h
        # Eliminação de Gauss pequena.
        A = [J[q] + [-rsd[q]] for q in range(n)]
        for c in range(n):
            piv = max(range(c, n), key=lambda q: abs(A[q][c])); A[c], A[piv] = A[piv], A[c]
            for q in range(n):
                if q != c:
                    fac = A[q][c] / A[c][c]
                    A[q] = [A[q][t] - fac * A[c][t] for t in range(n + 1)]
        for q in range(n): x[q] += A[q][n] / A[q][q]
    g, ab = model(x)
    springs = [0.0, 0.0]
    for k in (0, 1):
        if not neg[k]:
            springs[k] = f[k][k] - g[k][k]
            if springs[k] < -tol:
                return represent(f, L, (True, True))
            springs[k] = max(springs[k], 0.0)
    assert all(v >= 0 for v in ab) and ab[0] + ab[1] < L, ("trecho rígido sem solução", ab)
    return x[0], ab, springs

out = []
for idx, m in enumerate(members):
    (x1, y1), (x2, y2) = nodes[m["i"]], nodes[m["j"]]
    L = math.hypot(x2 - x1, y2 - y1)
    rec = dict(i=find(m["i"]), j=find(m["j"]), A=m["A"], E=m["E"], I=m["I"], truss=m["truss"], conn=[None, None], offset=0.0, offsetEnd=0.0)
    if not m["truss"]:
        EI = m["E"] * m["I"]
        d1, d2, o = m["d"]
        det = d1 * d2 - o * o
        c = L / EI
        f = [[d2 / det * c, -o / det * c], [-o / det * c, d1 / det * c]]
        sf = [end_flex.get((idx, 0), 0.0), end_flex.get((idx, 1), 0.0)]
        if any(math.isinf(x) for x in sf):
            # Rótula numa ponta: a barra fica com a rigidez modificada só na outra; com f infinito a representação
            # é a barra EI·(f) com a ponta liberada. Só ocorre com rigidez padrão nos modelos usados.
            assert m["d"] == (4.0, 4.0, 2.0), ("rótula em barra modificada", idx)
            rec["conn"] = [0.0 if math.isinf(sf[0]) else (1 / sf[0] if sf[0] > 0 else None),
                           0.0 if math.isinf(sf[1]) else (1 / sf[1] if sf[1] > 0 else None)]
            out.append(rec); continue
        f[0][0] += sf[0]; f[1][1] += sf[1]
        EIp, ab, sp = represent(f, L)
        g = basic_flex_with_zones(EIp, L, ab[0], ab[1]); g[0][0] += sp[0]; g[1][1] += sp[1]
        err = max(abs(g[p][q] - f[p][q]) for p in (0, 1) for q in (0, 1)) / f[0][0]
        if err > 1e-9: print("ERRO representação", idx, m["i"], m["j"], err, ab, sp)
        rec["I"] = EIp / m["E"]
        rec["A"] = m["A"] * (L - ab[0] - ab[1]) / L  # mesma rigidez axial
        rec["offset"] = ab[0]
        rec["offsetEnd"] = ab[1]
        tol = 1e-12 * f[0][0]
        rec["conn"] = [None if sp[0] <= tol else 1 / sp[0], None if sp[1] <= tol else 1 / sp[1]]
    out.append(rec)

fix = {find(f[0]): f[1:] for f in r["fix"]}
mass = {}
for mm in r["mass"]:
    n = find(mm[0]); cur = mass.get(n, [0, 0, 0])
    mass[n] = [cur[0] + mm[1], cur[1] + mm[2], cur[2] + mm[3]]
used = sorted({find(n) for n in nodes})
json.dump(dict(source=sys.argv[3] if len(sys.argv) > 3 else "", nodes={n: nodes[n] for n in used}, members=out, fix=fix, mass=mass,
               uxTies=[(find(a), find(b)) for a, b in ux_ties], periods=r["periods"]), open(sys.argv[2], "w"))
print("nós", len(used), "barras", len(out), "molas", len(springs), "com trecho rígido", sum(1 for x in out if x["offset"] + x["offsetEnd"] > 0))
