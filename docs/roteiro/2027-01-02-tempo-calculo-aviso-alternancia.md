# Tempo do cálculo: aviso de alternância da sobrecarga só com laje de concreto

- PR #1910 (Motor, 02/01/2027).
- O aviso LAJE_SEM_ALTERNANCIA montava as regiões de todas as lajes, vigas e panos do modelo e só no fim descartava as lajes de steel deck, protendidas, alveolares e de aço. No prédio de aço da galeria (laje de steel deck, 65.790 incógnitas) eram 13 s em série depois das combinações.
- Agora sai logo quando nenhuma laje pode entrar na lista. Mesmo aviso, mesmos resultados.
- Medido na mesma máquina, uma versão atrás da outra (Release, 4 núcleos, coletor de servidor como no aplicativo): prédio de aço 48 e 46 s → 33 e 35 s; casa de concreto com P-Delta e mais de mil combinações 15,6 e 15,1 s → 15,4 e 15,4 s (sem mudança).
- O que sobra no prédio de aço: 20 s nas 96 combinações com tirantes (33 fatorações de 65.790 incógnitas, 277 resoluções), 8 s nos 10 casos, 4 s na preparação (divisão das barras refaz as listas de carga de cada caso barra a barra). Na casa, 11 dos 15 s são o P-Delta das combinações.
