# Exemplos de Gu e Huang → referências do OpenSees

Transcrição para o OpenSeesPy (3.8) dos `model.tcl` dos capítulos 2, 4.1, 4.2 e 11 de
https://github.com/OpenSeesXMU/A-practical-guide-to-OpenSees---examples. Os registros de aceleração (`elcentro.txt`,
`tabas.txt`, `el.txt`) vêm de lá; copie-os para a pasta de trabalho com os nomes `ch02_elcentro.txt`,
`ch04_tabas.txt` e `ch11_el.txt`.

```bash
python referencias.py   # caps. 2, 4.1 e 11 → ref.json
python secao_4_2.py     # seção 4.2 (flexão elástica e bilinear) → acrescenta ao referencias.json dos testes
```

Os resultados vão, com 7 algarismos, para `tests/Reacao.Solver.Tests/Data/GuHuang/referencias.json`.
