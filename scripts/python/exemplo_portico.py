"""Exemplo: propõe ao aplicativo aberto um pórtico de três vãos e dois pavimentos, mais um pilar e uma viga avulsos.

Rode com o Reação aberto:  python exemplo_portico.py
A proposta aparece no painel "Propostas do assistente"; nada muda no modelo até você aprovar.
"""

import reacao

vaos = [6.0, 6.0, 5.0]
alturas = [3.5, 3.0]

operacoes = [
    reacao.portico(vaos, alturas, "W 200 x 26,6", "W 250 x 32,7", "MR250", apoio="engaste"),
    # Barras avulsas por coordenadas: um pilar a 5 m do pórtico e a viga que o liga ao topo do primeiro pilar.
    reacao.barra((0.0, 5.0, 0.0), (0.0, 5.0, 6.5), "W 200 x 26,6", "MR250"),
    reacao.barra((0.0, 0.0, 6.5), (0.0, 5.0, 6.5), "W 150 x 13,0", "MR250"),
    reacao.apoio([(0.0, 5.0, 0.0)], "rotula"),
]

try:
    pid, alteracoes = reacao.propor("Pórtico do exemplo: vãos 6 + 6 + 5 m, pavimentos 3,5 + 3,0 m", operacoes)
except reacao.ErroReacao as e:
    raise SystemExit(f"Não foi possível propor: {e}")

print(f"Proposta {pid} pendente, com {sum(len(a) for a in alteracoes)} linhas de diferença.")
print("Aprove ou recuse no painel Propostas do assistente.")
