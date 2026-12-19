"""Exemplo: lê do aplicativo aberto os quantitativos, a análise modal e o CSV do modelo e imprime um resumo.

Rode com o Reação aberto:  python exemplo_relatorios.py
Só leitura: nada muda no modelo. Os números são do catálogo e do solver; o script só os repete.
"""

import reacao

try:
    q = reacao.quantitativos()
    m = reacao.modal()
    modelo, _ = reacao.csv()
except reacao.ErroReacao as e:
    raise SystemExit(f"Não foi possível ler: {e}")

total = q["total"]
print(f"Barras: {total['barras']}, comprimento {total['comprimento']:.3f} m, peso {total['peso']:.3f} kN")
for modo in m["modos"]:
    print(f"Modo {modo['modo']}: T = {modo['periodo']:.4f} s, massa X {modo['massaX']:.3f}, Y {modo['massaY']:.3f}")
print(f"CSV do modelo: {len(modelo.splitlines())} linhas")
if m.get("aviso"):
    print(m["aviso"])
