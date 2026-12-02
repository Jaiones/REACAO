"""Compara os.json (OpenSeesPy) e reacao.json (Reação) e imprime as tabelas do relatório em Markdown.

Uso: python compara.py os.json[,os_grandes.json,...] reacao.json[,reacao_grandes.json,...]
"""
import json
import math
import sys

def load(names):
    out = {}
    for name in names.split(","):
        out.update(json.load(open(name)))
    return out


# Cada argumento aceita vários arquivos separados por vírgula (rodadas parciais: --grandes, --placa).
os_ = load(sys.argv[1])
re_ = load(sys.argv[2])


def pct(a, b):
    return f"{(a / b - 1) * 100:+.4f}%"


def peak_diff(ref, val):
    n = min(len(ref), len(val))
    peak = max(abs(x) for x in ref[:n])
    return max(abs(ref[i] - val[i]) for i in range(n)) / peak, peak


def fmt_t(t):
    return "—" if t is None else (f"{t * 1000:.1f} ms" if t < 1 else f"{t:.2f} s")


# Soluções fechadas
L, E, I, H = 6.0, 2.0e8, 1.0e-4, 10.0
EI = E * I
PCR = math.pi ** 2 * EI / (4 * L * L)
P = 0.5 * PCR
k = math.sqrt(P / EI)
DELTA = H * (math.tan(k * L) - k * L) / (P * k)
MBASE = H * math.tan(k * L) / k
ELASTICA = (0.16064172082517958, 0.4934574803932185)  # u/L e w/L, α = 2 (integração numérica da elástica)

if "placa" in os_ and "placa" in re_:
    a, t, e, nu, q = 4.0, 0.10, 2.5e7, 0.2, 10.0
    navier = 0.00406 * q * a ** 4 / (e * t ** 3 / (12 * (1 - nu ** 2)))
    print("## Placa simplesmente apoiada (4 m × 4 m, t = 0,10 m, q = 10 kN/m²)\n")
    print(f"Navier (placa fina): w = {navier:.6f} m\n")
    print("| Malha | OpenSees ShellMITC4 w | Reação w | Diferença | Tempo OS | Tempo Reação |")
    print("|---|---|---|---|---|---|")
    for n in ("8", "16", "32"):
        o, r = os_["placa"][n], re_["placa"][n]
        print(f"| {n}×{n} | {-o['w']:.9f} | {-r['w']:.9f} | {abs(r['w'] / o['w'] - 1):.1e} | {fmt_t(o['tempo'])} | {fmt_t(r['tempo'])} |")
    print()

print("## P-Delta e flambagem (pilar em balanço, P = 0,5·Pcr, H = 10 kN)\n")
print(f"Solução fechada: δ = {DELTA:.6f} m, M base = {MBASE:.4f} kN·m, Pcr = {PCR:.3f} kN\n")
print("| Elementos | OpenSees PDelta δ | Reação P-Delta δ | OpenSees corrotacional δ | Reação grandes desl. δ | Reação Pcr |")
print("|---|---|---|---|---|---|")
for n in (1, 2, 4, 8):
    o1 = os_["pdelta"][f"PDelta_{n}"]["ux"]; o2 = os_["pdelta"][f"Corotational_{n}"]["ux"]
    r = re_["pdelta"][f"PDelta_{n}"]
    print(f"| {n} | {o1:.6f} ({pct(o1, DELTA)}) | {r['ux']:.6f} ({pct(r['ux'], DELTA)}) | {o2:.6f} | {r['ux_grandes']:.6f} ({pct(r['ux_grandes'], o2)} do OpenSees) | {r['pcr']:.2f} ({pct(r['pcr'], PCR)}) |")

