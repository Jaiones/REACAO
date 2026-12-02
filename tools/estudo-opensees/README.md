# Estudo comparativo Reação × OpenSeesPy

Os mesmos casos montados nos dois programas: `os_casos.py` (OpenSeesPy 3.8) e `Bench/` (console .NET 8 que usa o
`Reacao.Solver`), com o script `compara.py`, que imprime as tabelas. Resultados e conclusões em
[docs/estudo-opensees.md](../../docs/estudo-opensees.md).

Casos: placa com cascas, P-Delta e flambagem, grandes deslocamentos, oscilador bilinear e grelha 3D sob El Centro,
pushover com fibras (aço e concreto armado) e grelhas 3D de 960 a 86 700 gl (estático e modal, com massa distribuída e
concentrada).

O projeto `Bench` não faz parte da solução (`Reacao.sln`) nem do CI. Opções dos dois lados: `--grandes` (só as grelhas
de 40 560 e 86 700 gl), `--historico` (só os casos no tempo) e, no `Bench`, `--placa`. O `Bench` lê `os.json` da pasta
atual para usar os mesmos coeficientes de Rayleigh do OpenSees.
