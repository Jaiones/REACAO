# ADR 0162 — Ligações: elementos finitos de casca no solver do Reação, com o OpenSees como conferência

- Situação: proposta
- Data: 2026-12-20
- Frente: ligações (v0.8, roteiro 8.6); detalha o item 6 da ADR 0161

## Contexto

A ADR 0161 previu o cálculo da ligação genérica (e a conferência dos tipos prontos) por elementos finitos de casca
"pela ponte OpenSees", como no CYPE Connect: aproveitamento por peça, von Mises, deformação plástica limite de 5%
(EN 1993-1-5, anexo C), rigidez à rotação e classificação, e flambagem depois.

Olhando o código em 20/12/2026, o solver do Reação já tem o que precisa para a casca:

- `ShellElement` (quadrilátero e triângulo) e as restrições `EqualConstraint` e `RigidBodyConstraint` no Core;
- `LayeredShellAnalysis` com `LayerMaterial.VonMises` (elastoplástico perfeito em estado plano, retorno de Simo e
  Taylor, 1986), que guarda a deformação plástica por camada;
- a ponte OpenSees exporta cascas (`ASDShellQ4`) e compara resultados (`EngineComparer`, `CrossCheck`).

Depender só do OpenSees obrigaria o usuário a instalá-lo para verificar uma ligação genérica, o que não combina com a
regra do projeto de o Reação calcular sozinho e usar o OpenSees como segunda opinião.

## Decisão

1. **Solver principal: o do Reação.** `Reacao.Connections` monta um `StructuralModel` só de cascas para a ligação
   (`ConnectionFem`), a partir da genérica (`ConnectionTemplates.ToGeneric` para os tipos prontos):
   - chapas das operações em malha de quadriláteros (padrão de 25 mm, ajustável; abaixo de 20 mm o contato por conjunto
     ativo fica lento);
   - mesas e alma de cada barra num trecho de pelo menos 2·d a partir do nó, também em casca;
   - parafusos como barras elásticas entre as superfícies médias das peças que atravessam, com rótula de corte e tração
     transmitida (no começo sem pré-tensão);
   - soldas como nós em comum (ou `EqualConstraint`) ao longo do cordão;
   - na ponta livre de cada barra, `RigidBodyConstraint` com os esforços de `ConnectionForces.At`; a barra que apoia
     (ou a fundação, na base) fica presa na outra ponta.
2. **Fases**, cada uma um PR pequeno:
   - 8.6a: malha e análise linear elástica, tensão de von Mises por elemento e aproveitamento σ_vM/f_y por peça (os
     mesmos números de peça de `PartSolid` e `PartCheck`). Teste com solução fechada (chapa em balanço, flexão e
     cisalhamento).
   - 8.6b: análise elastoplástica pela `LayeredShellAnalysis` com o limite de 5% de deformação plástica; parafusos e
     soldas verificados pelas forças nos elementos, pelos itens da NBR 8800 já em `Nbr8800Connections`.
   - 8.6c: rigidez à rotação pela curva momento-rotação e classificação (NBR 8800, 6.1.2; EN 1993-1-8, 5.2.2), que
     alimenta a mola da análise global (8.3).
   - 8.6d: contato só de compressão entre chapas (efeito alavanca) e flambagem linear.
3. **OpenSees como conferência.** O mesmo modelo de cascas sai pela ponte existente, como já se faz com a estrutura,
   e o resultado aparece lado a lado quando o OpenSees está instalado. Nada da verificação depende dele.

## Consequências

- A ligação genérica pode ser verificada sem programa externo.
- Até a 8.6d não há contato: chapa de extremidade tracionada sem efeito alavanca fica contra a segurança nos
  parafusos; a tela precisa avisar enquanto isso valer (linha em `docs/limitacoes.md`).
- A malha das peças fica no `Reacao.Connections`; o solver não muda na 8.6a. Se faltar algum recurso no solver
  (mola só de compressão, por exemplo), o pedido vai à frente Motor.
