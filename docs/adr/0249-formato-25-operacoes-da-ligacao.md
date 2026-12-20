# ADR 0249 — Formato 25: propriedades por operação da ligação genérica

- Situação: aceita (pedido da Interface A e da frente Ligações; faixa da frente Formato 0240–0249)
- Data: 2026-12-20
- Frente: Formato (dona única de `ModelFile.cs`)
- Relacionadas: ADR 0160 e 0161 (ligações no jeito do CYPE Connect), ADR 0163 (cálculo da ligação), ADR 0244 e 0247

## Contexto

O João pediu a janela de ligações mais próxima do CYPE Connect: uma árvore de operações, cada uma com caixinha para
ligar ou desligar e o seu painel de propriedades. A frente Ligações pediu dados para o cálculo que ainda não tinham
lugar no arquivo.

## Decisão

1. **Toda operação:** `Name` opcional (nome na árvore) e `Enabled` (padrão ligado). Uma operação desligada fica no
   arquivo, mas sai do 3D e do cálculo.
2. **Chapa:** `Shape` Polygon ou Rectangular. A retangular é criada por `PlateOperation.Rectangle` (centrada) e grava
   `width`/`height` no lugar do contorno. `Corners` traz os cantos modificados (vértice, chanfro ou arredondado, medida).
3. **Posição (`PartPlacement`):** `Against` (livre, barra ou peça, o "Encostada a"), `Part` quando encosta numa
   chapa, `Face` (mesa de cima, mesa de baixo, alma ou topo) e `Side` (face anterior ou posterior, a "Localização").
4. **Operações novas:** `stiffener` (enrijecedor na alma: barra, posição a partir da ponta, espessura, chanfro, aço,
   lado ou os dois), `contact` (relação entre duas peças ou barras: com contato, sem contato ou soldada) e `concrete`
   (bloco sob a base: a × b, altura, f_ck em kN/m²).
5. **Modelo de cálculo por barra:** `GenericConnection.MemberModels` (barra, esforços que entram como flags
   N/Vy/Vz/Mx/My/Mz, distância do ponto de aplicação da carga). Uma barra sem entrada recebe todos os esforços, no nó.
6. **Fica para o formato 26:** perfil adicional (mísula ou console), plano de referência com "Ajustar barra" e
   abertura no perfil, que pedem geometria própria.
7. **No arquivo:** valores padrão são omitidos (`enabled` verdadeiro, `against` livre, `side` anterior).
   **Migração:** nada muda do 24 para o 25.

## Consequências

- A Interface A liga a árvore editável. A frente Ligações faz o ConnectionFem, o Check e o ConnectionGeometry pularem
  as operações desligadas, e passa a ler o enrijecedor, o contato, o bloco e o modelo por barra.
- Testes: `Format25Tests` (Codes).