print("\n## Grandes deslocamentos (balanço de 1 m, EI = 1, 40 passos)\n")
print("| Caso | Elementos | OpenSees (u, w) | Reação (u, w), tol. 1e-9 | Reação, tol. 1e-12 |")
print("|---|---|---|---|---|")
for name, exact in (("momento", (-1.0, 0.0)), ("forca", (-ELASTICA[0], -ELASTICA[1]))):
    for n in (4, 8, 16, 32):
        o = os_["grandes"][f"{name}_{n}"]
        r9 = re_["grandes"][f"{name}_{n}_tol1e-9"]
        r12 = re_["grandes"][f"{name}_{n}_tol1e-12"]
        os_txt = f"{o['ux']:.6f}; {o['uy']:.6f}" + (" (não convergiu)" if o["ok"] != 0 else "")
        r9_txt = f"{r9['ux']:.6f}; {r9['uy']:.6f}" if r9["ok"] == 0 else "não convergiu"
        r12_txt = f"{r12['ux']:.6f}; {r12['uy']:.6f}" if r12["ok"] == 0 else "não convergiu"
        print(f"| {name} | {n} | {os_txt} | {r9_txt} | {r12_txt} |")
    print(f"| {name} | exata | {exact[0]:.6f}; {exact[1]:.6f} | | |")

print("\n## Histórico no tempo\n")
d, pk = peak_diff(os_["oscilador"]["u"], re_["oscilador"]["u"])
df, pf = peak_diff(os_["oscilador"]["f"], re_["oscilador"]["f"])
print(f"Oscilador bilinear: pico u {pk:.6f} m, diferença máxima {d:.2e} do pico; força {pf:.4f} kN, diferença {df:.2e}; tempo OpenSees {fmt_t(os_['oscilador']['tempo'])}, Reação {fmt_t(re_['oscilador']['tempo'])}")
d, pk = peak_diff(os_["historico_grelha"]["ux_topo"], re_["historico_grelha"]["ux_topo"])
print(f"Grelha 5×5×20, 1500 passos: pico {pk:.6f} m, diferença máxima {d:.2e} do pico; tempo OpenSees {fmt_t(os_['historico_grelha']['tempo'])} (padrão), {fmt_t(os_.get('historico_grelha_fatora_uma_vez', {}).get('tempo'))} (-factorOnce), Reação {fmt_t(re_['historico_grelha']['tempo'])}")

print("\n## Pushover com fibras (pilar de 3 m, elemento em forças, 5 pontos de Lobatto)\n")
print("| Seção | Deriva | OpenSees V (kN) | Reação V (kN) | Diferença |")
print("|---|---|---|---|---|")
for name in ("aco", "concreto"):
    oc = os_["pushover"][name]["curva"]
    rc = {round(u, 9): v for u, v in re_["pushover"][name]["curva"]}
    for idx in (1, 4, 9, 19, 29, 39, 59):
        u, v = oc[idx]
        if round(u, 9) in rc:
            print(f"| {name} | {u / 3.0 * 100:.2f}% | {v:.3f} | {rc[round(u, 9)]:.3f} | {pct(rc[round(u, 9)], v)} |")
    print(f"| {name} | tempo | {fmt_t(os_['pushover'][name]['tempo'])} | {fmt_t(re_['pushover'][name]['tempo'])} | |")

print("\n## Grelha 3D: resultados e desempenho\n")
print("| Modelo | gl | u topo OpenSees | u topo Reação | T1 OpenSees | T1 Reação | Estático OS | Estático Reação | Modal OS | Modal Reação |")
print("|---|---|---|---|---|---|---|---|---|---|")
for key in sorted((k for k in os_ if k.startswith("grelha")), key=lambda k: (k.endswith("concentrada"), os_[k]["gl"])):
    o = os_[key]; r = re_.get(key)
    if r is None:
        continue
    t1o = o.get("periodos", [None])[0]; t1r = (r.get("periodos") or [None])[0]
    print(f"| {key} | {o['gl']} | {o['ux_topo']:.9f} | {r['ux_topo']:.9f} | {t1o if t1o is None else f'{t1o:.6f}'} | {t1r if t1r is None else f'{t1r:.6f}'} | {fmt_t(o['estatico'])} | {fmt_t(r['estatico'])} | {fmt_t(o.get('modal-genBandArpack'))} | {fmt_t(r.get('modal')) if r.get('modal') is not None else 'erro: ' + r.get('erro_modal', '')[:80]} |")
    po, pr = o.get("periodos"), r.get("periodos")
    if po and pr:
        worst = max(abs(a / b - 1) for a, b in zip(pr, po))
        print(f"|  | maior diferença nos {min(len(po), len(pr))} períodos: {worst:.1e} | | | | | | | | |")
