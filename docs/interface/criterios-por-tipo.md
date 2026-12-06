# Proposta: critérios de projeto por material e tipo de barra

Status: proposta da Interface (avaliação de 06/12, item 8), espera a aprovação do João. Não há código.

![Proposta](criterios-por-tipo.png)

## O problema

A janela "Tipo de barra" junta numa barra só tudo o que a NBR 8800 pede: tipo, flambagem (K, Lb), flambagem lateral (travamentos, Cb), flecha e disposição da seção. Isso funciona para o aço, mas o concreto pede outras coisas: agressividade ambiental, cobrimento, concreto mínimo, faixa de bitolas, estribos, abertura de fissura e flecha. Pôr tudo nas mesmas abas, barra a barra, fica confuso, e o engenheiro acaba repetindo o mesmo valor em dezenas de barras.

## A ideia

Como as opções por tipo de elemento do CYPE 3D e as configurações do Eberick:

1. **Critérios de projeto** (Configuração do projeto): uma lista por material e tipo de barra.
   - Aço, NBR 8800: pilar, viga, terça ou longarina, contravento e tirante.
   - Concreto, NBR 6118: pilar e viga; laje quando houver.
   - Cada critério guarda só o que faz sentido para aquele material e tipo. Para o concreto, a agressividade ambiental já sugere o cobrimento, o concreto mínimo e a abertura de fissura; o engenheiro pode mudar.
2. **A barra herda.** A barra tem material e tipo, e com isso um critério. Na barra aparece o que ela usa, marcado "do critério". Só o que for diferente nela é guardado na barra ("só nesta barra", com "voltar"). Mudar o critério muda todas as barras que não têm ajuste próprio.
3. **As abas seguem o material.** Barra de aço mostra flambagem, travamento lateral, flecha e disposição; barra de concreto mostra durabilidade, armadura e serviço. Não aparecem campos que não valem para o material.
4. **Duplicar critério** para casos particulares ("Viga de cobertura", "Pilar de canto"), em vez de ajustar barra a barra.

## O que muda fora da Interface

- **Formato (núcleo):** lista de critérios no `.reacao` e, na barra, o nome do critério mais os ajustes próprios. Hoje o projeto da barra (`MemberDesign`, formato 7) guarda tudo na barra. Precisa de issue para o núcleo, com migração: cada barra de hoje vira "critério do tipo + ajustes".
- **Normas (Reacao.Codes):** os valores sugeridos pela agressividade (NBR 6118) e a lista de campos de cada norma vêm da frente de Normas, com as fontes citadas; a Interface só mostra.

## Próximos passos, se aprovado

1. Issue "interface" para o núcleo (formato) e para Normas (campos e sugestões da NBR 6118).
2. Tela de Critérios de projeto com os critérios de aço de hoje (sem mudar o cálculo).
3. Janela da barra com "do critério" e "só nesta barra".
4. Concreto quando a frente de Normas tiver a NBR 6118.
